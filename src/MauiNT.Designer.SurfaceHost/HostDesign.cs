// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using MauiNT.Designer.Core.Hosting;
using MauiNT.Designer.Extensibility;
using MauiNT.Designer.Extensibility.Model;
using MauiNT.Designer.Model;
using MauiNT.Designer.Serialization.Xaml;
using Microsoft.Maui.Platform.MauiGraphics;

namespace MauiNT.Designer.SurfaceHost;

/// <summary>
/// The design session of one XAML document in the surface host: the model over the same text the server has, the live
/// views from the load, and the commands that run extension code (placement, parenting, initializers). Use on the UI
/// thread.
/// </summary>
/// <remarks>
/// M3 (docs/PLAN.md): the editing gestures (move, resize, add, paste, copy, reparent, layout commands) and property
/// writes. M4: the property grid, resources (create, convert, apply), data binding (the design-time BindingContext,
/// members, bound controls), a Grid's rows and columns (the rails), alignment pins, smart tags and the context menu
/// entries of designer extensions.
/// </remarks>
internal sealed partial class HostDesign
{
    private readonly LoadedDocument load;

    public HostDesign(XamlDocument document, LoadedDocument load, FeatureHost features)
    {
        this.load = load;
        Features = features;
        Context = new EditingContext();
        // Subscribers to context items are extension code: a failure is reported, the others still run, and a
        // subscriber whose type is disabled (FeatureHost.FailureLimit failures) is not called again.
        Context.Items.CallbackFailed = (type, e) =>
        {
            features.ReportFailure(type, e);
            return !features.IsDisabled(type);
        };
        Context.Services.CallbackFailed = (type, e) =>
        {
            features.ReportFailure(type, e);
            return !features.IsDisabled(type);
        };
        Model = new XamlModelService(document, Context, ViewOf, localAssembly: MauiXamlLoader.LocalAssembly);
        Model.InheritedParents = InheritedParent;
        Model.CallbackFailed = (type, e) =>
        {
            features.ReportFailure(type, e);
            return !features.IsDisabled(type);
        };
        Commands = new DesignCommands(Model, features);
    }

    public FeatureHost Features { get; }

    public EditingContext Context { get; }

    public XamlModelService Model { get; }

    public DesignCommands Commands { get; }

    /// <summary>The built-in designers (MauiNT.Designer.Design), shared by every document of the process.</summary>
    public static FeatureHost BuiltInFeatures()
    {
        var features = new FeatureHost();
        features.AddAssembly(typeof(MauiNT.Designer.Design.BuiltInMetadata).Assembly);
        return features;
    }

    // The live view of an item that was loaded and is on the surface (or a part of the template being edited, or an
    // element of an open menu, drawn by its stand-in).
    private ViewItem? ViewOf(XamlModelItem item) =>
        item.LoadIndex >= 0 && menuParts.TryGetValue(item.LoadIndex, out View? standIn) && LayoutCapture.ViewOf(standIn) is { Root: not null } shown
            && load.Objects.GetValueOrDefault(item.LoadIndex) is { } menuObject
            ? new StandInView(menuObject, shown)
        : item.LoadIndex >= 0 && LiveObject(item.LoadIndex) is VisualElement element
            && LayoutCapture.ViewOf(element) is { Root: not null } view
            ? new LiveView(element, view)
        : item.LoadIndex >= 0 && LiveObject(item.LoadIndex) is { } part && PageParts.IsPart(part)
            ? new PartView(part, () => PageParts.Capture(load).GetValueOrDefault(item.LoadIndex).Bounds)
            : null;

