// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Net;
using System.Text.Json;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace MauiNT.Designer.Server.Tests.Mcp;

/// <summary>
/// M8: each MCP tool through the official SDK client against a document open in a designer. Writes are checked
/// against golden XAML, as one undo step each, and reach the open designer as source changes.
/// </summary>
public sealed class McpToolTests : IAsyncLifetime
{
    private McpFixture mcp = null!;

    private int Doc => mcp.DocumentId;

    public async Task InitializeAsync() => mcp = await McpFixture.StartAsync();

    public async Task DisposeAsync() => await mcp.DisposeAsync();

    [Fact]
    public async Task TheToolsHaveTheNamesSharedWithTheWinFormsDesigner()
    {
        IList<McpClientTool> tools = await mcp.Client.ListToolsAsync(cancellationToken: TestServer.Timeout());
        Assert.Equal(
            [
                "maui_add_component", "maui_apply", "maui_check", "maui_delete", "maui_get_context",
                "maui_get_data_context", "maui_get_outline", "maui_get_properties", "maui_get_source", "maui_invoke_command",
                "maui_list_commands", "maui_list_documents", "maui_list_events", "maui_list_resources", "maui_list_toolbox",
                "maui_move", "maui_open_document", "maui_render", "maui_resize", "maui_save",
                "maui_set_event", "maui_set_preview", "maui_set_properties", "maui_set_selection", "maui_write_source",
            ],
            tools.Select(t => t.Name).Order(StringComparer.Ordinal));
        Assert.All(tools, t => Assert.False(string.IsNullOrWhiteSpace(t.Description)));

        // The descriptions speak MAUI, not WPF.
        string all = string.Join("\n", tools.Select(t => t.Description + "\n" + t.JsonSchema.GetRawText()));
        foreach (string wpf in new[] { "WPF", "wpf:", "Canvas", "DockPanel", "HorizontalAlignment", "\"Content\"" })
        {
            Assert.DoesNotContain(wpf, all, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task ListDocumentsShowsTheOpenOnes()
    {
        JsonElement d = (await mcp.Call("maui_list_documents", new { })).GetProperty("documents").EnumerateArray().Single();
        Assert.Equal(Doc, d.GetProperty("document").GetInt32());
        Assert.Equal(mcp.File, d.GetProperty("path").GetString());
        Assert.Equal("ContentView", d.GetProperty("rootType").GetString());
        Assert.True(d.GetProperty("editable").GetBoolean());
        Assert.False(d.GetProperty("unsaved").GetBoolean());

        // Only open documents: anything else is refused.
        Assert.Contains("is not open in a designer", await mcp.Error("maui_get_source", new { document = 99 }), StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheOutlineGivesEachElementsLayoutSlot()
    {
        JsonElement[] elements = [.. (await mcp.Call("maui_get_outline", new { document = Doc })).GetProperty("elements").EnumerateArray()];
        JsonElement E(string name) => elements.Single(e => e.TryGetProperty("name", out JsonElement n) && n.GetString() == name);

        Assert.Equal("e0", elements[0].GetProperty("id").GetString());
        Assert.False(elements[0].TryGetProperty("slot", out _));
        Assert.Equal(("400", "300"), (elements[0].GetProperty("layout").GetProperty("WidthRequest").GetString(), elements[0].GetProperty("layout").GetProperty("HeightRequest").GetString()));
        JsonElement grid = E("layout").GetProperty("grid");
        Assert.Equal(2, grid.EnumerateObject().Count());
        Assert.Equal(2, grid.GetProperty("rows").GetInt32());
        Assert.Equal(2, grid.GetProperty("columns").GetInt32());

        JsonElement title = E("title").GetProperty("slot");
        Assert.Equal(("Grid", 0, 0, 1, 2), (title.GetProperty("layout").GetString(), title.GetProperty("row").GetInt32(), title.GetProperty("column").GetInt32(), title.GetProperty("rowSpan").GetInt32(), title.GetProperty("columnSpan").GetInt32()));

        // AbsoluteLayout: x, y, width and height from LayoutBounds, AutoSize and the flags as written.
        JsonElement badge = E("badge");
        JsonElement slot = badge.GetProperty("slot");
        Assert.Equal(("AbsoluteLayout", 10d, 10d, 40d, 20d), (slot.GetProperty("layout").GetString(), slot.GetProperty("x").GetDouble(), slot.GetProperty("y").GetDouble(), slot.GetProperty("width").GetDouble(), slot.GetProperty("height").GetDouble()));
        Assert.False(slot.TryGetProperty("flags", out _));
        Assert.Equal(40, badge.GetProperty("bounds").GetProperty("width").GetDouble());
        JsonElement bar = E("bar").GetProperty("slot");
        Assert.Equal((0.5, 1d, 0.8, "AutoSize", "PositionProportional,WidthProportional"), (bar.GetProperty("x").GetDouble(), bar.GetProperty("y").GetDouble(), bar.GetProperty("width").GetDouble(), bar.GetProperty("height").GetString(), bar.GetProperty("flags").GetString()));
        Assert.Equal(1, bar.GetProperty("index").GetInt32());
        Assert.Equal("4", E("bar").GetProperty("layout").GetProperty("HeightRequest").GetString());

        Assert.Equal("End", E("stack").GetProperty("layout").GetProperty("HorizontalOptions").GetString());
        Assert.Equal(("HorizontalStackLayout", 0), (E("ok").GetProperty("slot").GetProperty("layout").GetString(), E("ok").GetProperty("slot").GetProperty("index").GetInt32()));
        Assert.Equal("stack", elements.Single(e => e.GetProperty("id").GetString() == E("ok").GetProperty("parent").GetString()).GetProperty("name").GetString());
    }

    [Fact]
    public async Task PropertiesIncludeAttachedOnesAndFilter()
    {
        JsonElement ok = await mcp.Call("maui_get_properties", new { document = Doc, element = "ok", filter = "Text" });
        JsonElement text = ok.GetProperty("properties").EnumerateArray().Single(p => p.GetProperty("name").GetString() == "Text");
        Assert.Equal(("OK", "local", true), (text.GetProperty("value").GetString(), text.GetProperty("source").GetString(), text.GetProperty("bindable").GetBoolean()));

        JsonElement title = await mcp.Call("maui_get_properties", new { document = Doc, element = "title", filter = "Grid." });
        Assert.Contains(title.GetProperty("properties").EnumerateArray(), p => p.GetProperty("name").GetString() == "Grid.ColumnSpan" && p.GetProperty("value").GetString() == "2");

        string missing = await mcp.Error("maui_get_properties", new { document = Doc, element = "nothing" });
        Assert.Contains("No element 'nothing'", missing, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RenderReturnsAPngOfTheDocument()
    {
        foreach ((double zoom, int width, int height) in new[] { (1d, 400, 300), (2d, 800, 600) })
        {
            CallToolResult result = await mcp.CallRaw("maui_render", new { document = Doc, zoom });
            Assert.NotEqual(true, result.IsError);
            ImageContentBlock image = result.Content.OfType<ImageContentBlock>().Single();
            Assert.Equal("image/png", image.MimeType);
            byte[] png = image.DecodedData.ToArray();
            Assert.Equal(new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G' }, png[..4]);
            Assert.Equal(width, System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16)));
            Assert.Equal(height, System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(20)));
        }
    }

    // The M5 preview from MCP: set_preview (once set_device and set_theme) changes the server's settings (the surface host loads every
    // document again), refuse unknown values with the choices, and an open designer is told.
    [Fact]
    public async Task SetPreviewDrivesThePreview()
    {
        await using McpFixture page = await McpFixture.StartAsync("""
            <ContentPage xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                         xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml">
                <Label x:Name="platform" Text="{OnPlatform Default=Other, Android=Droid}"/>
            </ContentPage>
            """);
        JsonElement read = await page.Call("maui_set_preview", new { });
        Assert.Equal("desktop", read.GetProperty("device").GetString());
        Assert.Equal("Default", read.GetProperty("platform").GetString());
        Assert.Contains(read.GetProperty("devices").EnumerateArray(), d => d.GetProperty("id").GetString() == "phone-android");
        Assert.Equal(["System", "Light", "Dark"], read.GetProperty("appThemes").EnumerateArray().Select(t => t.GetString()));

        // A device brings its platform and idiom; the page fills its screen.
        JsonElement phone = await page.Call("maui_set_preview", new { device = "phone-android" });
        Assert.Equal(("phone-android", "Android", "Phone"), (phone.GetProperty("device").GetString(), phone.GetProperty("platform").GetString(), phone.GetProperty("idiom").GetString()));
        Assert.Equal(412, phone.GetProperty("screen").GetProperty("width").GetDouble());
        Assert.Equal((412, 915), await RenderedSizeAsync(page));
        JsonElement told = await page.Designer.WaitFor("preview/changed", p => p.GetProperty("settings").GetProperty("device").GetString() == "phone-android");
        Assert.Equal("Android", told.GetProperty("settings").GetProperty("platform").GetString());

        // Platform and idiom alone, the device kept.
        JsonElement tablet = await page.Call("maui_set_preview", new { platform = "iOS", idiom = "Tablet" });
        Assert.Equal(("phone-android", "iOS", "Tablet"), (tablet.GetProperty("device").GetString(), tablet.GetProperty("platform").GetString(), tablet.GetProperty("idiom").GetString()));

        JsonElement dark = await page.Call("maui_set_preview", new { appTheme = "Dark", ntTheme = "Material" });
        Assert.Equal(("Dark", "Material"), (dark.GetProperty("appTheme").GetString(), dark.GetProperty("ntTheme").GetString()));
        Assert.Equal("phone-android", dark.GetProperty("device").GetString());
        Assert.Equal((412, 915), await RenderedSizeAsync(page));

        // Unknown values are refused with the choices, and nothing changes.
        Assert.Contains("is not a device (desktop, phone-android", await page.Error("maui_set_preview", new { device = "watch" }), StringComparison.Ordinal);
        Assert.Contains("Aero2", await page.Error("maui_set_preview", new { ntTheme = "Metro" }), StringComparison.Ordinal);
        JsonElement kept = await page.Call("maui_set_preview", new { });
        Assert.Equal(("Dark", "Material", "iOS"), (kept.GetProperty("appTheme").GetString(), kept.GetProperty("ntTheme").GetString(), kept.GetProperty("platform").GetString()));

        // Back to the design size.
        await page.Call("maui_set_preview", new { device = "desktop" });
        (int width, int height) = await RenderedSizeAsync(page);
        Assert.NotEqual((412, 915), (width, height));
    }

    private static async Task<(int Width, int Height)> RenderedSizeAsync(McpFixture fixture)
    {
        CallToolResult result = await fixture.CallRaw("maui_render", new { document = fixture.DocumentId, zoom = 1 });
        Assert.NotEqual(true, result.IsError);
        byte[] png = result.Content.OfType<ImageContentBlock>().Single().DecodedData.ToArray();
        return (System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16)), System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(20)));
    }

    [Fact]
    public async Task RenderWorksWhileTheDesignerStreamsCompressedFrames()
    {
        // The open designer's view streams LZ4 frames from the same surface host; the agent's render asks for raw
        // pixels and must get them (the host once kept the first request's compression for every later frame).
        await mcp.Designer.Request("viewport/set", $$$"""{"documentId":{{{Doc}}},"zoom":1,"dpr":1,"scrollX":0,"scrollY":0,"width":1200,"height":800}""");
        await mcp.Designer.WaitForFrame();
        foreach ((double zoom, int width) in new[] { (1d, 400), (0.5d, 200) })
        {
            CallToolResult result = await mcp.CallRaw("maui_render", new { document = Doc, zoom });
            Assert.NotEqual(true, result.IsError);
            byte[] png = result.Content.OfType<ImageContentBlock>().Single().DecodedData.ToArray();
            Assert.Equal(width, System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16)));
        }
    }

