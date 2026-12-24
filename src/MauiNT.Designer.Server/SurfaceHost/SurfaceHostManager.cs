// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using Microsoft.Extensions.Logging;
using MauiNT.Designer.Core.Hosting;
using MauiNT.Designer.Serialization.Xaml;
using MauiNT.Designer.Core.Rendering;
using MauiNT.Designer.ProjectSystem;

namespace MauiNT.Designer.Server.SurfaceHost;

/// <summary>A document as the server sees it; follows the document across host restarts.</summary>
internal sealed class HostDocument(string path)
{
    public string Path { get; } = path;

    public int Generation { get; set; } = -1;

    public int HostDocumentId { get; set; }

    public double Width { get; set; }

    public double Height { get; set; }

    /// <summary>Gets or sets, for an editor surface, the title of its dialog (a dialog editor's own title; M7), or null.</summary>
    public string? Title { get; set; }

    public HostDiagnostic[] Diagnostics { get; set; } = [];

    /// <summary>Gets or sets the elements the root inherits from its base class, as the last layout reported them.</summary>
    public HostInheritedElement[] Inherited { get; set; } = [];

    /// <summary>Gets or sets whether elements hidden in the source are shown on the surface (the default).</summary>
    public bool ShowHidden { get; set; } = true;

    /// <summary>Gets or sets the XAML text the host should show instead of the file (after designer edits).</summary>
    public string? Text { get; set; }

    public bool Closed { get; set; }

    /// <summary>
    /// Gets or sets the Control whose template the designer edits (Phase 15g), as the last layout reported it, so a
    /// restarted host enters it again; null in the document.
    /// </summary>
    public int? TemplateScope { get; set; }

    /// <summary>Gets or sets the template property of <see cref="TemplateScope"/> (Phase 16q), or null for the Template.</summary>
    public string? TemplateProperty { get; set; }

    /// <summary>
    /// Gets or sets the design-time view state (shown tab, open Expander; Phase 16c) as the last layout reported
    /// it, so a restarted host shows it again.
    /// </summary>
    public HostViewState[] ViewState { get; set; } = [];

    /// <summary>
    /// Gets or sets the text whose element paths <see cref="ViewState"/> holds (the text the host had at that layout),
    /// or null for the text the document opens with; a restarted host follows the elements from it to the current text.
    /// </summary>
    public string? ViewStateText { get; set; }

    /// <summary>
    /// Gets or sets, for an editor surface (<c>editor:</c>), the document whose element it edits (Phase 16h): the
    /// host's id of that document changes when the host restarts, so the editor is opened again by this document and
    /// <see cref="EditorElement"/> and <see cref="EditorName"/>, and keeps the server's id. Null for other documents.
    /// </summary>
    public HostDocument? EditorOwner { get; set; }

    /// <summary>
    /// Gets or sets an editor surface's element (its index in the owner's current text, followed across the owner's
    /// edits; null when the element is gone), or null for other documents.
    /// </summary>
    public int? EditorElement { get; set; }

    /// <summary>Gets or sets an editor surface's editor name (the property, or a category or extended editor).</summary>
    public string? EditorName { get; set; }

    /// <summary>Gets or sets an editor surface's colours (the designer's theme), kept for its rebuilds and host restarts.</summary>
    public MauiNT.Designer.Protocol.Messages.EditorTheme? EditorTheme { get; set; }

    /// <summary>Gets or sets whether an editor surface could not be opened again after a restart (its element is gone).</summary>
    public bool EditorLost { get; set; }

    /// <summary>Gets or sets whether the last reload with new text changed the live tree in place (tests, Phase 16h).</summary>
    public bool ReloadedInPlace { get; set; }

    /// <summary>Gets the path the host opens: an editor surface's names its owner's id in the current host.</summary>
    public string HostPath => EditorOwner is { } owner ? $"{HostDocumentPaths.EditorPrefix}{owner.HostDocumentId}:{EditorElement}:{EditorName}" : Path;
}

/// <summary>
/// The server's surface host: one process per server (one project per server). Watches the
/// project's output assembly; after a rebuild it re-reads the project (design-time build), starts a new host,
/// switches documents to it and stops the old one. The server and its WebSocket sessions stay up.
/// </summary>
internal sealed partial class SurfaceHostManager : IAsyncDisposable
{
    private static readonly TimeSpan ReloadDelay = TimeSpan.FromMilliseconds(500);

    private readonly string? projectPath;
    private readonly ILogger logger;
    private readonly SemaphoreSlim swapLock = new(1, 1);
    private readonly List<HostDocument> documents = [];
    private SurfaceHostProcess? host;
    private int generation;
    private FileSystemWatcher? watcher;
    private FileSystemWatcher? applicationWatcher;
    private CancellationTokenSource? pendingReload;
    private bool disposed;

    public SurfaceHostManager(string? projectPath, ILogger logger)
    {
        this.projectPath = projectPath;
        this.logger = logger;
    }

    /// <summary>Raised after a reload has switched documents to the new host.</summary>
    public event Action? Reloaded;

    /// <summary>Gets the current host's process id, or null before the first start.</summary>
    public int? HostProcessId => host?.ProcessId;

    /// <summary>Gets the path of the server's project file, if it has one.</summary>
    public string? ProjectPath => projectPath;

