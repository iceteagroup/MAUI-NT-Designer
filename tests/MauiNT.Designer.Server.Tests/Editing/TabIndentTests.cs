// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Text.Json;

namespace MauiNT.Designer.Server.Tests.Editing;

/// <summary>
/// MAUI-5: in a tab-indented file, a child added to a container emptied by a delete is indented with a tab, also when
/// the text no longer has nested elements to show it.
/// </summary>
public sealed class TabIndentTests : IAsyncLifetime
{
    private readonly string dir = Directory.CreateTempSubdirectory("designer-tabs-").FullName;
    private TestServer server = null!;
    private Peer designer = null!;

    public async Task InitializeAsync()
    {
        server = await TestServer.StartAsync();
        designer = await Peer.ConnectAsync(server);
    }

    public async Task DisposeAsync()
    {
        designer.Dispose();
        await server.DisposeAsync();
        Directory.Delete(dir, recursive: true);
    }

    [Theory]
    [InlineData("<ContentPage xmlns=\"http://schemas.microsoft.com/dotnet/2021/maui\">\n\t<VerticalStackLayout>\n\t\t<Label Text=\"A\"/>\n\t</VerticalStackLayout>\n</ContentPage>", "e1", "e2")]
    [InlineData("<ContentPage xmlns=\"http://schemas.microsoft.com/dotnet/2021/maui\">\n\t<Grid>\n\t\t<Label Text=\"A\"/>\n\t</Grid>\n</ContentPage>", "e1", "e2")]
    [InlineData("<ContentPage xmlns=\"http://schemas.microsoft.com/dotnet/2021/maui\">\n\t<Border>\n\t\t<Label Text=\"A\"/>\n\t</Border>\n</ContentPage>", "e1", "e2")]
    [InlineData("<ContentView xmlns=\"http://schemas.microsoft.com/dotnet/2021/maui\">\n\t<Label Text=\"A\"/>\n</ContentView>", "e0", "e1")]
    public async Task AChildAddedToAnEmptiedContainerIsIndentedWithTabs(string view, string container, string child)
    {
        string file = Path.Combine(dir, "View.xaml");
        await File.WriteAllTextAsync(file, view);
        int id = (await designer.Request("document/open", $$$"""{"path":{{{JsonSerializer.Serialize(file)}}}}""")).GetProperty("documentId").GetInt32();
        await designer.Request("component/delete", $$$"""{"documentId":{{{id}}},"componentIds":["{{{child}}}"]}""");
        await designer.Request("component/add", $$$"""{"documentId":{{{id}}},"toolboxItemId":"maui:Button","parentId":"{{{container}}}","bounds":{"x":5,"y":5,"width":0,"height":0}}""");
        string text = (await designer.Request("document/text", $$$"""{"documentId":{{{id}}}}""")).GetProperty("text").GetString()!;
        Assert.Contains("\t<Button", text, StringComparison.Ordinal);
        Assert.DoesNotContain("    ", text, StringComparison.Ordinal);
    }
}