    [Fact]
    public async Task TheSourceAndTheToolboxCanBeRead()
    {
        CallToolResult source = await mcp.CallRaw("maui_get_source", new { document = Doc });
        Assert.Equal(McpFixture.View.ReplaceLineEndings("\n"), McpFixture.Text(source));
        JsonElement[] items = [.. (await mcp.Call("maui_list_toolbox", new { document = Doc })).GetProperty("items").EnumerateArray()];
        Assert.Contains(items, i => i.GetProperty("id").GetString() == "maui:Button" && i.GetProperty("type").GetString() == "Microsoft.Maui.Controls.Button");
    }

    [Fact]
    public async Task AddPlacesByLayoutSlotOneUndoStepEach()
    {
        string Element(JsonElement r) => r.GetProperty("element").GetString()!;
        Assert.Equal("Button", (await mcp.Call("maui_add_component", new { document = Doc, type = "Button", parent = "layout", placement = new { row = 0, column = 1 } })).GetProperty("type").GetString());

        // AbsoluteLayout: one LayoutBounds; a size not given is AutoSize.
        await mcp.Call("maui_add_component", new { document = Doc, type = "maui:Ellipse", parent = "board", placement = new { x = 60, y = 30, width = 20, height = 20 } });
        await mcp.Call("maui_add_component", new { document = Doc, type = "Entry", parent = "board", placement = new { x = 10, y = 50 } });

        // Elsewhere: width and height are WidthRequest and HeightRequest.
        await mcp.Call("maui_add_component", new { document = Doc, type = "Label", parent = "panel", placement = new { width = 100 } });
        string first = Element(await mcp.Call("maui_add_component", new { document = Doc, type = "CheckBox", parent = "stack", placement = new { index = 0 } }));
        Assert.Matches("^e\\d+$", first);
        await mcp.CheckGolden("add.xaml");

        // Refused: a placement of another layout, WinForms and WPF concepts, an unknown type.
        Assert.Contains("places a child of an AbsoluteLayout, but the parent is a Grid", await mcp.Error("maui_add_component", new { document = Doc, type = "Button", parent = "layout", placement = new { x = 5 } }), StringComparison.Ordinal);
        Assert.Contains("places a child of a Grid, but the parent is an AbsoluteLayout", await mcp.Error("maui_add_component", new { document = Doc, type = "Button", parent = "board", placement = new { row = 1 } }), StringComparison.Ordinal);
        Assert.Contains("WinForms concept", await mcp.Error("maui_add_component", new { document = Doc, type = "Button", parent = "board", placement = new { location = "10,10" } }), StringComparison.Ordinal);
        Assert.Contains("MAUI has no Canvas", await mcp.Error("maui_add_component", new { document = Doc, type = "Button", parent = "board", placement = new { left = 10 } }), StringComparison.Ordinal);
        Assert.Contains("No toolbox item 'Gizmo'", await mcp.Error("maui_add_component", new { document = Doc, type = "Gizmo", parent = "layout" }), StringComparison.Ordinal);
        Assert.Contains("cannot take a child", await mcp.Error("maui_add_component", new { document = Doc, type = "Button", parent = "ok" }), StringComparison.Ordinal);

        for (int i = 0; i < 5; i++)
        {
            await mcp.Call("maui_invoke_command", new { document = Doc, command = "undo" });
        }

        Assert.Equal(McpFixture.View.ReplaceLineEndings("\n"), await mcp.Source());
    }

