// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Reflection;
using MauiNT.Designer.Core.Hosting;
using MauiNT.Designer.Core.Rendering;
using MauiNT.Designer.Core.Samples;
using MauiNT.Designer.Core.Streaming;
using MauiNt;
using MauiNT.Designer.Extensibility.PropertyEditing;
using MauiNT.Designer.Serialization.Xaml;

namespace MauiNT.Designer.SurfaceHost;

/// <summary>
/// The surface host process (<c>--surface-host</c>): owns the design surfaces and the project's code, renders on
/// request. Requests and responses go over the server's pipe (<see cref="HostChannel"/>; stdin and stdout without one);
/// logs go to stderr. The host exits when the channel closes, so it never outlives the server.
/// </summary>
/// <remarks>
/// Milestones M1 to M3 (docs/PLAN.md): documents open, render, measure and reload, and the editing commands run here
/// (<see cref="HostDesign"/>); M4 adds the property grid, resources, data binding, Grid tracks, alignment pins, smart tags
/// and the context menu entries of extensions; M8 loads the project's design assemblies (<see cref="ProjectAssemblies"/>),
/// publishes the context items extensions read and renders their adorners as the glyph layer (<see cref="AdornerLayer"/>).
/// </remarks>
internal static class SurfaceHostMain
{
    public static async Task<int> RunAsync(string? manifestPath, string? channelName = null)
    {
        // The server's pipe is the channel (stdin and stdout without one): what the project's code, a native library or a
        // child process writes to stdout (fd 1) cannot reach it. The pipe is not inherited by child processes.
        using Stream input = channelName is null ? Console.OpenStandardInput() : await ConnectAsync(channelName);
        using Stream output = channelName is null ? Console.OpenStandardOutput() : input;
        var channel = new HostChannel(input, output);

        // Whatever the project's code, an extension or MAUI writes with Console.Write goes to stderr (a line there is
        // relayed at debug), before any of it is loaded; without the server's pipe stdout is the channel.
        Console.SetOut(Console.Error);

        HostDiagnostic[] projectProblems = [];
        if (manifestPath is not null)
        {
            projectProblems = await LoadProjectAsync(manifestPath);
        }

        MauiUi ui = await MauiUi.StartAsync();
        ui.UnhandledException += e => HostStderr.Write($"unhandled {e.GetType().Name} on the UI thread", e.Message);

        var documents = new Dictionary<int, HostSurface>();
        var editors = new Dictionary<int, EditorSurface>();
        var producers = new Dictionary<int, FrameProducer>();
        HostTypeRef[] editorTypes = [];
        bool effectsEnabled = true;
        int nextId = 1;
        try
        {
            while (await channel.ReadRequestAsync() is { } request)
            {
                try
                {
                    switch (request.Operation)
                    {
                        case HostOperation.ViewOptions when request.Effects is bool effects:
                            // Effects rendering (Phase 16p): every surface, applied before each frame.
                            effectsEnabled = effects;
                            await channel.WriteAsync(new HostResponse { Id = request.Id, Ok = true, ViewChanged = true }, default);
                            break;
                        case HostOperation.Ping:
                            await channel.WriteAsync(new HostResponse { Id = request.Id, Ok = true }, default);
                            break;
                        case HostOperation.Open when request.Path?.StartsWith(HostDocumentPaths.EditorPrefix, StringComparison.Ordinal) == true:
                            // editor:<document>:<element>:<property>: a property editor, streamed like a surface.
                            (EditorSurface? editorSurface, string? editorError) = await ui.InvokeAsync(() => OpenEditor(ui, request.Path, documents, editorTypes, request.Theme));
                            if (editorSurface is null)
                            {
                                await channel.WriteAsync(new HostResponse { Id = request.Id, Ok = false, Error = editorError }, default);
                                break;
                            }

                            int editorId = nextId++;
                            editors[editorId] = editorSurface;
                            (double editorWidth, double editorHeight) = await ui.InvokeAsync(() => editorSurface.Renderer.RootSize);
                            await channel.WriteAsync(new HostResponse { Id = request.Id, Ok = true, DocumentId = editorId, RootWidth = editorWidth, RootHeight = editorHeight, Diagnostics = [], Title = editorSurface.Title }, default);
                            break;
                        case HostOperation.Open:
                            (HostSurface? opened, string? error) = await ui.InvokeAsync(() => Open(ui, request.Path ?? string.Empty));
                            if (opened is null)
                            {
                                await channel.WriteAsync(new HostResponse { Id = request.Id, Ok = false, Error = error }, default);
                                break;
                            }

                            int id = nextId++;
                            documents[id] = opened;
                            double width, height;
                            HostDiagnostic[] openedProblems;
                            try
                            {
                                await ui.InvokeAsync(() => opened.Design?.ShowHidden(opened.ShowHidden));
                                (width, height, openedProblems) = await ui.InvokeAsync(() => (opened.Renderer.RootSize.Width, opened.Renderer.RootSize.Height, opened.Diagnostics()));
                            }
                            catch
                            {
                                // The server gets no id for it, so it would never close it: the document goes now.
                                documents.Remove(id);
                                await ui.InvokeAsync(() =>
                                {
                                    opened.Design?.Close();
                                    ui.Application.Close(opened.Renderer.Host);
                                });
                                throw;
                            }

                            await channel.WriteAsync(new HostResponse { Id = request.Id, Ok = true, DocumentId = id, RootWidth = width, RootHeight = height, Diagnostics = [.. projectProblems, .. openedProblems] }, default);
                            break;
                        case HostOperation.RenderFrame when editors.TryGetValue(request.DocumentId ?? 0, out EditorSurface? shown) && request.Viewport is not null:
                            if (!producers.TryGetValue(request.DocumentId!.Value, out FrameProducer? editorProducer))
                            {
                                editorProducer = new FrameProducer(request.FrameDocumentId);
                                producers[request.DocumentId.Value] = editorProducer;
                            }

                            PixelBuffer? editorReuse = editorProducer.Spare;
                            PixelBuffer editorPixels = await ui.InvokeAsync(() => shown.Renderer.Render(request.Viewport, editorReuse));
                            byte[]? editorFrame = editorProducer.Produce(editorPixels, request.Viewport, request.Full, request.Compression);
                            await channel.WriteAsync(new HostResponse { Id = request.Id, Ok = true }, editorFrame ?? ReadOnlyMemory<byte>.Empty);
                            break;
                        case HostOperation.RenderFrame:
                            if (!documents.TryGetValue(request.DocumentId ?? 0, out HostSurface? surface) || request.Viewport is null)
                            {
                                await channel.WriteAsync(new HostResponse { Id = request.Id, Ok = false, Error = "Unknown document or missing viewport." }, default);
                                break;
                            }

                            if (!producers.TryGetValue(request.DocumentId!.Value, out FrameProducer? producer))
                            {
                                producer = new FrameProducer(request.FrameDocumentId);
                                producers[request.DocumentId.Value] = producer;
                            }

                            PixelBuffer? reuse = producer.Spare;
                            bool drawEffects = effectsEnabled;
                            PixelBuffer rendered = await ui.InvokeAsync(() =>
                            {
                                // The view extensions see (the DesignView context item; Phase 16r).
                                surface.Design?.ShowViewport(request.Viewport);
                                DesignEffects.Apply(surface.Load.Page, drawEffects);
                                return surface.Renderer.Render(request.Viewport, reuse);
                            });
                            byte[]? frame = producer.Produce(rendered, request.Viewport, request.Full, request.Compression);
                            await channel.WriteAsync(new HostResponse { Id = request.Id, Ok = true }, frame ?? ReadOnlyMemory<byte>.Empty);
                            break;
                        case HostOperation.Layout when editors.ContainsKey(request.DocumentId ?? 0):
                            // An editor surface has no elements of a document.
                            await channel.WriteAsync(new HostResponse { Id = request.Id, Ok = true, Elements = [] }, default);
                            break;
                        case HostOperation.Layout:
                            if (!documents.TryGetValue(request.DocumentId ?? 0, out HostSurface? measured))
                            {
                                await channel.WriteAsync(new HostResponse { Id = request.Id, Ok = false, Error = "Unknown document." }, default);
                                break;
                            }

                            (HostElementLayout[] elements, HostViewState[]? measuredState) = await ui.InvokeAsync(() =>
                            {
                                measured.Renderer.UpdateLayout();
                                return (LayoutCapture.Capture(measured.Load, measured.Design), measured.Design?.ViewState);
                            });
                            // The design-time view state goes with the layout: the server shows it again on a restarted host.
                            await channel.WriteAsync(new HostResponse { Id = request.Id, Ok = true, Elements = elements, ViewState = measuredState, Inherited = HostDesign.ToHost(measured.Load.Document?.Inherited) }, default);
                            break;
                        case HostOperation.Reload:
                            if (!documents.TryGetValue(request.DocumentId ?? 0, out HostSurface? previous) || previous.Path is null || request.Text is null)
                            {
                                await channel.WriteAsync(new HostResponse { Id = request.Id, Ok = false, Error = "Only XAML documents can be reloaded from text." }, default);
                                break;
                            }

                            // A full reload: the new tree replaces the window's page (incremental reload comes in M3).
                            HostSurface reloaded = await ui.InvokeAsync(() => previous.ReloadKeepingView(LoadWithApplication(request.Text, previous.Path)));
                            documents[request.DocumentId!.Value] = reloaded;
                            // The reload keeps the show-hidden setting (Reload copies the surface).
                            await ui.InvokeAsync(() => reloaded.Design?.ShowHidden(reloaded.ShowHidden));
                            await ui.InvokeAsync(() => RebuildEditors(ui, documents, editors, request.DocumentId.Value, previous.Load.Document));
                            (double reloadedWidth, double reloadedHeight, HostDiagnostic[] reloadedProblems) = await ui.InvokeAsync(() => (reloaded.Renderer.RootSize.Width, reloaded.Renderer.RootSize.Height, reloaded.Diagnostics()));
                            await channel.WriteAsync(new HostResponse { Id = request.Id, Ok = true, DocumentId = request.DocumentId, RootWidth = reloadedWidth, RootHeight = reloadedHeight, Diagnostics = [.. projectProblems, .. reloadedProblems], InPlace = false }, default);
                            break;
                        case HostOperation.Edit:
                            if (!documents.TryGetValue(request.DocumentId ?? 0, out HostSurface? edited) || edited.Design is null || request.Edit is null)
                            {
                                await channel.WriteAsync(new HostResponse { Id = request.Id, Ok = false, Error = "Only XAML documents can be edited." }, default);
                                break;
                            }

                            HostResponse result = await ui.InvokeAsync(() =>
                            {
                                edited.Renderer.UpdateLayout();
                                return edited.Design.Run(request.Id, request.Edit);
                            });
                            await channel.WriteAsync(result, default);
                            break;
                        case HostOperation.TextEdit:
                        case HostOperation.Properties:
                        case HostOperation.EventSignature:
                        case HostOperation.NewTypes:
                            if (!documents.TryGetValue(request.DocumentId ?? 0, out HostSurface? inspected) || inspected.Design is null)
                            {
                                await channel.WriteAsync(new HostResponse { Id = request.Id, Ok = false, Error = request.Operation == HostOperation.TextEdit ? "Only elements of XAML documents have text to edit." : "Only elements of XAML documents have properties." }, default);
                                break;
                            }

                            HostResponse inspection = await ui.InvokeAsync(() =>
                            {
                                try
                                {
                                    inspected.Renderer.UpdateLayout();
                                    return request.Operation switch
                                    {
                                        HostOperation.Properties => inspected.Design.Properties(request.Id, request.Indexes ?? [], request.WithEvents),
                                        HostOperation.NewTypes => inspected.Design.NewTypes(request.Id, request.Index ?? 0, request.Name ?? string.Empty),
                                        HostOperation.EventSignature => inspected.Design.EventSignature(request.Id, request.Index ?? -1, request.Name ?? string.Empty),
                                        _ => inspected.Design.TextEdit(request.Id, request.Index ?? -1),
                                    };
                                }
                                catch (Exception e) when (e is ArgumentException or InvalidOperationException)
                                {
                                    return new HostResponse { Id = request.Id, Ok = true, Error = HostDesign.MessageOf(e) };
                                }
                            });
                            await channel.WriteAsync(inspection, default);
                            break;
                        case HostOperation.Close when editors.Remove(request.DocumentId ?? 0, out EditorSurface? closingEditor):
                            await ui.InvokeAsync(closingEditor.Close);
                            producers.Remove(request.DocumentId ?? 0);
                            await channel.WriteAsync(new HostResponse { Id = request.Id, Ok = true }, default);
                            break;
                        case HostOperation.Close:
                            if (documents.Remove(request.DocumentId ?? 0, out HostSurface? closing))
                            {
                                // Its editors and its extensions' adorner providers go with it.
                                int closedId = request.DocumentId!.Value;
                                EditorSurface[] owned = [.. editors.Where(e => e.Value.Owner == closedId).Select(e => e.Value)];
                                foreach (int editorOf in editors.Where(e => e.Value.Owner == closedId).Select(e => e.Key).ToArray())
                                {
                                    editors.Remove(editorOf);
                                    producers.Remove(editorOf);
                                }

                                await ui.InvokeAsync(() =>
                                {
                                    foreach (EditorSurface editor in owned)
                                    {
                                        editor.Close();
                                    }

                                    closing.Design?.Close();
                                    ui.Application.Close(closing.Renderer.Host);
                                });
                            }

                            producers.Remove(request.DocumentId ?? 0);
                            await channel.WriteAsync(new HostResponse { Id = request.Id, Ok = true }, default);
                            break;
                        case HostOperation.Adorners:
                            // The selection's handles, alignment pins and smart tag are the client's (from the
                            // server's glyphs), and so are a Grid's rails (from the track edges and sizes of the
                            // layout and outline). The adorners of extension providers are the glyph layer.
                            if (!documents.TryGetValue(request.DocumentId ?? 0, out HostSurface? adorned) || request.Viewport is null)
                            {
                                await channel.WriteAsync(new HostResponse { Id = request.Id, Ok = false, Error = "Only XAML documents have adorners." }, default);
                                break;
                            }

                            // Selection behaviors (a ScrollView bringing the selection into view) run when the primary
                            // selection changed.
                            (bool viewChanged, HostDiagnostic[]? adornerFailures, PixelBuffer? layer) = adorned.Design is { } selecting
                                ? await ui.InvokeAsync(() =>
                                {
                                    var failed = new List<Model.FeatureFailure>();
                                    selecting.Features.Failed += failed.Add;
                                    try
                                    {
                                        adorned.Renderer.UpdateLayout();
                                        // The menus of the selection open, the others close (Phase 16q), on every refresh:
                                        // they follow the selection even when it did not change.
                                        bool changed = selecting.ShowMenusFor(request.Index ?? -1, adorned.Renderer.UpdateLayout);
                                        if (request.SelectionChanged && selecting.RunSelectionBehaviors(request.Index ?? -1, out _))
                                        {
                                            changed = true;
                                            adorned.Renderer.UpdateLayout();
                                        }

                                        List<(VisualElement Adorner, Rect Bounds)> placed = selecting.Adorners(request.Index ?? -1, request.Viewport, request.Selection);
                                        PixelBuffer? pixels = placed.Count == 0 ? null : (adornerLayer ??= new AdornerLayer(ui)).Render(placed, adorned.Renderer.RootSize, request.Viewport);
                                        // With those of view subscribers during frames since the last report, once each.
                                        return (changed, HostDesign.Failures([.. selecting.TakeDeferredFailures().Concat(failed).Distinct()]), pixels);
                                    }
                                    finally
                                    {
                                        selecting.Features.Failed -= failed.Add;
                                    }
                                })
                                : (false, null, null);
                            await channel.WriteAsync(new HostResponse { Id = request.Id, Ok = true, ViewChanged = viewChanged, Failures = adornerFailures }, GlyphFrame(layer, request.Viewport, request.FrameDocumentId, request.Compression));
                            break;
                        case HostOperation.Actions:
                        case HostOperation.ContextMenu:
                            if (!documents.TryGetValue(request.DocumentId ?? 0, out HostSurface? tagged) || tagged.Design is null)
                            {
                                // Only elements of XAML documents have smart tags and extension menu entries.
                                await channel.WriteAsync(request.Operation == HostOperation.Actions
                                    ? new HostResponse { Id = request.Id, Ok = true, Actions = [] }
                                    : new HostResponse { Id = request.Id, Ok = true, MenuItems = [] }, default);
                                break;
                            }

                            HostResponse listed = await ui.InvokeAsync(() =>
                            {
                                try
                                {
                                    tagged.Renderer.UpdateLayout();
                                    return request.Operation == HostOperation.Actions
                                        ? tagged.Design.Actions(request.Id, request.Index ?? -1)
                                        : tagged.Design.MenuItems(request.Id, request.Indexes ?? []);
                                }
                                catch (Exception e) when (e is ArgumentException or InvalidOperationException)
                                {
                                    return new HostResponse { Id = request.Id, Ok = false, Error = HostDesign.MessageOf(e) };
                                }
                            });
                            await channel.WriteAsync(listed, default);
                            break;
                        case HostOperation.Scroll:
                            if (!documents.TryGetValue(request.DocumentId ?? 0, out HostSurface? scrolled) || request.Scroll is null)
                            {
                                await channel.WriteAsync(new HostResponse { Id = request.Id, Ok = false, Error = "Only ScrollViews of XAML documents scroll." }, default);
                                break;
                            }

                            bool moved = await ui.InvokeAsync(() => Scroll(scrolled, request.Index ?? -1, request.Scroll.DeltaX, request.Scroll.DeltaY));
                            await channel.WriteAsync(new HostResponse { Id = request.Id, Ok = true, ViewChanged = moved }, default);
                            break;
                        case HostOperation.EditorTheme:
                            if (!editors.TryGetValue(request.DocumentId ?? 0, out EditorSurface? themed))
                            {
                                await channel.WriteAsync(new HostResponse { Id = request.Id, Ok = false, Error = "Only editor surfaces take a theme." }, default);
                                break;
                            }

                            await ui.InvokeAsync(() => themed.SetTheme(request.Theme));
                            await channel.WriteAsync(new HostResponse { Id = request.Id, Ok = true }, default);
                            break;
                        case HostOperation.EditorTypes:
                            // The toolbox's controls, for the editors opened next (Phase 16e); the server sends them before each.
                            editorTypes = request.Types ?? [];
                            await channel.WriteAsync(new HostResponse { Id = request.Id, Ok = true }, default);
                            break;
                        case HostOperation.Input:
                            if (!editors.TryGetValue(request.DocumentId ?? 0, out EditorSurface? target) || request.Input is null)
                            {
                                await channel.WriteAsync(new HostResponse { Id = request.Id, Ok = false, Error = "Only editor surfaces take input." }, default);
                                break;
                            }

                            await channel.WriteAsync(await ui.InvokeAsync(() => Inject(request.Id, target, request.Input, documents)), default);
                            break;
                        case HostOperation.ViewOptions when request.TemplateScope is int scopeIndex:
                            if (!documents.TryGetValue(request.DocumentId ?? 0, out HostSurface? scoped))
                            {
                                await channel.WriteAsync(new HostResponse { Id = request.Id, Ok = false, Error = "Unknown document." }, default);
                                break;
                            }

                            // Template editing scope (Phase 15g, 16q): enter an element's template, or leave it (-1).
                            string? scopeError = await ui.InvokeAsync(() =>
                            {
                                if (scoped.Design is null)
                                {
                                    return "Only XAML documents have templates to edit.";
                                }

                                scoped.Renderer.UpdateLayout();
                                string? entered = null;
                                if (scopeIndex < 0)
                                {
                                    scoped.Design.LeaveTemplate();
                                    scoped.Renderer.UpdateLayout();
                                }
                                else
                                {
                                    entered = scoped.Design.EnterTemplate(scopeIndex, request.TemplateProperty, scoped.Renderer.UpdateLayout);
                                }

                                scoped.Design.PublishView();
                                return entered;
                            });
                            await channel.WriteAsync(new HostResponse { Id = request.Id, Ok = scopeError is null, Error = scopeError, ViewChanged = scopeError is null }, default);
                            break;
                        case HostOperation.ViewOptions when request.Selection is not null || request.SetsTool:
                            // The context items of extensions (Phase 16r): the selection and the tool.
                            HostDiagnostic[]? contextFailures = documents.TryGetValue(request.DocumentId ?? 0, out HostSurface? selectedIn) && selectedIn.Design is { } contextDesign
                                ? await ui.InvokeAsync(() =>
                                {
                                    var failed = new List<Model.FeatureFailure>();
                                    contextDesign.Features.Failed += failed.Add;
                                    try
                                    {
                                        if (request.Selection is { } selected)
                                        {
                                            contextDesign.SetSelection(selected);
                                        }

                                        if (request.SetsTool)
                                        {
                                            contextDesign.SetTool(request.Tool);
                                        }

                                        return HostDesign.Failures(failed);
                                    }
                                    finally
                                    {
                                        contextDesign.Features.Failed -= failed.Add;
                                    }
                                })
                                : null;
                            await channel.WriteAsync(new HostResponse { Id = request.Id, Ok = true, Failures = contextFailures }, default);
                            break;
                        case HostOperation.ViewOptions when request.DragHidden is { } dragged:
                            if (!documents.TryGetValue(request.DocumentId ?? 0, out HostSurface? dragging))
                            {
                                await channel.WriteAsync(new HostResponse { Id = request.Id, Ok = false, Error = "Unknown document." }, default);
                                break;
                            }

                            // A move's elements, not drawn in their places while it lasts (or drawn again).
                            bool hiddenChanged = await ui.InvokeAsync(() => dragging.Design?.HideForDrag(dragged) ?? false);
                            await channel.WriteAsync(new HostResponse { Id = request.Id, Ok = true, ViewChanged = hiddenChanged }, default);
                            break;
                        case HostOperation.ViewOptions when request.ViewState is { } shownState:
                            if (!documents.TryGetValue(request.DocumentId ?? 0, out HostSurface? viewed))
                            {
                                await channel.WriteAsync(new HostResponse { Id = request.Id, Ok = false, Error = "Unknown document." }, default);
                                break;
                            }

                            // The server's copy of the design-time view state, after a host restart (Phase 16c).
                            (bool stateChanged, HostViewState[] kept) = await ui.InvokeAsync(() => viewed.Design is not { } design
                                ? (false, Array.Empty<HostViewState>())
                                : (design.ApplyViewState(shownState, request.Text, viewed.Renderer.UpdateLayout), design.ViewState));
                            await channel.WriteAsync(new HostResponse { Id = request.Id, Ok = true, ViewChanged = stateChanged, ViewState = kept }, default);
                            break;
                        case HostOperation.ViewOptions:
                            if (!documents.TryGetValue(request.DocumentId ?? 0, out HostSurface? shadowed))
                            {
                                await channel.WriteAsync(new HostResponse { Id = request.Id, Ok = false, Error = "Unknown document." }, default);
                                break;
                            }

                            // Show hidden elements (the designer's IsVisible shadow), kept across reloads.
                            shadowed = shadowed with { ShowHidden = request.ShowHidden ?? true };
                            documents[request.DocumentId!.Value] = shadowed;
                            HostSurface shadowedSurface = shadowed;
                            bool shadowChanged = await ui.InvokeAsync(() => shadowedSurface.Design?.ShowHidden(shadowedSurface.ShowHidden) ?? false);
                            await channel.WriteAsync(new HostResponse { Id = request.Id, Ok = true, ViewChanged = shadowChanged }, default);
                            break;
                        case HostOperation.ToolboxTypes when request.Text == "references":
                            // The references' controls; where they are available is ToolboxSupport's.
                            HostToolboxType[] referenced = await ui.InvokeAsync(() => ReferencedToolbox.Get(Project, () => ProjectToolbox.ReferencedTypes(MauiXamlLoader.LocalAssembly, ProjectReferencePaths, DesignAssemblies))
                                .Select(e => e.Item).ToArray());
                            await channel.WriteAsync(new HostResponse { Id = request.Id, Ok = true, ToolboxTypes = referenced }, default);
                            break;
                        case HostOperation.ToolboxTypes when request.Text == "maui":
                            // MAUI's and MAUI NT's toolbox items: its controls, and the other elements that say they are
                            // items (a Shell's items, a page's bar items; M6). Where they are available is ToolboxSupport's.
                            HostToolboxType[] maui = await ui.InvokeAsync(() => MauiToolbox.Get(Project, () => ProjectToolbox.MauiTypes(MauiElementTypes, DesignAssemblies))
                                .Select(e => e.Item).ToArray());
                            await channel.WriteAsync(new HostResponse { Id = request.Id, Ok = true, ToolboxTypes = maui }, default);
                            break;
                        case HostOperation.ToolboxTypes:
                            string? ownClass = documents.TryGetValue(request.DocumentId ?? 0, out HostSurface? listing) ? ProjectToolbox.XClass(listing.Load.Document) : null;
                            HostToolboxType[] toolboxTypes = await ui.InvokeAsync(() => ProjectToolbox.Types(MauiXamlLoader.LocalAssembly, ownClass, DesignAssemblies));
                            await channel.WriteAsync(new HostResponse { Id = request.Id, Ok = true, ToolboxTypes = toolboxTypes }, default);
                            break;
                        case HostOperation.ToolboxSupport:
                            // Which items the context element (Indexes[0]) takes, by their [ToolboxItemFilter]s (Visual Studio's rules).
                            HostTypeRef[] candidates = request.Types ?? [];
                            bool[] supported = await ui.InvokeAsync(() =>
                                documents.TryGetValue(request.DocumentId ?? 0, out HostSurface? context) && context.Design is { } contextDesign
                                    ? contextDesign.ToolboxSupport(request.Indexes is [int at, ..] ? at : 0, candidates)
                                    : [.. candidates.Select(_ => true)]);
                            await channel.WriteAsync(new HostResponse { Id = request.Id, Ok = true, Supported = supported }, default);
                            break;
                        case HostOperation.Binding when request.Text == "types":
                            HostToolboxType[] dataTypes = await ui.InvokeAsync(() => ProjectToolbox.DataTypes(MauiXamlLoader.LocalAssembly));
                            await channel.WriteAsync(new HostResponse { Id = request.Id, Ok = true, Binding = new HostBindingResult { Types = dataTypes } }, default);
                            break;
                        case HostOperation.Binding:
                            if (!documents.TryGetValue(request.DocumentId ?? 0, out HostSurface? bound) || bound.Design is null)
                            {
                                await channel.WriteAsync(new HostResponse { Id = request.Id, Ok = false, Error = "Only elements of XAML documents have a data context." }, default);
                                break;
                            }

                            HostResponse members = await ui.InvokeAsync(() =>
                            {
                                try
                                {
                                    bound.Renderer.UpdateLayout();
                                    return request.Text is "resources" or "resources+system"
                                        ? bound.Design.BindingResources(request.Id, request.Index ?? 0, request.Name, request.Text == "resources+system")
                                        : bound.Design.BindingMembers(request.Id, request.Index ?? 0, request.Name ?? string.Empty, request.Indexes is [int source, ..] ? source : null,
                                            request.SourceKind == "ancestor" ? request.SourceName : null, request.SourceLevel ?? 1, request.SourceKind == "resource" ? request.SourceName : null);
                                }
                                catch (Exception e) when (e is ArgumentException or InvalidOperationException)
                                {
                                    return new HostResponse { Id = request.Id, Ok = false, Error = HostDesign.MessageOf(e) };
                                }
                            });
                            await channel.WriteAsync(members, default);
                            break;
                        case HostOperation.ApplicationResources when request.Text is { } applicationText:
                            // App.xaml's unsaved buffer: its resources replace the file's until the host restarts (the
                            // server sends it to a new host before it opens documents). Without a project App.xaml, nothing.
                            HostDiagnostic[] applicationProblems = await ui.InvokeAsync(() => AppResources.ReplaceText(applicationText));
                            if (applicationProblems.Length > 0)
                            {
                                HostStderr.Write("App.xaml's unsaved text has problems", string.Join("\n", applicationProblems.Select(p => p.Message)));
                            }

                            await channel.WriteAsync(new HostResponse { Id = request.Id, Ok = true }, default);
                            break;
                        case HostOperation.ApplicationResources:
                            await channel.WriteAsync(new HostResponse { Id = request.Id, Ok = true }, default);
                            break;
                        case HostOperation.Completion:
                            // XAML completion (Phase 16f): types only, so it needs no document.
                            HostCompletion[] completions = request.Completion is { } query ? await ui.InvokeAsync(() => HostCompletions.Answer(query)) : [];
                            await channel.WriteAsync(new HostResponse { Id = request.Id, Ok = true, Completions = completions }, default);
                            break;
                        default:
                            await channel.WriteAsync(new HostResponse { Id = request.Id, Ok = false, Error = $"{request.Operation} is not available in the MAUI NT designer yet." }, default);
                            break;
                    }
                }
                catch (Exception e) when (e is not OutOfMemoryException)
                {
                    // A failing document must not end the host. When the pipe really is closed, the answer below fails
                    // too and the loop ends there.
                    HostStderr.Write($"{request.Operation} failed ({e.GetType().Name})", e.ToString());
                    await channel.WriteAsync(new HostResponse { Id = request.Id, Ok = false, Error = $"{e.GetType().Name}: {e.Message}" }, default);
                }
            }
        }
        catch (IOException)
        {
            // The server closed the pipe.
        }

        UnloadProject();
        return 0;
    }

