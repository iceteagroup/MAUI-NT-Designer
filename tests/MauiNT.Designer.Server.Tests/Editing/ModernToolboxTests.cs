// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Text.Json;

namespace MauiNT.Designer.Server.Tests.Editing;

/// <summary>
/// M5: MAUI NT's modern controls (MauiNt.Modern) in the toolbox. They are in MAUI's default XAML namespace, so a drop
/// writes them without a prefix, with their defaults, and the surface host loads them like MAUI's own controls.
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
    public async Task TheModernCategoryListsMauiNtsModernControls()
    {
        JsonElement[] items = [.. (await designer.Request("toolbox/list", $$$"""{"documentId":{{{documentId}}}}""")).GetProperty("items").EnumerateArray()];
        JsonElement[] modern = [.. items.Where(i => i.GetProperty("category").GetString() == "Modern")];
        Assert.Contains(modern, i => i.GetProperty("id").GetString() == "maui:KpiPanel");
        Assert.All(modern, i => Assert.Equal("MauiNt.Modern", i.GetProperty("assemblyName").GetString()));
        Assert.Equal("MauiNt.Modern.ChartView", modern.Single(i => i.GetProperty("displayName").GetString() == "ChartView").GetProperty("typeName").GetString());
        Assert.False(string.IsNullOrEmpty(modern.Single(i => i.GetProperty("displayName").GetString() == "ChipLabel").GetProperty("description").GetString()));

        // Choose Items offers the others (a Kanban board), from MauiNt.Modern.
        JsonElement[] choices = [.. (await designer.Request("toolbox/choose", $$$"""{"documentId":{{{documentId}}}}""")).GetProperty("controls").EnumerateArray()];
        Assert.Contains(choices, c => c.GetProperty("id").GetString() == "maui:KanbanBoard" && c.GetProperty("assemblyName").GetString() == "MauiNt.Modern");
    }

    [Fact]
    public async Task ADroppedModernControlIsWrittenWithItsDefaultsAndShows()
    {
        await designer.Request("component/add", $$$"""{"documentId":{{{documentId}}},"toolboxItemId":"maui:KpiPanel","parentId":"e0","bounds":{"x":20,"y":30,"width":0,"height":0}}""");
        string text = (await designer.Request("document/text", $$$"""{"documentId":{{{documentId}}}}""")).GetProperty("text").GetString()!;
        Assert.True(text.Contains("<KpiPanel Title=\"Revenue\" Value=\"$12,400\" Trend=\"0.08\" AbsoluteLayout.LayoutBounds=\"20,30,220,120\"/>", StringComparison.Ordinal), text);

        JsonElement node = (await designer.Request("document/outline", $$$"""{"documentId":{{{documentId}}}}""")).GetProperty("nodes").EnumerateArray().Single(n => n.GetProperty("componentId").GetString() == "e1");
        Assert.Equal("KpiPanel", node.GetProperty("typeName").GetString());
        Assert.Equal(220, node.GetProperty("bounds").GetProperty("width").GetDouble());
        Assert.Empty(server.Server.Documents.TryGet(documentId, out MauiNT.Designer.Server.Documents.SurfaceDocument document) ? document.Host.Diagnostics : []);
    }
}
