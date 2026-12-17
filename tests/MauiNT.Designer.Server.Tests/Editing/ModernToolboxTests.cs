// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Text.Json;

namespace MauiNT.Designer.Server.Tests.Editing;

/// <summary>
/// M5: MAUI NT's modern controls (MauiNt.Modern) in the toolbox, read from its assembly like MAUI's own. They are in
/// MAUI's default XAML namespace, so a drop writes them without a prefix, with their defaults, and the surface host loads
/// them like MAUI's own controls.
/// </summary>
public sealed class ModernToolboxTests : IAsyncLifetime
{
    private const string View = """
        <AbsoluteLayout xmlns="http://schemas.microsoft.com/dotnet/2021/maui" WidthRequest="600" HeightRequest="400"/>
        """;

    private readonly string dir = Directory.CreateTempSubdirectory("designer-modern-").FullName;
    private string file = null!;
    private TestServer server = null!;
    private Peer designer = null!;
    private int documentId;

    public async Task InitializeAsync()
    {
        file = Path.Combine(dir, "View.xaml");
        await File.WriteAllTextAsync(file, View);
        server = await TestServer.StartAsync();
        designer = await Peer.ConnectAsync(server);
        documentId = (await designer.Request("document/open", $$$"""{"path":{{{JsonSerializer.Serialize(file)}}}}""")).GetProperty("documentId").GetInt32();
    }

    public async Task DisposeAsync()
    {
        designer.Dispose();
        await server.DisposeAsync();
        Directory.Delete(dir, recursive: true);
    }

