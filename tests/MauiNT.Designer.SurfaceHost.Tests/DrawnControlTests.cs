// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using MauiNT.Designer.Core.Hosting;
using MauiNT.Designer.Core.Rendering;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Platform.MauiGraphics;
using Microsoft.Maui.Platform.MauiGraphics.Handlers;

namespace MauiNT.Designer.SurfaceHost.Tests;

/// <summary>MAUI NT's drawn controls as the designer renders them: ListView, TableView, 3D rotation, ImageButton.</summary>
public sealed class DrawnControlTests
{
    private const string Xmlns = """xmlns="http://schemas.microsoft.com/dotnet/2021/maui" xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml" """;

    static DrawnControlTests() => Environment.SetEnvironmentVariable("MAUINT_PLATFORM", "headless");

    [Fact]
    public async Task AListViewDrawsItsViewCellsInRowsOfRowHeight()
    {
        PixelBuffer picture = await RenderAsync($"""
            <Grid {Xmlns} WidthRequest="300" HeightRequest="300" BackgroundColor="White">
              <ListView RowHeight="40" SeparatorVisibility="None">
                <ListView.ItemsSource><x:Array Type="{"{x:Type x:String}"}"><x:String>Red</x:String><x:String>Lime</x:String><x:String>Blue</x:String></x:Array></ListView.ItemsSource>
                <ListView.ItemTemplate><DataTemplate><ViewCell><BoxView Color="{"{Binding .}"}"/></ViewCell></DataTemplate></ListView.ItemTemplate>
              </ListView>
            </Grid>
            """, 300, 300);

        Assert.Equal((0, 0, 0xFF, 0xFF), Pixel(picture, 150, 20));
        Assert.Equal((0, 0xFF, 0, 0xFF), Pixel(picture, 150, 60));
        Assert.Equal((0xFF, 0, 0, 0xFF), Pixel(picture, 150, 100));
        Assert.Equal(White, Pixel(picture, 150, 140));
    }

    [Fact]
    public async Task AListViewWithoutATemplateShowsEachItemsTextAndHighlightsTheSelectedOne()
    {
        string xaml = $"""
            <Grid {Xmlns} WidthRequest="300" HeightRequest="300" BackgroundColor="White">
              <ListView RowHeight="50" SeparatorVisibility="None" SelectedItem="Two">
                <ListView.ItemsSource><x:Array Type="{"{x:Type x:String}"}"><x:String>One</x:String><x:String>Two</x:String><x:String>Three</x:String></x:Array></ListView.ItemsSource>
              </ListView>
            </Grid>
            """;
        PixelBuffer picture = await RenderAsync(xaml, 300, 300);

        // Text in each of the three rows (dark pixels on the line through it), none below them, and no placeholder.
        Assert.True(DarkPixels(picture, 25) > 0);
        Assert.True(DarkPixels(picture, 75) > 0);
        Assert.True(DarkPixels(picture, 125) > 0);
        Assert.Equal(0, DarkPixels(picture, 200));
        // The selected row ("Two") is highlighted to its right end; the others are not.
        Assert.Equal(White, Pixel(picture, 290, 25));
        Assert.NotEqual(White, Pixel(picture, 290, 75));
        Assert.Equal(White, Pixel(picture, 290, 125));
    }

