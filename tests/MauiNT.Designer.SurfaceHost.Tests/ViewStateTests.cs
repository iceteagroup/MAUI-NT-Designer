// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using Microsoft.Maui.Controls;

namespace MauiNT.Designer.SurfaceHost.Tests;

/// <summary>The design-time view state a reload keeps: a ScrollView's offsets, on the element the new text still has.</summary>
public sealed class ViewStateTests
{
    private const string View = """
        <AbsoluteLayout xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                        xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
                        WidthRequest="400" HeightRequest="300">
            <ScrollView x:Name="scroll" AbsoluteLayout.LayoutBounds="0,0,200,100">
                <BoxView HeightRequest="1000" WidthRequest="150" Color="Teal"/>
            </ScrollView>
            <Label x:Name="label" AbsoluteLayout.LayoutBounds="250,0,100,20" Text="A"/>
        </AbsoluteLayout>
        """;

    static ViewStateTests() => Environment.SetEnvironmentVariable("MAUINT_PLATFORM", "headless");

    [Fact]
    public async Task AReloadKeepsAScrollViewsOffset()
    {
        MauiUi ui = await MauiUi.StartAsync();
        (double before, double after, double replaced) = await ui.InvokeAsync(() =>
        {
            SurfaceHostMain.HostSurface surface = SurfaceHostMain.HostSurface.Create(ui, MauiXamlLoader.Load(View, null), path: null);
            try
            {
                surface.Renderer.UpdateLayout();
                Assert.True(SurfaceHostMain.Scroll(surface, 1, 0, 300));
                double scrolled = ((ScrollView)surface.Load.Objects[1]).ScrollY;

                // An edit elsewhere: the ScrollView is the same element and keeps its offset.
                surface = surface.ReloadKeepingView(MauiXamlLoader.Load(View.Replace("Text=\"A\"", "Text=\"B\"", StringComparison.Ordinal), null));
                double kept = ((ScrollView)surface.Load.Objects[1]).ScrollY;

                // Its own attribute edited (moved): still the same element.
                surface = surface.ReloadKeepingView(MauiXamlLoader.Load(View.Replace("Text=\"A\"", "Text=\"B\"", StringComparison.Ordinal).Replace("0,0,200,100", "1,0,200,100", StringComparison.Ordinal), null));
                kept = Math.Min(kept, ((ScrollView)surface.Load.Objects[1]).ScrollY);

                // The ScrollView replaced (its start tag rewritten as a new element): it starts at the top.
                surface = surface.ReloadKeepingView(MauiXamlLoader.Load(View.Replace("<ScrollView x:Name=\"scroll\"", "<ScrollView x:Name=\"other\"", StringComparison.Ordinal).Replace("Text=\"A\"", "Text=\"C\"", StringComparison.Ordinal), null));
                return (scrolled, kept, ((ScrollView)surface.Load.Objects[1]).ScrollY);
            }
            finally
            {
                ui.Application.Close(surface.Renderer.Host);
            }
        });

        Assert.Equal(300, before);
        Assert.Equal(300, after);
        Assert.Equal(0, replaced);
    }
}