    /// <summary>The property grid's rows and events of elements.</summary>
    public HostResponse Properties(long id, int[] indexes, bool withEvents)
    {
        (PropertyRow[] rows, EventRow[] events) = PropertyGrid.List([.. indexes.Select(Model.ItemAt)], Features, withEvents);
        // Category editors (Phase 16d) edit one component.
        CategoryEditorRow[] editors = indexes.Length == 1 ? PropertyGrid.CategoryEditors(Model.ItemAt(indexes[0]), Features, rows.Select(r => (r.Name, r.Category))) : [];
        return new HostResponse
        {
            Id = id,
            Ok = true,
            Properties = [.. rows.Select(r => new HostProperty(r.Name, r.Category, r.Type, r.DisplayValue, r.IsReadOnly, r.ValueSource, r.HasEditor, r.StandardValues, r.IsBindable, r.Markup,
                r.ObjectIndex, r.ObjectType, r.CanCreate, r.IsSet, r.ExtendedEditor, editors.FirstOrDefault(e => e.Category == r.Category && e.Properties.Contains(r.Name))?.Id, r.FlagValues))],
            Events = [.. events.Select(e => new HostEvent(e.Name, e.Category, e.Handler))],
            CategoryEditors = editors.Length == 0 ? null : [.. editors.Select(e => new HostCategoryEditor(e.Id, e.Category, e.Title))],
        };
    }

    private static System.Reflection.Assembly[] LocalAssemblies => MauiXamlLoader.LocalAssembly is { } local ? [local] : [];

    /// <summary>The types "New" offers for a property of an element.</summary>
    public HostResponse NewTypes(long id, int index, string name) => new()
    {
        Id = id,
        Ok = true,
        NewTypes = [.. PropertyCommands.NewTypes(Model.ItemAt(index), Features, name, LocalAssemblies).Select(t => new HostNewType(t.TypeId, t.Name))],
    };

    /// <summary>An event's handler parameters: the delegate's Invoke parameters as "FullTypeName name".</summary>
    public HostResponse EventSignature(long id, int index, string name)
    {
        XamlModelItem item = Model.ItemAt(index);
        System.Reflection.EventInfo e = item.ItemType.GetEvent(name) ?? throw new ArgumentException($"{item.ItemType.Name} has no event '{name}'.");
        System.Reflection.ParameterInfo[] parameters = e.EventHandlerType!.GetMethod("Invoke")!.GetParameters();
        return new HostResponse
        {
            Id = id,
            Ok = true,
            Parameters = [.. parameters.Select(p => $"{(p.ParameterType == typeof(object) ? "object" : CSharpName(p.ParameterType))} {p.Name}")],
        };
    }

    // A type as C# writes it, fully qualified: System.EventArgs, System.EventHandler<Microsoft.Maui.Controls.TappedEventArgs>.
    private static string CSharpName(Type type)
    {
        if (!type.IsGenericType)
        {
            return (type.FullName ?? type.Name).Replace('+', '.');
        }

        string name = type.GetGenericTypeDefinition().FullName!;
        return $"{name[..name.IndexOf('`', StringComparison.Ordinal)].Replace('+', '.')}<{string.Join(", ", type.GetGenericArguments().Select(CSharpName))}>";
    }

