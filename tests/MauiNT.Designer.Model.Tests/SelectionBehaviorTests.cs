// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using MauiNT.Designer.Core.Hosting;
using Microsoft.Maui.Controls;

namespace MauiNT.Designer.Model.Tests;

/// <summary>
/// Selection behaviors (Phase 16e) on live documents: a ScrollView brings a selected element inside it into view with the
/// least scrolling, and leaves the source alone.
/// </summary>
public sealed class SelectionBehaviorTests
{
    // A 200 x 100 ScrollView over three bands 80 high (0..80, 80..160, 160..240).
    private const string Form = """
        <AbsoluteLayout xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                        xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
                        WidthRequest="500" HeightRequest="400">
            <ScrollView x:Name="viewer" AbsoluteLayout.LayoutBounds="20,20,200,100">
                <VerticalStackLayout x:Name="panel">
                    <BoxView x:Name="top" HeightRequest="80" Color="Red"/>
                    <BoxView x:Name="middle" HeightRequest="80" Color="Lime"/>
                    <BoxView x:Name="bottom" HeightRequest="80" Color="Blue"/>
                </VerticalStackLayout>
            </ScrollView>
        </AbsoluteLayout>
        """;

    private static double ScrollY(LiveDocument doc) => ((ScrollView)doc.Model.FromName("viewer")!.GetCurrentValue()!).ScrollY;

    [Fact]
    public Task SelectingAnElementBelowTheViewScrollsItsBottomEdgeIntoView() => LiveDocument.RunAsync(Form, doc =>
    {
        Assert.True(doc.Design.RunSelectionBehaviors(doc.IndexOf("bottom"), out HostDiagnostic[]? failures));
        Assert.Null(failures);
        Assert.Equal(140, ScrollY(doc)); // 240 - 100

        // Above the view now: its top edge comes to the view's top.
        Assert.True(doc.Design.RunSelectionBehaviors(doc.IndexOf("top"), out _));
        Assert.Equal(0, ScrollY(doc));
        Assert.Equal(Form.ReplaceLineEndings("\n"), doc.Text);
        return true;
    });

    [Fact]
    public Task AnElementInViewOrCoveringTheViewDoesNotScroll() => LiveDocument.RunAsync(Form, doc =>
    {
        Assert.False(doc.Design.RunSelectionBehaviors(doc.IndexOf("top"), out _));
        Assert.False(doc.Design.RunSelectionBehaviors(doc.IndexOf("panel"), out _));
        Assert.False(doc.Design.RunSelectionBehaviors(doc.IndexOf("viewer"), out _));
        Assert.Equal(0, ScrollY(doc));
        return true;
    });
}