    [Fact]
    public async Task SetPropertiesWritesSeveralInOneStepAndRefusesBadValues()
    {
        await mcp.Call("maui_set_properties", new { document = Doc, element = "ok", values = new Dictionary<string, object?> { ["Text"] = "{Binding SaveText}", ["IsEnabled"] = false, ["Margin"] = "4", ["WidthRequest"] = 80 } });
        await mcp.Call("maui_set_properties", new { document = Doc, element = "title", values = new Dictionary<string, object?> { ["Grid.ColumnSpan"] = null, ["Grid.Column"] = "1" } });
        await mcp.CheckGolden("set.xaml");

        Assert.Contains("'wide' is not a valid Double for WidthRequest", await mcp.Error("maui_set_properties", new { document = Doc, element = "ok", values = new { WidthRequest = "wide" } }), StringComparison.Ordinal);
        Assert.Contains("Colour", await mcp.Error("maui_set_properties", new { document = Doc, element = "ok", values = new { Colour = "Red" } }), StringComparison.Ordinal);

        // A refused value writes nothing, not even the good ones before it.
        await mcp.Error("maui_set_properties", new { document = Doc, element = "ok", values = new Dictionary<string, object?> { ["Text"] = "Changed", ["WidthRequest"] = "wide" } });
        await mcp.CheckGolden("set.xaml");

        await mcp.Call("maui_invoke_command", new { document = Doc, command = "undo" });
        await mcp.Call("maui_invoke_command", new { document = Doc, command = "undo" });
        Assert.Equal(McpFixture.View.ReplaceLineEndings("\n"), await mcp.Source());
    }

