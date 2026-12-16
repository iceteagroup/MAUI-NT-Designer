// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Xml.Linq;
using MauiNT.Designer.Core.Hosting;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;

namespace MauiNT.Designer.SurfaceHost.Tests;

/// <summary>
/// The toolbox from the assemblies: the controls of MAUI's XAML namespace (MAUI's and MAUI NT's, by their
/// <c>[XmlnsDefinition]</c>), what each is (the size a drop gives it), and the elements a page root takes.
/// </summary>
public sealed class ToolboxDiscoveryTests
{
    // The test's folder has MAUI NT, as the host's build folder does.
    private static readonly Type[] Elements = ProjectToolbox.MauiElementTypes(Directory.EnumerateFiles(AppContext.BaseDirectory, "*.dll"));

    [Fact]
    public void MauisXamlNamespaceHasMauisAndMauiNtsControlsAndNoOthers()
    {
        HostToolboxType[] controls = ProjectToolbox.MauiTypes(Elements);
        HostToolboxType Control(string name) => Assert.Single(controls, c => c.FullName.EndsWith("." + name, StringComparison.Ordinal));

        Assert.Equal(("Microsoft.Maui.Controls.Button", "Microsoft.Maui.Controls", "Common"), (Control("Button").FullName, Control("Button").Assembly, Control("Button").Category));
        Assert.Equal(("MauiNt.Modern.KpiPanel", "MauiNt.Modern"), (Control("KpiPanel").FullName, Control("KpiPanel").Category));
        Assert.Equal("Microsoft.Maui.Controls.Shapes.Ellipse", Control("Ellipse").FullName);

        // Not abstract, generic, hidden, a page or a view without a public constructor; not another XAML namespace's.
        Assert.DoesNotContain(controls, c => c.FullName is "Microsoft.Maui.Controls.View" or "Microsoft.Maui.Controls.ContentPage" or "Microsoft.Maui.Controls.ItemsView");
        Assert.All(controls, c => Assert.True(c.Assembly is "Microsoft.Maui.Controls" or "MauiNt.Modern", c.FullName));
        Assert.Equal(controls.Length, controls.Select(c => c.FullName[(c.FullName.LastIndexOf('.') + 1)..]).Distinct().Count());
    }

    [Fact]
    public void WhatAControlIsComesFromItsType()
    {
        Assert.Equal(HostToolboxKinds.Control, ProjectToolbox.KindOf(typeof(Button)));
        Assert.Equal(HostToolboxKinds.Control, ProjectToolbox.KindOf(typeof(RadioButton)));
        Assert.Equal(HostToolboxKinds.Container, ProjectToolbox.KindOf(typeof(Grid)));
        Assert.Equal(HostToolboxKinds.Container, ProjectToolbox.KindOf(typeof(Border)));
        Assert.Equal(HostToolboxKinds.Container, ProjectToolbox.KindOf(typeof(ScrollView)));
        Assert.Equal(HostToolboxKinds.Items, ProjectToolbox.KindOf(typeof(CollectionView)));
        Assert.Equal(HostToolboxKinds.Shape, ProjectToolbox.KindOf(typeof(Ellipse)));

        // A content view that builds its content has a size of its own.
        Assert.Equal(HostToolboxKinds.Control, ProjectToolbox.KindOf(typeof(Filled)));
    }

    [Fact]
    public void APageRootOffersTheElementsItsCollectionsTake()
    {
        static string[] Names(HostToolboxType[] types, string category) =>
            [.. types.Where(t => t.Category == category).Select(t => t.FullName[(t.FullName.LastIndexOf('.') + 1)..])];

        HostToolboxType[] shell = ProjectToolbox.PageRootTypes(typeof(Shell), Elements);
        Assert.Equal(["FlyoutItem", "TabBar", "Tab", "ShellContent"], Names(shell, "Shell"));
        Assert.Contains("ToolbarItem", Names(shell, "Page"));
        Assert.All(shell, t => Assert.Equal(HostToolboxKinds.PageRoot, t.Kind));

        Assert.Contains("ContentPage", Names(ProjectToolbox.PageRootTypes(typeof(TabbedPage), Elements), "MultiPage"));
        Assert.DoesNotContain(ProjectToolbox.PageRootTypes(typeof(ContentPage), Elements), t => t.FullName.EndsWith(".ContentPage", StringComparison.Ordinal));

        // A view's collections (its children, its gesture recognizers) take no toolbox elements besides views.
        Assert.Empty(ProjectToolbox.PageRootTypes(typeof(VerticalStackLayout), Elements));
    }

    [Fact]
    public void ADocCommentIsOneLineWithReferencesByName()
    {
        var summary = XElement.Parse("""
            <summary>
              A button <see cref="T:Microsoft.Maui.Controls.View" /> that is <see langword="true" />
              until <see cref="M:Microsoft.Maui.Controls.Button.SendClicked" /> with <paramref name="value" />.
            </summary>
            """);
        Assert.Equal("A button View that is true until Button.SendClicked with value.", XmlDocumentation.Text(summary));
    }

    private sealed class Filled : ContentView
    {
        public Filled() => Content = new Label { Text = "Filled" };
    }
}