    // Connects to the server's pipe for the channel.
    private static async Task<Stream> ConnectAsync(string name)
    {
        var pipe = new System.IO.Pipes.NamedPipeClientStream(".", name, System.IO.Pipes.PipeDirection.InOut, System.IO.Pipes.PipeOptions.Asynchronous | System.IO.Pipes.PipeOptions.CurrentUserOnly);
        try
        {
            await pipe.ConnectAsync(TimeSpan.FromSeconds(30), CancellationToken.None);
            return pipe;
        }
        catch
        {
            await pipe.DisposeAsync();
            throw;
        }
    }

    /// <summary>Opens a document: a .xaml file or a built-in sample. Call on the UI thread.</summary>
    internal static (HostSurface? Surface, string? Error) Open(MauiUi ui, string path)
    {
        LoadedDocument load;
        if (path.StartsWith(SampleSurfaces.Prefix, StringComparison.Ordinal))
        {
            if (SampleSurfaces.Xaml(path[SampleSurfaces.Prefix.Length..]) is not { } sample)
            {
                return (null, $"Unknown sample '{path}'. Samples: {string.Join(", ", SampleSurfaces.Names.Select(n => SampleSurfaces.Prefix + n))}.");
            }

            load = MauiXamlLoader.Load(sample, null);
            return (HostSurface.Create(ui, load, path: null), null);
        }

        if (path.StartsWith(HostDocumentPaths.TypePrefix, StringComparison.Ordinal))
        {
            if (MauiXamlLoader.LocalAssembly is not { } assembly)
            {
                return (null, "type: documents need a project (--project).");
            }

            string typeName = path[HostDocumentPaths.TypePrefix.Length..];
            if (assembly.GetType(typeName) is not { IsPublic: true } type)
            {
                return (null, $"The project has no public type '{typeName}'.");
            }

            if (!typeof(View).IsAssignableFrom(type) || type.IsAbstract || type.GetConstructor(Type.EmptyTypes) is null)
            {
                return (null, typeof(Page).IsAssignableFrom(type)
                    ? $"'{typeName}' is a page; open its XAML file instead."
                    : $"'{typeName}' must be a non-abstract View with a public parameterless constructor.");
            }

            // A control whose own code throws still opens, showing what it threw.
            return (HostSurface.Create(ui, MauiXamlLoader.LoadType(type), path: null), null);
        }

        if (!path.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase))
        {
            return (null, "Only .xaml files and built-in samples (sample:name) can be opened.");
        }

