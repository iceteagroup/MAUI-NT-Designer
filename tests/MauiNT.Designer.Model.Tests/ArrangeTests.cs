// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using Microsoft.Maui.Controls;

namespace MauiNT.Designer.Model.Tests;

/// <summary>Arrange commands (align, same size, group, ungroup), property writes and design-time flags on live documents.</summary>
public sealed class ArrangeTests
{
    private const string Form = """
        <AbsoluteLayout xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                        xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
                        WidthRequest="400" HeightRequest="300">
            <BoxView x:Name="a" AbsoluteLayout.LayoutBounds="20,30,80,24"/>
            <BoxView x:Name="b" AbsoluteLayout.LayoutBounds="150,50,100,40"/>
        </AbsoluteLayout>
        """;

    private static string Golden(string text) => text.ReplaceLineEndings("\n");

    [Fact]
    public Task AlignLeftMovesTheOthersToThePrimary() => LiveDocument.RunAsync(Form, doc =>
    {
        CommandResult r = doc.Commands.Align([doc.IndexOf("a"), doc.IndexOf("b")], "left");
        Assert.Equal(Golden(Form).Replace("LayoutBounds=\"150,50,100,40\"", "LayoutBounds=\"20,50,100,40\"", StringComparison.Ordinal), doc.Text);
        Assert.NotNull(r.Commit);
        return true;
    });

    [Fact]
    public Task MakeSameWidthResizesTheOthers() => LiveDocument.RunAsync(Form, doc =>
    {
        doc.Commands.MakeSameSize([doc.IndexOf("a"), doc.IndexOf("b")], "width");
        Assert.Equal(Golden(Form).Replace("LayoutBounds=\"150,50,100,40\"", "LayoutBounds=\"150,50,80,40\"", StringComparison.Ordinal), doc.Text);
        return true;
    });

    [Fact]
    public Task ResetSizeMakesAnAbsoluteLayoutChildAutoSized() => LiveDocument.RunAsync(Form, doc =>
    {
        doc.Commands.ResetLayout([doc.IndexOf("a")], "size");
        Assert.Equal(Golden(Form).Replace("LayoutBounds=\"20,30,80,24\"", "LayoutBounds=\"20,30,AutoSize,AutoSize\"", StringComparison.Ordinal), doc.Text);
        return true;
    });

    [Fact]
    public Task GroupIntoAGridKeepsThePlaceAndUngroupRestoresIt() => LiveDocument.RunAsync(Form, doc =>
    {
        CommandResult grouped = doc.Commands.Group([doc.IndexOf("a"), doc.IndexOf("b")], typeof(Grid));
        Assert.Equal(Golden("""
            <AbsoluteLayout xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                            xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
                            WidthRequest="400" HeightRequest="300">
                <Grid AbsoluteLayout.LayoutBounds="20,30,230,60">
                    <BoxView x:Name="a" HorizontalOptions="Start" VerticalOptions="Start" WidthRequest="80" HeightRequest="24"/>
                    <BoxView x:Name="b" Margin="130,20,0,0" HorizontalOptions="Start" VerticalOptions="Start" WidthRequest="100" HeightRequest="40"/>
                </Grid>
            </AbsoluteLayout>
            """), doc.Text);
        int grid = Assert.Single(grouped.Selection);

        // Ungrouped (in the same session, so the elements are placed from the text): back where they were.
        doc.Commands.Ungroup(grid);
        Assert.Contains("<BoxView x:Name=\"b\"", doc.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("<Grid", doc.Text, StringComparison.Ordinal);
        return true;
    });

    [Fact]
    public Task TheTabOrderIsWrittenAsMauiNtsAttachedTabIndex() => LiveDocument.RunAsync(Form, doc =>
    {
        // .NET MAUI has no TabIndex: MAUI NT's MgSemanticProperties.TabIndex, its clr-namespace declared as mg.
        XamlModelItem a = (XamlModelItem)doc.Model.FromName("a")!;
        PropertyWriter.Set([a], doc.Features, "MgSemanticProperties.TabIndex", "2");
        Assert.Contains("xmlns:mg=\"clr-namespace:Microsoft.Maui.Platform.MauiGraphics;assembly=MauiNt.Drawn\"", doc.Text, StringComparison.Ordinal);
        Assert.Contains("<BoxView x:Name=\"a\" AbsoluteLayout.LayoutBounds=\"20,30,80,24\" mg:MgSemanticProperties.TabIndex=\"2\"/>", doc.Text, StringComparison.Ordinal);
        Assert.Throws<ArgumentException>(() => PropertyWriter.Set([a], doc.Features, "MgSemanticProperties.TabIndex", "first"));
        return true;
    });

    [Fact]
    public Task PropertiesAreWrittenAsTextAndBadTextIsRefused() => LiveDocument.RunAsync(Form, doc =>
    {
        XamlModelItem a = (XamlModelItem)doc.Model.FromName("a")!;
        PropertyWriter.Set([a], doc.Features, "Color", "Red");
        PropertyWriter.Set([a], doc.Features, "HorizontalOptions", "Center");
        Assert.Contains("<BoxView x:Name=\"a\" AbsoluteLayout.LayoutBounds=\"20,30,80,24\" Color=\"Red\" HorizontalOptions=\"Center\"/>", doc.Text, StringComparison.Ordinal);
        ArgumentException e = Assert.Throws<ArgumentException>(() => PropertyWriter.Set([a], doc.Features, "IsVisible", "maybe"));
        Assert.StartsWith("'maybe' is not a valid Boolean for IsVisible.", e.Message, StringComparison.Ordinal);
        return true;
    });

    [Fact]
    public Task ADesignTimeFlagDeclaresTheDesignNamespace() => LiveDocument.RunAsync(Form, doc =>
    {
        DesignFlags.Set(doc.Model, [(XamlModelItem)doc.Model.FromName("b")!], "IsHidden", on: true);
        Assert.Equal(Golden("""
            <AbsoluteLayout xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                            xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
                            WidthRequest="400" HeightRequest="300" xmlns:d="http://schemas.microsoft.com/dotnet/2021/maui/design" xmlns:mc="http://schemas.openxmlformats.org/markup-compatibility/2006" mc:Ignorable="d">
                <BoxView x:Name="a" AbsoluteLayout.LayoutBounds="20,30,80,24"/>
                <BoxView x:Name="b" AbsoluteLayout.LayoutBounds="150,50,100,40" d:IsHidden="True"/>
            </AbsoluteLayout>
            """), doc.Text);
        return true;
    });
}
