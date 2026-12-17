// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using MauiNT.Designer.Core.Hosting;
using MauiNT.Designer.Core.Rendering;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;

namespace MauiNT.Designer.SurfaceHost.Tests;

/// <summary>MAUI NT in the surface host: one UI thread for the process, as in the host.</summary>
public sealed class SurfaceHostTests
{
    private const string Page = """
        <ContentPage xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                     xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
                     xmlns:d="http://schemas.microsoft.com/dotnet/2021/maui/design"
                     xmlns:mc="http://schemas.openxmlformats.org/markup-compatibility/2006"
                     mc:Ignorable="d" d:DesignWidth="400" d:DesignHeight="300"
                     x:Class="Sample.MainPage" BackgroundColor="White">
          <VerticalStackLayout Padding="20" Spacing="10">
            <Label Text="Title" d:Text="Design title" />
            <Button x:Name="Ok" Text="OK" WidthRequest="100" HorizontalOptions="Start" Clicked="OnOk" />
            <Grid ColumnDefinitions="*,*" HeightRequest="50">
              <BoxView Color="Red" />
              <BoxView Grid.Column="1" Color="Blue" />
            </Grid>
          </VerticalStackLayout>
        </ContentPage>
        """;

    static SurfaceHostTests() => Environment.SetEnvironmentVariable("MAUINT_PLATFORM", "headless");

    [Fact]
    public async Task EveryElementGetsItsObjectAndTheDesignSize()
    {
        MauiUi ui = await MauiUi.StartAsync();
        LoadedDocument load = await ui.InvokeAsync(() => MauiXamlLoader.Load(Page, null));

        Assert.Empty(load.Diagnostics); // the Clicked handler names the x:Class, which the designer does not create
        Assert.Equal((400d, 300d), load.Size);
        Assert.IsType<ContentPage>(load.Objects[0]);
        Assert.IsType<VerticalStackLayout>(load.Objects[1]);
        Assert.Equal("Design title", Assert.IsType<Label>(load.Objects[2]).Text); // d:Text wins on the surface
        Assert.Equal("OK", Assert.IsType<Button>(load.Objects[3]).Text);
        Assert.IsType<Grid>(load.Objects[4]);
        Assert.Equal(Colors.Blue, Assert.IsType<BoxView>(load.Objects[6]).Color);
    }

    [Fact]
    public async Task AViewRootAtDesignSizeAutoTakesItsOwnSize()
    {
        // No d:DesignWidth/Height and no WidthRequest/HeightRequest: the window is the card's size, not 1024×768, so its
        // badge is not stretched to the window's height.
        const string Card = """
            <ContentView xmlns="http://schemas.microsoft.com/dotnet/2021/maui">
              <HorizontalStackLayout Spacing="8" Padding="12">
                <Label Text="Order" />
                <Border Padding="6,2"><Label Text="Pending" /></Border>
              </HorizontalStackLayout>
            </ContentView>
            """;
        MauiUi ui = await MauiUi.StartAsync();
        (double Width, double Height) size = await ui.InvokeAsync(() =>
        {
            SurfaceHostMain.HostSurface surface = SurfaceHostMain.HostSurface.Create(ui, MauiXamlLoader.Load(System.Text.Encoding.UTF8.GetBytes(Card), null), null);
            try
            {
                return surface.Load.Size;
            }
            finally
            {
                ui.Application.Close(surface.Renderer.Host);
            }
        });

        Assert.InRange(size.Width, 40, 400);
        Assert.InRange(size.Height, 20, 120);
    }