    /// <summary>Gets the project information of the current host, if any.</summary>
    public ProjectInfo? Project { get; private set; }

    /// <summary>Gets the last design-time build errors, if the project could not be read.</summary>
    public IReadOnlyList<string> ProjectErrors { get; private set; } = [];

    /// <summary>
    /// Gets why the project's code is not loaded (it could not be read, or it has not been built), or null when it is
    /// loaded or there is no project. Documents report it: their project controls show as placeholders until a build.
    /// </summary>
    public string? ProjectProblem { get; private set; }

    /// <summary>
    /// Gets why the current host was started by the designer itself (the previous one stopped or stopped answering), or
    /// null; documents report it until the next reload.
    /// </summary>
    public string? HostProblem { get; private set; }

    /// <summary>Gets or sets how long each kind of host request may take before the host is ended (shorter in tests).</summary>
    internal HostDeadlines Deadlines
    {
        get => deadlines;
        set
        {
            deadlines = value;
            host?.Deadlines = value;
        }
    }

    private HostDeadlines deadlines = HostDeadlines.Default;

    /// <summary>Gets or sets the least time between two restarts of a host that failed (shorter in tests).</summary>
    internal TimeSpan RecoveryInterval { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>Gets or sets how long closing a document waits for a reload in progress before it leaves the host's copy.</summary>
    internal TimeSpan CloseWait { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Gets or sets whether the project's code is disabled (Phase 16p, Visual Studio's "Disable project code"): the
    /// host then starts without the project's assemblies, so none of its code runs and its controls show as
    /// placeholders with their name. Takes effect at the next (re)start of the host.
    /// </summary>
    public bool ProjectCodeDisabled { get; set; }

    /// <summary>
    /// Gets a value indicating whether effects are drawn on the surfaces (Phase 16p); a restarted host gets it again.
    /// Change it with <see cref="SetEffectsAsync"/>.
    /// </summary>
    public bool EffectsEnabled { get; private set; } = true;

    /// <summary>Sets whether effects are drawn, before the first start (no host is asked).</summary>
    public void InitializeEffects(bool enabled) => EffectsEnabled = enabled;

    /// <summary>Turns effects rendering on or off in the current host.</summary>
    public async Task SetEffectsAsync(bool enabled, CancellationToken cancellationToken = default)
    {
        await swapLock.WaitAsync(cancellationToken);
        try
        {
            EffectsEnabled = enabled;
            if (host is not null)
            {
                await host.QueryAsync(new HostRequest { Id = 0, Operation = HostOperation.ViewOptions, Effects = enabled }, cancellationToken);
            }
        }
        finally
        {
            swapLock.Release();
        }
    }

    /// <summary>
    /// Gets the MAUI preview (M5): the device, platform, idiom and themes every document is shown with. MAUI NT reads
    /// them when it starts, so a change restarts the host (<see cref="SetPreviewAsync"/>).
    /// </summary>
    public MauiNT.Designer.Protocol.Messages.PreviewSettings Preview { get; private set; } = Editing.Preview.Defaults;

    /// <summary>Sets the preview, before the first start (no host is restarted).</summary>
    public void InitializePreview(MauiNT.Designer.Protocol.Messages.PreviewSettings preview) => Preview = preview;

    /// <summary>
    /// Shows every document with new preview settings: a new host starts with them and loads the documents again, as
    /// <see cref="ReloadAsync(CancellationToken, string?)"/> does (their view state kept).
    /// </summary>
    public Task SetPreviewAsync(MauiNT.Designer.Protocol.Messages.PreviewSettings preview, CancellationToken cancellationToken = default, string? applicationText = null) =>
        // The preview is the new host's: it becomes current at the swap, so a reload that fails (or a reload of the
        // watcher meanwhile) leaves the documents with the preview they show.
        ReloadAsync(cancellationToken, applicationText, preview);

    /// <summary>Starts the first host and, with a project, the output watcher.</summary>
    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        await swapLock.WaitAsync(cancellationToken);
        try
        {
            (SurfaceHostProcess started, ProjectState state) = await StartHostAsync(Preview, cancellationToken);
            Use(started, state, Preview);
            generation = 1;
        }
        finally
        {
            swapLock.Release();
        }

        EnsureWatchers();
    }

    // The watched project output and App.xaml, as the last start or reload read them.
    private readonly object watchLock = new();
    private string? watchedTarget;
    private string? watchedApplication;

    /// <summary>
    /// Watches the project's output and App.xaml as the last design-time build named them: after the first start, and
    /// after every reload (a fresh clone whose first design-time build failed has none to watch until one succeeds, and
    /// a reload can move the output).
    /// </summary>
    private void EnsureWatchers()
    {
        if (Project is not { } project)
        {
            return;
        }

        lock (watchLock)
        {
            if (watcher is null || !string.Equals(watchedTarget, project.TargetPath, StringComparison.Ordinal))
            {
                watcher?.Dispose();
                watcher = null;
                watchedTarget = project.TargetPath;
                Watch(project.TargetPath);
            }

            if (applicationWatcher is null || !string.Equals(watchedApplication, project.ApplicationDefinition, StringComparison.Ordinal))
            {
                applicationWatcher?.Dispose();
                applicationWatcher = null;
                watchedApplication = project.ApplicationDefinition;
                WatchApplication(project.ApplicationDefinition);
            }
        }
    }