    [Fact]
    public async Task TheToolboxListsMauisAndMauiNtsControlsFromTheirAssemblies()
    {
        JsonElement[] items = [.. (await designer.Request("toolbox/list", $$$"""{"documentId":{{{documentId}}}}""")).GetProperty("items").EnumerateArray()];

        // MAUI NT's modern controls are under their [Category("Modern")], all of them (a Kanban board too), not their parts.
        JsonElement[] modern = [.. items.Where(i => i.GetProperty("category").GetString() == "Modern")];
        Assert.Contains(modern, i => i.GetProperty("id").GetString() == "maui:KpiPanel");
        Assert.Contains(modern, i => i.GetProperty("id").GetString() == "maui:KanbanBoard");
        Assert.DoesNotContain(items, i => i.GetProperty("id").GetString() == "maui:SuggestionList");
        Assert.All(modern, i => Assert.Equal("MauiNt.Modern", i.GetProperty("assemblyName").GetString()));
        Assert.Equal("MauiNt.Modern.ChartView", modern.Single(i => i.GetProperty("displayName").GetString() == "ChartView").GetProperty("typeName").GetString());

        // MAUI's controls by what they are, described by MAUI's XML documentation.
        string Category(string id) => items.Single(i => i.GetProperty("id").GetString() == id).GetProperty("category").GetString()!;
        Assert.Equal<string[]>(["Common", "Layouts", "Layouts", "Items", "Shapes"], [Category("maui:Button"), Category("maui:Grid"), Category("maui:Border"), Category("maui:CollectionView"), Category("maui:Ellipse")]);
        JsonElement button = items.Single(i => i.GetProperty("id").GetString() == "maui:Button");
        Assert.Equal(("Microsoft.Maui.Controls.Button", "Microsoft.Maui.Controls"), (button.GetProperty("typeName").GetString(), button.GetProperty("assemblyName").GetString()));
        Assert.Contains("button", button.GetProperty("description").GetString(), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(items, i => i.GetProperty("id").GetString() is "maui:View" or "maui:ContentPage" or "maui:Map");

        // Choose Items offers the same controls, all of them in the toolbox.
        JsonElement[] choices = [.. (await designer.Request("toolbox/choose", $$$"""{"documentId":{{{documentId}}}}""")).GetProperty("controls").EnumerateArray()];
        Assert.Contains(choices, c => c.GetProperty("id").GetString() == "maui:KanbanBoard" && c.GetProperty("assemblyName").GetString() == "MauiNt.Modern" && c.GetProperty("chosen").GetBoolean());
    }

    [Fact]
    public async Task ADroppedModernControlIsWrittenWithItsDefaultsAndShows()
    {
        // A control with a size of its own keeps it: positioned only (AbsoluteLayout: AutoSize).
        await designer.Request("component/add", $$$"""{"documentId":{{{documentId}}},"toolboxItemId":"maui:KpiPanel","parentId":"e0","bounds":{"x":20,"y":30,"width":0,"height":0}}""");
        string text = (await designer.Request("document/text", $$$"""{"documentId":{{{documentId}}}}""")).GetProperty("text").GetString()!;
        Assert.True(text.Contains("<KpiPanel Title=\"Revenue\" Value=\"$12,400\" Trend=\"0.08\" AbsoluteLayout.LayoutBounds=\"20,30,AutoSize,AutoSize\"/>", StringComparison.Ordinal), text);

        JsonElement node = (await designer.Request("document/outline", $$$"""{"documentId":{{{documentId}}}}""")).GetProperty("nodes").EnumerateArray().Single(n => n.GetProperty("componentId").GetString() == "e1");
        Assert.Equal("KpiPanel", node.GetProperty("typeName").GetString());
        Assert.True(node.GetProperty("bounds").GetProperty("width").GetDouble() > 0);
        Assert.Empty(server.Server.Documents.TryGet(documentId, out MauiNT.Designer.Server.Documents.SurfaceDocument document) ? document.Host.Diagnostics : []);
    }

    [Fact]
    public async Task ALayoutDroppedWithoutASizeGetsTheDefaultOfItsKind()
    {
        // A layout has no size of its own.
        await designer.Request("component/add", $$$"""{"documentId":{{{documentId}}},"toolboxItemId":"maui:Grid","parentId":"e0","bounds":{"x":20,"y":30,"width":0,"height":0}}""");
        string text = (await designer.Request("document/text", $$$"""{"documentId":{{{documentId}}}}""")).GetProperty("text").GetString()!;
        Assert.Contains("AbsoluteLayout.LayoutBounds=\"20,30,200,200\"", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AModernControlWithNoNaturalSizeIsDroppedWithABox()
    {
        // A chip group without chips is 0×0 at its natural size: a drop gives it a box, so it can be seen and selected.
        await designer.Request("component/add", $$$"""{"documentId":{{{documentId}}},"toolboxItemId":"maui:ChipGroup","parentId":"e0","bounds":{"x":20,"y":30,"width":0,"height":0}}""");
        string text = (await designer.Request("document/text", $$$"""{"documentId":{{{documentId}}}}""")).GetProperty("text").GetString()!;
        Assert.Contains("AbsoluteLayout.LayoutBounds=\"20,30,240,40\"", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AControlDroppedInAGridCellKeepsItsNaturalSize()
    {
        string grid = Path.Combine(dir, "Grid.xaml");
        await File.WriteAllTextAsync(grid, """
            <Grid xmlns="http://schemas.microsoft.com/dotnet/2021/maui" WidthRequest="200" HeightRequest="150" ColumnDefinitions="100,100"/>
            """);
        int gridId = (await designer.Request("document/open", $$$"""{"path":{{{JsonSerializer.Serialize(grid)}}}}""")).GetProperty("documentId").GetInt32();
        await designer.Request("component/add", $$$"""{"documentId":{{{gridId}}},"toolboxItemId":"maui:DatePicker","parentId":"e0","bounds":{"x":150,"y":40,"width":0,"height":0}}""");
        string text = (await designer.Request("document/text", $$$"""{"documentId":{{{gridId}}}}""")).GetProperty("text").GetString()!;
        Assert.Contains("<DatePicker Grid.Column=\"1\" Margin=\"50,40,0,0\" HorizontalOptions=\"Start\" VerticalOptions=\"Start\"/>", text, StringComparison.Ordinal);
    }
}