        byte[] bytes;
        try
        {
            bytes = File.ReadAllBytes(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return (null, $"The file could not be read: {e.Message}");
        }

        return (HostSurface.Create(ui, LoadWithApplication(bytes, path), path), null);
    }

    /// <summary>
    /// Opens a property editor (<c>editor:&lt;document&gt;:&lt;element&gt;:&lt;property&gt;</c>) of an open XAML
    /// document. Call on the UI thread.
    /// </summary>
    internal static (EditorSurface? Editor, string? Error) OpenEditor(MauiUi ui, string path, Dictionary<int, HostSurface> documents, HostTypeRef[] editorTypes, MauiNT.Designer.Protocol.Messages.EditorTheme? theme)
    {
        string[] parts = path[HostDocumentPaths.EditorPrefix.Length..].Split(':', 3);
        if (parts.Length != 3 || !int.TryParse(parts[0], System.Globalization.CultureInfo.InvariantCulture, out int owner) || !int.TryParse(parts[1], System.Globalization.CultureInfo.InvariantCulture, out int element)
            || !documents.TryGetValue(owner, out HostSurface? source) || source.Design is null || element < 0 || element >= source.Design.Model.Document.Elements.Count)
        {
            return (null, $"'{path}' does not name a property of an open XAML document.");
        }

        source.Renderer.UpdateLayout();
        ItemTypeCatalog catalog = Catalog(editorTypes, source.Design.Model.Document.Root);
        View? editor = source.Design.CreateEditor(element, parts[2], catalog, out Type? provider, out string? title);
        return editor is null
            ? (null, $"The property '{parts[2]}' has no editor.")
            : (new EditorSurface(ui, owner, element, parts[2], editor, catalog, theme, EditorTheming.Themes(provider)) { Title = title }, null);
    }

