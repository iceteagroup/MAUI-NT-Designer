// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;
using System.Xml.Linq;
using MauiNT.Designer.Core.Hosting;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;

namespace MauiNT.Designer.SurfaceHost.Tests;

/// <summary>
/// The toolbox from the assemblies: the items of MAUI's XAML namespace (MAUI's and MAUI NT's, by their
/// <c>[XmlnsDefinition]</c>), which types are items (<c>[ToolboxItem]</c>), where (<c>[ToolboxItemFilter]</c>, as Visual
/// Studio matches them) and what each is (the size a drop gives it).
/// </summary>
public sealed class ToolboxDiscoveryTests
{
    // The test's folder has MAUI NT, as the host's build folder does.
    private static readonly ToolboxEntry[] Maui = ProjectToolbox.MauiTypes(ProjectToolbox.MauiElementTypes(Directory.EnumerateFiles(AppContext.BaseDirectory, "*.dll")));

    [Fact]
    public void MauisXamlNamespaceOffersTheControlsThatSayTheyAreToolboxItems()
    {
        HostToolboxType Item(string name) => Assert.Single(Maui, e => e.Type.Name == name).Item;

        Assert.Equal(("Microsoft.Maui.Controls.Button", "Microsoft.Maui.Controls", "Common"), (Item("Button").FullName, Item("Button").Assembly, Item("Button").Category));
        Assert.Equal(("MauiNt.Modern.KpiPanel", "Modern"), (Item("KpiPanel").FullName, Item("KpiPanel").Category));
        Assert.Equal("Microsoft.Maui.Controls.Shapes.Ellipse", Item("Ellipse").FullName);
        Assert.Equal(("Shell", HostToolboxKinds.PageRoot), (Item("FlyoutItem").Category, Item("FlyoutItem").Kind));

        // MenuItem, which MAUI hides for its subclasses' sake, is the designer's own Shell item, required by a Shell only.
        Assert.Equal(("Shell", HostToolboxKinds.PageRoot), (Item("MenuItem").Category, Item("MenuItem").Kind));
        Assert.False(ToolboxRules.Supported(typeof(MenuItem), typeof(ContentPage)));
        Assert.True(ToolboxRules.Supported(typeof(MenuItem), typeof(Shell)));
        Assert.True(ToolboxRules.Supported(typeof(ToolbarItem), typeof(ContentPage)));

        // [ToolboxItem(false)] (template parts, base classes, a control's own parts), and elements that do not say they
        // are items; abstract, obsolete and hidden types.
        Assert.DoesNotContain(Maui, e => e.Type.Name is "ContentPresenter" or "TemplatedView" or "SwipeItemView" or "SelectableItemsView" or "SuggestionList"
            or "Span" or "GradientStop" or "TapGestureRecognizer" or "ShellItem" or "SwipeItem" or "View" or "ListView" or "Frame");
        Assert.All(Maui, e => Assert.True(e.Item.Assembly is "Microsoft.Maui.Controls" or "MauiNt.Modern", e.Item.FullName));
        Assert.Equal(Maui.Length, Maui.Select(e => e.Type.Name).Distinct().Count());
    }

    [Fact]
    public void ToolboxItemDecidesWithInheritance()
    {
        // A view without the attribute is an item (a third-party or project control); [ToolboxItem(false)] hides it and
        // what derives from it, unless that says [ToolboxItem(true)].
        Assert.True(ToolboxRules.InToolbox(typeof(Plain)));
        Assert.False(ToolboxRules.InToolbox(typeof(Hidden)));
        Assert.False(ToolboxRules.InToolbox(typeof(FromHidden)));
        Assert.True(ToolboxRules.InToolbox(typeof(ShownAgain)));

        // A [ToolboxItem(false)] inherited from another assembly does not hide: MAUI hides TemplatedView and
        // ContentPresenter, not the controls others derive from them. Another element still needs [ToolboxItem(true)].
        Assert.False(ToolboxRules.InToolbox(typeof(TemplatedView)));
        Assert.True(ToolboxRules.InToolbox(typeof(FromTemplatedView)));
        Assert.True(ToolboxRules.InToolbox(typeof(FromContentPresenter)));
        Assert.False(ToolboxRules.InToolbox(typeof(FromMenuItem)));

        // Any other element only when it says it is one.
        Assert.False(ToolboxRules.InToolbox(typeof(Span)));
        Assert.True(ToolboxRules.InToolbox(typeof(DeclaredElement)));
    }