    [Fact]
    public async Task MoveMapsToTheLayoutAndRefusesWinFormsConcepts()
    {
        await mcp.Call("maui_move", new { document = Doc, element = "title", to = new { row = 1, column = 1 } });

        // AbsoluteLayout: the LayoutBounds parts not given are kept; proportional parts are fractions.
        await mcp.Call("maui_move", new { document = Doc, element = "badge", to = new { x = 30, y = 5 } });
        await mcp.Call("maui_move", new { document = Doc, element = "bar", to = new { x = 0, width = 1 } });
        await mcp.Call("maui_move", new { document = Doc, element = "ok", to = new { parent = "panel", index = 0 } });
        await mcp.Call("maui_move", new { document = Doc, element = "stack", to = new { parent = "board", x = 100, y = 40 } });
        await mcp.CheckGolden("move.xaml");

        Assert.Contains("WinForms concept", await mcp.Error("maui_move", new { document = Doc, element = "badge", to = new { location = new { x = 1, y = 2 } } }), StringComparison.Ordinal);
        Assert.Contains("HorizontalOptions and VerticalOptions Fill", await mcp.Error("maui_move", new { document = Doc, element = "ok", to = new { dock = "Fill" } }), StringComparison.Ordinal);
        Assert.Contains("MAUI has no DockPanel", await mcp.Error("maui_move", new { document = Doc, element = "ok", to = new { dock = "Top" } }), StringComparison.Ordinal);
        Assert.Contains("HorizontalOptions, VerticalOptions", await mcp.Error("maui_move", new { document = Doc, element = "badge", to = new { anchor = "Top, Left" } }), StringComparison.Ordinal);
        Assert.Contains("from 0 to 1", await mcp.Error("maui_move", new { document = Doc, element = "bar", to = new { x = 20 } }), StringComparison.Ordinal);
        Assert.Contains("places a child of an AbsoluteLayout, but the parent is a Grid", await mcp.Error("maui_move", new { document = Doc, element = "title", to = new { x = 20 } }), StringComparison.Ordinal);
        Assert.Contains("root element cannot be moved", await mcp.Error("maui_move", new { document = Doc, element = "e0", to = new { index = 0 } }), StringComparison.Ordinal);
        await mcp.CheckGolden("move.xaml");
    }

