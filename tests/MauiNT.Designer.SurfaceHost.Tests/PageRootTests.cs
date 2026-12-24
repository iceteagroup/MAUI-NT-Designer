// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Reflection;
using MauiNT.Designer.Core.Hosting;
using MauiNT.Designer.Serialization.Xaml;
using Microsoft.Maui.Controls;

namespace MauiNT.Designer.SurfaceHost.Tests;

/// <summary>
/// M6: page roots on the surface. Shell's items, sections and contents, its menu items, the tabs of a TabbedPage, a
/// page's toolbar and menu bar items are laid out at what MAUI NT draws for them (a tab, a flyout row, a button, a menu
/// title), so they are selected there and listed in the outline; selecting one shows it (the Shell's current item, the
/// open flyout, the TabbedPage's tab); what is shown is design-time view state that a reload and a restarted host keep.
/// </summary>
public sealed class PageRootTests
{
    private static readonly string Corpus = Path.Combine(
        typeof(PageRootTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().Single(a => a.Key == "RepoRoot").Value!,
        "tests", "MauiNT.Designer.Serialization.Tests", "Corpus", "maui");

    static PageRootTests() => Environment.SetEnvironmentVariable("MAUINT_PLATFORM", "headless");

    private static SurfaceHostMain.HostSurface Open(MauiUi ui, string name)
    {
        SurfaceHostMain.HostSurface surface = SurfaceHostMain.HostSurface.Create(ui, MauiXamlLoader.Load(File.ReadAllBytes(Path.Combine(Corpus, name)), Path.Combine(Corpus, name)), null);
        surface.Renderer.UpdateLayout();
        return surface;
    }

    private static int At(SurfaceHostMain.HostSurface surface, string localName, string? title = null) =>
        surface.Load.Document!.Elements.First(e => e.LocalName == localName && (title is null || (e.Attribute("Title") ?? e.Attribute("Text"))?.Value == title)).Index;

    private static Dictionary<int, HostElementLayout> Layouts(SurfaceHostMain.HostSurface surface) =>
        LayoutCapture.Capture(surface.Load, surface.Design).ToDictionary(l => l.Index);

    private static (double X, double Y, double W, double H) Box(HostElementLayout l) => (l.X, l.Y, l.Width, l.Height);

    private static void Select(SurfaceHostMain.HostSurface surface, int index)
    {
        surface.Design!.RunSelectionBehaviors(index, out HostDiagnostic[]? failed);
        Assert.True(failed is null or { Length: 0 });
        surface.Renderer.UpdateLayout();
    }

    private static async Task OnUi(Action<MauiUi> work)
    {
        MauiUi ui = await MauiUi.StartAsync();
        await ui.InvokeAsync(() =>
        {
            work(ui);
            return true;
        });
    }

    [Fact]
    public Task ANavigationPageRootShowsThePageOfItsArguments() => OnUi(ui =>
    {
        // MAUI loads the root into the instance the designer created, so x:Arguments never reached its constructor: the
        // root showed an empty navigation bar. Its page is its root page now, with its title, toolbar item and content.
        const string Xaml = """
            <NavigationPage xmlns="http://schemas.microsoft.com/dotnet/2021/maui" xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml">
                <x:Arguments>
                    <ContentPage Title="Orders">
                        <ContentPage.ToolbarItems><ToolbarItem Text="Add"/></ContentPage.ToolbarItems>
                        <Label Text="Hello"/>
                    </ContentPage>
                </x:Arguments>
            </NavigationPage>
            """;
        SurfaceHostMain.HostSurface surface = SurfaceHostMain.HostSurface.Create(ui, MauiXamlLoader.Load(System.Text.Encoding.UTF8.GetBytes(Xaml), null), null);
        try
        {
            surface.Renderer.UpdateLayout();
            var navigation = Assert.IsType<NavigationPage>(surface.Load.Root);
            Assert.Equal("Orders", navigation.RootPage?.Title);
            HostElementLayout label = Layouts(surface)[At(surface, "Label")];
            Assert.True(label.Width > 0 && label.Height > 0 && label.Y >= 56, $"{label.X},{label.Y} {label.Width}x{label.Height}");
        }
        finally
        {
            ui.Application.Close(surface.Renderer.Host);
        }
    });

    [Fact]
    public Task ShellsTabsContentsAndMenuItemsAreLaidOutAtTheirChrome() => OnUi(ui =>
    {
        SurfaceHostMain.HostSurface surface = Open(ui, "AppShell.xaml");
        try
        {
            Dictionary<int, HostElementLayout> layouts = Layouts(surface);

            // At 1024x768: the navigation bar to 56, the search box to 108, the top tabs Today and Week, the bottom tabs Overview and Inbox.
            Assert.Equal((0, 56, 1024, 712), Box(layouts[At(surface, "FlyoutItem", "Home")]));
            Assert.Equal((0, 704, 512, 64), Box(layouts[At(surface, "Tab", "Overview")]));
            Assert.Equal((512, 704, 512, 64), Box(layouts[At(surface, "ShellContent", "Inbox")]));
            Assert.Equal((512, 108, 512, 48), Box(layouts[At(surface, "ShellContent", "Week")]));

            // The current content is its tab and its page (a click on the page selects it); a sibling's tab is above it.
            Assert.Equal((0, 108, 1024, 596), Box(layouts[At(surface, "ShellContent", "Today")]));
            Assert.True(layouts[At(surface, "ShellContent", "Week")].InMenu);

            // What is not shown is listed (the outline) with no bounds: the TabBar and its contents, the closed flyout's
            // menu item, the SearchHandler.
            foreach (int hidden in new[] { At(surface, "TabBar"), At(surface, "ShellContent", "About"), At(surface, "MenuItem"), At(surface, "SearchHandler") })
            {
                Assert.Equal((0, 0, 0, 0), Box(layouts[hidden]));
            }

            // Shell and its items take children (the toolbox's Shell elements); a ShellContent with a page does not.
            Assert.True(layouts[0].AcceptsChildren);
            Assert.True(layouts[At(surface, "Tab", "Overview")].AcceptsChildren);
            Assert.False(layouts[At(surface, "ShellContent", "Today")].AcceptsChildren);
            Assert.Equal(0, layouts[At(surface, "FlyoutItem", "Home")].ParentIndex);
        }
        finally
        {
            ui.Application.Close(surface.Renderer.Host);
        }
    });

    [Fact]
    public Task SelectingShowsWhatIsSelected() => OnUi(ui =>
    {
        SurfaceHostMain.HostSurface surface = Open(ui, "AppShell.xaml");
        try
        {
            var shell = (Shell)surface.Load.Objects[0];

            // A menu item opens the flyout: its row, the Shell item's rows and the header are laid out above the page.
            Select(surface, At(surface, "MenuItem", "Help"));
            Assert.True(shell.FlyoutIsPresented);
            Dictionary<int, HostElementLayout> open = Layouts(surface);
            HostElementLayout help = open[At(surface, "MenuItem", "Help")];
            Assert.True(help.InMenu);
            Assert.Equal((0, 300), (help.X, help.Width));
            Assert.True(help.Height > 0);
            Assert.True(open[At(surface, "Tab", "Overview")].InMenu);
            Assert.True(open[At(surface, "Label", "Corpus")].InMenu);

            // A top tab shows it and closes the flyout.
            Select(surface, At(surface, "ShellContent", "Week"));
            Assert.False(shell.FlyoutIsPresented);
            Assert.Equal("Week", shell.CurrentItem.CurrentItem.CurrentItem.Title);
            Assert.Equal((0, 108, 1024, 596), Box(Layouts(surface)[At(surface, "ShellContent", "Week")]));

            // A content of another item (the TabBar) makes that item current; its inline page is laid out.
            Select(surface, At(surface, "Label", "About this app"));
            Assert.IsType<TabBar>(shell.CurrentItem);
            Assert.Equal("About", shell.CurrentItem.CurrentItem.CurrentItem.Title);
            Dictionary<int, HostElementLayout> about = Layouts(surface);
            Assert.Equal((0, 108, 1024, 596), Box(about[At(surface, "ContentPage", "About")]));
            Assert.Equal((0, 0, 0, 0), Box(about[At(surface, "FlyoutItem", "Home")]));

            // The flyout header's elements open the flyout too.
            Select(surface, At(surface, "Label", "Corpus"));
            Assert.True(shell.FlyoutIsPresented);
        }
        finally
        {
            ui.Application.Close(surface.Renderer.Host);
        }
    });

    [Fact]
    public Task UndoingTheDeleteOfTheShownContentShowsWhatAReloadShows() => OnUi(ui =>
    {
        // MAUI-3: the content shown after the delete was only the Shell's fallback, not a choice: the undo's reload shows
        // the restored content, as a fresh load of the same text does.
        SurfaceHostMain.HostSurface surface = Open(ui, "AppShell.xaml");
        try
        {
            string path = Path.Combine(Corpus, "AppShell.xaml");
            string text = surface.Load.Document!.Text;
            string line = "            <ShellContent Title=\"Today\" Route=\"today\" ContentTemplate=\"{DataTemplate pages:TodayPage}\" />";
            Assert.Contains(line, text, StringComparison.Ordinal);
            surface = surface.ReloadKeepingView(MauiXamlLoader.Load(text.Replace(line, string.Empty, StringComparison.Ordinal), path));
            Assert.Equal("Week", ((Shell)surface.Load.Objects[0]).CurrentItem.CurrentItem.CurrentItem.Title);

            surface = surface.ReloadKeepingView(MauiXamlLoader.Load(text, path));
            Assert.Equal("Today", ((Shell)surface.Load.Objects[0]).CurrentItem.CurrentItem.CurrentItem.Title);

            // A content the user chose stays shown through an edit that deletes another.
            Select(surface, At(surface, "ShellContent", "Inbox"));
            surface = surface.ReloadKeepingView(MauiXamlLoader.Load(text.Replace(line, string.Empty, StringComparison.Ordinal), path));
            Assert.Equal("Inbox", ((Shell)surface.Load.Objects[0]).CurrentItem.CurrentItem.CurrentItem.Title);
        }
        finally
        {
            ui.Application.Close(surface.Renderer.Host);
        }
    });

    [Fact]
    public Task WhatAShellShowsIsViewStateThatReloadsAndRestartsKeep() => OnUi(ui =>
    {
        SurfaceHostMain.HostSurface surface = Open(ui, "AppShell.xaml");
        try
        {
            Select(surface, At(surface, "ShellContent", "Week"));
            Select(surface, At(surface, "MenuItem", "Help"));
            HostViewState[] states = surface.Design!.ViewState;
            Assert.Contains(states, s => s.Kind == "Shown" && s.Element == "ShellContent" && s.Path.SequenceEqual([3, 0, 1]));
            Assert.Contains(states, s => s.Kind == "FlyoutOpen" && s.Element == "Shell" && s.Path.Length == 0);

            // An edit elsewhere (the Shell's title): the same content and the open flyout.
            string text = surface.Load.Document!.Text;
            string edited = text.Replace("Title=\"Corpus\"", "Title=\"Corpus 2\"", StringComparison.Ordinal);
            surface = surface.ReloadKeepingView(MauiXamlLoader.Load(edited, Path.Combine(Corpus, "AppShell.xaml")));
            var shell = (Shell)surface.Load.Objects[0];
            Assert.Equal("Week", shell.CurrentItem.CurrentItem.CurrentItem.Title);
            Assert.True(shell.FlyoutIsPresented);

            // A restarted host gets the server's copy, with the paths of the text they were taken on.
            SurfaceHostMain.HostSurface fresh = Open(ui, "AppShell.xaml");
            try
            {
                Assert.True(fresh.Design!.ApplyViewState(states, text, fresh.Renderer.UpdateLayout));
                var restarted = (Shell)fresh.Load.Objects[0];
                Assert.Equal("Week", restarted.CurrentItem.CurrentItem.CurrentItem.Title);
                Assert.True(restarted.FlyoutIsPresented);
            }
            finally
            {
                ui.Application.Close(fresh.Renderer.Host);
            }
        }
        finally
        {
            ui.Application.Close(surface.Renderer.Host);
        }
    });

    [Fact]
    public Task ATabbedPagesTabsAreItsPagesAndSelectingOneShowsIt() => OnUi(ui =>
    {
        SurfaceHostMain.HostSurface surface = Open(ui, "TabbedPage.xaml");
        try
        {
            var tabbed = (TabbedPage)surface.Load.Objects[0];
            Dictionary<int, HostElementLayout> layouts = Layouts(surface);
            int browse = At(surface, "NavigationPage", "Browse");
            Assert.Equal(48, layouts[browse].Height);
            Assert.True(layouts[browse].X > 300);
            Assert.Equal((0, 0, 0, 0), Box(layouts[At(surface, "ToolbarItem", "Add")]));

            // A toolbar item of the Browse tab's page: the tab is shown, and the item is its button in the bar.
            Select(surface, At(surface, "ToolbarItem", "Add"));
            Assert.Same(surface.Load.Objects[browse], tabbed.CurrentPage);
            HostElementLayout add = Layouts(surface)[At(surface, "ToolbarItem", "Add")];
            Assert.True(add.Width > 0 && add.Height > 0 && add.X > 800, $"{add.X},{add.Y} {add.Width}x{add.Height}");
            Assert.Contains(surface.Design!.ViewState, s => s.Kind == "Shown" && s.Element == "NavigationPage");
        }
        finally
        {
            ui.Application.Close(surface.Renderer.Host);
        }
    });

    [Fact]
    public Task AFlyoutPagesFlyoutOpensWhenSomethingInItIsSelected() => OnUi(ui =>
    {
        const string popover = """
            <FlyoutPage xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                        xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
                        FlyoutLayoutBehavior="Popover">
                <FlyoutPage.Flyout>
                    <ContentPage Title="Menu">
                        <Label x:Name="item" Text="Contacts"/>
                    </ContentPage>
                </FlyoutPage.Flyout>
                <FlyoutPage.Detail>
                    <ContentPage Title="Detail">
                        <Label x:Name="detail" Text="Detail"/>
                    </ContentPage>
                </FlyoutPage.Detail>
            </FlyoutPage>
            """;
        SurfaceHostMain.HostSurface surface = SurfaceHostMain.HostSurface.Create(ui, MauiXamlLoader.Load(popover, null), null);
        try
        {
            surface.Renderer.UpdateLayout();
            var page = (FlyoutPage)surface.Load.Objects[0];
            Assert.False(page.IsPresented);
            Select(surface, 3);
            Assert.True(page.IsPresented);
            Assert.True(Layouts(surface)[3].InMenu);
            Assert.Contains(surface.Design!.ViewState, s => s.Kind == "FlyoutOpen" && s.Element == "FlyoutPage");
            Select(surface, 6);
            Assert.False(page.IsPresented);
        }
        finally
        {
            ui.Application.Close(surface.Renderer.Host);
        }
    });

    [Fact]
    public Task AMenuBarItemIsItsTitleInTheMenuBar() => OnUi(ui =>
    {
        SurfaceHostMain.HostSurface surface = Open(ui, "Navigation-Menus.xaml");
        try
        {
            HostElementLayout file = Layouts(surface)[At(surface, "MenuBarItem", "File")];
            Assert.True(file.Width > 0 && file.Height > 0 && file.Y < 32, $"{file.X},{file.Y} {file.Width}x{file.Height}");
        }
        finally
        {
            ui.Application.Close(surface.Renderer.Host);
        }
    });

    [Fact]
    public Task AShellContentWithoutAPageShowsAPlaceholderThatSaysSo() => OnUi(ui =>
    {
        const string shell = """
            <Shell xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                   xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml">
                <ShellContent Title="Empty" Route="empty"/>
            </Shell>
            """;
        SurfaceHostMain.HostSurface surface = SurfaceHostMain.HostSurface.Create(ui, MauiXamlLoader.Load(shell, null), null);
        try
        {
            surface.Renderer.UpdateLayout();
            var page = Assert.IsType<ContentPage>(((IShellContentController)((Shell)surface.Load.Objects[0]).CurrentItem.CurrentItem.CurrentItem).Page);
            Assert.Contains("has no page", Assert.IsType<Label>(Assert.IsType<Border>(page.Content).Content).Text, StringComparison.Ordinal);
        }
        finally
        {
            ui.Application.Close(surface.Renderer.Host);
        }
    });
}