    [Fact]
    public async Task LayoutIsInWindowCoordinatesWithParents()
    {
        MauiUi ui = await MauiUi.StartAsync();
        HostElementLayout[] layout = await ui.InvokeAsync(() =>
        {
            (SurfaceHostMain.HostSurface? surface, _) = SurfaceHostMain.Open(ui, "sample:basic");
            surface!.Renderer.UpdateLayout();
            return LayoutCapture.Capture(surface.Load);
        });

        HostElementLayout root = layout.Single(e => e.Index == 0);
        Assert.Equal(-1, root.ParentIndex);
        Assert.Equal((0d, 0d, 800d, 600d), (root.X, root.Y, root.Width, root.Height));

        HostElementLayout grid = layout.Single(e => e.TypeName == "Grid");
        Assert.Equal(HostContainerKind.Grid, grid.Container);
        HostElementLayout absolute = layout.Single(e => e.TypeName == "AbsoluteLayout");
        Assert.Equal(HostContainerKind.Canvas, absolute.Container);
        Assert.True(absolute.FreeForm);
        Assert.Equal(grid.Index, absolute.ParentIndex);

        // AbsoluteLayout.LayoutBounds="24,24,160,100" inside the right column's 24-unit margin.
        HostElementLayout rectangle = layout.Single(e => e.TypeName == "Rectangle");
        Assert.Equal(absolute.Index, rectangle.ParentIndex);
        Assert.Equal(absolute.X + 24, rectangle.X, 3);
        Assert.Equal(absolute.Y + 24, rectangle.Y, 3);
        Assert.Equal((160d, 100d), (rectangle.Width, rectangle.Height));
    }

    [Fact]
    public async Task ZoomScalesPixelsAndScrollMovesThem()
    {
        MauiUi ui = await MauiUi.StartAsync();
        (PixelBuffer full, PixelBuffer zoomed, PixelBuffer scrolled) = await ui.InvokeAsync(() =>
        {
            (SurfaceHostMain.HostSurface? surface, _) = SurfaceHostMain.Open(ui, "sample:basic");
            SurfaceRenderer renderer = surface!.Renderer;
            return (
                renderer.Render(Viewport(1, 0, 0, 800, 600)),
                renderer.Render(Viewport(2, 0, 0, 800, 600)),
                renderer.Render(Viewport(1, 400, 0, 400, 600)));
        });

        Assert.Equal((800, 600), (full.Width, full.Height));
        Assert.Equal((800, 600), (zoomed.Width, zoomed.Height));

        // The orange ellipse's centre (AbsoluteLayout at 424,24; ellipse at 180,160, 120 wide) is at (664, 244).
        Assert.Equal(Orange, Pixel(full, 664, 244));
        Assert.Equal(Orange, Pixel(scrolled, 264, 244));
        // At 2x the "Customer" title (around y = 36 at 1x) is drawn around y = 72: dark text pixels on that row.
        Assert.True(DarkPixels(zoomed, 72) > DarkPixels(full, 72));
    }

    [Theory]
    [InlineData("\r\n")]
    [InlineData("\r")]
    public async Task EveryElementGetsItsObjectWhateverTheLineEndings(string newline)
    {
        MauiUi ui = await MauiUi.StartAsync();
        LoadedDocument load = await ui.InvokeAsync(() => MauiXamlLoader.Load(Page.ReplaceLineEndings(newline), null));

        Assert.Empty(load.Diagnostics);
        Assert.IsType<Label>(load.Objects[2]);
        Assert.IsType<BoxView>(load.Objects[6]);
    }

    [Fact]
    public async Task AStructureTheParserRejectsIsADiagnosticNotAnException()
    {
        const string twice = """
            <ContentView xmlns="http://schemas.microsoft.com/dotnet/2021/maui">
              <Label><Label.Text>a</Label.Text><Label.Text>b</Label.Text></Label>
            </ContentView>
            """;
        MauiUi ui = await MauiUi.StartAsync();
        LoadedDocument load = await ui.InvokeAsync(() => MauiXamlLoader.Load(twice, null));

        Assert.NotEmpty(load.Diagnostics);
        Assert.NotNull(load.Page);
    }