    [Fact]
    public async Task ResizeWritesLayoutBoundsOrSizeRequests()
    {
        // In an AbsoluteLayout the size in LayoutBounds ("Auto" is AutoSize), elsewhere WidthRequest and HeightRequest.
        await mcp.Call("maui_resize", new { document = Doc, element = "badge", size = new { width = 80, height = "Auto" } });
        await mcp.Call("maui_resize", new { document = Doc, element = "ok", size = new { width = 120, height = 40 } });
        await mcp.Call("maui_resize", new { document = Doc, element = "bar", size = new { width = 0.5 } });
        await mcp.Call("maui_resize", new { document = Doc, element = "bar", size = new { height = "Auto" } });
        await mcp.Call("maui_resize", new { document = Doc, element = "ok", size = new { height = "Auto" } });
        await mcp.CheckGolden("resize.xaml");

        Assert.Contains("WinForms concept", await mcp.Error("maui_resize", new { document = Doc, element = "badge", size = new { size = "10,10" } }), StringComparison.Ordinal);
        Assert.Contains("from 0 to 1", await mcp.Error("maui_resize", new { document = Doc, element = "bar", size = new { width = 300 } }), StringComparison.Ordinal);
    }

    [Fact]
    public async Task DeleteRemovesElementsInOneStep()
    {
        await mcp.Call("maui_delete", new { document = Doc, elements = new[] { "badge", "ok" } });
        await mcp.CheckGolden("delete.xaml");
        Assert.Contains("root element cannot be deleted", await mcp.Error("maui_delete", new { document = Doc, elements = new[] { "e0" } }), StringComparison.Ordinal);
        await mcp.Call("maui_invoke_command", new { document = Doc, command = "undo" });
        Assert.Equal(McpFixture.View.ReplaceLineEndings("\n"), await mcp.Source());
    }

