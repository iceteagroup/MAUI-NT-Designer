// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Globalization;
using System.Net.WebSockets;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using ModelContextProtocol;
using MauiNT.Designer.Core.Editing;
using MauiNT.Designer.Core.Rendering;
using MauiNT.Designer.Protocol;
using MauiNT.Designer.Protocol.Frames;
using MauiNT.Designer.Protocol.Messages;
using MauiNT.Designer.Serialization.Xaml;
using MauiNT.Designer.Server.Documents;
using MauiNT.Designer.Server.SurfaceHost;

namespace MauiNT.Designer.Server.Mcp;

/// <summary>
/// What the MCP tools do (M8). Writes are designer protocol requests sent by the endpoint's own session
/// (<see cref="LoopbackClient"/>), so they are the designer's own edit operations: checked against the live element
/// tree, written by the designer's serializer, one undo step each and visible at once in every open designer.
/// Elements are named by <c>x:Name</c> or outline id (<c>e3</c>), never by pixels; placement follows the parent's
/// MAUI layout (a Grid cell, an AbsoluteLayout's LayoutBounds, a child position).
/// </summary>
internal sealed partial class DesignerBridge(
    DocumentRegistry registry,
    SurfaceHostManager hosts,
    Func<WebSocket, CancellationToken, Task> runSession,
    ILogger logger) : IAsyncDisposable
{
    private const string XamlNamespace = "http://schemas.microsoft.com/winfx/2009/xaml";

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    private const string AbsoluteLayout = "AbsoluteLayout";

    private const string LayoutBounds = "AbsoluteLayout.LayoutBounds";

    private const string LayoutFlags = "AbsoluteLayout.LayoutFlags";

    private const string AutoSize = "AutoSize";

    // The MAUI layout properties of a view (the outline's 'layout').
    private static readonly string[] LayoutNames =
    [
        "WidthRequest", "HeightRequest", "MinimumWidthRequest", "MinimumHeightRequest", "MaximumWidthRequest", "MaximumHeightRequest",
        "Margin", "Padding", "HorizontalOptions", "VerticalOptions", "IsVisible", "ZIndex",
    ];

    // The layout properties of a Grid (the outline's 'grid', after its row and column counts).
    private static readonly string[] GridNames = ["RowSpacing", "ColumnSpacing"];

    private readonly SemaphoreSlim connectLock = new(1, 1);
    private readonly HashSet<int> attached = [];
    private LoopbackClient? client;

    // ------------------------------------------------------------ read

    public string ListDocuments()
    {
        var list = new JsonArray();
        foreach (SurfaceDocument d in registry.Documents())
        {
            list.Add(new JsonObject
            {
                ["document"] = d.Id,
                ["path"] = d.Path,
                ["rootType"] = d.Editor?.Model.Root.LocalName,
                ["editable"] = d.Editor is not null,
                ["unsaved"] = d.Editor?.IsDirty ?? false,
            });
        }

        return new JsonObject { ["documents"] = list }.ToJsonString(Json);
    }

    public async Task<string> GetOutlineAsync(int document, CancellationToken cancellationToken)
    {
        (OutlineNode[] nodes, XamlDocument source) = await OutlineAndSourceAsync(document, cancellationToken);
        var elements = new JsonArray();
        foreach (OutlineNode n in nodes)
        {
            OutlineNode? parent = n.ParentId is null ? null : nodes.FirstOrDefault(p => p.ComponentId == n.ParentId);
            XamlElement element = source.Elements[ComponentIds.Parse(n.ComponentId)];
            var entry = new JsonObject
            {
                ["id"] = n.ComponentId,
                ["name"] = n.Name,
                ["type"] = n.TypeName,
                ["parent"] = n.ParentId,
                ["acceptsChildren"] = n.AcceptsChildren,
            };
            if (n.Bounds is { } b)
            {
                entry["bounds"] = new JsonObject { ["x"] = b.X, ["y"] = b.Y, ["width"] = b.Width, ["height"] = b.Height };
            }

            if (parent is not null)
            {
                entry["slot"] = Slot(element, parent, nodes.Where(s => s.ParentId == n.ParentId).ToList().FindIndex(s => s.ComponentId == n.ComponentId));
            }

            var layout = new JsonObject();
            foreach (string name in LayoutNames)
            {
                if (element.Attribute(name) is { } a)
                {
                    layout[name] = a.Value;
                }
            }

            if (layout.Count > 0)
            {
                entry["layout"] = layout;
            }

            if (n.Rows is { Length: > 0 } || n.Columns is { Length: > 0 })
            {
                // Rows and Columns are the track edges: one more than the tracks.
                var grid = new JsonObject { ["rows"] = Math.Max(1, (n.Rows?.Length ?? 2) - 1), ["columns"] = Math.Max(1, (n.Columns?.Length ?? 2) - 1) };
                foreach (string name in GridNames)
                {
                    if (element.Attribute(name) is { } a)
                    {
                        grid[char.ToLowerInvariant(name[0]) + name[1..]] = a.Value;
                    }
                }

                entry["grid"] = grid;
            }

            elements.Add(entry);
        }

        return new JsonObject { ["document"] = document, ["elements"] = elements }.ToJsonString(Json);
    }

    public async Task<string> GetPropertiesAsync(int document, string element, string? filter, CancellationToken cancellationToken)
    {
        LoopbackClient c = await AttachAsync(document, cancellationToken);
        string id = await ResolveAsync(document, element, cancellationToken);
        PropertyListResult result = await c.RequestAsync(
            "property/list",
            new PropertyListParams { DocumentId = document, ComponentIds = [id] },
            ProtocolJsonContext.Default.PropertyListParams,
            ProtocolJsonContext.Default.PropertyListResult,
            cancellationToken);
        string? f = string.IsNullOrWhiteSpace(filter) ? null : filter.Trim();
        var list = new JsonArray();
        foreach (PropertyInfo p in result.Properties.Where(p => f is null || p.Name.Contains(f, StringComparison.OrdinalIgnoreCase) || p.Category.Contains(f, StringComparison.OrdinalIgnoreCase)))
        {
            list.Add(new JsonObject
            {
                ["name"] = p.Name,
                ["category"] = p.Category,
                ["type"] = p.Type,
                ["value"] = p.DisplayValue,
                ["source"] = JsonSerializer.SerializeToNode(p.ValueSource, ProtocolJsonContext.Default.PropertyValueSource),
                ["readOnly"] = p.IsReadOnly ? true : null,
                ["bindable"] = p.IsBindable == true ? true : null,
                ["standardValues"] = p.StandardValues is { } values ? new JsonArray([.. values.Select(v => (JsonNode?)v)]) : null,
            });
        }

        return new JsonObject { ["element"] = id, ["title"] = result.Title, ["properties"] = list }.ToJsonString(Json);
    }

    public async Task<string> GetSourceAsync(int document, CancellationToken cancellationToken)
    {
        LoopbackClient c = await AttachAsync(document, cancellationToken);
        DocumentTextResult text = await c.RequestAsync("document/text", new DocumentTextParams { DocumentId = document }, ProtocolJsonContext.Default.DocumentTextParams, ProtocolJsonContext.Default.DocumentTextResult, cancellationToken);
        return text.Text;
    }

    public async Task<string> ListToolboxAsync(int? document, CancellationToken cancellationToken)
    {
        ToolboxItem[] items = await ToolboxAsync(document, cancellationToken);
        var list = new JsonArray();
        foreach (ToolboxItem i in items)
        {
            list.Add(new JsonObject { ["id"] = i.Id, ["name"] = i.DisplayName, ["category"] = i.Category, ["type"] = i.TypeName, ["description"] = i.Description });
        }

        return new JsonObject { ["items"] = list }.ToJsonString(Json);
    }

    /// <summary>Renders the document's root at a zoom: premultiplied BGRA from the surface host, encoded as PNG.</summary>
    public async Task<(byte[] Png, int Width, int Height)> RenderAsync(int document, double zoom, CancellationToken cancellationToken)
    {
        SurfaceDocument d = Open(document);
        zoom = Math.Clamp(zoom, RenderViewport.MinZoom, 4);
        int width = Math.Clamp((int)Math.Ceiling(d.Host.Width * zoom), 1, 4096);
        int height = Math.Clamp((int)Math.Ceiling(d.Host.Height * zoom), 1, 4096);
        var viewport = new RenderViewport { Zoom = zoom, Dpr = 1, ScrollX = 0, ScrollY = 0, Width = width, Height = height };
        byte[]? encoded = await hosts.RenderFrameAsync(d.Host, (uint)d.Id, viewport, full: true, compression: false, cancellationToken);

        // The surface host now holds this render as the document's last frame: the designer's next frame is full.
        d.Streamer.Invalidate();
        if (encoded is null)
        {
            throw new McpException($"Document {document} could not be rendered.");
        }

        Frame frame = FrameCodec.Decode(encoded);
        int w = frame.Header.ViewportWidth;
        int h = frame.Header.ViewportHeight;
        byte[] pixels = new byte[w * h * 4];
        foreach (FrameRect r in frame.Rects)
        {
            for (int y = 0; y < r.Height && r.Y + y < h; y++)
            {
                int columns = Math.Min(r.Width, w - r.X);
                r.Payload.Span.Slice(y * r.Width * 4, columns * 4).CopyTo(pixels.AsSpan((((r.Y + y) * w) + r.X) * 4));
            }
        }

        return (Png.FromPremultipliedBgra(pixels, w, h), w, h);
    }

    // ------------------------------------------------------------ write

    public async Task<string> AddComponentAsync(int document, string type, string parent, JsonElement? placement, CancellationToken cancellationToken)
    {
        LoopbackClient c = await AttachAsync(document, cancellationToken);
        ToolboxItem item = ToolboxItemFor(await ToolboxAsync(document, cancellationToken), type);
        (OutlineNode[] nodes, _) = await OutlineAndSourceAsync(document, cancellationToken);
        OutlineNode parentNode = Node(nodes, parent);
        if (!parentNode.AcceptsChildren)
        {
            throw new McpException($"{Describe(parentNode)} cannot take a child element.");
        }

        Placement p = Placement.Parse(placement, parentNode.TypeName, allowParent: false, element: null);
        JsonElement result = await c.RequestAsync(
            "component/add",
            new ComponentAddParams
            {
                DocumentId = document,
                ToolboxItemId = item.Id,
                ParentId = parentNode.ComponentId,
                Bounds = new Protocol.Messages.Rect { X = 0, Y = 0, Width = 0, Height = 0 },
                Index = p.Index,
                Placed = false,
                Properties = p.Values.Count > 0 ? [.. p.Values] : null,
            },
            ProtocolJsonContext.Default.ComponentAddParams,
            cancellationToken);
        string id = result.Deserialize(ProtocolJsonContext.Default.ComponentAddResult)!.ComponentId;
        LogWrite(logger, "maui_add_component", document);
        return new JsonObject { ["element"] = id, ["type"] = item.DisplayName, ["parent"] = parentNode.ComponentId }.ToJsonString(Json);
    }

    public async Task<string> SetPropertiesAsync(int document, string element, JsonElement values, CancellationToken cancellationToken)
    {
        if (values.ValueKind != JsonValueKind.Object || !values.EnumerateObject().Any())
        {
            throw new McpException("Give the properties as an object of name and XAML attribute text, for example {\"Text\": \"OK\", \"Grid.Row\": \"1\"}; null resets one.");
        }

        var list = new List<PropertyValue>();
        foreach (JsonProperty p in values.EnumerateObject())
        {
            string? text = p.Value.ValueKind switch
            {
                JsonValueKind.Null => null,
                JsonValueKind.String => p.Value.GetString(),
                JsonValueKind.Number => p.Value.GetRawText(),
                JsonValueKind.True => "True",
                JsonValueKind.False => "False",
                _ => throw new McpException($"The value of {p.Name} must be XAML attribute text (a string), a number, a Boolean or null."),
            };
            list.Add(new PropertyValue { Name = p.Name, Text = text });
        }

        await SetAsync(document, element, list, "maui_set_properties", cancellationToken);
        return new JsonObject { ["element"] = await ResolveAsync(document, element, cancellationToken), ["set"] = new JsonArray([.. list.Select(v => (JsonNode?)v.Name)]) }.ToJsonString(Json);
    }

    public async Task<string> MoveAsync(int document, string element, JsonElement to, CancellationToken cancellationToken)
    {
        LoopbackClient c = await AttachAsync(document, cancellationToken);
        (OutlineNode[] nodes, XamlDocument source) = await OutlineAndSourceAsync(document, cancellationToken);
        OutlineNode node = Node(nodes, element);
        if (node.ParentId is null)
        {
            throw new McpException("The root element cannot be moved.");
        }

        string? newParent = to.ValueKind == JsonValueKind.Object && to.TryGetProperty("parent", out JsonElement pe) && pe.ValueKind == JsonValueKind.String ? pe.GetString() : null;
        OutlineNode parent = Node(nodes, newParent ?? node.ParentId);
        Placement p = Placement.Parse(to, parent.TypeName, allowParent: true, source.Elements[ComponentIds.Parse(node.ComponentId)]);
        if (newParent is not null || p.Index is not null)
        {
            if (!parent.AcceptsChildren)
            {
                throw new McpException($"{Describe(parent)} cannot take a child element.");
            }

            int index = p.Index ?? nodes.Count(n => n.ParentId == parent.ComponentId && n.ComponentId != node.ComponentId);
            await c.RequestAsync(
                "component/reparent",
                new ComponentReparentParams { DocumentId = document, ComponentIds = [node.ComponentId], ParentId = parent.ComponentId, Index = index, Properties = p.Values.Count > 0 ? [.. p.Values] : null },
                ProtocolJsonContext.Default.ComponentReparentParams,
                cancellationToken);
            LogWrite(logger, "maui_move", document);
        }
        else if (p.Values.Count > 0)
        {
            await SetAsync(document, node.ComponentId, p.Values, "maui_move", cancellationToken);
        }
        else
        {
            throw new McpException(Placement.Help(parent.TypeName, move: true));
        }

        return new JsonObject { ["element"] = node.ComponentId, ["parent"] = parent.ComponentId }.ToJsonString(Json);
    }

    public async Task<string> ResizeAsync(int document, string element, JsonElement size, CancellationToken cancellationToken)
    {
        if (size.ValueKind != JsonValueKind.Object)
        {
            throw new McpException("Give the size as {\"width\": 120, \"height\": 30} in device-independent units; \"Auto\" lets the layout size it.");
        }

        (OutlineNode[] nodes, XamlDocument source) = await OutlineAndSourceAsync(document, cancellationToken);
        OutlineNode node = Node(nodes, element);
        XamlElement x = source.Elements[ComponentIds.Parse(node.ComponentId)];
        bool absolute = node.ParentId is not null && Node(nodes, node.ParentId).TypeName == AbsoluteLayout;
        string?[] bounds = absolute ? Bounds(x.Attribute(LayoutBounds)?.Value) : [];
        var values = new List<PropertyValue>();
        foreach (JsonProperty p in size.EnumerateObject())
        {
            int part = p.Name.ToLowerInvariant() switch
            {
                "width" or "widthrequest" => 2,
                "height" or "heightrequest" => 3,
                "size" or "bounds" or "clientsize" => throw new McpException($"'{p.Name}' is a WinForms concept; in MAUI give width and height ({(absolute ? "the size in the element's AbsoluteLayout.LayoutBounds" : "WidthRequest and HeightRequest")}; \"Auto\" lets the layout size it)."),
                _ => throw new McpException($"Unknown size '{p.Name}': give width and/or height."),
            };
            string? text = SizeText(p);
            if (absolute)
            {
                bounds[part] = text ?? AutoSize;
            }
            else
            {
                values.Add(new PropertyValue { Name = part == 2 ? "WidthRequest" : "HeightRequest", Text = text });
            }
        }

        if (absolute)
        {
            if (bounds.All(b => b is null))
            {
                throw new McpException("Give width and/or height.");
            }

            values.Add(new PropertyValue { Name = LayoutBounds, Text = Placement.WriteBounds(bounds, x.Attribute(LayoutFlags)?.Value) });
        }

        if (values.Count == 0)
        {
            throw new McpException("Give width and/or height.");
        }

        await SetAsync(document, node.ComponentId, values, "maui_resize", cancellationToken);
        return new JsonObject { ["element"] = node.ComponentId, ["set"] = new JsonArray([.. values.Select(v => (JsonNode?)v.Name)]) }.ToJsonString(Json);
    }

    // A size as XAML text: a number, or null for "Auto" (the layout sizes it).
    private static string? SizeText(JsonProperty p)
    {
        if (p.Value.ValueKind == JsonValueKind.Number)
        {
            return p.Value.GetDouble() >= 0 ? Placement.Format(p.Value.GetDouble()) : throw new McpException($"{p.Name} must not be negative; \"Auto\" lets the layout size it.");
        }

        string? text = p.Value.ValueKind switch
        {
            JsonValueKind.Null => null,
            JsonValueKind.String => p.Value.GetString()?.Trim(),
            _ => throw new McpException($"{p.Name} must be a number (device-independent units) or \"Auto\"."),
        };
        if (text is null || text.Equals("Auto", StringComparison.OrdinalIgnoreCase) || text.Equals(AutoSize, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && v >= 0
            ? Placement.Format(v)
            : throw new McpException($"{p.Name} must be a number (device-independent units) or \"Auto\", not '{text}'.");
    }

    // The four parts of an AbsoluteLayout.LayoutBounds (x, y, width, height; a size may be AutoSize), or nulls for parts
    // that cannot be read (no LayoutBounds means 0,0,AutoSize,AutoSize, MAUI's default).
    private static string?[] Bounds(string? text)
    {
        if (text is null)
        {
            return ["0", "0", AutoSize, AutoSize];
        }

        string[] parts = [.. text.Split(',').Select(t => t.Trim())];
        string? Part(int i)
        {
            if (i >= parts.Length)
            {
                return AutoSize; // "x,y": the size is AutoSize.
            }

            if (i >= 2 && parts[i].Equals(AutoSize, StringComparison.OrdinalIgnoreCase))
            {
                return AutoSize;
            }

            return double.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out _) ? parts[i] : null;
        }

        return parts.Length is 2 or 4 ? [Part(0), Part(1), Part(2), Part(3)] : [null, null, null, null];
    }

    public async Task<string> DeleteAsync(int document, string[] elements, CancellationToken cancellationToken)
    {
        LoopbackClient c = await AttachAsync(document, cancellationToken);
        if (elements.Length == 0)
        {
            throw new McpException("Name at least one element.");
        }

        string[] ids = [.. await Task.WhenAll(elements.Select(e => ResolveAsync(document, e, cancellationToken)))];
        if (ids.Contains("e0"))
        {
            throw new McpException("The root element cannot be deleted.");
        }

        await c.RequestAsync("component/delete", new ComponentDeleteParams { DocumentId = document, ComponentIds = ids }, ProtocolJsonContext.Default.ComponentDeleteParams, cancellationToken);
        LogWrite(logger, "maui_delete", document);
        return new JsonObject { ["deleted"] = new JsonArray([.. ids.Select(i => (JsonNode?)i)]) }.ToJsonString(Json);
    }

    public async Task<string> SetEventAsync(int document, string element, string name, string? handler, CancellationToken cancellationToken)
    {
        LoopbackClient c = await AttachAsync(document, cancellationToken);
        string id = await ResolveAsync(document, element, cancellationToken);
        EventCreateResult result = await c.RequestAsync(
            "event/create",
            new EventCreateParams { DocumentId = document, ComponentId = id, Name = name, Handler = string.IsNullOrWhiteSpace(handler) ? null : handler },
            ProtocolJsonContext.Default.EventCreateParams,
            ProtocolJsonContext.Default.EventCreateResult,
            cancellationToken);
        LogWrite(logger, "maui_set_event", document);
        return new JsonObject { ["element"] = id, ["event"] = name, ["handler"] = result.Handler, ["codeBehind"] = result.CodePath, ["line"] = result.Line }.ToJsonString(Json);
    }

    public async Task<string> InvokeCommandAsync(int document, string command, string? element, CancellationToken cancellationToken)
    {
        LoopbackClient c = await AttachAsync(document, cancellationToken);
        switch (command.Trim().ToLowerInvariant())
        {
            case "undo":
                await c.RequestAsync("undo", new UndoParams { DocumentId = document }, ProtocolJsonContext.Default.UndoParams, cancellationToken);
                LogWrite(logger, "maui_invoke_command", document);
                return new JsonObject { ["command"] = "undo" }.ToJsonString(Json);
            case "redo":
                await c.RequestAsync("redo", new RedoParams { DocumentId = document }, ProtocolJsonContext.Default.RedoParams, cancellationToken);
                LogWrite(logger, "maui_invoke_command", document);
                return new JsonObject { ["command"] = "redo" }.ToJsonString(Json);
        }

        if (string.IsNullOrWhiteSpace(element))
        {
            throw new McpException($"Unknown command '{command}'. Commands: undo, redo, or an element's designer action (pass element; an unknown command lists them).");
        }

        string id = await ResolveAsync(document, element, cancellationToken);
        ActionListResult actions = await c.RequestAsync("action/list", new ActionListParams { DocumentId = document, ComponentId = id }, ProtocolJsonContext.Default.ActionListParams, ProtocolJsonContext.Default.ActionListResult, cancellationToken);
        ActionItem[] methods = [.. actions.Items.Where(a => a.Kind == ActionItemKind.Method)];
        ActionItem? action = methods.FirstOrDefault(a => a.Id == command)
            ?? methods.FirstOrDefault(a => string.Equals(a.DisplayName, command, StringComparison.OrdinalIgnoreCase))
            ?? methods.FirstOrDefault(a => string.Equals(Plain(a.DisplayName), Plain(command), StringComparison.OrdinalIgnoreCase));
        if (action is null)
        {
            string available = methods.Length == 0 ? "none" : string.Join(", ", methods.Select(a => $"\"{a.DisplayName}\""));
            throw new McpException($"Unknown command '{command}' for {element}. Commands: undo, redo; this element's actions: {available}.");
        }

        await c.RequestAsync("action/invoke", new ActionInvokeParams { DocumentId = document, ComponentId = id, ActionId = action.Id }, ProtocolJsonContext.Default.ActionInvokeParams, cancellationToken);
        LogWrite(logger, "maui_invoke_command", document);
        return new JsonObject { ["command"] = action.DisplayName, ["element"] = id }.ToJsonString(Json);
    }

    public async Task<string> SaveAsync(int document, CancellationToken cancellationToken)
    {
        LoopbackClient c = await AttachAsync(document, cancellationToken);
        await c.RequestAsync("document/save", new DocumentSaveParams { DocumentId = document }, ProtocolJsonContext.Default.DocumentSaveParams, cancellationToken);
        LogWrite(logger, "maui_save", document);
        return new JsonObject { ["saved"] = Open(document).Path }.ToJsonString(Json);
    }

    // ------------------------------------------------------------ preview (M8)

    /// <summary>
    /// Sets the device the documents are shown on and the platform and idiom their XAML sees (the M5 preview, for every
    /// open document); a device brings its platform and idiom unless they are given. With nothing given, only reads.
    /// </summary>
    public Task<string> SetDeviceAsync(string? device, string? platform, string? idiom, CancellationToken cancellationToken) =>
        SetPreviewAsync(new SetPreviewParams { Device = device, Platform = platform, Idiom = idiom }, "maui_set_device", cancellationToken);

    /// <summary>Sets the app theme (AppThemeBinding) and the MAUI NT theme family the documents are drawn with. With nothing given, only reads.</summary>
    public Task<string> SetThemeAsync(string? appTheme, string? ntTheme, CancellationToken cancellationToken) =>
        SetPreviewAsync(new SetPreviewParams { AppTheme = appTheme, NtTheme = ntTheme }, "maui_set_theme", cancellationToken);

    // The preview is the server's, kept per user: preview/set restarts the surface host and loads every document again
    // (their view state kept), and every designer is told; the result is the settings and the choices.
    private async Task<string> SetPreviewAsync(SetPreviewParams change, string tool, CancellationToken cancellationToken)
    {
        LoopbackClient c = await ConnectAsync(cancellationToken);
        bool changes = change is not { Device: null, Platform: null, Idiom: null, AppTheme: null, NtTheme: null };
        if (changes)
        {
            await c.RequestAsync("preview/set", change, ProtocolJsonContext.Default.SetPreviewParams, cancellationToken);
            LogPreview(logger, tool);
        }

        PreviewOptionsResult options = await c.RequestAsync("preview/options", new PreviewOptionsParams(), ProtocolJsonContext.Default.PreviewOptionsParams, ProtocolJsonContext.Default.PreviewOptionsResult, cancellationToken);
        PreviewSettings settings = options.Settings;
        PreviewDevice shown = options.Devices.FirstOrDefault(d => d.Id == settings.Device) ?? options.Devices[0];
        var devices = new JsonArray();
        foreach (PreviewDevice d in options.Devices)
        {
            var entry = new JsonObject { ["id"] = d.Id, ["name"] = d.DisplayName, ["platform"] = d.Platform, ["idiom"] = d.Idiom };
            if (d.Width is double w && d.Height is double h)
            {
                entry["width"] = w;
                entry["height"] = h;
            }

            devices.Add(entry);
        }

        return new JsonObject
        {
            ["device"] = settings.Device,
            ["screen"] = shown.Width is double width && shown.Height is double height ? new JsonObject { ["width"] = width, ["height"] = height } : "design size",
            ["platform"] = settings.Platform,
            ["idiom"] = settings.Idiom,
            ["appTheme"] = settings.AppTheme,
            ["ntTheme"] = settings.NtTheme,
            ["devices"] = devices,
            ["platforms"] = new JsonArray([.. options.Platforms.Select(v => (JsonNode)v)]),
            ["idioms"] = new JsonArray([.. options.Idioms.Select(v => (JsonNode)v)]),
            ["appThemes"] = new JsonArray([.. options.AppThemes.Select(v => (JsonNode)v)]),
            ["ntThemes"] = new JsonArray([.. options.NtThemes.Select(v => (JsonNode)v)]),
        }.ToJsonString(Json);
    }

    // The endpoint's session, for requests about no document.
    private async Task<LoopbackClient> ConnectAsync(CancellationToken cancellationToken)
    {
        await connectLock.WaitAsync(cancellationToken);
        try
        {
            return await LiveClientAsync(cancellationToken);
        }
        finally
        {
            connectLock.Release();
        }
    }

    // The endpoint's session, connected again when it ended (its socket failed, the session's loop stopped): a dead one
    // made every MCP tool fail until the server restarted. Inside connectLock.
    private async Task<LoopbackClient> LiveClientAsync(CancellationToken cancellationToken)
    {
        if (client is { IsAlive: false } dead)
        {
            client = null;
            attached.Clear();
            await dead.DisposeAsync();
        }

        return client ??= await LoopbackClient.ConnectAsync(runSession, cancellationToken);
    }

    public async ValueTask DisposeAsync()
    {
        if (client is not null)
        {
            await client.DisposeAsync();
        }

        connectLock.Dispose();
    }

    // ------------------------------------------------------------ helpers

    private async Task SetAsync(int document, string element, IReadOnlyList<PropertyValue> values, string tool, CancellationToken cancellationToken)
    {
        LoopbackClient c = await AttachAsync(document, cancellationToken);
        string id = await ResolveAsync(document, element, cancellationToken);
        await c.RequestAsync("property/setMany", new PropertySetManyParams { DocumentId = document, ComponentIds = [id], Values = [.. values] }, ProtocolJsonContext.Default.PropertySetManyParams, cancellationToken);
        LogWrite(logger, tool, document);
    }

    private SurfaceDocument Open(int document) =>
        registry.TryGet(document, out SurfaceDocument d) && registry.Documents().Contains(d)
            ? d
            : throw new McpException($"Document {document} is not open in a designer. maui_list_documents lists the open ones; open the XAML in the IDE's designer first.");

    // The endpoint's session attaches to a document (as a panel client does) before addressing it.
    private async Task<LoopbackClient> AttachAsync(int document, CancellationToken cancellationToken)
    {
        SurfaceDocument d = Open(document);
        if (d.Editor is null)
        {
            throw new McpException($"Document {document} ({d.Path}) is shown but cannot be edited.");
        }

        await connectLock.WaitAsync(cancellationToken);
        try
        {
            LoopbackClient live = await LiveClientAsync(cancellationToken);
            if (!attached.Contains(document))
            {
                await live.RequestAsync("document/attach", new DocumentAttachParams { DocumentId = document }, ProtocolJsonContext.Default.DocumentAttachParams, cancellationToken);
                attached.Add(document);
            }

            return live;
        }
        finally
        {
            connectLock.Release();
        }
    }

    private async Task<(OutlineNode[] Nodes, XamlDocument Source)> OutlineAndSourceAsync(int document, CancellationToken cancellationToken)
    {
        LoopbackClient c = await AttachAsync(document, cancellationToken);
        DocumentOutlineResult outline = await c.RequestAsync("document/outline", new DocumentOutlineParams { DocumentId = document }, ProtocolJsonContext.Default.DocumentOutlineParams, ProtocolJsonContext.Default.DocumentOutlineResult, cancellationToken);
        DocumentTextResult text = await c.RequestAsync("document/text", new DocumentTextParams { DocumentId = document }, ProtocolJsonContext.Default.DocumentTextParams, ProtocolJsonContext.Default.DocumentTextResult, cancellationToken);
        return (outline.Nodes, XamlDocument.Parse(text.Text));
    }

    private async Task<string> ResolveAsync(int document, string element, CancellationToken cancellationToken)
    {
        (OutlineNode[] nodes, _) = await OutlineAndSourceAsync(document, cancellationToken);
        return Node(nodes, element).ComponentId;
    }

    private static OutlineNode Node(OutlineNode[] nodes, string element)
    {
        string e = element.Trim();
        OutlineNode? node = nodes.FirstOrDefault(n => n.ComponentId == e) ?? nodes.FirstOrDefault(n => n.Name == e);
        if (node is not null)
        {
            return node;
        }

        string names = string.Join(", ", nodes.Where(n => n.Name is not null).Select(n => n.Name).Take(30));
        throw new McpException($"No element '{element}'. Name an element by x:Name or by its outline id (e0 is the root); named elements: {(names.Length == 0 ? "none" : names)}. maui_get_outline lists them all.");
    }

    private async Task<ToolboxItem[]> ToolboxAsync(int? document, CancellationToken cancellationToken)
    {
        if (document is int d)
        {
            LoopbackClient c = await AttachAsync(d, cancellationToken);
            return (await c.RequestAsync("toolbox/list", new ToolboxListParams { DocumentId = d }, ProtocolJsonContext.Default.ToolboxListParams, ProtocolJsonContext.Default.ToolboxListResult, cancellationToken)).Items;
        }

        await connectLock.WaitAsync(cancellationToken);
        try
        {
            client ??= await LoopbackClient.ConnectAsync(runSession, cancellationToken);
        }
        finally
        {
            connectLock.Release();
        }

        return (await client.RequestAsync("toolbox/list", new ToolboxListParams(), ProtocolJsonContext.Default.ToolboxListParams, ProtocolJsonContext.Default.ToolboxListResult, cancellationToken)).Items;
    }

    private static ToolboxItem ToolboxItemFor(ToolboxItem[] items, string type)
    {
        string t = type.Trim();
        ToolboxItem[] matches = items.FirstOrDefault(i => i.Id == t) is { } exact
            ? [exact]
            : [.. items.Where(i => string.Equals(i.DisplayName, t, StringComparison.OrdinalIgnoreCase) || string.Equals(i.TypeName, t, StringComparison.Ordinal))];
        return matches.Length switch
        {
            1 => matches[0],
            0 => throw new McpException($"No toolbox item '{type}'. maui_list_toolbox lists them (ids like maui:Button, project:Assembly:Namespace.Type)."),
            _ => throw new McpException($"'{type}' is ambiguous: {string.Join(", ", matches.Select(m => m.Id))}. Pass the id."),
        };
    }

    // Where an element sits in its parent, the way the parent's layout places it.
    private static JsonObject Slot(XamlElement element, OutlineNode parent, int index)
    {
        string? A(string name) => element.Attribute(name)?.Value;
        int Int(string name, int fallback) => int.TryParse(A(name), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : fallback;
        var slot = new JsonObject { ["layout"] = parent.TypeName, ["index"] = index };
        switch (parent.TypeName)
        {
            case "Grid":
                slot["row"] = Int("Grid.Row", 0);
                slot["column"] = Int("Grid.Column", 0);
                slot["rowSpan"] = Int("Grid.RowSpan", 1);
                slot["columnSpan"] = Int("Grid.ColumnSpan", 1);
                break;
            case AbsoluteLayout:
                string?[] bounds = Bounds(A(LayoutBounds));
                string[] names = ["x", "y", "width", "height"];
                for (int i = 0; i < 4; i++)
                {
                    slot[names[i]] = bounds[i] switch
                    {
                        null => null,
                        AutoSize => AutoSize,
                        { } b => double.Parse(b, NumberStyles.Float, CultureInfo.InvariantCulture),
                    };
                }

                if (bounds.Any(b => b is null))
                {
                    slot["bounds"] = A(LayoutBounds);
                }

                if (A(LayoutFlags) is { } flags)
                {
                    slot["flags"] = flags;
                }

                break;
        }

        return slot;
    }

    private static string Describe(OutlineNode n) => n.Name is null ? $"{n.TypeName} {n.ComponentId}" : $"{n.TypeName} '{n.Name}'";

    private static string Plain(string text) => NonLetters().Replace(text, string.Empty);

    [GeneratedRegex("[^A-Za-z0-9]")]
    private static partial Regex NonLetters();

    [LoggerMessage(Level = LogLevel.Information, Message = "MCP {Tool} wrote document {Document}.")]
    private static partial void LogWrite(ILogger logger, string tool, int document);

    [LoggerMessage(Level = LogLevel.Information, Message = "MCP {Tool} changed the preview.")]
    private static partial void LogPreview(ILogger logger, string tool);

    /// <summary>
    /// A placement in the parent's MAUI layout: a Grid cell, an AbsoluteLayout's LayoutBounds (x, y, width, height and
    /// flags), a child position; width and height elsewhere are WidthRequest and HeightRequest.
    /// </summary>
    internal sealed record Placement(List<PropertyValue> Values, int? Index)
    {
        // Single-child hosts: their child fills them and is placed with its options and margin.
        private static readonly HashSet<string> ContentHosts = ["Border", "ContentView", "ScrollView", "Frame", "ContentPage", "RefreshView", "SwipeView"];

        /// <summary>Parses a placement for a child of <paramref name="layout"/>; <paramref name="element"/> is the element moved (null for a new one).</summary>
        public static Placement Parse(JsonElement? json, string layout, bool allowParent, XamlElement? element)
        {
            var values = new List<PropertyValue>();
            int? index = null;
            if (json is not { ValueKind: JsonValueKind.Object } p)
            {
                if (json is { ValueKind: not (JsonValueKind.Null or JsonValueKind.Undefined) })
                {
                    throw new McpException(Help(layout, allowParent));
                }

                return new Placement(values, null);
            }

            bool absolute = layout == AbsoluteLayout;
            string?[] bounds = [null, null, null, null];
            string? flags = null;
            foreach (JsonProperty prop in p.EnumerateObject())
            {
                string key = prop.Name;
                switch (key.ToLowerInvariant())
                {
                    case "parent" when allowParent:
                        break;
                    case "row" or "column" or "rowspan" or "columnspan":
                        Require(layout, "Grid", key);
                        values.Add(new PropertyValue { Name = "Grid." + Upper(key), Text = Integer(prop, key.Contains("span", StringComparison.OrdinalIgnoreCase) ? 1 : 0) });
                        break;
                    case "x" or "y":
                        Require(layout, AbsoluteLayout, key);
                        bounds[key.Equals("x", StringComparison.OrdinalIgnoreCase) ? 0 : 1] = Number(prop);
                        break;
                    case "width" or "height" when absolute:
                        bounds[key.Equals("width", StringComparison.OrdinalIgnoreCase) ? 2 : 3] = SizeText(prop) ?? AutoSize;
                        break;
                    case "width" or "height":
                        values.Add(new PropertyValue { Name = Upper(key) + "Request", Text = SizeText(prop) });
                        break;
                    case "flags":
                        Require(layout, AbsoluteLayout, key);
                        flags = prop.Value.ValueKind == JsonValueKind.String ? prop.Value.GetString() : throw new McpException("flags is AbsoluteLayout.LayoutFlags text: None, All, or XProportional, YProportional, WidthProportional, HeightProportional, PositionProportional, SizeProportional separated by commas.");
                        values.Add(new PropertyValue { Name = LayoutFlags, Text = flags });
                        break;
                    case "index":
                        index = prop.Value.TryGetInt32(out int i) && i >= 0 ? i : throw new McpException("index must be a child position from 0.");
                        break;
                    case "left" or "top" or "right" or "bottom":
                        throw new McpException($"'{key}' is a Canvas (WPF) placement; MAUI has no Canvas. {(absolute ? "In an AbsoluteLayout give x and y (its AbsoluteLayout.LayoutBounds)." : "An AbsoluteLayout places a child by x and y (AbsoluteLayout.LayoutBounds); elsewhere use Margin with HorizontalOptions and VerticalOptions.")} {Help(layout, allowParent)}");
                    case "location" or "point":
                        throw new McpException($"'{key}' is a WinForms concept (pixels). MAUI places a child by its layout: {LayoutHelp(layout)}");
                    case "size" or "bounds" or "clientsize":
                        throw new McpException($"'{key}' is a WinForms concept. In MAUI give width and height ({(absolute ? "the size in AbsoluteLayout.LayoutBounds" : "WidthRequest and HeightRequest")}; \"Auto\" lets the layout size it).");
                    case "anchor":
                        throw new McpException("'anchor' is a WinForms concept. In MAUI set HorizontalOptions, VerticalOptions (Start, Center, End, Fill) and Margin with maui_set_properties; in an AbsoluteLayout, proportional LayoutBounds (flags) keep a child at a relative position.");
                    case "dock":
                        string dock = prop.Value.ValueKind == JsonValueKind.String ? prop.Value.GetString() ?? string.Empty : prop.Value.GetRawText();
                        throw new McpException(dock.Equals("Fill", StringComparison.OrdinalIgnoreCase)
                            ? "Dock=Fill is a WinForms concept. In MAUI a child fills its cell or layout with HorizontalOptions and VerticalOptions Fill (set them with maui_set_properties); a Grid row or column of * takes the rest."
                            : $"Dock '{dock}' is a WinForms (and WPF DockPanel) concept; MAUI has no DockPanel. Put the child in a Grid row or column (Auto for the docked side, * for the rest), or set HorizontalOptions and VerticalOptions (Start, Center, End, Fill).");
                    default:
                        throw new McpException($"Unknown placement '{key}'. {Help(layout, allowParent)}");
                }
            }

            if (bounds.Any(b => b is not null))
            {
                // One AbsoluteLayout.LayoutBounds: the parts not given are the element's current ones (a new element's size is AutoSize).
                string?[] current = Bounds(element?.Attribute(LayoutBounds)?.Value);
                for (int i = 0; i < 4; i++)
                {
                    bounds[i] ??= current[i] ?? throw new McpException($"The element's AbsoluteLayout.LayoutBounds ('{element?.Attribute(LayoutBounds)?.Value}') is not x,y,width,height text: give x, y, width and height, or set it with maui_set_properties.");
                }

                values.Add(new PropertyValue { Name = LayoutBounds, Text = WriteBounds(bounds, flags ?? element?.Attribute(LayoutFlags)?.Value) });
            }

            return new Placement(values, index);
        }

        public static string Help(string layout, bool move) =>
            $"Placement in {A(layout)}: {LayoutHelp(layout)}; also index (child position){(move ? ", parent (another container)" : string.Empty)}{(layout == AbsoluteLayout ? string.Empty : ", width and height (WidthRequest and HeightRequest)")}.";

        /// <summary>The LayoutBounds text of four parts, checked against the proportional parts of <paramref name="flags"/>.</summary>
        public static string WriteBounds(string?[] bounds, string? flags)
        {
            string[] parts = [.. bounds.Select(b => b ?? throw new McpException("The element's AbsoluteLayout.LayoutBounds is not x,y,width,height text: give both width and height, or set it with maui_set_properties."))];
            string f = (flags ?? string.Empty).Replace(" ", string.Empty, StringComparison.Ordinal);
            bool Has(params string[] names) => f.Split(',').Any(n => names.Contains(n, StringComparer.OrdinalIgnoreCase));
            bool[] proportional =
            [
                Has("All", "XProportional", "PositionProportional"), Has("All", "YProportional", "PositionProportional"),
                Has("All", "WidthProportional", "SizeProportional"), Has("All", "HeightProportional", "SizeProportional"),
            ];
            string[] names = ["x", "y", "width", "height"];
            for (int i = 0; i < 4; i++)
            {
                if (proportional[i] && parts[i] != AutoSize && double.Parse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture) is < 0 or > 1)
                {
                    throw new McpException($"{names[i]} is proportional (AbsoluteLayout.LayoutFlags=\"{flags}\"): give a fraction of the layout from 0 to 1, not {parts[i]}.");
                }
            }

            return string.Join(",", parts);
        }

        public static string Format(double value) => value.ToString(CultureInfo.InvariantCulture);

        private static string LayoutHelp(string layout) => layout switch
        {
            "Grid" => "{\"row\": 1, \"column\": 0, \"rowSpan\": 1, \"columnSpan\": 2} (Grid.Row, Grid.Column, Grid.RowSpan, Grid.ColumnSpan)",
            AbsoluteLayout => "{\"x\": 20, \"y\": 40, \"width\": 100, \"height\": \"AutoSize\"}, written as one AbsoluteLayout.LayoutBounds (the parts not given are kept; a part made proportional by AbsoluteLayout.LayoutFlags is a fraction from 0 to 1), and \"flags\": \"PositionProportional\" for AbsoluteLayout.LayoutFlags",
            _ when ContentHosts.Contains(layout) => "it holds a single child (its Content), placed with HorizontalOptions, VerticalOptions and Margin",
            _ => "{\"index\": 0} (the child position; this layout arranges its children in order)",
        };

        private static void Require(string layout, string expected, string key)
        {
            if (layout != expected)
            {
                throw new McpException($"'{key}' places a child of {A(expected)}, but the parent is {A(layout)}. {Help(layout, move: false)}");
            }
        }

        private static string A(string name) => ("AEIOU".Contains(name[0], StringComparison.Ordinal) ? "an " : "a ") + name;

        private static string Upper(string key) => key.ToLowerInvariant() switch
        {
            "rowspan" => "RowSpan",
            "columnspan" => "ColumnSpan",
            _ => char.ToUpperInvariant(key[0]) + key[1..].ToLowerInvariant(),
        };

        private static string Integer(JsonProperty p, int minimum) =>
            p.Value.ValueKind == JsonValueKind.Number && p.Value.TryGetInt32(out int v) && v >= minimum
                ? v.ToString(CultureInfo.InvariantCulture)
                : throw new McpException($"{p.Name} must be a whole number from {minimum}.");

        private static string Number(JsonProperty p) =>
            p.Value.ValueKind == JsonValueKind.Number ? Format(p.Value.GetDouble()) : throw new McpException($"{p.Name} must be a number (device-independent units, or a fraction from 0 to 1 where it is proportional).");
    }
}