    /// <summary>Runs an edit: one undo step, its text and the selection after it, or a refusal for people.</summary>
    public HostResponse Run(long id, HostEdit edit)
    {
        ArgumentNullException.ThrowIfNull(edit);
        if (InheritedRefusal(edit) is { } refusal)
        {
            return new HostResponse { Id = id, Ok = true, Error = refusal };
        }

        Model.RememberIndentUnit(edit.IndentUnit);
        var failures = new List<FeatureFailure>();
        Features.Failed += failures.Add;
        try
        {
            CommandResult result = edit.Kind switch
            {
                HostEditKind.Move => Commands.Move(Placements(edit), edit.Target),
                HostEditKind.Resize => Commands.Resize(Placements(edit)),
                HostEditKind.Add => WithValues($"Add {edit.TypeName}", edit, () => ReplacingText(edit.ReplaceContent, () => Commands.Add(
                    ResolveType(edit.TypeNamespace, edit.TypeName),
                    edit.Target ?? 0,
                    edit.Items.Length > 0 ? new Rect(edit.Items[0].X, edit.Items[0].Y, edit.Items[0].Width, edit.Items[0].Height) : default,
                    new Size(edit.DefaultWidth, edit.DefaultHeight),
                    edit.Position,
                    !edit.NoPlacement,
                    edit.Sizing is { } sizing ? Enum.Parse<AddSizing>(sizing, ignoreCase: true) : AddSizing.Sized))),
                HostEditKind.SetProperties => InScope(edit.Values.Length == 1 ? $"Set {edit.Values[0].Name}" : $"Set {edit.Values.Length} properties", [.. edit.Indexes.Select(Model.ItemAt)], items =>
                {
                    foreach (HostPropertyValue v in edit.Values)
                    {
                        PropertyWriter.Set(items, Features, v.Name, v.Text);
                    }
                }),
                HostEditKind.SetProperty when edit.IsMarkup => InScope($"Set {edit.Name}", [.. edit.Indexes.Select(Model.ItemAt)], items => PropertyWriter.SetMarkup(items, Features, edit.Name ?? string.Empty, edit.Text)),
                HostEditKind.SetProperty => InScope($"Set {edit.Name}", [.. edit.Indexes.Select(Model.ItemAt)], items => PropertyWriter.Set(items, Features, edit.Name ?? string.Empty, edit.Text)),
                HostEditKind.Reparent => WithValues("Move", edit, () => Commands.Reparent(edit.Indexes, edit.Target ?? -1, edit.Position ?? 0)),
                HostEditKind.DesignFlag => InScope("Change design-time flags", [.. edit.Indexes.Select(Model.ItemAt)], items =>
                {
                    foreach (HostPropertyValue flag in edit.Values)
                    {
                        DesignFlags.Set(Model, items, flag.Name, flag.Text is not null);
                    }
                }),
                HostEditKind.DesignTimeValue => InScope($"Set design-time {edit.Name}", [.. edit.Indexes.Select(Model.ItemAt)], items =>
                    DesignTimeValues.Set(Model, items, edit.Name ?? string.Empty, edit.Text)),
                HostEditKind.SetDesignSize => InScope("Set design size", [Model.ItemAt(0)], _ =>
                {
                    double[]? size = edit.Text?.Split(',').Select(v => double.Parse(v, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
                    MauiNT.Designer.Model.DesignSize.Set(Model, size?[0], size?[1]);
                }),
                HostEditKind.Arrange => Arrange(edit),
                HostEditKind.PropertyCommand => InScope($"Set {edit.Name}", [.. edit.Indexes.Select(Model.ItemAt)], items =>
                {
                    string name = edit.Name ?? string.Empty;
                    switch (edit.Text)
                    {
                        case "local":
                            PropertyCommands.ConvertToLocal(items, Features, name);
                            break;
                        case "new":
                            PropertyCommands.New(items, Features, name, PropertyCommands.ResolveTypeId(edit.TypeName ?? string.Empty, LocalAssemblies)
                                ?? throw new ArgumentException($"'{edit.TypeName}' is not a type the designer knows."));
                            break;
                        case "transform":
                            throw new ArgumentException("MAUI views have no Transform property: set Rotation, Scale and TranslationX/Y instead.");
                        default:
                            throw new ArgumentException($"'{edit.Text}' is not a property command.");
                    }
                }),
                HostEditKind.SetEvent => InScope($"Handle {edit.Name}", [Model.ItemAt(edit.Target ?? -1)], items =>
                {
                    if (items[0].ItemType.GetEvent(edit.Name ?? string.Empty) is null)
                    {
                        throw new ArgumentException($"{items[0].ItemType.Name} has no event '{edit.Name}'.");
                    }

                    items[0].SetAttributeText(edit.Name!, edit.Text);
                }),
                HostEditKind.CopyTo => Commands.CopyTo(
                    [.. edit.Paste.Select((p, i) => (p.Markup, edit.Indexes[i], p.Bounds is { Length: 4 } b ? new Rect(b[0], b[1], b[2], b[3]) : throw new ArgumentException("A copy needs its bounds.")))],
                    edit.Target),
                HostEditKind.Paste => Commands.Paste(
                    [.. edit.Paste.Select(p => (p.Markup, p.Bounds is { Length: 4 } b ? new Rect(b[0], b[1], b[2], b[3]) : (Rect?)null))],
                    edit.Target ?? 0),
                HostEditKind.SetSnapLines => InScope(edit.Items.Length == 0 ? "Set snap lines" : "Move snap line", [.. edit.Indexes.Select(Model.ItemAt)], _ =>
                {
                    if (edit.Items.Length > 0)
                    {
                        Commands.Move(Placements(edit), null);
                    }

                    SnapLineWriter.Set(Model, edit.Text);
                }),
                HostEditKind.SetDataContext => InScope("Set design-time data context", [Model.ItemAt(edit.Target ?? -1)], items =>
                    DataBindings.SetDesignContext(items[0], string.IsNullOrEmpty(edit.TypeName) ? null : ResolveType(edit.TypeNamespace, edit.TypeName))),
                HostEditKind.AddBound => AddBound(edit),
                HostEditKind.Resource => CreateResource(edit),
                HostEditKind.ApplyResource => ApplyResource(edit),
                HostEditKind.GridTrack => GridTrack(edit),
                HostEditKind.Pin => InScope("Change alignment", [Model.ItemAt(edit.Target ?? -1)], items => MauiNT.Designer.Design.AlignmentPins.Toggle(items[0], edit.Name ?? string.Empty)),
                HostEditKind.Invoke => InvokeAction(edit.Target ?? -1, edit.ActionId ?? string.Empty),
                HostEditKind.MenuCommand => RunMenuItem(edit.Indexes, edit.ActionId ?? string.Empty),
                _ => throw new NotSupportedException($"The {edit.Kind} edit is not known to the MAUI NT designer."),
            };
            (string? text, int[] selection) = Saved(result.Commit?.After, [.. result.Selection]);
            return new HostResponse
            {
                Id = id,
                Ok = true,
                Text = text,
                Description = result.Commit?.Description,
                Selection = selection,
                ResourceKey = edit.Kind is HostEditKind.Resource or HostEditKind.ApplyResource ? lastResourceKey : null,
                ResourceMarkup = edit.Kind == HostEditKind.Resource ? lastResourceMarkup : null,
                Failures = Failures(failures),

                // A smart-tag or context menu command that changed no source may have changed the live view (design-time
                // state: a flyout shown open, M6).
                ViewChanged = result.Commit is null && edit.Kind is HostEditKind.Invoke or HostEditKind.MenuCommand,
            };
        }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException or NotSupportedException or FormatException)
        {
            // The edit is not possible (for example a type without an XML namespace): refused, nothing changed.
            return new HostResponse { Id = id, Ok = true, Error = MessageOf(e), Failures = Failures(failures) };
        }
        finally
        {
            Features.Failed -= failures.Add;
        }
    }

    /// <summary>
    /// What in-place text editing (F2) edits on an element: the property its text is in (Text, or Content for a
    /// RadioButton), the text, and the element's bounds and font.
    /// </summary>
    public HostResponse TextEdit(long id, int index)
    {
        if (index < 0 || index >= Model.Document.Elements.Count)
        {
            throw new ArgumentException("The element is not in the document.");
        }

        XamlModelItem item = Model.ItemAt(index);
        XamlElement element = Model.Document.Elements[index];
        object? instance = item.GetCurrentValue();
        string type = element.LocalName;
        string property = instance switch
        {
            Label or Button or Entry or Editor or SearchBar or Span => "Text",
            RadioButton => "Content",
            _ => throw new ArgumentException($"{type} has no text to edit on the surface."),
        };

        string NotText(string what) => $"{type}'s {property} is {what}, not plain text: edit it in the Properties window or the XAML.";
        if (element.Elements.Any(e => e.IsPropertyElement && e.LocalName.EndsWith("." + property, StringComparison.Ordinal)))
        {
            throw new ArgumentException(NotText("a property element"));
        }

        string? text = null;
        if (element.Attribute(property) is { } attribute)
        {
            if (attribute.Value.StartsWith('{') && !attribute.Value.StartsWith("{}", StringComparison.Ordinal))
            {
                throw new ArgumentException(NotText("a markup extension"));
            }

            text = attribute.Value.StartsWith("{}", StringComparison.Ordinal) ? attribute.Value[2..] : attribute.Value;
        }

        // Written as the element's content: plain text only.
        if (element.Elements.FirstOrDefault(e => !e.IsPropertyElement) is { } child)
        {
            throw new ArgumentException(NotText($"a {child.LocalName}"));
        }

        if (element.Children.OfType<XamlMarkup>().Any())
        {
            throw new ArgumentException(NotText("markup"));
        }

        string written = string.Concat(element.Children.OfType<XamlText>().Select(t => t.Value)).Trim();
        if (written.Length > 0)
        {
            text = written; // XamlText.Value is decoded already
        }

        Rect bounds = item.View?.Bounds ?? throw new ArgumentException($"{type} is not on the surface.");
        (string? family, double size, FontAttributes attributes) = instance switch
        {
            Label l => (l.FontFamily, l.FontSize, l.FontAttributes),
            Button b => (b.FontFamily, b.FontSize, b.FontAttributes),
            Entry en => (en.FontFamily, en.FontSize, en.FontAttributes),
            Editor ed => (ed.FontFamily, ed.FontSize, ed.FontAttributes),
            SearchBar s => (s.FontFamily, s.FontSize, s.FontAttributes),
            _ => ((string?)null, 14d, FontAttributes.None),
        };
        return new HostResponse
        {
            Id = id,
            Ok = true,
            TextEdit = new HostTextEdit(
                property,
                text ?? string.Empty,
                bounds.X,
                bounds.Y,
                bounds.Width,
                bounds.Height,
                string.IsNullOrEmpty(family) ? "Segoe UI" : family,
                size > 0 ? size : 14,
                attributes.HasFlag(FontAttributes.Bold) ? 700 : 400,
                attributes.HasFlag(FontAttributes.Italic)),
        };
    }

    /// <summary>The event a double-click on an element creates a handler for (Phase 16l), or null.</summary>
    public string? DefaultEvent(int index)
    {
        if (index < 0 || index >= Model.Document.Elements.Count)
        {
            return null;
        }

        try
        {
            return DesignCommands.DefaultEvent(Model.ItemAt(index).ItemType, isRoot: Model.Document.Elements[index].Parent is null);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            return null;
        }
    }

    /// <summary>Whether an element is a container, can take a new child, and places children freely.</summary>
    public (bool Container, bool Accepts, bool FreeForm) ContainerInfo(int index)
    {
        if (index < 0 || index >= Model.Document.Elements.Count)
        {
            return default;
        }

        XamlModelItem item = Model.ItemAt(index);
        return Commands.IsContainer(item) ? (true, Commands.CanParent(item, typeof(View)), Commands.IsFreeForm(item)) : default;
    }

    // Group Into's container: one of DesignCommands.GroupContainers, as the client's Group Into lists them.
    private static Type GroupContainer(string? name) =>
        DesignCommands.GroupContainers.FirstOrDefault(t => t.Name == name)
        ?? throw new ArgumentException($"'{name}' is not a container for Group Into in MAUI.");

    /// <summary>An exception's message for people, without the parameter name an argument exception adds.</summary>
    public static string MessageOf(Exception e) =>
        e is ArgumentException { ParamName: { } name } ? e.Message.Replace($" (Parameter '{name}')", string.Empty, StringComparison.Ordinal) : e.Message;

    /// <summary>
    /// The problems of designer extensions that failed: one line each (the extension, whether it is disabled now, the
    /// message); the stack goes in the problem's exception, which the problems strip folds away, not in its text.
    /// </summary>
    public static HostDiagnostic[]? Failures(IReadOnlyCollection<FeatureFailure> failures) => failures.Count == 0 ? null :
        [.. failures.Select(f => new HostDiagnostic
        {
            Message = $"Designer extension {f.Provider} failed{(f.Disabled ? " and is disabled for this session" : string.Empty)}: {f.Message}",
            Code = "designer-extension",
            Exception = ExceptionOfText(f.StackTrace, f.Message),
        })];

    // An exception's text (Exception.ToString: "Type: message", then "   at Method(...) in path:line n" frames) as the
    // problem's exception; frames outside .NET, MAUI and the designer are the extension's own.
    internal static MauiNT.Designer.Protocol.Messages.DiagnosticException? ExceptionOfText(string text, string message)
    {
        string[] lines = text.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length == 0)
        {
            return null;
        }

        int colon = lines[0].IndexOf(':', StringComparison.Ordinal);
        string type = colon > 0 ? lines[0][..colon] : lines[0];
        MauiNT.Designer.Protocol.Messages.DiagnosticFrame[] frames = [.. lines.Where(l => l.StartsWith("at ", StringComparison.Ordinal)).Take(40).Select(l =>
        {
            string frame = l[3..];
            string? path = null;
            int? line = null;
            int at = frame.LastIndexOf(" in ", StringComparison.Ordinal);
            if (at > 0)
            {
                string location = frame[(at + 4)..];
                frame = frame[..at];
                int mark = location.LastIndexOf(":line ", StringComparison.Ordinal);
                path = mark > 0 ? location[..mark] : location;
                line = mark > 0 && int.TryParse(location[(mark + 6)..], out int n) ? n : null;
            }

            int open = frame.IndexOf('(', StringComparison.Ordinal);
            string method = open > 0 ? frame[..open] : frame;
            bool user = !(method.StartsWith("System.", StringComparison.Ordinal) || method.StartsWith("Microsoft.", StringComparison.Ordinal) || method.StartsWith("MauiNT.Designer.", StringComparison.Ordinal));
            return new MauiNT.Designer.Protocol.Messages.DiagnosticFrame { Method = method, User = user, Path = path, Line = line };
        })];
        return new MauiNT.Designer.Protocol.Messages.DiagnosticException { Type = type, Message = message, Frames = frames };
    }