    [Fact]
    public async Task SetEventWiresTheHandlerAndWritesTheStub()
    {
        JsonElement result = await mcp.Call("maui_set_event", new { document = Doc, element = "ok", @event = "Clicked", handler = (string?)null });
        Assert.Equal("ok_Clicked", result.GetProperty("handler").GetString());
        Assert.Contains("<Button x:Name=\"ok\" Text=\"OK\" Clicked=\"ok_Clicked\"/>", await mcp.Source(), StringComparison.Ordinal);
        Assert.Contains("private void ok_Clicked(object sender, System.EventArgs e)", await File.ReadAllTextAsync(mcp.File + ".cs"), StringComparison.Ordinal);
        Assert.Contains("has no event 'Clack'", await mcp.Error("maui_set_event", new { document = Doc, element = "ok", @event = "Clack", handler = (string?)null }), StringComparison.Ordinal);
    }

    [Fact]
    public async Task CommandsAreUndoRedoAndTheElementsDesignerActions()
    {
        await mcp.Call("maui_invoke_command", new { document = Doc, command = "Add row", elements = new[] { "layout" } });
        // The Grid designer's own "Add row".
        Assert.Equal(3, System.Text.RegularExpressions.Regex.Count(await mcp.Source(), "<RowDefinition"));
        await mcp.Call("maui_invoke_command", new { document = Doc, command = "undo" });
        Assert.Equal(McpFixture.View.ReplaceLineEndings("\n"), await mcp.Source());
        await mcp.Call("maui_invoke_command", new { document = Doc, command = "redo" });
        Assert.NotEqual(McpFixture.View.ReplaceLineEndings("\n"), await mcp.Source());

        string error = await mcp.Error("maui_invoke_command", new { document = Doc, command = "Explode", elements = new[] { "layout" } });
        Assert.Contains("\"Add row\"", error, StringComparison.Ordinal);
        Assert.Contains("Unknown command 'Explode'", await mcp.Error("maui_invoke_command", new { document = Doc, command = "Explode" }), StringComparison.Ordinal);
    }