    /// <summary>Opens a document in the current host.</summary>
    public async Task<HostDocument> OpenAsync(string path, CancellationToken cancellationToken = default, MauiNT.Designer.Protocol.Messages.EditorTheme? theme = null)
    {
        var document = new HostDocument(path) { EditorTheme = theme };
        if (path.StartsWith(HostDocumentPaths.EditorPrefix, StringComparison.Ordinal)
            && path[HostDocumentPaths.EditorPrefix.Length..].Split(':', 3) is [{ } owner, { } index, { } name]
            && int.TryParse(owner, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int ownerId)
            && int.TryParse(index, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int element))
        {
            // An editor surface follows its document and element across edits and host restarts (Phase 16h).
            lock (documents)
            {
                document.EditorOwner = documents.FirstOrDefault(d => d.EditorOwner is null && !d.Closed && d.Generation == generation && d.HostDocumentId == ownerId);
            }

            if (document.EditorOwner is not null)
            {
                (document.EditorElement, document.EditorName) = (element, name);
            }
        }

        await EnsureOpenAsync(document, cancellationToken);
        lock (documents)
        {
            documents.Add(document);
        }

        return document;
    }

    /// <summary>
    /// Renders and encodes a document's next frame in the host (only the encoded frame crosses the process
    /// boundary). After a host restart the document is reopened and the frame is always full.
    /// </summary>
    public async Task<byte[]?> RenderFrameAsync(HostDocument document, uint frameDocumentId, RenderViewport viewport, bool full, bool compression, CancellationToken cancellationToken = default)
    {
        await swapLock.WaitAsync(cancellationToken);
        try
        {
            bool reopened = document.Generation != generation;
            await EnsureOpenLockedAsync(document, cancellationToken);
            return await host!.RenderFrameAsync(document.HostDocumentId, frameDocumentId, viewport, full || reopened, compression, cancellationToken);
        }
        finally
        {
            swapLock.Release();
        }
    }

    /// <summary>Shows new XAML text for a document (after an edit) and returns its root size and diagnostics.</summary>
    public async Task ReloadAsync(HostDocument document, string text, CancellationToken cancellationToken = default, (int Start, int Length)? removed = null)
    {
        await swapLock.WaitAsync(cancellationToken);
        try
        {
            FollowEditors(document, document.Text ?? OpenedText(document.Path), text);
            document.Text = text;
            bool reopened = document.Generation != generation;
            await EnsureOpenLockedAsync(document, cancellationToken);
            if (!reopened)
            {
                (double width, double height, HostDiagnostic[] diagnostics, bool inPlace) = await host!.ReloadAsync(document.HostDocumentId, text, cancellationToken, removed);
                (document.Width, document.Height, document.Diagnostics, document.ReloadedInPlace) = (width, height, diagnostics, inPlace);
            }
        }
        finally
        {
            swapLock.Release();
        }
    }

    /// <summary>Gets the layout of a XAML document's elements.</summary>
    public async Task<HostElementLayout[]> LayoutAsync(HostDocument document, CancellationToken cancellationToken = default)
    {
        await swapLock.WaitAsync(cancellationToken);
        try
        {
            await EnsureOpenLockedAsync(document, cancellationToken);
            (HostElementLayout[] elements, HostViewState[]? viewState, document.Inherited) = await host!.LayoutAsync(document.HostDocumentId, cancellationToken);
            document.TemplateScope = elements.FirstOrDefault(e => e.TemplateOf is not null)?.TemplateOf;
            if (document.TemplateScope is null)
            {
                document.TemplateProperty = null;
            }

            if (viewState is not null)
            {
                document.ViewState = viewState;
                document.ViewStateText = viewState.Length == 0 ? null : document.Text ?? OpenedText(document.Path);
            }
            return elements;
        }
        finally
        {
            swapLock.Release();
        }
    }

    /// <summary>Runs an edit command in the host (on the text the host loaded last).</summary>
    public async Task<HostResponse> EditAsync(HostDocument document, HostEdit edit, CancellationToken cancellationToken = default)
    {
        await swapLock.WaitAsync(cancellationToken);
        try
        {
            await EnsureOpenLockedAsync(document, cancellationToken);
            return await host!.EditAsync(document.HostDocumentId, edit, cancellationToken);
        }
        finally
        {
            swapLock.Release();
        }
    }

    /// <summary>Lists an element's smart-tag actions.</summary>
    public Task<HostResponse> ActionsAsync(HostDocument document, int index, CancellationToken cancellationToken = default) =>
        LockedAsync(document, h => h.ActionsAsync(document.HostDocumentId, index, cancellationToken), cancellationToken);

    /// <summary>Renders the glyph layer of a document for its primary selection.</summary>
    public Task<(HostResponse Response, byte[] Frame)> AdornersAsync(HostDocument document, int index, RenderViewport viewport, uint frameDocumentId, bool compression, bool selectionChanged = true, CancellationToken cancellationToken = default, int[]? selection = null) =>
        LockedAsync(document, h => h.AdornersAsync(document.HostDocumentId, index, viewport, frameDocumentId, compression, selectionChanged, cancellationToken, selection), cancellationToken);

