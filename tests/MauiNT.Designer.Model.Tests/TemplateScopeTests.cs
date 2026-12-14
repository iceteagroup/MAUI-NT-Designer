// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using MauiNT.Designer.Core.Hosting;
using MauiNT.Designer.Serialization.Xaml;
using MauiNT.Designer.SurfaceHost;
using Microsoft.Maui.Controls;

#pragma warning disable CS0618 // ListView and its cells are obsolete in MAUI, but pages still use them

namespace MauiNT.Designer.Model.Tests;

/// <summary>
/// The template editing scope: a ContentView's ControlTemplate, a CollectionView's and a ListView's ItemTemplate, edited
/// in place.
/// </summary>
public sealed class TemplateScopeTests
{
    private const string View = """
        <AbsoluteLayout xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                        xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
                        WidthRequest="500" HeightRequest="400">
            <AbsoluteLayout.Resources>
                <DataTemplate x:Key="Row"><Grid HeightRequest="30"><Label x:Name="text" Text="{Binding .}"/></Grid></DataTemplate>
            </AbsoluteLayout.Resources>
            <ContentView x:Name="plain" AbsoluteLayout.LayoutBounds="300,20,100,30"><Label Text="Plain"/></ContentView>
            <ContentView x:Name="ok" AbsoluteLayout.LayoutBounds="20,100,80,24">
                <ContentView.ControlTemplate>
                    <ControlTemplate>
                        <Border x:Name="chrome" BackgroundColor="LightBlue"><ContentPresenter/></Border>
                    </ControlTemplate>
                </ContentView.ControlTemplate>
                <Label x:Name="okText" Text="OK"/>
            </ContentView>
            <CollectionView x:Name="list" AbsoluteLayout.LayoutBounds="20,200,150,100" ItemTemplate="{StaticResource Row}"/>
            <Button x:Name="button" AbsoluteLayout.LayoutBounds="300,100,80,30" Text="B"/>
        </AbsoluteLayout>
        """;

    private static int IndexOf(LiveDocument doc, string localName) => doc.Model.Document.Elements.First(e => e.LocalName == localName).Index;

    [Fact]
    public Task AContentViewsControlTemplateIsEnteredAndLeft() => LiveDocument.RunAsync(View, doc =>
    {
        int ok = doc.IndexOf("ok");
        Assert.Null(doc.Design.EnterTemplate(ok, null, doc.Layout));
        Assert.Equal(ok, doc.Design.TemplateScope);

        HostElementLayout[] layout = LayoutCapture.Capture(doc.Design.Load, doc.Design);
        HostElementLayout border = Assert.Single(layout, e => e.Index == IndexOf(doc, "Border"));
        Assert.Equal((ok, ok, 20d, 100d), (border.TemplateOf, border.ParentIndex, border.X, border.Y));
        HostElementLayout presenter = Assert.Single(layout, e => e.Index == IndexOf(doc, "ContentPresenter"));
        Assert.Equal(border.Index, presenter.ParentIndex);

        // The parts are elements of the design: the property grid sees them.
        Assert.NotNull(doc.Model.ItemAt(border.Index).View);

        doc.Design.LeaveTemplate();
        Assert.Null(doc.Design.TemplateScope);
        Assert.DoesNotContain(LayoutCapture.Capture(doc.Design.Load, doc.Design), e => e.TemplateOf is not null);
        return true;
    });

    [Fact]
    public Task ATemplateNotInTheDocumentOrAControlWithoutOneIsRefused() => LiveDocument.RunAsync(View, doc =>
    {
        Assert.Contains("not in this document", doc.Design.EnterTemplate(doc.IndexOf("plain"), null, doc.Layout), StringComparison.Ordinal);
        Assert.Contains("handlers", doc.Design.EnterTemplate(doc.IndexOf("button"), null, doc.Layout), StringComparison.Ordinal);
        Assert.Null(doc.Design.TemplateScope);
        return true;
    });

    [Fact]
    public Task AnItemTemplateIsEnteredOnASampleItemThatLeavingTakesOut() => LiveDocument.RunAsync(View, doc =>
    {
        int list = doc.IndexOf("list");
        Assert.Equal(["ItemTemplate", "EmptyViewTemplate", "HeaderTemplate", "FooterTemplate"], doc.Design.AdditionalTemplates(list)!);
        Assert.Null(doc.Design.AdditionalTemplates(doc.IndexOf("button")));

        Assert.Null(doc.Design.EnterTemplate(list, "ItemTemplate", doc.Layout));
        Assert.Equal("ItemTemplate", doc.Design.TemplateProperty);
        HostElementLayout[] layout = LayoutCapture.Capture(doc.Design.Load, doc.Design);
        HostElementLayout grid = Assert.Single(layout, e => e.Index == IndexOf(doc, "Grid"));
        Assert.Equal((list, list, 30d), (grid.TemplateOf, grid.ParentIndex, grid.Height));
        Assert.Contains(layout, e => e.Index == doc.IndexOf("text") && e.ParentIndex == grid.Index);

        var items = (CollectionView)doc.Model.ItemAt(list).View!.PlatformObject;
        Assert.NotNull(items.ItemsSource);
        doc.Design.LeaveTemplate();
        Assert.Null(items.ItemsSource);

        Assert.Contains("HeaderTemplate", doc.Design.EnterTemplate(list, "HeaderTemplate", doc.Layout), StringComparison.Ordinal);
        return true;
    });

