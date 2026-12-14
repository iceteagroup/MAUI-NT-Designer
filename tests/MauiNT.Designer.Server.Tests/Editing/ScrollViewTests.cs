// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Text.Json;
using System.Xml.Linq;
using MauiNT.Designer.Core.Hosting;
using MauiNT.Designer.Server.SurfaceHost;

namespace MauiNT.Designer.Server.Tests.Editing;

/// <summary>
/// Phase 16e on MAUI: a ScrollView's content scrolls on the surface (<c>view/scroll</c>), and the offset is design-time
/// view state (16c's map): kept across reloads and a surface host restart, never written to the source.
/// </summary>
public sealed class ScrollViewTests : IAsyncLifetime
{
    // The ScrollView shows 200 x 100 at (20, 20) of a 500 x 400 layout; its content is 240 high.
    private const string View = """
        <AbsoluteLayout xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                        xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
                        WidthRequest="500" HeightRequest="400" BackgroundColor="White">
            <ScrollView x:Name="viewer" AbsoluteLayout.LayoutBounds="20,20,200,100">
                <VerticalStackLayout x:Name="panel">
                    <BoxView x:Name="top" HeightRequest="80" Color="Red"/>
                    <BoxView x:Name="middle" HeightRequest="80" Color="Green"/>
                    <BoxView x:Name="bottom" HeightRequest="80" Color="Blue"/>
                </VerticalStackLayout>
            </ScrollView>
            <Button x:Name="ok" AbsoluteLayout.LayoutBounds="300,20,80,40" Text="OK"/>
        </AbsoluteLayout>
        """;

    private readonly string dir = Directory.CreateTempSubdirectory("designer-scroll-").FullName;
    private string file = null!;
    private TestServer server = null!;
    private Peer designer = null!;
    private int documentId;

    public async Task InitializeAsync()
    {
        file = Path.Combine(dir, "View.xaml");
        await File.WriteAllTextAsync(file, View.ReplaceLineEndings("\n"));
        server = await TestServer.StartAsync();
        designer = await Peer.ConnectAsync(server);
        documentId = (await designer.Request("document/open", $$$"""{"path":{{{JsonSerializer.Serialize(file)}}}}""")).GetProperty("documentId").GetInt32();
        await designer.Request("viewport/set", $$$"""{"documentId":{{{documentId}}},"zoom":1,"dpr":1,"scrollX":0,"scrollY":0,"width":500,"height":400}""");
    }

    public async Task DisposeAsync()
    {
        designer.Dispose();
        await server.DisposeAsync();
        Directory.Delete(dir, recursive: true);
    }

    [Fact]
    public async Task ScrollingMovesTheContentsChildren()
    {
        Assert.True((await Node("viewer")).GetProperty("isScrollViewer").GetBoolean());
        Assert.Equal(100, await Top("middle"));

        Assert.True(await Scroll("viewer", 0, 50));
        Assert.Equal(50, await Top("middle"));
        Assert.Equal(-30, await Top("top"));

        // Past the end of the range nothing moves; up again to the top.
        Assert.True(await Scroll("viewer", 0, 1000));
        Assert.False(await Scroll("viewer", 0, 1000));
        Assert.True(await Scroll("viewer", 0, -1000));
        Assert.Equal(100, await Top("middle"));
        await AssertSourceUnchangedBut();
    }

    [Fact]
    public async Task OnlyAScrollViewScrolls() =>
        Assert.Equal(-32602, await designer.ErrorOf("view/scroll", $$$"""{"documentId":{{{documentId}}},"componentId":"{{{await Id("ok")}}}","deltaX":0,"deltaY":10}"""));