    // What editors offer for new items (Phase 16e): the project's creatable types (not the document's own class) and the
    // toolbox's controls the server sent, resolved by XAML namespace and name (one that does not resolve is left out).
    private static ItemTypeCatalog Catalog(HostTypeRef[] toolbox, MauiNT.Designer.Serialization.Xaml.XamlElement root)
    {
        var toolboxTypes = new List<Type>();
        foreach (HostTypeRef type in toolbox)
        {
            try
            {
                if (MauiNT.Designer.Model.MauiTypes.Resolve(type.Namespace, type.Name, MauiXamlLoader.LocalAssembly) is { } resolved)
                {
                    toolboxTypes.Add(resolved);
                }
            }
            catch (Exception e) when (e is FileNotFoundException or FileLoadException or TypeLoadException or BadImageFormatException)
            {
                // A control whose assembly cannot be loaded is not offered.
            }
        }

        string? ownClass = root.Attributes.FirstOrDefault(a => a.Name.EndsWith(":Class", StringComparison.Ordinal))?.Value;
        return new ItemTypeCatalog(ProjectToolbox.CreatableTypes(MauiXamlLoader.LocalAssembly, ownClass), toolboxTypes);
    }

    // Input to an editor: whatever its handlers change in the owner's model is returned as the owner's new text.
    private static HostResponse Inject(long id, EditorSurface editor, HostInput input, Dictionary<int, HostSurface> documents)
    {
        if (editor.Lost)
        {
            return new HostResponse { Id = id, Ok = true, Error = "The element this editor edits is no longer in the document." };
        }

        if (!documents.TryGetValue(editor.Owner, out HostSurface? owner) || owner.Design is null)
        {
            return new HostResponse { Id = id, Ok = true, Error = "The document this editor edits is closed." };
        }

        var failures = new List<MauiNT.Designer.Model.FeatureFailure>();
        MauiNT.Designer.Model.ModelCommit? first = null;
        MauiNT.Designer.Model.ModelCommit? last = null;
        void OnCommit(MauiNT.Designer.Model.ModelCommit c)
        {
            first ??= c;
            last = c;
        }

        owner.Design.Model.Committed += OnCommit;
        owner.Design.Features.Failed += failures.Add;
        try
        {
            var modifiers = (input.Shift ? MauiNt.Platform.Windowing.KeyModifiers.Shift : 0)
                | (input.Ctrl ? MauiNt.Platform.Windowing.KeyModifiers.Control : 0)
                | (input.Alt ? MauiNt.Platform.Windowing.KeyModifiers.Alt : 0);
            if (input.Kind == "key")
            {
                editor.Key(input.Key ?? string.Empty, modifiers);
            }
            else
            {
                editor.Pointer(input.Kind, input.X, input.Y, input.ClickCount, input.DeltaY);
            }
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            // Extension code in the editor's handlers: reported, the session goes on.
            owner.Design.Features.ReportFailure(typeof(EditorSurface), e);
        }
        finally
        {
            owner.Design.Model.Committed -= OnCommit;
            owner.Design.Features.Failed -= failures.Add;
        }

        return new HostResponse
        {
            Id = id,
            Ok = true,
            OwnerDocumentId = last is null ? null : editor.Owner,
            Text = owner.Design.Saved(last?.After, []).Text,
            Description = first?.Description,
            Failures = HostDesign.Failures(failures),
        };
    }