    // The context menu's layout commands.
    private CommandResult Arrange(HostEdit edit)
    {
        string command = edit.Name ?? string.Empty;
        int colon = command.IndexOf(':', StringComparison.Ordinal);
        string verb = colon < 0 ? command : command[..colon];
        string argument = colon < 0 ? string.Empty : command[(colon + 1)..];
        return verb switch
        {
            "order" => Commands.Order(edit.Indexes, argument),
            "align" => Commands.Align(edit.Indexes, argument),
            "size" => Commands.MakeSameSize(edit.Indexes, argument),
            "reset" => Commands.ResetLayout(edit.Indexes, argument),
            "group" => Commands.Group(edit.Indexes, GroupContainer(edit.TypeName)),
            "margin" when argument.Split(',') is [string x, string y] => Commands.NudgeMargin(edit.Indexes,
                double.Parse(x, System.Globalization.CultureInfo.InvariantCulture), double.Parse(y, System.Globalization.CultureInfo.InvariantCulture)),
            "ungroup" => Commands.Ungroup(edit.Indexes.Length == 1 ? edit.Indexes[0] : throw new ArgumentException("Select one container to ungroup.")),
            _ => throw new ArgumentException($"'{command}' is not a layout command."),
        };
    }

    // A drop the user confirmed may replace the parent's text content; nothing else may.
    private CommandResult ReplacingText(bool allowed, Func<CommandResult> add)
    {
        Model.ReplaceTextContent = allowed;
        try
        {
            return add();
        }
        finally
        {
            Model.ReplaceTextContent = false;
        }
    }