    [Fact]
    public async Task TappingAListViewRowSelectsItsItemAndRaisesItemTapped()
    {
        string file = Write($"""
            <Grid {Xmlns} WidthRequest="300" HeightRequest="300">
              <ListView RowHeight="40">
                <ListView.ItemsSource><x:Array Type="{"{x:Type x:String}"}"><x:String>One</x:String><x:String>Two</x:String></x:Array></ListView.ItemsSource>
              </ListView>
            </Grid>
            """);
        try
        {
            MauiUi ui = await MauiUi.StartAsync();
            (object? selected, object? tapped, int rows) = await ui.InvokeAsync(() =>
            {
                (SurfaceHostMain.HostSurface? surface, _) = SurfaceHostMain.Open(ui, file);
                surface!.Renderer.Render(Viewport(300, 300));
#pragma warning disable CS0618 // ListView is obsolete
                ListView list = surface.Load.Objects.Values.OfType<ListView>().Single();
#pragma warning restore CS0618
                object? tappedItem = null;
                list.ItemTapped += (_, e) => tappedItem = e.Item;
                var node = (MgView)list.Handler!.PlatformView!;
                MgCellContainer[] containers = node.Children.OfType<MgCellContainer>().OrderBy(c => c.Frame.Y).ToArray();
                containers[1].Semantics.Tap!();
                return (list.SelectedItem, tappedItem, containers.Length);
            });

            Assert.Equal(2, rows);
            Assert.Equal("Two", selected);
            Assert.Equal("Two", tapped);
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Fact]
    public async Task AGroupedListViewDrawsAHeaderBeforeEachGroupAndTheHeaderAndFooterViews()
    {
        PixelBuffer picture = await RenderAsync($"""
            <Grid {Xmlns} WidthRequest="300" HeightRequest="400" BackgroundColor="White">
              <ListView IsGroupingEnabled="True" RowHeight="40" SeparatorVisibility="None">
                <ListView.Header><BoxView Color="Red" HeightRequest="30"/></ListView.Header>
                <ListView.Footer><BoxView Color="Blue" HeightRequest="30"/></ListView.Footer>
                <ListView.GroupHeaderTemplate><DataTemplate><ViewCell><BoxView Color="Lime"/></ViewCell></DataTemplate></ListView.GroupHeaderTemplate>
                <ListView.ItemsSource>
                  <x:Array Type="{"{x:Type x:Object}"}">
                    <x:Array Type="{"{x:Type x:String}"}"><x:String>A1</x:String></x:Array>
                    <x:Array Type="{"{x:Type x:String}"}"><x:String>B1</x:String></x:Array>
                  </x:Array>
                </ListView.ItemsSource>
              </ListView>
            </Grid>
            """, 300, 400);

        // Header 0-30, group A's header 30-70 and item 70-110, group B's header 110-150 and item 150-190, footer 190-220.
        Assert.Equal((0, 0, 0xFF, 0xFF), Pixel(picture, 150, 15));
        Assert.Equal((0, 0xFF, 0, 0xFF), Pixel(picture, 150, 50));
        Assert.True(DarkPixels(picture, 90) > 0);
        Assert.Equal((0, 0xFF, 0, 0xFF), Pixel(picture, 150, 130));
        Assert.True(DarkPixels(picture, 170) > 0);
        Assert.Equal((0xFF, 0, 0, 0xFF), Pixel(picture, 150, 205));
        Assert.Equal(White, Pixel(picture, 150, 300));
    }

    [Fact]
    public async Task ATableViewDrawsItsSectionsTitlesAndCells()
    {
        PixelBuffer picture = await RenderAsync($"""
            <Grid {Xmlns} WidthRequest="300" HeightRequest="300" BackgroundColor="White">
              <TableView RowHeight="40" Intent="Settings">
                <TableRoot>
                  <TableSection Title="Colors">
                    <ViewCell><BoxView Color="Red"/></ViewCell>
                    <SwitchCell Text="Switch" On="True"/>
                  </TableSection>
                </TableRoot>
              </TableView>
            </Grid>
            """, 300, 300);

        // The title over the first cell: text, then the red cell (not at the top), then the switch row.
        int red = Enumerable.Range(0, 300).First(y => Pixel(picture, 150, y) == (0, 0, 0xFF, 0xFF));
        Assert.InRange(red, 20, 60);
        Assert.Contains(Enumerable.Range(0, red), y => DarkPixels(picture, y) > 0 || NonWhitePixels(picture, y) > 0);
        Assert.Equal((0, 0, 0xFF, 0xFF), Pixel(picture, 150, red + 38));
        Assert.True(Enumerable.Range(red + 42, 36).Max(y => NonWhitePixels(picture, y)) > 20);
    }

    [Fact]
    public async Task RotationXAndRotationYForeshortenTheViewAboutItsAnchor()
    {
        PixelBuffer picture = await RenderAsync($"""
            <AbsoluteLayout {Xmlns} WidthRequest="300" HeightRequest="200" BackgroundColor="White">
              <BoxView Color="Red" AbsoluteLayout.LayoutBounds="20,50,100,100" RotationX="60"/>
              <BoxView Color="Blue" AbsoluteLayout.LayoutBounds="160,50,100,100" RotationY="60"/>
            </AbsoluteLayout>
            """, 300, 200);

        // cos 60° = 0.5: the red box is 100 wide and 50 high (y 75-125), the blue one 50 wide (x 185-235) and 100 high.
        Assert.Equal((0, 0, 0xFF, 0xFF), Pixel(picture, 70, 100));
        Assert.Equal((0, 0, 0xFF, 0xFF), Pixel(picture, 25, 80));
        Assert.Equal(White, Pixel(picture, 70, 60));
        Assert.Equal(White, Pixel(picture, 70, 140));
        Assert.Equal((0xFF, 0, 0, 0xFF), Pixel(picture, 210, 55));
        Assert.Equal(White, Pixel(picture, 170, 100));
        Assert.Equal(White, Pixel(picture, 250, 100));
    }

    [Fact]
    public async Task AnImageButtonsCornerRadiusRoundsItsBackgroundAndItsBorderIsDrawn()
    {
        PixelBuffer picture = await RenderAsync($"""
            <AbsoluteLayout {Xmlns} WidthRequest="200" HeightRequest="100" BackgroundColor="White">
              <ImageButton AbsoluteLayout.LayoutBounds="20,20,60,60" BackgroundColor="Red" CornerRadius="30"/>
              <ImageButton AbsoluteLayout.LayoutBounds="120,20,60,60" BackgroundColor="Red" BorderColor="Blue" BorderWidth="4" CornerRadius="10"/>
            </AbsoluteLayout>
            """, 200, 100);

        // A circle: red in the middle and at the edges' midpoints, white in the corners.
        Assert.Equal((0, 0, 0xFF, 0xFF), Pixel(picture, 50, 50));
        Assert.Equal((0, 0, 0xFF, 0xFF), Pixel(picture, 22, 50));
        Assert.Equal(White, Pixel(picture, 23, 23));
        Assert.Equal(White, Pixel(picture, 77, 77));
        // The bordered one: blue along the edge, red inside, white beyond the rounded corner.
        Assert.Equal((0xFF, 0, 0, 0xFF), Pixel(picture, 121, 50));
        Assert.Equal((0, 0, 0xFF, 0xFF), Pixel(picture, 150, 50));
        Assert.Equal(White, Pixel(picture, 120, 20));
    }

    private static readonly (byte B, byte G, byte R, byte A) White = (0xFF, 0xFF, 0xFF, 0xFF);

    private static async Task<PixelBuffer> RenderAsync(string xaml, double width, double height)
    {
        string file = Write(xaml);
        try
        {
            MauiUi ui = await MauiUi.StartAsync();
            return await ui.InvokeAsync(() =>
            {
                (SurfaceHostMain.HostSurface? surface, string? error) = SurfaceHostMain.Open(ui, file);
                Assert.True(surface is not null, error);
                return surface!.Renderer.Render(Viewport(width, height));
            });
        }
        finally
        {
            File.Delete(file);
        }
    }

    private static string Write(string xaml)
    {
        string file = Path.Combine(Path.GetTempPath(), $"drawn-{Guid.NewGuid():N}.xaml");
        File.WriteAllText(file, xaml);
        return file;
    }

    private static RenderViewport Viewport(double width, double height) =>
        new() { Zoom = 1, Dpr = 1, ScrollX = 0, ScrollY = 0, Width = width, Height = height };

    private static (byte B, byte G, byte R, byte A) Pixel(PixelBuffer buffer, int x, int y)
    {
        int i = ((y * buffer.Width) + x) * 4;
        return (buffer.Pixels[i], buffer.Pixels[i + 1], buffer.Pixels[i + 2], buffer.Pixels[i + 3]);
    }

    private static int DarkPixels(PixelBuffer buffer, int y) =>
        Enumerable.Range(0, buffer.Width).Count(x => Pixel(buffer, x, y) is { R: < 120, G: < 120, B: < 120 });

    private static int NonWhitePixels(PixelBuffer buffer, int y) =>
        Enumerable.Range(0, buffer.Width).Count(x => Pixel(buffer, x, y) is { R: < 230 } or { G: < 230 } or { B: < 230 });
}