    [Fact]
    public async Task NothingIsSavedWithoutSave()
    {
        await mcp.Call("maui_set_properties", new { document = Doc, element = "ok", values = new { Text = "Save" } });
        Assert.Equal(McpFixture.View.ReplaceLineEndings("\n"), await File.ReadAllTextAsync(mcp.File));
        Assert.True((await mcp.Call("maui_list_documents", new { })).GetProperty("documents")[0].GetProperty("unsaved").GetBoolean());
        await mcp.Call("maui_save", new { document = Doc });
        Assert.Contains("<Button x:Name=\"ok\" Text=\"Save\"/>", await File.ReadAllTextAsync(mcp.File), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnOpenDesignerSeesEachWriteAtOnce()
    {
        await mcp.Call("maui_set_properties", new { document = Doc, element = "ok", values = new { Text = "Live" } });
        JsonElement changed = await mcp.Designer.WaitFor("document/sourceChanged", p => p.GetProperty("documentId").GetInt32() == Doc);
        Assert.Contains("Live", changed.GetProperty("edits").GetRawText(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheEndpointNeedsTheTokenAndIsOffByDefault()
    {
        using var http = new HttpClient();
        var body = new StringContent("""{"jsonrpc":"2.0","id":1,"method":"tools/list"}""", System.Text.Encoding.UTF8, "application/json");
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.PostAsync($"http://127.0.0.1:{mcp.Server.Port}/mcp", body)).StatusCode);
        using var wrong = new HttpRequestMessage(HttpMethod.Post, $"http://127.0.0.1:{mcp.Server.Port}/mcp") { Content = body };
        wrong.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", "not-the-token-0123456789");
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.SendAsync(wrong)).StatusCode);

        await using TestServer plain = await TestServer.StartAsync();
        using var request = new HttpRequestMessage(HttpMethod.Post, $"http://127.0.0.1:{plain.Port}/mcp") { Content = body };
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", TestServer.Token);
        Assert.Equal(HttpStatusCode.NotFound, (await http.SendAsync(request)).StatusCode);
    }

    [Fact]
    public async Task TheContextGivesTheActiveDocumentAndItsSelection()
    {
        await mcp.Call("maui_set_selection", new { elements = new[] { "ok", "title" } });
        JsonElement context = await mcp.Call("maui_get_context", new { });
        Assert.Equal("maui", context.GetProperty("designer").GetString());
        Assert.Equal(Doc, context.GetProperty("document").GetProperty("document").GetInt32());
        Assert.True(context.GetProperty("document").TryGetProperty("activeAt", out _));
        JsonElement[] selection = [.. context.GetProperty("selection").EnumerateArray()];
        Assert.Equal(["ok", "title"], selection.Select(e => e.GetProperty("name").GetString()));
        Assert.True(selection[0].GetProperty("primary").GetBoolean());
        Assert.False(string.IsNullOrEmpty(selection[0].GetProperty("type").GetString()));

        // The instructions tell the agent to use the tools and the context.
        Assert.Contains("maui_get_context", mcp.Client.ServerInstructions, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WithoutADocument_TheToolsFollowTheDocumentTheUserWorksIn()
    {
        string second = Path.Combine(mcp.Dir, "Second.xaml");
        await File.WriteAllTextAsync(second, "<ContentView xmlns='http://schemas.microsoft.com/dotnet/2021/maui' xmlns:x='http://schemas.microsoft.com/winfx/2009/xaml'><Grid/></ContentView>");
        int secondId = (await mcp.Designer.Request("document/open", $$$"""{"path":{{{JsonSerializer.Serialize(second)}}}}""")).GetProperty("documentId").GetInt32();

        // The document opened last is the one the user works in.
        JsonElement context = await mcp.Call("maui_get_context", new { });
        Assert.Equal(secondId, context.GetProperty("document").GetProperty("document").GetInt32());
        JsonElement set = await mcp.Call("maui_set_properties", new { element = "e0", values = new { AutomationId = "second" } });
        Assert.Equal(secondId, set.GetProperty("at").GetProperty("document").GetInt32());

        // The user clicks back into the first document: the next call goes there, and says so.
        await Task.Delay(20);
        await mcp.Designer.Request("selection/set", $$$"""{"documentId":{{{Doc}}},"componentIds":["e0"]}""");
        set = await mcp.Call("maui_set_properties", new { element = "ok", values = new { AutomationId = "first" } });
        Assert.Equal(Doc, set.GetProperty("at").GetProperty("document").GetInt32());
        Assert.Equal(mcp.File, set.GetProperty("at").GetProperty("path").GetString());
        Assert.Contains("AutomationId=\"first\"", await mcp.Source(), StringComparison.Ordinal);

        // The agent's own calls do not move it; a document named still wins.
        await mcp.Call("maui_get_outline", new { document = secondId });
        Assert.Equal(Doc, (await mcp.Call("maui_get_context", new { })).GetProperty("document").GetProperty("document").GetInt32());
    }

    [Fact]
    public async Task SetPropertiesIsOneStep_ReturnsTheValuesShown_AndWritesNothingOnAnError()
    {
        string before = await mcp.Source();
        Assert.Contains("NoSuchProperty", await mcp.Error("maui_set_properties", new { element = "ok", values = new Dictionary<string, object> { ["Text"] = "Changed", ["NoSuchProperty"] = "1" } }), StringComparison.Ordinal);
        Assert.Equal(before, await mcp.Source());

        JsonElement set = await mcp.Call("maui_set_properties", new { element = "ok", values = new Dictionary<string, object> { ["Text"] = "Changed", ["AutomationId"] = "t" } });
        Assert.Equal("Changed", set.GetProperty("values").GetProperty("Text").GetString());
        await mcp.Call("maui_invoke_command", new { command = "undo" });
        Assert.Equal(before, await mcp.Source());
    }

    [Fact]
    public async Task CommandsAndEventsAreListed_AndLayoutCommandsRun()
    {
        JsonElement commands = await mcp.Call("maui_list_commands", new { element = "e0" });
        Assert.Contains(commands.GetProperty("commands").EnumerateArray(), c => c.GetProperty("id").GetString() == "align:left");
        Assert.Contains(commands.GetProperty("commands").EnumerateArray(), c => c.GetProperty("id").GetString() == "undo");

        JsonElement events = await mcp.Call("maui_list_events", new { element = "ok" });
        Assert.NotEmpty(events.GetProperty("events").EnumerateArray());

        await mcp.Call("maui_invoke_command", new { command = "order:front", elements = new[] { "title" } });
        Assert.NotEqual(McpFixture.View.ReplaceLineEndings("\n"), await mcp.Source());
        await mcp.Call("maui_invoke_command", new { command = "undo" });
    }
}