    [Fact]
    public async Task TheScrollPositionIsKeptAcrossReloadsAndAHostRestart()
    {
        await Scroll("viewer", 0, 50);
        Assert.Equal(50, await Top("middle"));

        // A property edit, then an element added: the content stays scrolled, and the layout reports the state.
        await SetProperty("ok", "Text", "Go");
        Assert.Equal(50, await Top("middle"));
        await designer.Request("component/add", $$$"""{"documentId":{{{documentId}}},"toolboxItemId":"maui:Button","parentId":"e0","bounds":{"x":300,"y":200,"width":0,"height":0}}""");
        Assert.Equal(50, await Top("middle"));
        Assert.Contains(Host().ViewState, s => s is { Element: "ScrollView", Kind: "ScrollOffset", Value: "0,50" });

        // A surface host restart (a rebuild, Reload designer): the new host's own layout shows it scrolled.
        int oldHost = server.Server.Hosts.HostProcessId!.Value;
        await server.Server.Hosts.ReloadAsync();
        Assert.NotEqual(oldHost, server.Server.Hosts.HostProcessId!.Value);
        Assert.Equal(50, await HostTop("middle"));
        Assert.Contains(Host().ViewState, s => s is { Element: "ScrollView", Value: "0,50" });

        // Back at the top, the state is gone: a later restart shows it unscrolled.
        await Scroll("viewer", 0, -50);
        Assert.Equal(100, await Top("middle"));
        Assert.Empty(Host().ViewState);
        await server.Server.Hosts.ReloadAsync();
        Assert.Equal(100, await HostTop("middle"));
        await AssertSourceUnchangedBut("Text=\"Go\"");
    }

    private HostDocument Host() =>
        server.Server.Documents.TryGet(documentId, out MauiNT.Designer.Server.Documents.SurfaceDocument document) ? document.Host : throw new InvalidOperationException("No document.");

    private async Task<bool> Scroll(string name, double x, double y) =>
        (await designer.Request("view/scroll", $$$"""{"documentId":{{{documentId}}},"componentId":"{{{await Id(name)}}}","deltaX":{{{x}}},"deltaY":{{{y}}}}""")).GetProperty("scrolled").GetBoolean();

    private async Task<JsonElement> Node(string name)
    {
        string id = await Id(name);
        return (await designer.Request("document/outline", $$$"""{"documentId":{{{documentId}}}}""")).GetProperty("nodes").EnumerateArray()
            .Single(n => n.GetProperty("componentId").GetString() == id);
    }

    private async Task<double> Top(string name) => Math.Round((await Node(name)).GetProperty("bounds").GetProperty("y").GetDouble(), 3);

    // The top of an element in the host's own layout (after a restart, not the session's last one).
    private async Task<double> HostTop(string name)
    {
        int index = int.Parse((await Id(name))[1..], System.Globalization.CultureInfo.InvariantCulture);
        HostElementLayout[] layout = await server.Server.Hosts.LayoutAsync(Host());
        return Math.Round(layout.Single(l => l.Index == index).Y, 3);
    }

    private async Task<string> Id(string name)
    {
        string text = (await designer.Request("document/text", $$$"""{"documentId":{{{documentId}}}}""")).GetProperty("text").GetString()!;
        XNamespace x = "http://schemas.microsoft.com/winfx/2009/xaml";
        int index = XDocument.Parse(text).Root!.DescendantsAndSelf().ToList().FindIndex(e => (string?)e.Attribute(x + "Name") == name);
        Assert.True(index >= 0, $"No element is named '{name}'.");
        return $"e{index}";
    }

    private async Task SetProperty(string name, string property, string text) =>
        await designer.Request("property/set", $$$"""{"documentId":{{{documentId}}},"componentIds":["{{{await Id(name)}}}"],"name":"{{{property}}}","text":{{{JsonSerializer.Serialize(text)}}}}""");

    // The view state never reaches the source: only the property grid's edit and the added button do.
    private async Task AssertSourceUnchangedBut(string? edit = null)
    {
        string text = (await designer.Request("document/text", $$$"""{"documentId":{{{documentId}}}}""")).GetProperty("text").GetString()!;
        if (edit is not null)
        {
            Assert.Contains(edit, text, StringComparison.Ordinal);
        }

        Assert.DoesNotContain("Scroll", text.Replace("<ScrollView", string.Empty, StringComparison.Ordinal).Replace("</ScrollView>", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.Contains("<ScrollView x:Name=\"viewer\" AbsoluteLayout.LayoutBounds=\"20,20,200,100\">", text, StringComparison.Ordinal);
    }
}
