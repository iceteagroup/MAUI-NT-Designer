// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Text.Json;

namespace MauiNT.Designer.Server.Tests.Editing;

/// <summary>
/// M6: a Shell document through the server. Its toolbox offers Shell's elements (and only a Shell's does); the problems
/// list duplicate routes and ShellContents without a page, at the element; Open Page finds the XAML of the page behind a
/// ShellContent; a dropped FlyoutItem goes into the Shell with a page; the outline lists the Shell's items, laid out at
/// their tabs.
/// </summary>
public sealed class ShellDesignTests : IAsyncLifetime
{
    // e0 Shell > e1 FlyoutItem "home" > e2 Tab > e3 ShellContent "main" (MainPage), e4 ShellContent "about" (route
    // "main" again) > e5 ContentPage; e6 TabBar > e7 ShellContent "empty" (no page); e8 MenuItem.
    private const string Shell = """
        <Shell xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
               xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
               xmlns:pages="clr-namespace:App.Pages"
               x:Class="App.AppShell">
            <FlyoutItem Title="Home" Route="home">
                <Tab Title="Tabs">
                    <ShellContent Title="Main" Route="main" ContentTemplate="{DataTemplate pages:MainPage}"/>
                    <ShellContent Title="About" Route="main">
                        <ContentPage Title="About"/>
                    </ShellContent>
                </Tab>
            </FlyoutItem>
            <TabBar>
                <ShellContent Title="Empty" Route="empty"/>
            </TabBar>
            <MenuItem Text="Help"/>
        </Shell>
        """;

    private const string MainPage = """
        <ContentPage xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                     xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
                     x:Class="App.Pages.MainPage" Title="Main">
            <Label Text="Main"/>
        </ContentPage>
        """;

    private readonly string dir = Directory.CreateTempSubdirectory("designer-shell-").FullName;
    private string file = null!;
    private TestServer server = null!;
    private Peer designer = null!;
    private JsonElement opened;
    private int documentId;

    public async Task InitializeAsync()
    {
        file = Path.Combine(dir, "AppShell.xaml");
        await File.WriteAllTextAsync(file, Shell);
        Directory.CreateDirectory(Path.Combine(dir, "Pages"));
        await File.WriteAllTextAsync(Path.Combine(dir, "Pages", "MainPage.xaml"), MainPage);
        server = await TestServer.StartAsync();
        designer = await Peer.ConnectAsync(server);
        opened = await designer.Request("document/open", $$$"""{"path":{{{JsonSerializer.Serialize(file)}}}}""");
        documentId = opened.GetProperty("documentId").GetInt32();
    }

    public async Task DisposeAsync()
    {
        designer.Dispose();
        await server.DisposeAsync();
        Directory.Delete(dir, recursive: true);
    }