    /// <summary>Sends a query about a document (its host document id is filled in).</summary>
    public Task<HostResponse> QueryAsync(HostDocument document, HostRequest request, CancellationToken cancellationToken = default)
    {
        if (request.Operation == HostOperation.EditorTypes)
        {
            // What editors offer for new items (Phase 16e): a restarted host gets them again before its editors reopen.
            editorTypes = request.Types;
        }

        return LockedAsync(document, h => h.QueryAsync(request with { DocumentId = document.HostDocumentId }, cancellationToken), cancellationToken);
    }

    // The toolbox's controls last sent for editors (Phase 16e), sent again to a restarted host (Phase 16h).
    private HostTypeRef[]? editorTypes;

    /// <summary>Shows or hides the elements hidden in the source (the Visibility shadow); returns whether the view changed.</summary>
    public async Task<bool> ShowHiddenAsync(HostDocument document, bool show, CancellationToken cancellationToken = default)
    {
        document.ShowHidden = show;
        HostResponse response = await QueryAsync(document, new HostRequest { Id = 0, Operation = HostOperation.ViewOptions, ShowHidden = show }, cancellationToken);
        return response.ViewChanged;
    }

    /// <summary>
    /// Hides the elements a move drags while it lasts (they are drawn where the client draws them), or with none draws
    /// again those hidden before; returns whether the view changed.
    /// </summary>
    public async Task<bool> HideForDragAsync(HostDocument document, int[] indexes, CancellationToken cancellationToken = default)
    {
        HostResponse response = await QueryAsync(document, new HostRequest { Id = 0, Operation = HostOperation.ViewOptions, DragHidden = indexes }, cancellationToken);
        return response.ViewChanged;
    }

    /// <summary>
    /// Enters a Control's template (Phase 15g) or, with -1, returns to the document. Returns the host's refusal for people,
    /// or null.
    /// </summary>
    public async Task<string?> TemplateScopeAsync(HostDocument document, int index, CancellationToken cancellationToken = default, string? property = null)
    {
        try
        {
            await QueryAsync(document, new HostRequest { Id = 0, Operation = HostOperation.ViewOptions, TemplateScope = index, TemplateProperty = property }, cancellationToken);
        }
        catch (SurfaceHostException e)
        {
            return e.Message;
        }

        document.TemplateScope = index < 0 ? null : index;
        document.TemplateProperty = index < 0 ? null : property;
        return null;
    }

    /// <summary>Injects input into an editor surface.</summary>
    public Task<HostResponse> InputAsync(HostDocument document, HostInput input, CancellationToken cancellationToken = default) =>
        QueryAsync(document, new HostRequest { Id = 0, Operation = HostOperation.Input, Input = input }, cancellationToken);

    /// <summary>Draws an editor surface in new colours; they are kept for its rebuilds and host restarts.</summary>
    public async Task SetEditorThemeAsync(HostDocument document, MauiNT.Designer.Protocol.Messages.EditorTheme theme, CancellationToken cancellationToken = default)
    {
        document.EditorTheme = theme;
        await QueryAsync(document, new HostRequest { Id = 0, Operation = HostOperation.EditorTheme, Theme = theme }, cancellationToken);
    }

    /// <summary>Gets the host's id of a document (for <c>editor:</c> paths), opening it when needed.</summary>
    public Task<int> HostIdAsync(HostDocument document, CancellationToken cancellationToken = default) =>
        LockedAsync(document, _ => Task.FromResult(document.HostDocumentId), cancellationToken);

    private async Task<T> LockedAsync<T>(HostDocument document, Func<SurfaceHostProcess, Task<T>> call, CancellationToken cancellationToken)
    {
        await swapLock.WaitAsync(cancellationToken);
        try
        {
            await EnsureOpenLockedAsync(document, cancellationToken);
            return await call(host!);
        }
        finally
        {
            swapLock.Release();
        }
    }

    /// <summary>Closes a document.</summary>
    public async Task CloseAsync(HostDocument document)
    {
        lock (documents)
        {
            documents.Remove(document);
        }

        document.Closed = true;
        if (!await swapLock.WaitAsync(CloseWait))
        {
            // A reload (or a host that does not answer) holds the host: the session's close does not wait for it. The
            // host's copy of the document, if it has one, goes with that host (a reload does not open a closed document).
            LogCloseSkipped(logger);
            return;
        }

        try
        {
            if (document.Generation == generation && host is { HasExited: false, IsBroken: false })
            {
                await host.CloseAsync(document.HostDocumentId);
            }
        }
        catch (SurfaceHostException)
        {
            // The host is gone; nothing to close.
        }
        finally
        {
            swapLock.Release();
        }
    }

    /// <summary>
    /// Gets or sets how the restart after a rebuild reads App.xaml's unsaved buffer from an IDE host (Phase 16h): the
    /// text, or null to read the file.
    /// </summary>
    public Func<string, CancellationToken, Task<string?>>? ReadApplicationBuffer { get; set; }

    /// <summary>
    /// Re-reads the project and restarts the host now (also called by the output watcher). With
    /// <paramref name="applicationText"/>, the new host takes the application's resources from that text (the IDE's
    /// unsaved buffer of App.xaml, Phase 16g) instead of the file, until it is restarted again.
    /// </summary>
    public Task ReloadAsync(CancellationToken cancellationToken = default, string? applicationText = null) =>
        ReloadAsync(cancellationToken, applicationText, null);

