// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using Microsoft.Maui.Controls;

namespace MauiNT.Designer.SurfaceHost.Tests;

/// <summary>The view options of a surface: the IsVisible shadow (show hidden elements) and effects rendering.</summary>
public sealed class ViewOptionsTests
{
    static ViewOptionsTests() => Environment.SetEnvironmentVariable("MAUINT_PLATFORM", "headless");

    [Fact]
    public async Task ShowHiddenShadowsIsVisibleFromTheDesignTimeValueOverTheRealOne()
    {
        const string view = """
            <VerticalStackLayout xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                                 xmlns:d="http://schemas.microsoft.com/dotnet/2021/maui/design"
                                 xmlns:mc="http://schemas.openxmlformats.org/markup-compatibility/2006"
                                 mc:Ignorable="d">
              <Label Text="hidden" IsVisible="False"/>
              <Label Text="shown at design time" IsVisible="False" d:IsVisible="True"/>
              <Label Text="hidden at design time" d:IsVisible="False"/>
              <Label Text="eye" IsVisible="False" d:IsHidden="True"/>
              <Label Text="plain"/>
            </VerticalStackLayout>
            """;
        MauiUi ui = await MauiUi.StartAsync();
        (bool[] shown, bool[] hidden, bool changedTwice) = await ui.InvokeAsync(() =>
        {
            SurfaceHostMain.HostSurface surface = SurfaceHostMain.HostSurface.Create(ui, MauiXamlLoader.Load(view, null), path: null);
            try
            {
                bool[] Visible() => [.. Enumerable.Range(1, 5).Select(i => ((VisualElement)surface.Load.Objects[i]).IsVisible)];
                Assert.True(surface.Design!.ShowHidden(true));
                bool[] on = Visible();
                Assert.True(surface.Design.ShowHidden(false));
                bool[] off = Visible();
                return (on, off, surface.Design.ShowHidden(false));
            }
            finally
            {
                ui.Application.Close(surface.Renderer.Host);
            }
        });

        // d:IsHidden (the outline's eye) wins over the toggle.
        Assert.Equal([true, true, true, false, true], shown);
        Assert.Equal([false, true, false, false, true], hidden);
        Assert.False(changedTwice);
    }

    [Fact]
    public async Task EffectsOffDrawsWithoutShadowsAndOnGivesBackEachShadow()
    {
        const string view = """
            <VerticalStackLayout xmlns="http://schemas.microsoft.com/dotnet/2021/maui">
              <VerticalStackLayout.Resources>
                <Style TargetType="Label">
                  <Setter Property="Shadow"><Shadow Brush="Gray" Offset="2,2"/></Setter>
                </Style>
              </VerticalStackLayout.Resources>
              <Border><Border.Shadow><Shadow Brush="Black" Offset="4,4"/></Border.Shadow></Border>
              <Label Text="styled"/>
              <BoxView/>
            </VerticalStackLayout>
            """;
        MauiUi ui = await MauiUi.StartAsync();
        await ui.InvokeAsync(() =>
        {
            SurfaceHostMain.HostSurface surface = SurfaceHostMain.HostSurface.Create(ui, MauiXamlLoader.Load(view, null), path: null);
            try
            {
                var border = (Border)surface.Load.Objects.Values.Single(o => o is Border);
                var label = (Label)surface.Load.Objects.Values.Single(o => o is Label);
                var box = (BoxView)surface.Load.Objects.Values.Single(o => o is BoxView);
                Shadow own = border.Shadow, styled = label.Shadow;
                Assert.NotNull(own);
                Assert.NotNull(styled);

                Assert.True(DesignEffects.Apply(surface.Load.Page, enabled: false));
                Assert.Null(border.Shadow);
                Assert.Null(label.Shadow);
                Assert.False(DesignEffects.Apply(surface.Load.Page, enabled: false));

                Assert.True(DesignEffects.Apply(surface.Load.Page, enabled: true));
                Assert.Same(own, border.Shadow);
                Assert.Same(styled, label.Shadow);
                Assert.Null(box.Shadow);
                Assert.False(DesignEffects.Apply(surface.Load.Page, enabled: true));
            }
            finally
            {
                ui.Application.Close(surface.Renderer.Host);
            }
        });
    }
}