    [Fact]
    public async Task AFrameDrawsItsBorderColorWithRoundedCorners()
    {
        // MAUI NT drew a Frame with the Border handler, whose stroke mapper never ran for it (a Frame is no IBorderView).
        string file = Path.Combine(Path.GetTempPath(), $"frame-{Guid.NewGuid():N}.xaml");
        File.WriteAllText(file, """
            <Grid xmlns="http://schemas.microsoft.com/dotnet/2021/maui" WidthRequest="300" HeightRequest="200" BackgroundColor="White" Padding="40">
                <Frame BorderColor="Red" BackgroundColor="LightYellow"/>
            </Grid>
            """);
        try
        {
            MauiUi ui = await MauiUi.StartAsync();
            PixelBuffer frame = await ui.InvokeAsync(() =>
            {
                (SurfaceHostMain.HostSurface? surface, _) = SurfaceHostMain.Open(ui, file);
                return surface!.Renderer.Render(Viewport(1, 0, 0, 300, 200));
            });

            // A one-unit red stroke on the left edge, the yellow inside it, and a rounded (white) corner.
            Assert.Equal((0, 0, 0xFF, 0xFF), Pixel(frame, 40, 100));
            Assert.Equal((0xE0, 0xFF, 0xFF, 0xFF), Pixel(frame, 60, 100));
            Assert.Equal((0xFF, 0xFF, 0xFF, 0xFF), Pixel(frame, 40, 40));
        }
        finally
        {
            File.Delete(file);
        }
    }