    // A command and, in the same undo step, property values for the elements it selects (a drop's Grid.Row, say).
    private CommandResult WithValues(string description, HostEdit edit, Func<CommandResult> command)
    {
        if (edit.Values.Length == 0)
        {
            return command();
        }

        ModelCommit? commit = null;
        void OnCommit(ModelCommit c) => commit = c;
        Model.Committed += OnCommit;
        IReadOnlyList<int> selection;
        try
        {
            using ModelEditingScope scope = Model.BeginEdit(description);
            CommandResult inner = command();
            selection = inner.Selection;
            XamlModelItem[] items = [.. selection.Select(Model.ItemAt)];
            foreach (HostPropertyValue v in edit.Values)
            {
                PropertyWriter.Set(items, Features, v.Name, v.Text);
            }

            scope.Complete();
        }
        finally
        {
            Model.Committed -= OnCommit;
        }

        return new CommandResult(commit, [.. selection]);
    }

    private CommandResult InScope(string description, XamlModelItem[] items, Action<XamlModelItem[]> change)
    {
        ModelCommit? commit = null;
        void OnCommit(ModelCommit c) => commit = c;
        Model.Committed += OnCommit;
        try
        {
            using ModelEditingScope scope = Model.BeginEdit(description);
            change(items);
            scope.Complete();
        }
        finally
        {
            Model.Committed -= OnCommit;
        }

        return new CommandResult(commit, [.. items.Where(i => i.IsAttached).Select(i => i.Element.Index)]);
    }

