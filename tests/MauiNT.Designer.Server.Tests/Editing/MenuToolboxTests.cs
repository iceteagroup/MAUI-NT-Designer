// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Text.Json;

namespace MauiNT.Designer.Server.Tests.Editing;

/// <summary>
/// B17: a menu's items (MenuFlyoutItem, its separator and sub-item) are available in the toolbox only where something
/// takes them: a MenuBarItem or a flyout, not a layout.
/// </summary>
public sealed class MenuToolboxTests : IAsyncLifetime
{
    private const string Page = """
        <ContentPage xmlns="http://schemas.microsoft.com/dotnet/2021/maui">
            <ContentPage.MenuBarItems>
                <MenuBarItem Text="File"/>
            </ContentPage.MenuBarItems>
            <VerticalStackLayout>
                <Label Text="A"/>
            </VerticalStackLayout>
        </ContentPage>
        """;

    private readonly string dir = Directory.CreateTempSubdirectory("designer-menu-").FullName;
    private TestServer server = null!;
    private Peer designer = null!;
    private int documentId;

    public async Task InitializeAsync()
    {
        string file = Path.Combine(dir, "MainPage.xaml");
        await File.WriteAllTextAsync(file, Page);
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

    [Theory]
    [InlineData("e3", true)] // the VerticalStackLayout
    [InlineData("e2", false)] // the MenuBarItem
    public async Task MenuItemsAreAvailableOnlyWhereSomethingTakesThem(string selected, bool disabled)
    {
        JsonElement[] items = [.. (await designer.Request("toolbox/list", $$$"""{"documentId":{{{documentId}}},"componentId":"{{{selected}}}"}""")).GetProperty("items").EnumerateArray()];
        foreach (string name in new[] { "MenuFlyoutItem", "MenuFlyoutSeparator", "MenuFlyoutSubItem" })
        {
            JsonElement item = items.Single(i => i.GetProperty("displayName").GetString() == name);
            Assert.Equal(disabled, item.TryGetProperty("disabled", out JsonElement d) && d.GetBoolean());
        }

        Assert.False(items.Single(i => i.GetProperty("displayName").GetString() == "ToolbarItem").TryGetProperty("disabled", out _));
    }

    [Fact]
    public async Task AMenuTakesAMenuItemAddedWithItSelected()
    {
        JsonElement[] layout = [.. (await designer.Request("document/outline", $$$"""{"documentId":{{{documentId}}}}""")).GetProperty("nodes").EnumerateArray()];
        Assert.True(layout.Single(e => e.GetProperty("componentId").GetString() == "e2").GetProperty("acceptsChildren").GetBoolean());

        await designer.Request("component/add", $$$"""{"documentId":{{{documentId}}},"toolboxItemId":"maui:MenuFlyoutItem","parentId":"e2","bounds":{"x":0,"y":0,"width":0,"height":0}}""");
        string text = (await designer.Request("document/text", $$$"""{"documentId":{{{documentId}}}}""")).GetProperty("text").GetString()!;
        Assert.Matches("<MenuBarItem Text=\"File\">\\s*<MenuFlyoutItem", text);
    }
}