    private async Task ReloadAsync(CancellationToken cancellationToken, string? applicationText, MauiNT.Designer.Protocol.Messages.PreviewSettings? preview, string? hostProblem = null)
    {
        await swapLock.WaitAsync(cancellationToken);
        SurfaceHostProcess? old = null;
        bool swapped = false;
        try
        {
            preview ??= Preview;
            (SurfaceHostProcess next, ProjectState state) = await StartHostAsync(preview, cancellationToken);
            try
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                if (applicationText is not null && state.Project?.ApplicationDefinition is not null)
                {
                    try
                    {
                        await next.QueryAsync(new HostRequest { Id = 0, Operation = HostOperation.ApplicationResources, Text = applicationText }, cancellationToken);
                    }
                    catch (SurfaceHostRefusedException e)
                    {
                        // The file's resources stay in effect; the documents still open.
                        LogApplicationTextFailed(logger, e.GetType().Name);
                        LogFailureDetail(logger, e.Message);
                    }
                }

                if (editorTypes is { } types)
                {
                    try
                    {
                        await next.QueryAsync(new HostRequest { Id = 0, Operation = HostOperation.EditorTypes, Types = types }, cancellationToken);
                    }
                    catch (SurfaceHostRefusedException e)
                    {
                        // The reopened editors offer the project's types only.
                        LogReopenFailed(logger, "editor types", e.GetType().Name);
                        LogFailureDetail(logger, e.Message);
                    }
                }

                if (next.IsBroken || next.HasExited)
                {
                    throw new SurfaceHostException("The new surface host stopped before the documents moved to it.");
                }
            }
            catch
            {
                // Cancelled, or failed, before the swap: the new host is not used; the documents stay on the old one.
                await next.DisposeAsync();
                throw;
            }

            // Only a refusal is caught above: a new host that exited or stopped answering (App.xaml's text crashed it)
            // throws, and the documents stay on the old host.
            old = host;
            Use(next, state, preview);
            HostProblem = hostProblem;
            if (hostProblem is null)
            {
                lock (recoverLock)
                {
                    recoveries = 0;
                }
            }

            generation++;
            swapped = true;
            HostDocument[] open;
            lock (documents)
            {
                open = documents.ToArray();
            }

            // Documents first, then their editor surfaces (which name their document's new id, Phase 16h). Past the
            // swap the reload is not cancelled: the documents must be open in the host they now belong to.
            foreach (HostDocument document in open.OrderBy(d => d.EditorOwner is null ? 0 : 1))
            {
                if (document.Closed)
                {
                    continue; // closed while the reload held the host
                }

                try
                {
                    await EnsureOpenLockedAsync(document, CancellationToken.None);
                }
                catch (SurfaceHostException e)
                {
                    // An editor that cannot open again (its element is gone or no longer has the editor) is lost: the
                    // session closes it and tells its clients.
                    document.EditorLost |= document.EditorOwner is not null;
                    LogReopenFailed(logger, document.Path, e.GetType().Name);
                    LogFailureDetail(logger, e.Message);
                }
            }
        }
        finally
        {
            swapLock.Release();
            if (swapped)
            {
                // The old host (and the old code) goes, and the sessions learn of the new one, whatever happened after
                // the swap.
                await FinishReloadAsync(old);
            }
        }
    }

    private async Task FinishReloadAsync(SurfaceHostProcess? old)
    {
        try
        {
            if (old is not null)
            {
                await old.DisposeAsync();
            }
        }
        finally
        {
            EnsureWatchers();
            LogReloaded(logger, generation, host!.ProcessId);
            Reloaded?.Invoke();
        }
    }

    public async ValueTask DisposeAsync()
    {
        disposed = true;
        watcher?.Dispose();
        applicationWatcher?.Dispose();
        pendingReload?.Cancel();

        // A reload in progress swaps in its host before the old one goes: wait a while for it, so the host this disposes
        // is the last one (a reload that has not swapped yet sees the manager disposed and ends its new host).
        bool locked = await swapLock.WaitAsync(CloseWait);
        try
        {
            if (host is not null)
            {
                await host.DisposeAsync();
            }
        }
        finally
        {
            if (locked)
            {
                swapLock.Release();
            }
        }
    }

    private async Task EnsureOpenAsync(HostDocument document, CancellationToken cancellationToken)
    {
        await swapLock.WaitAsync(cancellationToken);
        try
        {
            await EnsureOpenLockedAsync(document, cancellationToken);
        }
        finally
        {
            swapLock.Release();
        }
    }

    private async Task EnsureOpenLockedAsync(HostDocument document, CancellationToken cancellationToken)
    {
        if (host is { } current && (current.IsBroken || current.HasExited))
        {
            // The host failed (it crashed, or was ended because it did not answer or broke the channel): a new one is
            // started in the background, and the documents open in it; until then requests fail.
            throw new SurfaceHostException(Recover(current)
                ? "The surface host stopped; the designer is starting a new one."
                : "The surface host stopped. Reload the designer, or rebuild the project, to start a new one.");
        }

        if (document.Generation == generation)
        {
            return;
        }

        if (document.EditorOwner is { } owner)
        {
            // The editor's document first: the editor names its id in this host.
            if (owner.Closed || document.EditorElement is null || document.EditorLost)
            {
                document.EditorLost = true;
                throw new SurfaceHostException(owner.Closed ? "The document this editor edits is closed." : "The element this editor edits is gone.");
            }

            await EnsureOpenLockedAsync(owner, cancellationToken);
        }

        (int id, double width, double height, HostDiagnostic[] diagnostics, string? title) = await host!.OpenAsync(document.HostPath, cancellationToken, document.EditorTheme);
        document.Title = title;
        if (document.Text is { } text)
        {
            // Edited since it was opened: a restarted host must show the edited text, not the file.
            (width, height, diagnostics, _) = await host.ReloadAsync(id, text, cancellationToken);
        }

        if (!document.ShowHidden)
        {
            // A restarted host shows hidden elements by default: apply the document's option again.
            await host.QueryAsync(new HostRequest { Id = 0, Operation = HostOperation.ViewOptions, DocumentId = id, ShowHidden = false }, cancellationToken);
        }

        if (document.ViewState.Length > 0)
        {
            // A restarted host shows the document as loaded: show the designer's view state again, before the scope (a
            // control whose template is edited may be on a tab the view state shows).
            // The paths belong to the text of the last layout: the host follows them to the text it now shows. A state
            // the host cannot show (a control that throws) is dropped there; a failed request drops them all.
            try
            {
                HostResponse shown = await host.QueryAsync(new HostRequest { Id = 0, Operation = HostOperation.ViewOptions, DocumentId = id, ViewState = document.ViewState, Text = document.ViewStateText }, cancellationToken);
                document.ViewState = shown.ViewState ?? [];
            }
            catch (SurfaceHostException e)
            {
                LogViewStateDropped(logger, e.GetType().Name);
                document.ViewState = [];
            }

            document.ViewStateText = document.ViewState.Length == 0 ? null : document.Text ?? OpenedText(document.Path);
        }

        if (document.TemplateScope is int scope)
        {
            // A restarted host shows the document: enter the template being edited again (refused: back to the document).
            try
            {
                await host.QueryAsync(new HostRequest { Id = 0, Operation = HostOperation.ViewOptions, DocumentId = id, TemplateScope = scope, TemplateProperty = document.TemplateProperty }, cancellationToken);
            }
            catch (SurfaceHostException)
            {
                document.TemplateScope = null;
            }
        }

        document.HostDocumentId = id;
        document.Diagnostics = diagnostics;
        document.Width = width;
        document.Height = height;
        document.Generation = generation;
    }

    // Follows the elements of a document's open editor surfaces from its previous text to the new one (16c's Follow):
    // an editor keeps editing its element when elements before it are added or removed; a removed element leaves the
    // editor without one (it is closed at the next restart).
    private void FollowEditors(HostDocument owner, string? before, string after)
    {
        HostDocument[] editors;
        lock (documents)
        {
            editors = [.. documents.Where(d => d.EditorOwner == owner && d.EditorElement is not null)];
        }

        if (editors.Length == 0 || before is null || before == after)
        {
            return;
        }

        Func<Serialization.Xaml.XamlElement, Serialization.Xaml.XamlElement?> follow;
        Serialization.Xaml.XamlDocument from;
        try
        {
            from = Serialization.Xaml.XamlDocument.Parse(before);
            follow = XamlTextQueries.Follow(from, Serialization.Xaml.XamlDocument.Parse(after));
        }
        catch (Serialization.Xaml.XamlSyntaxException)
        {
            return; // a text that does not parse is not loaded either: the editors stay where they are
        }

        foreach (HostDocument editor in editors)
        {
            int index = editor.EditorElement!.Value;
            editor.EditorElement = index < from.Elements.Count ? follow(from.Elements[index])?.Index : null;
        }
    }

    /// <summary>Gets a value indicating whether a document is open in the current host (an editor that was lost is not).</summary>
    public bool IsOpen(HostDocument document) => document.Generation == generation && !document.EditorLost;

    // The text a document opens with (its file), for view-state paths taken before any edit; null when not a file.
    private static string? OpenedText(string path)
    {
        try
        {
            return File.Exists(path) ? File.ReadAllText(path) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    // The project as a design-time build read it for a host: the manager's own once that host is in use.
    private sealed record ProjectState(ProjectInfo? Project, IReadOnlyList<string> Errors, string? Problem);

    // Makes a started host the current one, with the project state and preview it was started with (under swapLock).
    private void Use(SurfaceHostProcess started, ProjectState state, MauiNT.Designer.Protocol.Messages.PreviewSettings preview)
    {
        host = started;
        started.Failed += failed => Recover(failed);
        (Project, ProjectErrors, ProjectProblem) = (state.Project, state.Errors, state.Problem);
        Preview = preview;
    }

    // Recovery from a failed host: a reload in the background, at most one per RecoveryInterval and MaxRecoveries in a
    // row (until a reload of the user's), so a project whose code ends every host does not restart it in a loop.
    private const int MaxRecoveries = 3;
    private readonly object recoverLock = new();
    private bool recovering;
    private int recoveries;
    private DateTime lastRecovery = DateTime.MinValue;

    // Returns whether a new host is (being) started.
    private bool Recover(SurfaceHostProcess failed)
    {
        TimeSpan wait;
        lock (recoverLock)
        {
            if (recovering)
            {
                return true;
            }

            if (disposed || !ReferenceEquals(host, failed) || recoveries >= MaxRecoveries)
            {
                return false;
            }

            recovering = true;
            recoveries++;
            wait = lastRecovery + RecoveryInterval - DateTime.UtcNow;
        }

        LogHostFailed(logger, failed.ProcessId);
        _ = Task.Run(async () =>
        {
            try
            {
                if (wait > TimeSpan.Zero)
                {
                    await Task.Delay(wait);
                }

                if (!disposed && ReferenceEquals(host, failed))
                {
                    await ReloadAsync(CancellationToken.None, null, null, "The design surface's process stopped unexpectedly (it crashed, or stopped answering) and the designer started a new one. If it happens again, check the project's code that runs on the surface.");
                }
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                LogReloadFailed(logger, e);
            }
            finally
            {
                lock (recoverLock)
                {
                    recovering = false;
                    lastRecovery = DateTime.UtcNow;
                }
            }
        });
        return true;
    }

    private async Task<(SurfaceHostProcess Host, ProjectState State)> StartHostAsync(MauiNT.Designer.Protocol.Messages.PreviewSettings preview, CancellationToken cancellationToken)
    {
        HostProjectManifest? manifest = null;
        ProjectInfo? readProject = null;
        IReadOnlyList<string> projectErrors = [];
        string? projectProblem = null;
        if (projectPath is not null)
        {
            DesignTimeBuildResult result = await DesignTimeBuild.RunAsync(projectPath, "Debug", cancellationToken);
            readProject = result.Project;
            projectErrors = result.Errors;
            if (ProjectCodeDisabled)
            {
                projectProblem = "Project code is disabled, so the project's controls show as placeholders. Turn \"Disable project code\" off on the designer's toolbar to run it.";
                if (result.Project is { } built && File.Exists(built.TargetPath) && HostFrameworks.Mismatch(built.TargetFramework, Environment.Version) is null)
                {
                    // The designer ships no MAUI NT: the host still takes the project's, and nothing else of it.
                    manifest = ManifestOf(built) with { CodeDisabled = true };
                }
            }
            else if (result.Project is { } read && HostFrameworks.Mismatch(read.TargetFramework, Environment.Version) is { } mismatch)
            {
                // The surface host runs on the server's .NET: a project for a newer one cannot be loaded (every element
                // would fail on its own); one clear problem instead.
                projectProblem = mismatch;
                LogProjectUnavailable(logger, $"the project targets {read.TargetFramework}, newer than this .NET");
            }
            else if (result.Project is { } project && File.Exists(project.TargetPath))
            {
                manifest = ManifestOf(project);
            }
            else
            {
                projectProblem = result.Project is null
                    ? $"The project could not be read, so its controls cannot be shown: {string.Join("; ", result.Errors)}"
                    : "The project has not been built yet, so its controls cannot be shown. Build it: the designer reloads after every build.";
                ReportProjectUnavailable(logger, result.Project is null ? result.Errors : null);
            }
        }

        SurfaceHostProcess started = await SurfaceHostProcess.StartAsync(manifest, logger, cancellationToken, Editing.Preview.Environment(preview), Deadlines);
        if (!EffectsEnabled)
        {
            // Effects rendering off (Phase 16p) is the server's: a new host gets it before any document.
            try
            {
                await started.QueryAsync(new HostRequest { Id = 0, Operation = HostOperation.ViewOptions, Effects = false }, cancellationToken);
            }
            catch
            {
                await started.DisposeAsync();
                throw;
            }
        }

        return (started, new ProjectState(readProject, projectErrors, projectProblem));
    }

    /// <summary>The project code a surface host loads, from a design-time build's project information.</summary>
    internal static HostProjectManifest ManifestOf(ProjectInfo project) => new()
    {
        TargetPath = project.TargetPath,
        CopyLocalPaths = [.. project.CopyLocalPaths],
        CopyLocalFiles = project.CopyLocalFiles.Count == 0 ? null : [.. project.CopyLocalFiles.Select(f => new HostCopyLocalFile(f.Path, f.SubDirectory))],
        TargetFramework = project.TargetFramework,
        ApplicationDefinition = project.ApplicationDefinition,
        ProjectDirectory = Path.GetDirectoryName(project.ProjectPath),
    };

    private void Watch(string targetPath)
    {
        string? directory = Path.GetDirectoryName(targetPath);
        if (directory is null)
        {
            return;
        }

        Directory.CreateDirectory(directory);
        // A build counts, not an event about the build before the host started: macOS's FSEvents reports writes made
        // shortly before the watcher started, which restarted the host for nothing (and read App.xaml's IDE buffer
        // again). The assembly's time and size tell a new build.
        // The project's design assembly next to it (Name.Design.dll, docs/EXTENSIBILITY.md) is built after it: its
        // build counts too, so the host loads the new designers.
        string full = Path.GetFullPath(targetPath);
        string design = Path.Combine(directory, Path.GetFileNameWithoutExtension(targetPath) + ".Design.dll");
        string? Stamps() => BuildStamp(full) is { } target ? target + "|" + BuildStamp(design) : null;
        string? seen = Stamps();
        void Changed()
        {
            string? now = Stamps();
            if (now is null || now != Interlocked.Exchange(ref seen, now))
            {
                ScheduleReload();
            }
        }

        watcher = new FileSystemWatcher(directory)
        {
            NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.CreationTime | NotifyFilters.FileName,
        };
        watcher.Filters.Add(Path.GetFileName(targetPath));
        watcher.Filters.Add(Path.GetFileName(design));
        watcher.EnableRaisingEvents = true;
        watcher.Changed += (_, _) => Changed();
        watcher.Created += (_, _) => Changed();
        watcher.Renamed += (_, _) => Changed();
    }

    // App.xaml changed on disk while the designer is open: a merged dictionary or an application resource
    // added by another editor or tool reaches the documents without a rebuild or the page's Reload. Only App.xaml's
    // folder is watched, for that one file (inotify watches stay few).
    private void WatchApplication(string? application)
    {
        if (application is null || Path.GetDirectoryName(Path.GetFullPath(application)) is not { } directory || !Directory.Exists(directory))
        {
            return;
        }

        // Only a real change counts: macOS's FSEvents also reports writes made shortly before the watcher started (the
        // project being copied or saved), which must not restart the host.
        string full = Path.GetFullPath(application);
        string? seen = Stamp(full);
        void Changed()
        {
            string? now = Stamp(full);
            if (now != Interlocked.Exchange(ref seen, now))
            {
                ScheduleReload();
            }
        }

        applicationWatcher = new FileSystemWatcher(directory, Path.GetFileName(application))
        {
            NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName,
            EnableRaisingEvents = true,
        };
        applicationWatcher.Changed += (_, _) => Changed();
        applicationWatcher.Created += (_, _) => Changed();
        applicationWatcher.Renamed += (_, _) => Changed();
    }

    // The assembly's last write time and size (null while it does not exist).
    private static string? BuildStamp(string path)
    {
        var info = new FileInfo(path);
        return info.Exists ? $"{info.LastWriteTimeUtc.Ticks}:{info.Length}" : null;
    }

    // The file's content, as a hash (null when it cannot be read now).
    private static string? Stamp(string path)
    {
        try
        {
            return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(path)));
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    // A build writes the assembly in several steps: wait until it has been quiet for ReloadDelay.
    private void ScheduleReload()
    {
        var cancel = new CancellationTokenSource();
        Interlocked.Exchange(ref pendingReload, cancel)?.Cancel();
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(ReloadDelay, cancel.Token);
                // App.xaml's unsaved IDE buffer, as the restarts the designer asks for read it (Phase 16h).
                string? application = Project?.ApplicationDefinition is { } path && ReadApplicationBuffer is { } read ? await read(path, cancel.Token) : null;
                await ReloadAsync(cancel.Token, application);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception e)
            {
                LogReloadFailed(logger, e);
            }
        });
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Project reloaded (generation {Generation}, surface host {Pid}).")]
    private static partial void LogReloaded(ILogger logger, int generation, int pid);

    /// <summary>
    /// Logs why the project's code is not loaded: at warning only whether the project could not be read (and how many
    /// errors) or has not been built, since the errors can quote the project's files (an import's or a property's value);
    /// the errors themselves at debug.
    /// </summary>
    /// <param name="logger">The logger.</param>
    /// <param name="errors">The errors reading the project, or null when it was read but has not been built.</param>
    internal static void ReportProjectUnavailable(ILogger logger, IReadOnlyList<string>? errors)
    {
        if (errors is null)
        {
            LogProjectUnavailable(logger, "the project has not been built yet");
            return;
        }

        LogProjectUnavailable(logger, errors.Count == 1 ? "the project could not be read (1 error)" : $"the project could not be read ({errors.Count} errors)");
        if (errors.Count > 0)
        {
            LogFailureDetail(logger, string.Join("; ", errors));
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Project code is not loaded: {Reason}.")]
    private static partial void LogProjectUnavailable(ILogger logger, string reason);

    // Phase 16r: at warning the kind of failure only; its message (which can quote the XAML) at debug.
    [LoggerMessage(Level = LogLevel.Warning, Message = "Reopening {Path} after a reload failed ({Kind}).")]
    private static partial void LogReopenFailed(ILogger logger, string path, string kind);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The application's unsaved resources could not be loaded ({Kind}).")]
    private static partial void LogApplicationTextFailed(ILogger logger, string kind);

    [LoggerMessage(Level = LogLevel.Debug, Message = "The failure's message: {Message}")]
    private static partial void LogFailureDetail(ILogger logger, string message);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The design-time view state could not be shown again after a restart ({Failure}); it was dropped.")]
    private static partial void LogViewStateDropped(ILogger logger, string failure);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Surface host {Pid} failed; a new one is started.")]
    private static partial void LogHostFailed(ILogger logger, int pid);

    [LoggerMessage(Level = LogLevel.Warning, Message = "A document was closed while the surface host was busy; its copy there goes with that host.")]
    private static partial void LogCloseSkipped(ILogger logger);

    [LoggerMessage(Level = LogLevel.Error, Message = "Reloading the project failed.")]
    private static partial void LogReloadFailed(ILogger logger, Exception exception);
}