    [Fact]
    public void ObsoleteBrowsableEditorBrowsableAndDesignTimeVisibleHideATypeThatDeclaresThem()
    {
        Assert.False(ToolboxRules.Hidden(typeof(Plain)));
        Assert.True(ToolboxRules.Hidden(typeof(NotBrowsable)));
        Assert.True(ToolboxRules.Hidden(typeof(NotDesignTimeVisible)));
        Assert.True(ToolboxRules.Hidden(typeof(NeverBrowsable)));
#pragma warning disable CS0618 // The type is obsolete: that is what is tested.
        Assert.True(ToolboxRules.Hidden(typeof(Old)));
#pragma warning restore CS0618
        Assert.False(ToolboxRules.Hidden(typeof(FromNotBrowsable)));
    }

    [Fact]
    public void FiltersAreMatchedAsVisualStudioDoes()
    {
        // MAUI's: Shell's items in a Shell, a page's bar items on any page (a Shell is one), controls everywhere.
        Assert.True(ToolboxRules.Supported(typeof(FlyoutItem), typeof(Shell)));
        Assert.False(ToolboxRules.Supported(typeof(FlyoutItem), typeof(ContentPage)));
        Assert.True(ToolboxRules.Supported(typeof(ToolbarItem), typeof(ContentPage)));
        Assert.True(ToolboxRules.Supported(typeof(ToolbarItem), typeof(Shell)));
        Assert.False(ToolboxRules.Supported(typeof(ToolbarItem), typeof(VerticalStackLayout)));
        Assert.True(ToolboxRules.Supported(typeof(Button), typeof(ContentPage)));
        Assert.True(ToolboxRules.Supported(typeof(Button), typeof(Shell)));
        Assert.True(ToolboxRules.Supported(typeof(FlyoutItem), null));

        // A designer's Require needs the string on the item; a Prevent on either side excludes it.
        Assert.False(ToolboxRules.Supported(typeof(Plain), typeof(RequiringRoot)));
        Assert.True(ToolboxRules.Supported(typeof(Tagged), typeof(RequiringRoot)));
        Assert.False(ToolboxRules.Supported(typeof(Tagged), typeof(PreventingRoot)));
        Assert.False(ToolboxRules.Supported(typeof(Preventing), typeof(RequiringRoot)));

        // Custom: the designer decides.
        Assert.True(ToolboxRules.Supported(typeof(Plain), typeof(CustomRoot), _ => true));
        Assert.False(ToolboxRules.Supported(typeof(Plain), typeof(CustomRoot), _ => false));
        Assert.True(ToolboxRules.Supported(typeof(Plain), typeof(RequiringRoot.Allowing), _ => false));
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
        Assert.Equal(HostToolboxKinds.PageRoot, ProjectToolbox.KindOf(typeof(ToolbarItem)));

        // A content view that builds its content has a size of its own.
        Assert.Equal(HostToolboxKinds.Control, ProjectToolbox.KindOf(typeof(Filled)));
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

    private class Plain : View;

    [ToolboxItem(false)]
    private class Hidden : View;

    private class FromHidden : Hidden;

    [ToolboxItem(true)]
    private sealed class ShownAgain : Hidden;

    [ToolboxItem(true)]
    private sealed class DeclaredElement : Element;

    private sealed class FromTemplatedView : TemplatedView;

    private sealed class FromContentPresenter : ContentPresenter;

    private sealed class FromMenuItem : MenuItem;

    [Browsable(false)]
    private class NotBrowsable : View;

    private sealed class FromNotBrowsable : NotBrowsable;

    [DesignTimeVisible(false)]
    private sealed class NotDesignTimeVisible : View;

    [EditorBrowsable(EditorBrowsableState.Never)]
    private sealed class NeverBrowsable : View;

    [Obsolete("Test")]
    private sealed class Old : View;

    [ToolboxItemFilter("Test.Tag", ToolboxItemFilterType.Allow)]
    private sealed class Tagged : View;

    [ToolboxItemFilter("Test.Tag", ToolboxItemFilterType.Prevent)]
    private sealed class Preventing : View;

    [ToolboxItemFilter("Test.Tag", ToolboxItemFilterType.Require)]
    private sealed class RequiringRoot : ContentPage
    {
        [ToolboxItemFilter("Test.Other", ToolboxItemFilterType.Allow)]
        internal sealed class Allowing : ContentPage;
    }

    [ToolboxItemFilter("Test.Tag", ToolboxItemFilterType.Prevent)]
    private sealed class PreventingRoot : ContentPage;

    [ToolboxItemFilter("Test.Custom", ToolboxItemFilterType.Custom)]
    private sealed class CustomRoot : ContentPage;
}
