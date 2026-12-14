// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Text.Json.Nodes;
using ModelContextProtocol;
using MauiNT.Designer.Protocol;
using MauiNT.Designer.Protocol.Messages;

namespace MauiNT.Designer.Server.Mcp;

/// <summary>
/// set_preview (the NT designers' shared preview tool): how the documents are shown. In MAUI that is the server's
/// preview (device, platform, idiom, app theme and MAUI NT theme, for every document; it was maui_set_device and
/// maui_set_theme) and the document's design size (d:DesignWidth and d:DesignHeight), artboard background and effects.
/// With nothing given it only reads.
/// </summary>
internal sealed partial class DesignerBridge
{
    public async Task<string> SetPreviewAsync(SetPreviewParams change, int? document, double? designWidth, double? designHeight, bool clearDesignSize, string? background, bool? effects, CancellationToken cancellationToken)
    {
        JsonObject preview = await PreviewAsync(change, "maui_set_preview", cancellationToken);
        if (document is null)
        {
            if (designWidth is not null || designHeight is not null || clearDesignSize)
            {
                throw new McpException("No document is open to set a design size on.");
            }

            preview["document"] = null;
            return preview.ToJsonString(Json);
        }

        LoopbackClient c = await AttachAsync(document.Value, cancellationToken);
        if (background is not null && background is not ("plain" or "checkerboard"))
        {
            throw new McpException($"'{background}' is not a background: plain (the theme's) or checkerboard (shows transparency).");
        }

        if ((designWidth is not null || designHeight is not null) && clearDesignSize)
        {
            throw new McpException("Give a design size or clearDesignSize, not both.");
        }

        if (designWidth is <= 0 || designHeight is <= 0)
        {
            throw new McpException("The design size is in design units and above zero.");
        }

        if (designWidth is not null || designHeight is not null || clearDesignSize)
        {
            DesignSizeResult now = await c.RequestAsync("document/designSize", new DesignSizeParams { DocumentId = document.Value }, ProtocolJsonContext.Default.DesignSizeParams, ProtocolJsonContext.Default.DesignSizeResult, cancellationToken);
            await c.RequestAsync(
                "document/setDesignSize",
                clearDesignSize ? new SetDesignSizeParams { DocumentId = document.Value } : new SetDesignSizeParams { DocumentId = document.Value, Width = designWidth ?? now.Width ?? Open(document.Value).Host.Width, Height = designHeight ?? now.Height ?? Open(document.Value).Host.Height },
                ProtocolJsonContext.Default.SetDesignSizeParams,
                cancellationToken);
            LogWrite(logger, "maui_set_preview", document.Value);
        }

        if (background is not null || effects is not null)
        {
            await c.RequestAsync("artboard/setPreferences", new SetArtboardPreferencesParams { ArtboardBackground = background, EffectsEnabled = effects }, ProtocolJsonContext.Default.SetArtboardPreferencesParams, cancellationToken);
        }

        DesignSizeResult size = await c.RequestAsync("document/designSize", new DesignSizeParams { DocumentId = document.Value }, ProtocolJsonContext.Default.DesignSizeParams, ProtocolJsonContext.Default.DesignSizeResult, cancellationToken);
        ArtboardPreferencesResult artboard = await c.RequestAsync("artboard/preferences", new ArtboardPreferencesParams(), ProtocolJsonContext.Default.ArtboardPreferencesParams, ProtocolJsonContext.Default.ArtboardPreferencesResult, cancellationToken);
        foreach (KeyValuePair<string, JsonNode?> setting in new JsonObject
        {
            ["designSize"] = size.Width is double w && size.Height is double h ? new JsonObject { ["width"] = w, ["height"] = h } : null,
            ["rootSetsSize"] = size.Fixed ? true : null,
            ["background"] = artboard.ArtboardBackground,
            ["effects"] = artboard.EffectsEnabled,
            ["backgrounds"] = new JsonArray("plain", "checkerboard"),
            ["note"] = size.Fixed ? "The root sets its own WidthRequest or HeightRequest, which the design size does not change." : null,
        }.ToList())
        {
            preview[setting.Key] = setting.Value?.DeepClone();
        }

        return At(preview, document.Value);
    }
}