    private static Placement[] Placements(HostEdit edit) => [.. edit.Items.Select(p => new Placement(p.Index, new Rect(p.X, p.Y, p.Width, p.Height)))];

    /// <summary>
    /// Whether the element at <paramref name="index"/> takes each toolbox item: the items' <c>[ToolboxItemFilter]</c>s
    /// against the element's (ToolboxRules.Supported); where a <c>Custom</c> filter leaves it to the designer, whether
    /// the element can parent the type. Elements other than views (a Shell's items, a page's bar items) go into the
    /// root's collections wherever they are dropped (DesignCommands.Add), so the root is their context. A type that does
    /// not resolve is not refused here. Nor is an element that is not a view where nothing around the selection takes it.
    /// </summary>
    public bool[] ToolboxSupport(int index, HostTypeRef[] types)
    {
        XamlModelItem context = Model.ItemAt(Math.Clamp(index, 0, Model.Document.Elements.Count - 1));
        return [.. types.Select(t =>
        {
            Type type;
            try
            {
                type = ResolveType(t.Namespace, t.Name);
            }
            catch (ArgumentException)
            {
                return true;
            }

            XamlModelItem into = typeof(View).IsAssignableFrom(type) ? context : (XamlModelItem)Model.Root;
            return ToolboxRules.Supported(type, into.ItemType, item => Commands.CanParent(into, item))

                // An element that is not a view and that nothing around the selection takes (a MenuFlyoutItem with a
                // layout selected, B17) would only be refused at the add.
                && Commands.CanAdd(context, type);
        })];
    }

