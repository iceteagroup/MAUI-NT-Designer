// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Reflection;
using MauiNT.Designer.Core.Hosting;
using MauiNT.Designer.Serialization.Xaml;

namespace MauiNT.Designer.Model.Tests;

/// <summary>
/// M6 done-when: the designer's edits of page roots on the MAUI corpus (AppShell.xaml, TabbedPage.xaml,
/// FlyoutPage.xaml, Navigation-Menus.xaml), run by the surface host on the live laid-out page as the designer runs them:
/// smart-tag and context menu commands (add, move, convert), toolbox drops that find where they go, drags that reorder
/// tabs and flyout items, routes and Shell's attached properties. Each result is compared with a golden file
/// (Golden/PageRootEdits/&lt;case&gt;.xaml; MAUINT_UPDATE_GOLDEN=1 rewrites them, then review the diff), and the number
/// of changed lines is checked: the rest of the file is kept byte for byte.
/// </summary>
public sealed class PageRootEditGoldenTests
{
    private static readonly string RepoRoot = typeof(PageRootEditGoldenTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().Single(a => a.Key == "RepoRoot").Value!;

    private sealed record Case(string Name, string Source, int ChangedLines, Func<LiveDocument, HostEdit> Edit);

    // The index of the element with a local name and a title (or text).
    private static int At(LiveDocument doc, string localName, string? title = null) =>
        doc.Model.Document.Elements.First(e => e.LocalName == localName && (title is null || (e.Attribute("Title") ?? e.Attribute("Text"))?.Value == title)).Index;

    // A smart-tag command of an element, by its text.
    private static HostEdit Invoke(LiveDocument doc, int index, string action)
    {
        HostAction found = doc.Design.Actions(0, index).Actions!.FirstOrDefault(a => a.DisplayName == action)
            ?? throw new InvalidOperationException($"No '{action}' on element {index}: {string.Join(", ", doc.Design.Actions(0, index).Actions!.Select(a => a.DisplayName))}");
        return new HostEdit { Kind = HostEditKind.Invoke, Target = index, ActionId = found.Id };
    }

    // A context menu command of an element, by its title.
    private static HostEdit Menu(LiveDocument doc, int index, string title)
    {
        HostMenuItem found = doc.Design.MenuItems(0, [index]).MenuItems!.First(m => m.Title == title);
        Assert.True(found.Enabled, $"'{title}' is disabled.");
        return new HostEdit { Kind = HostEditKind.MenuCommand, Indexes = [index], ActionId = found.Id };
    }

    // A toolbox item dropped at a point on an element (no placement: page-root elements have none).
    private static HostEdit Drop(int parent, string typeName, double x, double y) => new()
    {
        Kind = HostEditKind.Add,
        Target = parent,
        Items = [new HostPlacement(-1, x, y, 0, 0)],
        TypeNamespace = "http://schemas.microsoft.com/dotnet/2021/maui",
        TypeName = typeName,
        NoPlacement = true,
    };

    // An element dragged so that its centre is at a point (a tab along its bar, a flyout row along the list).
    private static HostEdit Drag(LiveDocument doc, int index, double x, double y)
    {
        HostElementLayout layout = SurfaceHost.LayoutCapture.Capture(doc.Design.Load, doc.Design).Single(e => e.Index == index);
        return new HostEdit { Kind = HostEditKind.Move, Items = [new HostPlacement(index, x - (layout.Width / 2), y - (layout.Height / 2), layout.Width, layout.Height)] };
    }

    private static HostEdit Set(int index, string name, string text) => new() { Kind = HostEditKind.SetProperty, Indexes = [index], Name = name, Text = text };

    private static readonly Case[] Cases =
    [
        // AppShell.xaml: a FlyoutItem "Home" (a Tab "Overview" with Today and Week, a ShellContent Inbox), a TabBar
        // (Settings, About with an inline page), a MenuItem "Help". Laid out at 1024x768: the bottom tabs Overview and
        // Inbox at y 704, the top tabs Today and Week at y 56.
        new("shell-add-flyout-item", "AppShell.xaml", 5, d => Invoke(d, 0, "Add FlyoutItem")),
        new("shell-add-tab-bar", "AppShell.xaml", 5, d => Invoke(d, 0, "Add TabBar")),
        new("shell-add-menu-item", "AppShell.xaml", 1, d => Invoke(d, 0, "Add MenuItem")),
        new("flyout-item-add-tab", "AppShell.xaml", 5, d => Invoke(d, At(d, "FlyoutItem", "Home"), "Add Tab")),
        new("tab-add-shell-content", "AppShell.xaml", 3, d => Invoke(d, At(d, "Tab", "Overview"), "Add ShellContent")),
        new("tab-bar-add-shell-content", "AppShell.xaml", 3, d => Menu(d, At(d, "TabBar"), "Add ShellContent")),
        new("tab-convert-to-flyout-item", "AppShell.xaml", 4, d => Menu(d, At(d, "Tab", "Overview"), "Convert to FlyoutItem")),
        new("shell-content-move-down", "AppShell.xaml", 1, d => Invoke(d, At(d, "ShellContent", "Today"), "Move down")),
        new("shell-content-move-up", "AppShell.xaml", 1, d => Menu(d, At(d, "ShellContent", "Inbox"), "Move Up")),
        new("flyout-item-move-down", "AppShell.xaml", 7, d => Menu(d, At(d, "FlyoutItem", "Home"), "Move Down")),
        new("menu-item-move-up", "AppShell.xaml", 1, d => Invoke(d, At(d, "MenuItem", "Help"), "Move up")),
        new("drag-bottom-tab-first", "AppShell.xaml", 1, d => Drag(d, At(d, "ShellContent", "Inbox"), 100, 736)),
        new("drag-top-tab-last", "AppShell.xaml", 1, d => Drag(d, At(d, "ShellContent", "Today"), 1000, 80)),
        new("drop-shell-content-on-page", "AppShell.xaml", 3, d => Drop(At(d, "ShellContent", "Today"), "ShellContent", 900, 400)),
        new("drop-flyout-item-on-shell", "AppShell.xaml", 5, d => Drop(At(d, "ShellContent", "Today"), "FlyoutItem", 900, 400)),
        new("drop-menu-item-on-shell", "AppShell.xaml", 1, d => Drop(At(d, "Tab", "Overview"), "MenuItem", 100, 736)),
        new("set-route", "AppShell.xaml", 1, d => Set(At(d, "ShellContent", "Settings"), "Route", "settings/main")),
        new("set-flyout-display-options", "AppShell.xaml", 1, d => Set(At(d, "FlyoutItem", "Home"), "FlyoutDisplayOptions", "AsSingleItem")),
        new("set-shell-nav-bar-is-visible", "AppShell.xaml", 1, d => Set(At(d, "ContentPage", "About"), "Shell.NavBarIsVisible", "False")),
        new("set-shell-tab-bar-is-visible", "AppShell.xaml", 1, d => Set(At(d, "TabBar"), "Shell.TabBarIsVisible", "False")),
        new("set-flyout-item-is-visible", "AppShell.xaml", 1, d => Set(At(d, "MenuItem", "Help"), "Shell.FlyoutItemIsVisible", "False")),

        // TabbedPage.xaml: Home, Browse (a NavigationPage with Catalog and its toolbar items), Settings.
        new("tabbed-add-page", "TabbedPage.xaml", 1, d => Invoke(d, 0, "Add page")),
        new("tabbed-move-page-up", "TabbedPage.xaml", 11, d => Menu(d, At(d, "ContentPage", "Settings"), "Move Up")),
        new("tabbed-drag-tab-first", "TabbedPage.xaml", 11, d => Drag(d, At(d, "ContentPage", "Settings"), 20, 24)),
        new("drop-toolbar-item-on-tab-page", "TabbedPage.xaml", 3, d => Drop(At(d, "Label", "Home"), "ToolbarItem", 500, 400)),
        new("page-add-toolbar-item", "TabbedPage.xaml", 1, d => Invoke(d, At(d, "ContentPage", "Catalog"), "Add ToolbarItem")),

        // FlyoutPage.xaml and Navigation-Menus.xaml.
        new("flyout-page-layout-behavior", "FlyoutPage.xaml", 1, d => Set(0, "FlyoutLayoutBehavior", "Popover")),
        new("page-add-menu-bar-item", "Navigation-Menus.xaml", 1, d => Invoke(d, 0, "Add MenuBarItem")),
        new("drop-menu-flyout-item-on-menu", "Navigation-Menus.xaml", 1, d => Drop(At(d, "MenuBarItem", "File"), "MenuFlyoutItem", 20, 10)),
        new("drop-menu-bar-item-on-grid", "Navigation-Menus.xaml", 1, d => Drop(At(d, "Grid"), "MenuBarItem", 500, 300)),
        new("set-navigation-has-back-button", "Navigation-Menus.xaml", 2, d => Set(0, "NavigationPage.HasBackButton", "False")),
    ];

    public static TheoryData<string> Names()
    {
        var data = new TheoryData<string>();
        foreach (Case c in Cases)
        {
            data.Add(c.Name);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Names))]
    public async Task ThePageRootEditMatchesGoldenAndIsMinimal(string name)
    {
        Case c = Cases.Single(x => x.Name == name);
        string source = (await File.ReadAllTextAsync(Path.Combine(RepoRoot, "tests", "MauiNT.Designer.Serialization.Tests", "Corpus", "maui", c.Source))).ReplaceLineEndings("\n");
        HostResponse response = await LiveDocument.RunAsync(source, doc => doc.Design.Run(1, c.Edit(doc)), allowProblems: true);
        Assert.True(response.Ok, response.Error);
        Assert.Null(response.Error);
        string output = Assert.IsType<string>(response.Text);

        string golden = Path.Combine(RepoRoot, "tests", "MauiNT.Designer.Model.Tests", "Golden", "PageRootEdits", c.Name + ".xaml");
        if (Environment.GetEnvironmentVariable("MAUINT_UPDATE_GOLDEN") == "1")
        {
            Directory.CreateDirectory(Path.GetDirectoryName(golden)!);
            await File.WriteAllTextAsync(golden, output);
        }

        Assert.True(File.Exists(golden), $"Golden file {c.Name}.xaml is missing; run with MAUINT_UPDATE_GOLDEN=1 and review it.");
        Assert.Equal(await File.ReadAllTextAsync(golden), output);
        Assert.Equal(c.ChangedLines, ChangedLines(source, output));
        Assert.Equal(output, XamlDocument.Parse(output).Text);
    }

    // Lines not unchanged on both sides (a simple LCS diff), as EditGoldenTests counts them.
    private static int ChangedLines(string before, string after)
    {
        string[] a = before.Split('\n');
        string[] b = after.Split('\n');
        int[,] lcs = new int[a.Length + 1, b.Length + 1];
        for (int i = a.Length - 1; i >= 0; i--)
        {
            for (int j = b.Length - 1; j >= 0; j--)
            {
                lcs[i, j] = a[i] == b[j] ? lcs[i + 1, j + 1] + 1 : Math.Max(lcs[i + 1, j], lcs[i, j + 1]);
            }
        }

        return Math.Max(a.Length - lcs[0, 0], b.Length - lcs[0, 0]);
    }
}