    [Fact]
    public async Task TheToolboxOffersShellsElementsInAShell()
    {
        JsonElement[] items = [.. (await designer.Request("toolbox/list", $$$"""{"documentId":{{{documentId}}}}""")).GetProperty("items").EnumerateArray()];
        string[] shell = [.. items.Where(i => i.GetProperty("category").GetString() == "Shell").Select(i => i.GetProperty("displayName").GetString()!)];
        Assert.Equal(["FlyoutItem", "MenuItem", "ShellContent", "Tab", "TabBar"], shell.Order(StringComparer.Ordinal));
        // A page's bar items ([ToolboxItemFilter] Require Page: a Shell is a page); pages are no toolbox items.
        string[] page = [.. items.Where(i => i.GetProperty("category").GetString() == "Page").Select(i => i.GetProperty("displayName").GetString()!)];
        Assert.Contains("ToolbarItem", page);
        Assert.Contains("MenuBarItem", page);
        Assert.Contains("MenuFlyoutItem", page);
        Assert.DoesNotContain("ContentPage", page);

        // All available, but the items of a MenuBarItem, which nothing in this Shell takes (B17).
        string[] menu = ["MenuFlyoutItem", "MenuFlyoutSeparator", "MenuFlyoutSubItem"];
        Assert.All(items, i => Assert.Equal(menu.Contains(i.GetProperty("displayName").GetString()), i.TryGetProperty("disabled", out JsonElement d) && d.GetBoolean()));

        // Another document's toolbox lists them disabled (as Visual Studio greys what the designer does not take), and
        // the server refuses adding them there.
        string view = Path.Combine(dir, "View.xaml");
        await File.WriteAllTextAsync(view, """<VerticalStackLayout xmlns="http://schemas.microsoft.com/dotnet/2021/maui"/>""");
        int other = (await designer.Request("document/open", $$$"""{"path":{{{JsonSerializer.Serialize(view)}}}}""")).GetProperty("documentId").GetInt32();
        JsonElement[] plain = [.. (await designer.Request("toolbox/list", $$$"""{"documentId":{{{other}}}}""")).GetProperty("items").EnumerateArray()];
        Assert.All(plain.Where(i => i.GetProperty("category").GetString() is "Shell" or "Page"), i => Assert.True(i.GetProperty("disabled").GetBoolean()));
        Assert.False(plain.Single(i => i.GetProperty("displayName").GetString() == "Button").TryGetProperty("disabled", out _));
        // With the selection (its context: the root here), the same.
        JsonElement[] selected = [.. (await designer.Request("toolbox/list", $$$"""{"documentId":{{{other}}},"componentId":"e0"}""")).GetProperty("items").EnumerateArray()];
        Assert.True(selected.Single(i => i.GetProperty("displayName").GetString() == "FlyoutItem").GetProperty("disabled").GetBoolean());
        InvalidOperationException refused = await Assert.ThrowsAsync<InvalidOperationException>(() => designer.Request("component/add", $$$"""{"documentId":{{{other}}},"toolboxItemId":"maui:FlyoutItem","parentId":"e0","bounds":{"x":0,"y":0,"width":0,"height":0}}"""));
        Assert.Contains("not available here", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void DuplicateRoutesAndShellContentsWithoutAPageAreProblemsAtTheirElements()
    {
        JsonElement[] problems = [.. opened.GetProperty("diagnostics").EnumerateArray().Where(d => d.GetProperty("code").GetString()!.StartsWith("shell-", StringComparison.Ordinal))];
        Assert.Equal(
            [("shell-route-duplicate", "e3"), ("shell-route-duplicate", "e4"), ("shell-content-empty", "e7")],
            problems.Select(p => (p.GetProperty("code").GetString(), p.GetProperty("componentId").GetString())));
        Assert.Contains("'main'", problems[0].GetProperty("message").GetString(), StringComparison.Ordinal);
        Assert.Equal(7, problems[0].GetProperty("line").GetInt32());
    }

    [Fact]
    public async Task OpenPageFindsTheXamlOfThePageBehindAShellContent()
    {
        JsonElement[] items = [.. (await designer.Request("contextMenu/items", $$$"""{"documentId":{{{documentId}}},"componentIds":["e3"]}""")).GetProperty("items").EnumerateArray()];
        JsonElement open = items.Single(i => i.GetProperty("title").GetString() == "Open Page");
        Assert.True(open.GetProperty("enabled").GetBoolean());
        Assert.Equal("openFile:" + Path.GetFullPath(Path.Combine(dir, "Pages", "MainPage.xaml")), open.GetProperty("command").GetString());

        // The ShellContent without a page has none to open.
        JsonElement[] empty = [.. (await designer.Request("contextMenu/items", $$$"""{"documentId":{{{documentId}}},"componentIds":["e7"]}""")).GetProperty("items").EnumerateArray()];
        Assert.False(empty.Single(i => i.GetProperty("title").GetString() == "Open Page").GetProperty("enabled").GetBoolean());
    }

    [Fact]
    public async Task ADroppedFlyoutItemGoesIntoTheShellWithAPageAndTheOutlineListsItsTabs()
    {
        // Dropped on the shown page: the nearest element that takes a FlyoutItem is the Shell.
        await designer.Request("component/add", $$$"""{"documentId":{{{documentId}}},"toolboxItemId":"maui:FlyoutItem","parentId":"e3","bounds":{"x":300,"y":300,"width":0,"height":0}}""");
        string text = (await designer.Request("document/text", $$$"""{"documentId":{{{documentId}}}}""")).GetProperty("text").GetString()!;
        Assert.Contains("""
                <MenuItem Text="Help"/>
                <FlyoutItem Title="Item 2">
                    <ShellContent Title="Page 1">
                        <ContentPage Title="Page 1"/>
                    </ShellContent>
                </FlyoutItem>
            </Shell>
            """, text, StringComparison.Ordinal);

        JsonElement[] nodes = [.. (await designer.Request("document/outline", $$$"""{"documentId":{{{documentId}}}}""")).GetProperty("nodes").EnumerateArray()];
        Assert.Equal("ShellContent", nodes.Single(n => n.GetProperty("componentId").GetString() == "e4").GetProperty("typeName").GetString());
        Assert.Contains(nodes, n => n.GetProperty("typeName").GetString() == "FlyoutItem" && n.GetProperty("componentId").GetString() != "e1");
    }

    [Fact]
    public async Task ATabDraggedAmongItsSiblingsGoesNextToThemNotIntoThem()
    {
        // The About tab (e4) of the Tab: its sibling e3 is no target, the Tab is; elsewhere a ShellContent still is one.
        JsonElement drag = await designer.Request("drag/begin", $$$"""{"documentId":{{{documentId}}},"kind":"move","componentIds":["e4"],"pointer":{"x":10,"y":10}}""");
        string[] targets = [.. drag.GetProperty("dropTargets").EnumerateArray().Select(t => t.GetProperty("componentId").GetString()!)];
        Assert.DoesNotContain("e3", targets);
        Assert.Contains("e2", targets);
        await designer.Request("drag/cancel", $$$"""{"documentId":{{{documentId}}},"sessionId":{{{JsonSerializer.Serialize(drag.GetProperty("sessionId").GetString())}}}}""");
    }
}