    private static Type ResolveType(string? ns, string? name)
    {
        if (string.IsNullOrEmpty(name))
        {
            throw new ArgumentException("The edit names no element type.", nameof(name));
        }

        return MauiTypes.Resolve(ns ?? MauiTypes.MauiNamespace, name, MauiXamlLoader.LocalAssembly)
            ?? throw new ArgumentException($"Unknown element type '{name}'.", nameof(name));
    }

    /// <summary>The live view of an element, measured when asked (design units relative to the root).</summary>
    private sealed class LiveView(VisualElement element, MgView view) : ViewItem
    {
        public override object PlatformObject => element;

        public override Rect Bounds => view.BoundsInRoot();

        public override Thickness Margin => element is View v ? v.Margin : default;

        public override Rect ContentBounds => LayoutCapture.ContentBox(element, Bounds);

        public override double? Baseline => LayoutCapture.Baseline(view);
    }

    // An element of a page root's chrome (M6: a Shell item, a toolbar item, a tab's page): its object and where the
    // chrome shows it (empty when nothing does).
    private sealed class PartView(object instance, Func<Rect> bounds) : ViewItem
    {
        public override object PlatformObject => instance;

        public override Rect Bounds => bounds();

        public override Thickness Margin => default;

        public override Rect ContentBounds => Bounds;

        public override double? Baseline => null;
    }

    // An element without a view of its own (a menu item), shown by a stand-in view: its object and the stand-in's bounds.
    private sealed class StandInView(object instance, MgView view) : ViewItem
    {
        public override object PlatformObject => instance;

        public override Rect Bounds => view.BoundsInRoot();

        public override Thickness Margin => default;

        public override Rect ContentBounds => Bounds;

        public override double? Baseline => null;
    }
}