    // After its document reloads, an editor is rebuilt on the new model (its old model items are gone), on its element
    // followed from the text before (Phase 16h: elements added or removed before it move its index).
    internal static void RebuildEditors(MauiUi ui, Dictionary<int, HostSurface> documents, Dictionary<int, EditorSurface> editors, int owner, MauiNT.Designer.Serialization.Xaml.XamlDocument? before)
    {
        if (!documents.TryGetValue(owner, out HostSurface? source) || source.Design is null)
        {
            return;
        }

        MauiNT.Designer.Serialization.Xaml.XamlDocument now = source.Design.Model.Document;
        Func<MauiNT.Designer.Serialization.Xaml.XamlElement, MauiNT.Designer.Serialization.Xaml.XamlElement?>? follow =
            before is null || before.Text == now.Text ? null : MauiNT.Designer.Serialization.Xaml.XamlTextQueries.Follow(before, now);
        source.Renderer.UpdateLayout();
        foreach ((int id, EditorSurface old) in editors.Where(e => e.Value.Owner == owner).ToArray())
        {
            int at = old.Element;
            if (old.Lost)
            {
                continue;
            }

            if (follow is not null)
            {
                if (old.Element >= before!.Elements.Count || follow(before.Elements[old.Element]) is not { } moved)
                {
                    // The element is gone: the editor is never rebuilt again (the server closes it).
                    old.Lost = true;
                    continue;
                }

                at = moved.Index;
            }

            if (at >= now.Elements.Count)
            {
                old.Lost = true;
                continue;
            }

            if (source.Design.CreateEditor(at, old.Property, old.Catalog, out Type? provider, out string? title) is { } view)
            {
                // The new window first, then the old one closes (the host always has an editor window meanwhile).
                var rebuilt = new EditorSurface(ui, owner, at, old.Property, view, old.Catalog, old.Theme, EditorTheming.Themes(provider)) { Title = title ?? old.Title };
                old.Close();
                editors[id] = rebuilt;
            }
            else
            {
                // The element no longer has that editor: the old one edits a model that is gone, so its input would be
                // lost. It is lost too (the server closes it).
                old.Lost = true;
            }
        }
    }