    private const string Lists = """
        <AbsoluteLayout xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                        xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
                        WidthRequest="500" HeightRequest="400">
            <ListView x:Name="list" AbsoluteLayout.LayoutBounds="20,20,200,300" Header="Top" Footer="Bottom">
                <ListView.ItemTemplate>
                    <DataTemplate>
                        <ViewCell>
                            <Grid HeightRequest="40"><Label x:Name="text" Text="{Binding .}"/></Grid>
                        </ViewCell>
                    </DataTemplate>
                </ListView.ItemTemplate>
                <ListView.HeaderTemplate>
                    <DataTemplate><Border HeightRequest="30"><Label Text="{Binding .}"/></Border></DataTemplate>
                </ListView.HeaderTemplate>
            </ListView>
            <ListView x:Name="texts" AbsoluteLayout.LayoutBounds="250,20,200,300">
                <ListView.ItemTemplate>
                    <DataTemplate><TextCell Text="{Binding .}"/></DataTemplate>
                </ListView.ItemTemplate>
            </ListView>
        </AbsoluteLayout>
        """;

    [Fact]
    public Task AListViewsItemTemplateIsEnteredOnTheViewOfItsFirstCell() => LiveDocument.RunAsync(Lists, doc =>
    {
        int list = doc.IndexOf("list");
        Assert.Equal(["ItemTemplate", "HeaderTemplate", "FooterTemplate"], doc.Design.AdditionalTemplates(list)!);

        Assert.Null(doc.Design.EnterTemplate(list, "ItemTemplate", doc.Layout));
        HostElementLayout[] layout = LayoutCapture.Capture(doc.Design.Load, doc.Design);
        HostElementLayout grid = Assert.Single(layout, e => e.Index == IndexOf(doc, "Grid"));
        Assert.Equal((list, list, 40d, 200d), (grid.TemplateOf, grid.ParentIndex, grid.Height, grid.Width));
        // Under the header's row.
        Assert.True(grid.Y >= 20 + 30, $"{grid.Y}");
        Assert.Contains(layout, e => e.Index == doc.IndexOf("text") && e.ParentIndex == grid.Index);
        Assert.DoesNotContain(layout, e => e.Index == IndexOf(doc, "ViewCell"));

        // The sample item leaves with the scope.
        var items = (ListView)doc.Model.ItemAt(list).View!.PlatformObject;
        Assert.NotNull(items.ItemsSource);
        doc.Design.LeaveTemplate();
        Assert.Null(items.ItemsSource);

        // The header the HeaderTemplate made of Header.
        Assert.Null(doc.Design.EnterTemplate(list, "HeaderTemplate", doc.Layout));
        HostElementLayout border = Assert.Single(LayoutCapture.Capture(doc.Design.Load, doc.Design), e => e.Index == IndexOf(doc, "Border"));
        Assert.Equal((list, 20d, 20d, 30d), (border.TemplateOf, border.X, border.Y, border.Height));

        // No FooterTemplate in the document; TextCells draw no views of their own.
        Assert.Contains("not in this document", doc.Design.EnterTemplate(list, "FooterTemplate", doc.Layout), StringComparison.Ordinal);
        Assert.Contains("ViewCell", doc.Design.EnterTemplate(doc.IndexOf("texts"), "ItemTemplate", doc.Layout), StringComparison.Ordinal);
        Assert.Null(doc.Design.TemplateScope);
        return true;
    });

    [Fact]
    public void TheTemplateQueriesFindMauiTemplates()
    {
        XamlDocument document = XamlDocument.Parse(View);
        XamlElement ok = document.Elements.First(e => e.Attribute("x:Name")?.Value == "ok");
        Assert.Equal("ControlTemplate", XamlTextQueries.FindTemplate(document, ok)?.LocalName);
        XamlElement list = document.Elements.First(e => e.Attribute("x:Name")?.Value == "list");
        Assert.Equal("Row", XamlTextQueries.FindPropertyTemplate(document, list, "ItemTemplate")?.Attribute("x:Key")?.Value);
        Assert.Same(list, XamlTextQueries.AtPath(document, XamlTextQueries.PathOf(list)));

        XamlDocument styled = XamlDocument.Parse("""
            <ContentView xmlns="http://schemas.microsoft.com/dotnet/2021/maui" xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml">
                <ContentView.Resources>
                    <ControlTemplate x:Key="Round"><Border/></ControlTemplate>
                    <Style TargetType="ContentView"><Setter Property="ControlTemplate" Value="{StaticResource Round}"/></Style>
                </ContentView.Resources>
                <ContentView x:Name="card" ControlTemplate="{StaticResource Round}"/>
                <ContentView x:Name="implicit"/>
            </ContentView>
            """);
        Assert.Equal("Round", XamlTextQueries.ReferencedKey(styled.Elements.First(e => e.Attribute("x:Name")?.Value == "card")));
        Assert.Equal("Round", XamlTextQueries.FindTemplate(styled, styled.Elements.First(e => e.Attribute("x:Name")?.Value == "implicit"))?.Attribute("x:Key")?.Value);
    }
}