    // A shadow too large to blur at full resolution with its margins (16M pixels: a wide blur on a large display) is
    // blurred at a lower one and drawn scaled up; it was not drawn at all.
    [Fact]
    public async Task ALargeShadowIsDrawn()
    {
        string file = Path.Combine(Path.GetTempPath(), $"shadow-{Guid.NewGuid():N}.xaml");
        File.WriteAllText(file, """
            <Grid xmlns="http://schemas.microsoft.com/dotnet/2021/maui" WidthRequest="4000" HeightRequest="4000" BackgroundColor="White" Padding="200">
                <BoxView Color="White">
                    <BoxView.Shadow><Shadow Brush="Black" Radius="200" Opacity="1" Offset="0,0" /></BoxView.Shadow>
                </BoxView>
            </Grid>
            """);
        try
        {
            MauiUi ui = await MauiUi.StartAsync();
            PixelBuffer frame = await ui.InvokeAsync(() =>
            {
                (SurfaceHostMain.HostSurface? surface, _) = SurfaceHostMain.Open(ui, file);
                try
                {
                    return surface!.Renderer.Render(Viewport(1, 0, 0, 4000, 4000));
                }
                finally
                {
                    ui.Application.Close(surface!.Renderer.Host);
                }
            });

            // Beside the box, inside the blur's margin, the white background is darkened by the shadow.
            (byte b, byte g, byte r, _) = Pixel(frame, 190, 2000);
            Assert.True(r < 0xF0 && g < 0xF0 && b < 0xF0, $"No shadow beside the box: {r},{g},{b}.");
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Fact]
    public async Task AroundTheWindowThePictureIsTransparent()
    {
        MauiUi ui = await MauiUi.StartAsync();
        PixelBuffer half = await ui.InvokeAsync(() =>
        {
            (SurfaceHostMain.HostSurface? surface, _) = SurfaceHostMain.Open(ui, "sample:basic");
            return surface!.Renderer.Render(Viewport(0.5, 0, 0, 800, 600));
        });

        // The 800x600 window covers 400x300 at 50%: inside it is opaque, beyond it the artboard shows through.
        Assert.Equal(0xFF, Pixel(half, 10, 290).A);
        Assert.Equal(0, Pixel(half, 600, 450).A);
    }

    [Fact]
    public async Task AScrollViewScrollsWithinItsContentFromAnyElementInIt()
    {
        const string tall = """
            <ContentView xmlns="http://schemas.microsoft.com/dotnet/2021/maui" WidthRequest="200" HeightRequest="200">
              <ScrollView HeightRequest="200">
                <VerticalStackLayout>
                  <BoxView Color="Red" HeightRequest="300" />
                  <BoxView Color="Blue" HeightRequest="300" />
                </VerticalStackLayout>
              </ScrollView>
            </ContentView>
            """;
        MauiUi ui = await MauiUi.StartAsync();
        (bool moved, double y, bool clamped, double end, bool again) = await ui.InvokeAsync(() =>
        {
            LoadedDocument load = MauiXamlLoader.Load(tall, null);
            SurfaceHostMain.HostSurface surface = SurfaceHostMain.HostSurface.Create(ui, load, null);
            surface.Renderer.UpdateLayout();
            var scroll = (ScrollView)load.Objects[1];
            bool first = SurfaceHostMain.Scroll(surface, 3, 0, 150); // from the first BoxView inside it
            double afterFirst = scroll.ScrollY;
            bool second = SurfaceHostMain.Scroll(surface, 1, 0, 10_000);
            double afterSecond = scroll.ScrollY;
            return (first, afterFirst, second, afterSecond, SurfaceHostMain.Scroll(surface, 1, 0, 50));
        });

        Assert.True(moved);
        Assert.Equal(150, y);
        Assert.True(clamped);
        Assert.Equal(400, end); // 600 of content in 200
        Assert.False(again);    // at the end already
    }

    [Fact]
    public async Task TextViewsReportTheBaselineOfTheirFirstLineFromTheirTop()
    {
        const string form = """
            <AbsoluteLayout xmlns="http://schemas.microsoft.com/dotnet/2021/maui" WidthRequest="400" HeightRequest="300">
              <Label AbsoluteLayout.LayoutBounds="0,0,AutoSize,AutoSize" Text="Name:" />
              <Label AbsoluteLayout.LayoutBounds="0,50,AutoSize,AutoSize" Padding="5" Text="Name:" />
              <Entry AbsoluteLayout.LayoutBounds="100,0,160,AutoSize" Text="Hello" />
              <Button AbsoluteLayout.LayoutBounds="100,60,100,60" Text="OK" />
              <Border AbsoluteLayout.LayoutBounds="0,150,100,60" Padding="10" StrokeThickness="0">
                <Label Text="Inside" />
              </Border>
              <BoxView AbsoluteLayout.LayoutBounds="200,150,40,40" />
              <Picker AbsoluteLayout.LayoutBounds="250,150,140,AutoSize" Title="Pick" />
            </AbsoluteLayout>
            """;
        MauiUi ui = await MauiUi.StartAsync();
        HostElementLayout[] layout = await ui.InvokeAsync(() =>
        {
            LoadedDocument load = MauiXamlLoader.Load(form, null);
            SurfaceHostMain.HostSurface surface = SurfaceHostMain.HostSurface.Create(ui, load, null);
            try
            {
                surface.Renderer.UpdateLayout();
                return LayoutCapture.Capture(load, surface.Design);
            }
            finally
            {
                ui.Application.Close(surface.Renderer.Host);
            }
        });

        double label = layout.Single(e => e.Index == 1).Baseline!.Value;
        Assert.InRange(label, 5, layout.Single(e => e.Index == 1).Height);
        // The padding moves the text down by 5.
        Assert.Equal(label + 5, layout.Single(e => e.Index == 2).Baseline!.Value, 2);
        // An Entry centres its line: the baseline is below the label's, inside its box.
        HostElementLayout entry = layout.Single(e => e.Index == 3);
        Assert.InRange(entry.Baseline!.Value, label, entry.Height);
        // A Button centres its text in a 60-high box.
        Assert.InRange(layout.Single(e => e.Index == 4).Baseline!.Value, 30, 45);
        // A Border's baseline is its Label's, under its padding.
        Assert.Equal(label + 10, layout.Single(e => e.Index == 5).Baseline!.Value, 2);
        Assert.Null(layout.Single(e => e.Index == 7).Baseline);
        Assert.NotNull(layout.Single(e => e.Index == 8).Baseline);
    }

    [Fact]
    public async Task AGridReportsItsColumnRowAndCellEdgesInRootCoordinatesWhenNested()
    {
        const string nested = """
            <ContentView xmlns="http://schemas.microsoft.com/dotnet/2021/maui" WidthRequest="400" HeightRequest="300">
              <VerticalStackLayout Padding="10">
                <BoxView HeightRequest="20" />
                <Border Padding="5" StrokeThickness="0">
                  <Grid ColumnDefinitions="100,*" RowDefinitions="40,Auto" ColumnSpacing="4" RowSpacing="2" HeightRequest="100">
                    <BoxView Grid.Column="1" Grid.Row="1" HeightRequest="30" WidthRequest="20" HorizontalOptions="Start" />
                    <BoxView Grid.ColumnSpan="5" />
                  </Grid>
                </Border>
              </VerticalStackLayout>
            </ContentView>
            """;
        MauiUi ui = await MauiUi.StartAsync();
        HostElementLayout[] layout = await ui.InvokeAsync(() =>
        {
            LoadedDocument load = MauiXamlLoader.Load(nested, null);
            SurfaceHostMain.HostSurface surface = SurfaceHostMain.HostSurface.Create(ui, load, null);
            surface.Renderer.UpdateLayout();
            return LayoutCapture.Capture(load, surface.Design);
        });

        HostElementLayout grid = layout.Single(e => e.TypeName == "Grid");
        // The Grid sits inside the stack's padding (10), under the 20-high BoxView and inside the Border's padding (5).
        Assert.Equal([15, 35, 370, 100], new[] { grid.X, grid.Y, grid.Width, grid.Height });
        Assert.Equal([15, 119, 385], grid.Columns!); // left edges (spacing 4 before the second), then the right edge
        Assert.Equal([35, 77, 107], grid.Rows!);
        Assert.Equal([119, 77, 266, 30], layout.Single(e => e.Index == 5).Cell!);
        // A span past the last column is clamped to the grid.
        Assert.Equal([15, 35, 370, 40], layout.Single(e => e.Index == 6).Cell!);
        Assert.Equal([119, 77, 20, 30], layout.Single(e => e.Index == 5) is var child ? new[] { child.X, child.Y, child.Width, child.Height } : null);
        Assert.Null(layout.Single(e => e.TypeName == "Border").Cell);

        // The Grid is aligned in the Border's content box (its alignment pins); every view has smart-tag actions.
        Assert.Equal([15, 35, 370, 100], grid.Cell!);
        Assert.All(layout, e => Assert.True(e.HasActions));
    }

    [Fact]
    public async Task ACustomControlFromTheProjectAssemblyIsCreatedForAnUnqualifiedClrNamespace()
    {
        const string view = """
            <ContentView xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                         xmlns:local="clr-namespace:MauiNT.Designer.SurfaceHost.Tests"
                         WidthRequest="200" HeightRequest="100">
              <local:TestBadge Caption="New" />
            </ContentView>
            """;
        MauiUi ui = await MauiUi.StartAsync();
        System.Reflection.Assembly? previous = MauiXamlLoader.LocalAssembly;
        MauiXamlLoader.LocalAssembly = typeof(TestBadge).Assembly;
        try
        {
            (object? created, string? caption, int problems) = await ui.InvokeAsync(() =>
            {
                LoadedDocument load = MauiXamlLoader.Load(view, null);
                return (load.Objects.GetValueOrDefault(1), (load.Objects.GetValueOrDefault(1) as TestBadge)?.Caption, load.Diagnostics.Count(d => d.IsError));
            });

            Assert.IsType<TestBadge>(created);
            Assert.Equal("New", caption);
            Assert.Equal(0, problems);
        }
        finally
        {
            MauiXamlLoader.LocalAssembly = previous;
        }
    }

    [Fact]
    public async Task AnElementThatCannotBeCreatedIsAPlaceholderInItsPlaceWithTheProblemOnIt()
    {
        const string view = """
            <Grid xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                  xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
                  RowDefinitions="40,*" WidthRequest="400" HeightRequest="300">
              <Button Text="OK"/>
              <FancyGauge x:Name="gauge" Grid.Row="1" Value="3" Margin="5">
                <Label Text="Inside"/>
              </FancyGauge>
              <Label Text="After" Grid.Row="1" Foo="1"/>
            </Grid>
            """;
        MauiUi ui = await MauiUi.StartAsync();
        (LoadedDocument load, Rect bounds, string? caption) = await ui.InvokeAsync(() =>
        {
            LoadedDocument load = MauiXamlLoader.Load(view, null);
            SurfaceHostMain.HostSurface surface = SurfaceHostMain.HostSurface.Create(ui, load, path: null);
            surface.Renderer.UpdateLayout();
            var placeholder = (ContentView)load.Objects[2];
            return (load, placeholder.Bounds, ((placeholder.Content as Border)?.Content as Label)?.Text);
        });

        // The placeholder stands for the element, in its row, with its margin; what is inside it is gone.
        Assert.IsType<Button>(load.Objects[1]);
        ContentView gauge = Assert.IsType<ContentView>(load.Objects[2]);
        Assert.Equal(1, Grid.GetRow(gauge));
        Assert.Equal(new Microsoft.Maui.Thickness(5), gauge.Margin);
        Assert.False(load.Objects.ContainsKey(3));
        Assert.Equal("After", Assert.IsType<Label>(load.Objects[4]).Text);
        Assert.Equal("FancyGauge (not loaded)", caption);
        Assert.Equal(45, bounds.Y);

        // Its problem is on the element; the other problems stay where they are in the document.
        HostDiagnostic problem = Assert.Single(load.Diagnostics, d => d.Code == "element-load");
        Assert.Equal("e2", problem.ComponentId);
        Assert.Equal((5, 4), (problem.Line, problem.Column));
        Assert.StartsWith("FancyGauge could not be loaded: ", problem.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("Position", problem.Message, StringComparison.Ordinal);
        HostDiagnostic other = Assert.Single(load.Diagnostics, d => d.Code != "element-load");
        Assert.Equal(8, other.Line);
    }

    [Fact]
    public async Task AFailedResourceIsNoPlaceholder()
    {
        const string view = """
            <VerticalStackLayout xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                                 xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml">
              <VerticalStackLayout.Resources>
                <FancyConverter x:Key="fancy"/>
              </VerticalStackLayout.Resources>
              <Label Text="OK"/>
            </VerticalStackLayout>
            """;
        MauiUi ui = await MauiUi.StartAsync();
        LoadedDocument load = await ui.InvokeAsync(() => MauiXamlLoader.Load(view, null));
        Assert.DoesNotContain(load.Diagnostics, d => d.Code == "element-load");
        Assert.NotEmpty(load.Diagnostics);
        Assert.IsType<Label>(load.Objects[3]);
    }

    private static readonly string RepoRoot = typeof(SurfaceHostTests).Assembly
        .GetCustomAttributes(typeof(System.Reflection.AssemblyMetadataAttribute), false)
        .Cast<System.Reflection.AssemblyMetadataAttribute>().Single(a => a.Key == "RepoRoot").Value!;

    [Fact]
    public async Task TheProjectsAppXamlResourcesApplyToItsDocuments()
    {
        MauiUi ui = await MauiUi.StartAsync();
        string page = Path.Combine(RepoRoot, "samples", "MauiNtApp", "MainPage.xaml");
        LoadedDocument load = await ui.InvokeAsync(() => SurfaceHostMain.Open(ui, page).Surface!.Load);

        // Without the project's assembly (not built by this test) only its custom controls are missing.
        Assert.All(load.Diagnostics, d => Assert.Contains("Type OrderCard not found", d.Message, StringComparison.Ordinal));
        Assert.Equal(Path.Combine(RepoRoot, "samples", "MauiNtApp", "App.xaml"), AppResources.AppliedPath);
        Color primary = Color.FromArgb("#512BD4");
        Assert.Equal(Color.FromArgb("#FAF8FF"), Assert.IsType<ContentPage>(load.Objects[0]).BackgroundColor); // Colors.xaml
        Assert.Equal(28, Assert.IsType<Label>(load.Objects[2]).FontSize);                                     // Styles.xaml, keyed
        Assert.Equal(240, Assert.IsType<Border>(load.Objects[3]).WidthRequest);                               // App.xaml itself
        Assert.Equal(primary, Assert.IsType<Button>(load.Objects[9]).BackgroundColor);                        // implicit style
    }

    [Fact]
    public async Task TheSampleAppShellOpensWithItsFlyoutTabsAndRoutes()
    {
        MauiUi ui = await MauiUi.StartAsync();
        string shell = Path.Combine(RepoRoot, "samples", "MauiNtApp", "AppShell.xaml");
        LoadedDocument load = await ui.InvokeAsync(() => SurfaceHostMain.Open(ui, shell).Surface!.Load);

        Shell root = Assert.IsType<Shell>(load.Objects[0]);
        Assert.Equal(3, root.Items.Count); // the MenuItem is wrapped in a menu shell item, as in MAUI
        Assert.Equal(["orders", "about"], root.Items.Take(2).Select(i => i.Route));
        Assert.Equal(2, root.Items[0].Items.Count); // the Tab and the Settings content
        Assert.Contains(load.Objects.Values, o => o is MenuItem { Text: "Refresh" });
        // Pages behind ContentTemplate come from the project's assembly, not built by this test.
        Assert.All(load.Diagnostics, d => Assert.Matches("type for (local|pages):|Cannot assign property \"ContentTemplate\"|OnRefresh", d.Message));
    }

    [Fact]
    public void AppXamlIsFoundNextToTheProjectFile()
    {
        string app = Path.Combine(RepoRoot, "samples", "MauiNtApp");
        Assert.Equal(Path.Combine(app, "App.xaml"), AppResources.Find(Path.Combine(app, "Resources", "Styles")));

        string bare = Directory.CreateTempSubdirectory("maui-app-").FullName;
        File.WriteAllText(Path.Combine(bare, "Bare.csproj"), "<Project />");
        Directory.CreateDirectory(Path.Combine(bare, "Views"));
        Assert.Null(AppResources.Find(Path.Combine(bare, "Views")));
        Directory.Delete(bare, recursive: true);
    }

    private static readonly (byte B, byte G, byte R, byte A) Orange = (0x00, 0xA5, 0xFF, 0xFF);

    private static RenderViewport Viewport(double zoom, double x, double y, double width, double height) =>
        new() { Zoom = zoom, Dpr = 1, ScrollX = x, ScrollY = y, Width = width, Height = height };

    private static (byte B, byte G, byte R, byte A) Pixel(PixelBuffer buffer, int x, int y)
    {
        int i = ((y * buffer.Width) + x) * 4;
        return (buffer.Pixels[i], buffer.Pixels[i + 1], buffer.Pixels[i + 2], buffer.Pixels[i + 3]);
    }

    private static int DarkPixels(PixelBuffer buffer, int y) =>
        Enumerable.Range(0, buffer.Width).Count(x => Pixel(buffer, x, y) is { R: < 80, G: < 80, B: < 80 });
}

/// <summary>A custom control of the "project" (this assembly) for <see cref="SurfaceHostTests"/>.</summary>
public sealed class TestBadge : ContentView
{
    public string? Caption { get; set; }
}