    // A document of the project, with the project's application resources (App.xaml) applied first: its problems
    // are listed with the document's.
    internal static LoadedDocument LoadWithApplication(string text, string path) => WithApplication(path, () => MauiXamlLoader.Load(text, path));

    internal static LoadedDocument LoadWithApplication(byte[] bytes, string path) => WithApplication(path, () => MauiXamlLoader.Load(bytes, path));

    private static LoadedDocument WithApplication(string path, Func<LoadedDocument> load)
    {
        HostDiagnostic[] application = AppResources.For(path);
        LoadedDocument document = load();
        return application.Length == 0 ? document : document with { Diagnostics = [.. application, .. document.Diagnostics] };
    }

    // The project's code (shadow copies), or null without a project.
    private static ProjectAssemblies? Project { get; set; }

    // The project's design assemblies, loaded (their toolbox icons).
    internal static Assembly[] DesignAssemblies { get; private set; } = [];

    // The shadow copies of the project's references, for the toolbox.
    private static IEnumerable<string> ProjectReferencePaths => Project?.ReferencePaths ?? [];

    // Where MAUI's XAML namespace's controls are looked for besides the loaded assemblies: the project's references, or
    // without a project the host's own folder (the designer's build, which has a MAUI NT).
    private static IEnumerable<string> MauiToolboxFiles =>
        Project is not null ? ProjectReferencePaths : Directory.EnumerateFiles(AppContext.BaseDirectory, "*.dll");

