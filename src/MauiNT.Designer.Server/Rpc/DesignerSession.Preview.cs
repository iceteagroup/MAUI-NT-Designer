// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Net.WebSockets;
using System.Text.Json;
using MauiNT.Designer.Protocol;
using MauiNT.Designer.Protocol.JsonRpc;
using MauiNT.Designer.Protocol.Messages;
using MauiNT.Designer.Server.Editing;

namespace MauiNT.Designer.Server.Rpc;

/// <summary>M5: the MAUI preview (device, platform, idiom, app theme, MAUI NT theme).</summary>
internal sealed partial class DesignerSession
{
    private Task<JsonElement> PreviewOptionsAsync(object parameters, CancellationToken cancellationToken) =>
        Task.FromResult(JsonSerializer.SerializeToElement(
            new PreviewOptionsResult
            {
                Settings = hosts.Preview,
                Devices = Preview.Devices,
                Platforms = Preview.Platforms,
                Idioms = Preview.Idioms,
                AppThemes = Preview.AppThemes,
                NtThemes = Preview.NtThemes,
            },
            ProtocolJsonContext.Default.PreviewOptionsResult));

    // The surface host restarts with the new settings (MAUI NT reads them when it starts): every document loads again,
    // as Reload designer does, and every session is told.
    private async Task<JsonElement> SetPreviewAsync(object parameters, CancellationToken cancellationToken)
    {
        var p = (SetPreviewParams)parameters;
        (PreviewSettings? next, string? error) = Preview.Change(hosts.Preview, p);
        if (next is null)
        {
            throw new RpcException(RpcErrorCodes.InvalidParams, error!);
        }

        if (next == hosts.Preview)
        {
            return Empty();
        }

        // The host restarts first: a restart that fails leaves the preview as it was (choosing it again tries again), and
        // only a preview that is shown is kept in the preferences, which tells every session.
        await hosts.SetPreviewAsync(next, cancellationToken, await ApplicationBufferAsync(null, cancellationToken));
        try
        {
            server.Preferences.SetPreview(next);
        }
        catch (ArtboardPreferencesException e)
        {
            throw new RpcException(RpcErrorCodes.InternalError, e.Message);
        }

        return Empty();
    }

    private async Task NotifyPreviewAsync()
    {
        try
        {
            var changed = new PreviewChangedParams { Settings = server.Preferences.Preview };
            await SendAsync(RpcCodec.WriteNotification("preview/changed", JsonSerializer.SerializeToElement(changed, ProtocolJsonContext.Default.PreviewChangedParams)), WebSocketMessageType.Text, CancellationToken.None);
        }
        catch (Exception e) when (e is WebSocketException or ObjectDisposedException or OperationCanceledException)
        {
            LogIgnoredNotification(logger, sessionId, "preview/changed to a closed client");
        }
    }
}
