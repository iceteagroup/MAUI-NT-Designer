// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Text.Json;
using MauiNT.Designer.Core.Editing;
using MauiNT.Designer.Core.Hosting;
using MauiNT.Designer.Protocol;
using MauiNT.Designer.Protocol.JsonRpc;
using MauiNT.Designer.Protocol.Messages;
using MauiNT.Designer.Server.Documents;
using MauiNT.Designer.Server.Editing;

namespace MauiNT.Designer.Server.Rpc;

/// <summary>
/// Phase 16r: the extensibility API's context items and menu entries (<c>tool/set</c>, <c>contextMenu/items</c>,
/// <c>contextMenu/run</c>) and the read-only view of a file a problem names (<c>source/read</c>).
/// </summary>
internal sealed partial class DesignerSession
{
    /// <summary>The prefix of the client command that opens another file's designer (M6, Open Page).</summary>
    public const string OpenFileCommandPrefix = "openFile:";

    /// <summary>The designer command of Open Page as the surface host reports it (the Design assembly's PageRootMenu).</summary>
    public const string OpenPageCommand = "openPage";

    /// <summary>The largest file <c>source/read</c> returns (2 MB).</summary>
    public const long MaxSourceRead = 2 * 1024 * 1024;

    private static bool IsUnder(string path, string root)
    {
        StringComparison comparison = MauiNT.Designer.Serialization.Xaml.PathRules.Comparison;
        string prefix = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
        return path.StartsWith(prefix, comparison);
    }

    // The client picked a toolbox item, or is back to the pointer: extensions see it as the Tool context item.
    private async Task<JsonElement> SetToolAsync(object parameters, CancellationToken cancellationToken)
    {
        var p = (ToolSetParams)parameters;
        DocumentEditor editor = Editor(p.DocumentId);
        SurfaceDocument document = DocumentOf(editor);
        HostResponse response = await hosts.QueryAsync(document.Host, new HostRequest { Id = 0, Operation = HostOperation.ViewOptions, SetsTool = true, Tool = string.IsNullOrEmpty(p.ToolboxItemId) ? null : p.ToolboxItemId }, cancellationToken);
        await ReportFailuresAsync(document.Id, response.Failures ?? []);
        return Empty();
    }

    private async Task<JsonElement> ContextMenuItemsAsync(object parameters, CancellationToken cancellationToken)
    {
        var p = (ContextMenuItemsParams)parameters;
        DocumentEditor editor = Editor(p.DocumentId);
        SurfaceDocument document = DocumentOf(editor);
        int[] indexes = [.. p.ComponentIds.Select(id => ComponentIndex(editor, id))];
        HostResponse response = await hosts.QueryAsync(document.Host, new HostRequest { Id = 0, Operation = HostOperation.ContextMenu, Indexes = indexes }, cancellationToken);
        await ReportFailuresAsync(document.Id, response.Failures ?? []);
        // Open Page (M6): the page's XAML file, found here (the server has the project); without one it cannot be chosen.
        string? OpenPage() => indexes.Length == 0 ? null : PageFiles.Find(editor.Model, indexes[0], editor.Path, hosts.ProjectPath);
        ContextMenuItem[] items = [.. (response.MenuItems ?? []).Select(m =>
        {
            string? command = m.Command;
            bool enabled = m.Enabled;
            if (command == OpenPageCommand)
            {
                string? file = enabled ? OpenPage() : null;
                command = file is null ? command : OpenFileCommandPrefix + file;
                enabled &= file is not null;
            }

            return new ContextMenuItem
            {
                Id = m.Id,
                ParentId = m.ParentId,
                Title = m.Title,
                Enabled = enabled,
                Checked = m.Checked,
                Command = command,
                BuiltIn = m.BuiltIn ? true : null,
            };
        })];
        return JsonSerializer.SerializeToElement(new ContextMenuItemsResult { Items = items }, ProtocolJsonContext.Default.ContextMenuItemsResult);
    }

    private async Task<JsonElement> RunContextMenuAsync(object parameters, CancellationToken cancellationToken)
    {
        var p = (ContextMenuRunParams)parameters;
        DocumentEditor editor = Editor(p.DocumentId);
        int[] indexes = [.. p.ComponentIds.Select(id => ComponentIndex(editor, id))];
        if (indexes.Length == 0)
        {
            throw new RpcException(RpcErrorCodes.InvalidParams, "A context menu entry runs on a selection.");
        }

        await ApplyAsync(editor, () => editor.RunMenuItemAsync(indexes, p.ItemId), cancellationToken);
        return Empty();
    }

    // Only a file one of the document's problems names (the server's own report), never any path a client asks for.
    private async Task<JsonElement> ReadSourceAsync(object parameters, CancellationToken cancellationToken)
    {
        var p = (SourceReadParams)parameters;
        SurfaceDocument document;
        lock (documents)
        {
            if (!documents.TryGetValue(p.DocumentId, out document!))
            {
                throw new RpcException(RpcErrorCodes.DocumentNotFound, $"Document {p.DocumentId} is not open in this session.");
            }
        }

        Diagnostic[] diagnostics = document.LastDiagnostics is { } json ? JsonSerializer.Deserialize(json, ProtocolJsonContext.Default.DiagnosticArray) ?? [] : [];
        bool named = diagnostics
            .SelectMany(d => (d.Exception?.Frames ?? []).Select(f => f.Path).Prepend(d.Path))
            .Any(path => path is not null && MauiNT.Designer.Serialization.Xaml.PathRules.Same(path, p.Path));
        if (!named)
        {
            throw new RpcException(RpcErrorCodes.InvalidParams, "Only a file one of the document's problems names can be read.");
        }

        // A problem can name any path the XAML points at (a merged dictionary's Source): only files under the project's
        // folder or the document's are read, and only up to MaxSourceRead bytes.
        string full = Path.GetFullPath(p.Path);
        string?[] roots = [hosts.ProjectPath is { } project ? Path.GetDirectoryName(Path.GetFullPath(project)) : null, Path.IsPathFullyQualified(document.Host.Path) ? Path.GetDirectoryName(Path.GetFullPath(document.Host.Path)) : null];
        if (!roots.Any(root => root is not null && IsUnder(full, root)))
        {
            throw new RpcException(RpcErrorCodes.InvalidParams, "Only files in the project's folder or the document's can be read.");
        }

        try
        {
            if (new FileInfo(full).Length > MaxSourceRead)
            {
                throw new RpcException(RpcErrorCodes.InvalidParams, $"{Path.GetFileName(full)} is larger than {MaxSourceRead / (1024 * 1024)} MB; open it in an editor.");
            }

            return JsonSerializer.SerializeToElement(new SourceReadResult { Text = await File.ReadAllTextAsync(full, cancellationToken) }, ProtocolJsonContext.Default.SourceReadResult);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new RpcException(RpcErrorCodes.InvalidParams, $"{Path.GetFileName(p.Path)} could not be read ({e.GetType().Name}).");
        }
    }
}