    // The toolbox's controls, read once for the project's code that is loaded (the types do not change until it is).
    private static readonly ToolboxCache<ToolboxEntry[]> MauiToolbox = new();
    private static readonly ToolboxCache<ToolboxEntry[]> ReferencedToolbox = new();
    private static readonly ToolboxCache<Type[]> MauiElements = new();

    // The elements of MAUI's XAML namespace (its views and the elements of page roots). Call on the UI thread.
    private static Type[] MauiElementTypes => MauiElements.Get(Project, () => ProjectToolbox.MauiElementTypes(MauiToolboxFiles));

    private sealed class ToolboxCache<T>
        where T : class
    {
        private object? key;
        private T? value;

        public T Get(object? project, Func<T> read)
        {
            if (value is null || !ReferenceEquals(key, project))
            {
                value = read();
                key = project;
            }

            return value;
        }
    }

    /// <summary>
    /// Loads the project's code (shadow copies; the project's assembly names a clr-namespace without an assembly) and
    /// its design assemblies, whose designers join the built-in ones for every document. What could not be loaded is
    /// returned as problems every document lists.
    /// </summary>
    internal static async Task<HostDiagnostic[]> LoadProjectAsync(string manifestPath)
    {
        try
        {
            HostProjectManifest manifest = HostChannel.DeserializeManifest(await File.ReadAllTextAsync(manifestPath))
                ?? throw new InvalidDataException("Empty project manifest.");
            if (manifest.CodeDisabled)
            {
                MarkupPolicy.ProjectCodeDisabled = true;
                // "Disable project code": the manifest only brings MAUI NT (ProjectFramework); nothing of the project runs.
                return [];
            }

            AppResources.ApplicationDefinition = manifest.ApplicationDefinition is { } app && File.Exists(app) ? app : null;
            ProjectImageFiles.Install(manifest.ProjectDirectory);
            if (HostFrameworks.Mismatch(manifest.TargetFramework, Environment.Version) is { } mismatch)
            {
                // Every element would fail on its own with a load error: one problem instead.
                return [new HostDiagnostic { Message = mismatch, Code = "project-load" }];
            }

            ProjectAssemblies project = ProjectAssemblies.Load(manifest);
            Project = project;
            MauiXamlLoader.LocalAssembly = project.Main;
            (Model.FeatureHost features, HostDiagnostic[] problems, Assembly[] loaded) = project.LoadDesignAssemblies();
            Features = features;
            DesignAssemblies = loaded;
            return ProjectAssemblies.NewerThanHostProblem(project.NewerThanHost) is { } newer ? [newer, .. problems] : problems;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            // Whatever failed (a missing or unloadable assembly, a manifest that does not parse, a module initializer of
            // the project's that throws), the host goes on without the project's code and every document says why.
            HostStderr.Write($"the project's assemblies could not be loaded ({e.GetType().Name})", e.Message);
            return [new HostDiagnostic { Message = $"The project's assemblies could not be loaded: {e.Message}", Code = "project-load" }];
        }
    }

    /// <summary>Deletes the shadow copies of the project's code (the process is ending).</summary>
    internal static void UnloadProject() => Project?.Dispose();

    // The glyph layer for a viewport: the extension adorners' pixels, or none (the client clears its adorner layer).
    private static byte[] GlyphFrame(PixelBuffer? layer, RenderViewport viewport, uint documentId, bool compression)
    {
        var header = new MauiNT.Designer.Protocol.Frames.FrameHeader
        {
            Flags = MauiNT.Designer.Protocol.Frames.FrameFlags.FullFrame | MauiNT.Designer.Protocol.Frames.FrameFlags.GlyphLayer,
            DocumentId = documentId,
            FrameSeq = 0,
            Scale = (float)viewport.Scale,
            ViewportX = viewport.DeviceX,
            ViewportY = viewport.DeviceY,
            ViewportWidth = layer?.Width ?? viewport.DeviceWidth,
            ViewportHeight = layer?.Height ?? viewport.DeviceHeight,
        };
        return layer is null
            ? MauiNT.Designer.Protocol.Frames.FrameCodec.Encode(header, [])
            : FrameEncoder.Encode(header, layer, [new PixelRect(0, 0, layer.Width, layer.Height)], compression);
    }

    // The extension adorners' layer, made when a provider first has adorners (UI thread only).
    private static AdornerLayer? adornerLayer;

    /// <summary>
    /// Scrolls the ScrollView of an element (or the nearest one around it) by a delta in design units, within its
    /// content. Call on the UI thread.
    /// </summary>
    /// <returns>Whether it moved.</returns>
    internal static bool Scroll(HostSurface surface, int index, double deltaX, double deltaY)
    {
        Element? element = surface.Load.Objects.TryGetValue(index, out object? found) ? found as Element : null;
        while (element is not null and not ScrollView)
        {
            element = element.Parent;
        }

        if (element is not ScrollView scroll)
        {
            return false;
        }

        double x = Math.Clamp(scroll.ScrollX + deltaX, 0, Math.Max(0, scroll.ContentSize.Width - scroll.Width));
        double y = Math.Clamp(scroll.ScrollY + deltaY, 0, Math.Max(0, scroll.ContentSize.Height - scroll.Height));
        if (x == scroll.ScrollX && y == scroll.ScrollY)
        {
            return false;
        }

        _ = scroll.ScrollToAsync(x, y, animated: false);
        surface.Renderer.UpdateLayout();
        return true;
    }

    // The designers of every document of the process: the built-in ones and the project's design assemblies' (used on
    // the UI thread only once documents open).
    private static Model.FeatureHost? features;

    private static Model.FeatureHost Features
    {
        get => features ??= HostDesign.BuiltInFeatures();
        set => features = value;
    }

    /// <summary>A document in the host: its window and renderer, its load, its file, and its design session.</summary>
    internal sealed record HostSurface(SurfaceRenderer Renderer, LoadedDocument Load, string? Path)
    {
        /// <summary>Gets the design session (the editing commands), or null when the document did not load.</summary>
        public HostDesign? Design { get; init; } = DesignOf(Load);

        /// <summary>Gets whether elements hidden in the source are shown (the Visibility toggle; the default).</summary>
        public bool ShowHidden { get; init; } = true;

        /// <summary>
        /// Opens a window for a loaded document. Call on the UI thread. A page whose code throws when its window shows
        /// it is replaced by the error page (the window it was in is closed, not left behind).
        /// </summary>
        public static HostSurface Create(MauiUi ui, LoadedDocument load, string? path)
        {
            try
            {
                return CreateCore(ui, load, path);
            }
            catch (Exception e) when (e is not OutOfMemoryException && load.Root is not null)
            {
                return CreateCore(ui, MauiXamlLoader.NotShown(load, e), path);
            }
        }

        private static HostSurface CreateCore(MauiUi ui, LoadedDocument load, string? path)
        {
            NtWindowHost host = ui.OpenWindow(load.Page, load.Size.Width, load.Size.Height);
            try
            {
                if (host.Root?.VirtualWindow is Window window)
                {
                    load = MauiXamlLoader.FitToContent(load, window);
                }

                return new HostSurface(new SurfaceRenderer(host), load, path);
            }
            catch
            {
                ui.Application.Close(host);
                throw;
            }
        }

        private static HostDesign? DesignOf(LoadedDocument load) =>
            load is { Document: { } document, Root: not null } ? new HostDesign(document, load, Features) : null;

        /// <summary>
        /// The document's problems for the server: the load's, then those of templates inflated since (a DataTemplate's
        /// items are realized at layout). Call on the UI thread.
        /// </summary>
        public HostDiagnostic[] Diagnostics()
        {
            if (Load.Late is not { } late)
            {
                return Load.Diagnostics;
            }

            Renderer.UpdateLayout();
            return [.. Load.Diagnostics, .. late.All];
        }

        /// <summary>
        /// The same window showing a new load. Call on the UI thread. A page whose code throws when the window shows it
        /// is replaced by the error page.
        /// </summary>
        public HostSurface Reload(LoadedDocument load)
        {
            Window window = (Window)(Renderer.Host.Root?.VirtualWindow ?? throw new InvalidOperationException("The document's window is closed."));
            try
            {
                window.Page = load.Page;
            }
            catch (Exception e) when (e is not OutOfMemoryException && load.Root is not null)
            {
                load = MauiXamlLoader.NotShown(load, e);
                window.Page = load.Page;
            }

            if (window.Width != load.Size.Width || window.Height != load.Size.Height)
            {
                window.Width = load.Size.Width;
                window.Height = load.Size.Height;
            }

            load = MauiXamlLoader.FitToContent(load, window);
            return this with { Load = load, Design = DesignOf(load) };
        }

        /// <summary>
        /// The same window showing a new load, with the design-time view state of this one: the template scope and the
        /// ScrollViews' offsets of the elements the new text still has. Call on the UI thread. The new load is shown
        /// and returned whatever the view state's code (the project's, an extension's) throws: that is only reported.
        /// </summary>
        public HostSurface ReloadKeepingView(LoadedDocument load)
        {
            List<(ScrollView View, double X, double Y)> scrolled = [];
            HostViewState[] shown = [];
            string? shownText = Load.Document?.Text;
            try
            {
                scrolled = ScrollOffsets(load);
                shown = Design?.ChosenViewState.Where(s => s.Kind != HostDesign.ScrollOffsetKind).ToArray() ?? [];
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                HostStderr.Write($"the view state could not be read before a reload ({e.GetType().Name})", e.ToString());
            }

            HostSurface next = Reload(load);
            try
            {
                next.Renderer.UpdateLayout();
                if (scrolled.Count > 0)
                {
                    foreach ((ScrollView view, double x, double y) in scrolled)
                    {
                        _ = view.ScrollToAsync(x, y, animated: false);
                    }

                    next.Renderer.UpdateLayout();
                }

                // What page roots show (the Shell content, the tab, an open flyout) follows the elements into the new load.
                if (shown.Length > 0 && next.Design is { } design)
                {
                    design.ApplyViewState(shown, shownText, next.Renderer.UpdateLayout);
                }

                HostDesign.CarryOver(Design, next.Design, next.Renderer.UpdateLayout);
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                HostStderr.Write($"the view state could not be shown again after a reload ({e.GetType().Name})", e.ToString());
            }

            return next;
        }

        // The scrolled ScrollViews of this load, as the ScrollViews of the new load the same elements became.
        private List<(ScrollView View, double X, double Y)> ScrollOffsets(LoadedDocument next)
        {
            var result = new List<(ScrollView, double, double)>();
            if (Load.Document is not { } before || next.Document is not { } after)
            {
                return result;
            }

            Func<XamlElement, XamlElement?> follow = XamlTextQueries.Follow(before, after);
            foreach ((int index, object instance) in Load.Objects)
            {
                if (instance is ScrollView { ScrollX: var x, ScrollY: var y } && (x > 0 || y > 0)
                    && index < before.Elements.Count && follow(before.Elements[index]) is { } element
                    && next.Objects.GetValueOrDefault(element.Index) is ScrollView view)
                {
                    result.Add((view, x, y));
                }
            }

            return result;
        }
    }
}
