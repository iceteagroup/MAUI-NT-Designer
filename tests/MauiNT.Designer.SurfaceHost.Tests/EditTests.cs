// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using MauiNT.Designer.Core.Hosting;

namespace MauiNT.Designer.SurfaceHost.Tests;

/// <summary>
/// Edits in the surface host (HostOperation.Edit, milestone M3): the document is loaded and laid out as on the surface,
/// the edit runs through the built-in designers, and the answer carries the new text, golden.
/// </summary>
public sealed class EditTests
{
    // e0 ContentView 500x400 > e1 AbsoluteLayout > e2 Grid 20,20 200x100 (columns 100,*; rows 40,*) > e3 Button "ok";
    // e4 Button "limited" 260,20 80x30; e5 Rectangle "box" 20,200 100x60; e6 Label "label" 260,80 AutoSize;
    // e7 VerticalStackLayout "stack" 300,150 150 wide > e8 Label "one"; e9 Rectangle "half" proportional.
    private const string View = """
        <ContentView x:Class="Sample.Views.Edit"
                     xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                     xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
                     WidthRequest="500" HeightRequest="400">
            <AbsoluteLayout x:Name="root" BackgroundColor="White">
                <Grid x:Name="grid" AbsoluteLayout.LayoutBounds="20,20,200,100" ColumnDefinitions="100,*" RowDefinitions="40,*">
                    <Button x:Name="ok" Text="OK"/>
                </Grid>
                <Button x:Name="limited" AbsoluteLayout.LayoutBounds="260,20,80,30" Text="Limited"/>
                <Rectangle x:Name="box" AbsoluteLayout.LayoutBounds="20,200,100,60" Fill="SteelBlue"/>
                <Label x:Name="label" AbsoluteLayout.LayoutBounds="260,80,AutoSize,AutoSize" Text="Hello"/>
                <VerticalStackLayout x:Name="stack" AbsoluteLayout.LayoutBounds="300,150,150,AutoSize">
                    <Label x:Name="one" Text="One"/>
                </VerticalStackLayout>
                <Rectangle x:Name="half" AbsoluteLayout.LayoutBounds="0,1,0.5,40" AbsoluteLayout.LayoutFlags="XProportional,YProportional,WidthProportional" Fill="Orange"/>
            </AbsoluteLayout>
        </ContentView>
        """;

    static EditTests() => Environment.SetEnvironmentVariable("MAUINT_PLATFORM", "headless");

    private static Task<HostResponse> RunAsync(string text, HostEdit edit) => RunAsync(text, _ => edit);

    // The edit is made once the document is laid out (from the objects by element index).
    private static async Task<HostResponse> RunAsync(string text, Func<IReadOnlyDictionary<int, object>, HostEdit> edit)
    {
        MauiUi ui = await MauiUi.StartAsync();
        return await ui.InvokeAsync(() =>
        {
            SurfaceHostMain.HostSurface surface = SurfaceHostMain.HostSurface.Create(ui, MauiXamlLoader.Load(text, null), path: null);
            try
            {
                surface.Renderer.UpdateLayout();
                return surface.Design!.Run(1, edit(surface.Load.Objects));
            }
            finally
            {
                ui.Application.Close(surface.Renderer.Host);
            }
        });
    }

    private static string Edited(HostResponse response)
    {
        Assert.True(response.Ok);
        Assert.Null(response.Error);
        return Assert.IsType<string>(response.Text);
    }

    [Fact]
    public async Task AMoveInAnAbsoluteLayoutWritesItsLayoutBounds()
    {
        HostResponse response = await RunAsync(View, new HostEdit { Kind = HostEditKind.Move, Items = [new HostPlacement(5, 70, 210, 100, 60)] });
        Assert.Equal(View.Replace("""<Rectangle x:Name="box" AbsoluteLayout.LayoutBounds="20,200,100,60" """, """<Rectangle x:Name="box" AbsoluteLayout.LayoutBounds="70,210,100,60" """, StringComparison.Ordinal), Edited(response));
        Assert.Equal("Move Rectangle", response.Description);
        Assert.Equal([5], response.Selection!);
    }

    [Fact]
    public async Task AMoveKeepsAutoSizeAndAResizeWritesTheSize()
    {
        // A move keeps the element's size: the label is moved with its own (measured) size.
        HostResponse moved = await RunAsync(View, objects =>
        {
            Microsoft.Maui.Graphics.Rect size = ((Microsoft.Maui.IView)objects[6]).Frame;
            return new HostEdit { Kind = HostEditKind.Move, Items = [new HostPlacement(6, 270, 90, size.Width, size.Height)] };
        });
        string text = Edited(moved);
        Assert.True(text.Contains("""<Label x:Name="label" AbsoluteLayout.LayoutBounds="270,90,AutoSize,AutoSize" Text="Hello"/>""", StringComparison.Ordinal), text);

        HostResponse resized = await RunAsync(View, new HostEdit { Kind = HostEditKind.Resize, Items = [new HostPlacement(4, 260, 20, 120, 30)] });
        Assert.Equal(View.Replace("""AbsoluteLayout.LayoutBounds="260,20,80,30" """, """AbsoluteLayout.LayoutBounds="260,20,120,30" """, StringComparison.Ordinal), Edited(resized));
    }

    [Fact]
    public async Task ProportionalComponentsStayProportional()
    {
        // The layout is 500 wide and 400 high; the element 250 wide (half) and 40 high: x = 0.5 of the 250 left over,
        // y = 0.5 of the 360 left over.
        HostResponse response = await RunAsync(View, new HostEdit { Kind = HostEditKind.Move, Items = [new HostPlacement(9, 125, 180, 250, 40)] });
        Assert.Contains("""AbsoluteLayout.LayoutBounds="0.5,0.5,0.5,40" AbsoluteLayout.LayoutFlags""", Edited(response), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AMoveIntoAGridCellWritesTheCellAndAMarginFromItsCorner()
    {
        // The Grid's second column starts at 20 + 100, its second row at 20 + 40: the box's corner 130,75 is 10,15 into it.
        HostResponse response = await RunAsync(View, new HostEdit { Kind = HostEditKind.Move, Items = [new HostPlacement(5, 130, 75, 60, 30)], Target = 2 });
        string text = Edited(response);
        Assert.Contains("""
                    <Button x:Name="ok" Text="OK"/>
                    <Rectangle x:Name="box" Fill="SteelBlue" Grid.Column="1" Grid.Row="1" Margin="10,15,0,0" HorizontalOptions="Start" VerticalOptions="Start" WidthRequest="60" HeightRequest="30"/>
                </Grid>
        """, text, StringComparison.Ordinal);
        Assert.DoesNotContain("box\" AbsoluteLayout", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AMoveInsideAGridKeepsTheOptionsAndChangesTheMarginAndCell()
    {
        const string grid = """
            <ContentPage xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                         xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml">
                <Grid ColumnDefinitions="100,100" RowDefinitions="50,50" ColumnSpacing="10" WidthRequest="210" HeightRequest="100" HorizontalOptions="Start" VerticalOptions="Start">
                    <BoxView x:Name="box" WidthRequest="40" HeightRequest="20" HorizontalOptions="Start" VerticalOptions="Start" Margin="5"/>
                </Grid>
            </ContentPage>
            """;

        // The second column starts at 110 (100 and the spacing of 10).
        HostResponse response = await RunAsync(grid, new HostEdit { Kind = HostEditKind.Move, Items = [new HostPlacement(2, 120, 60, 40, 20)] });
        Assert.Contains("""<BoxView x:Name="box" WidthRequest="40" HeightRequest="20" HorizontalOptions="Start" VerticalOptions="Start" Margin="10,10,5,5" Grid.Column="1" Grid.Row="1"/>""", Edited(response), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AButtonDroppedIntoAVerticalStackLayoutGoesWhereItIsDroppedWithItsText()
    {
        HostResponse response = await RunAsync(View, new HostEdit
        {
            Kind = HostEditKind.Add,
            Target = 7,
            Items = [new HostPlacement(-1, 310, 140, 0, 0)],
            TypeNamespace = "http://schemas.microsoft.com/dotnet/2021/maui",
            TypeName = "Button",
            DefaultWidth = 96,
            DefaultHeight = 40,
        });
        Assert.Contains("""
                <VerticalStackLayout x:Name="stack" AbsoluteLayout.LayoutBounds="300,150,150,AutoSize">
                    <Button Text="Button" WidthRequest="96" HeightRequest="40"/>
                    <Label x:Name="one" Text="One"/>
        """, Edited(response), StringComparison.Ordinal);
        Assert.Equal("Add Button", response.Description);
        Assert.Equal([8], response.Selection!);
    }

    [Fact]
    public async Task ALabelDroppedIntoTheAbsoluteLayoutGetsItsBounds()
    {
        HostResponse response = await RunAsync(View, new HostEdit
        {
            Kind = HostEditKind.Add,
            Target = 1,
            Items = [new HostPlacement(-1, 40, 300, 0, 0)],
            TypeName = "Label",
            DefaultWidth = 120,
            DefaultHeight = 24,
        });
        Assert.Contains("""
                <Label Text="Label" AbsoluteLayout.LayoutBounds="40,300,120,24"/>
            </AbsoluteLayout>
        """, Edited(response), StringComparison.Ordinal);
    }

    [Fact]
    public async Task APasteGoesInTenUnitsFurtherWithANameOfItsOwn()
    {
        HostResponse response = await RunAsync(View, new HostEdit
        {
            Kind = HostEditKind.Paste,
            Target = 1,
            Paste = [new HostPasteItem("""<Rectangle x:Name="box" AbsoluteLayout.LayoutBounds="20,200,100,60" Fill="SteelBlue"/>""", [20, 200, 100, 60])],
        });
        Assert.Contains("""
                <Rectangle x:Name="box1" AbsoluteLayout.LayoutBounds="30,210,100,60" Fill="SteelBlue"/>
            </AbsoluteLayout>
        """, Edited(response), StringComparison.Ordinal);
        Assert.Equal([10], response.Selection!);
    }

    [Fact]
    public async Task APasteIntoAStackLayoutLosesTheAbsoluteLayoutsBounds()
    {
        HostResponse response = await RunAsync(View, new HostEdit
        {
            Kind = HostEditKind.Paste,
            Target = 7,
            Paste = [new HostPasteItem("""<Rectangle x:Name="box" AbsoluteLayout.LayoutBounds="20,200,100,60" Fill="SteelBlue"/>""", [20, 200, 100, 60])],
        });
        Assert.Contains("""
                    <Label x:Name="one" Text="One"/>
                    <Rectangle x:Name="box1" Fill="SteelBlue"/>
                </VerticalStackLayout>
        """, Edited(response), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ACopyToIsOneStepAndLeavesTheOriginal()
    {
        HostResponse response = await RunAsync(View, new HostEdit
        {
            Kind = HostEditKind.CopyTo,
            Indexes = [5],
            Paste = [new HostPasteItem("""<Rectangle x:Name="box" AbsoluteLayout.LayoutBounds="20,200,100,60" Fill="SteelBlue"/>""", [120, 300, 100, 60])],
        });
        string text = Edited(response);
        Assert.Contains("""<Rectangle x:Name="box" AbsoluteLayout.LayoutBounds="20,200,100,60" Fill="SteelBlue"/>""", text, StringComparison.Ordinal);
        Assert.Contains("""<Rectangle x:Name="box1" AbsoluteLayout.LayoutBounds="120,300,100,60" Fill="SteelBlue"/>""", text, StringComparison.Ordinal);
        Assert.Equal("Copy", response.Description);
    }

    [Fact]
    public async Task AReparentMovesTheElementAndDropsTheOldLayoutsProperties()
    {
        HostResponse response = await RunAsync(View, new HostEdit { Kind = HostEditKind.Reparent, Indexes = [6], Target = 7, Position = 0 });
        Assert.Contains("""
                <VerticalStackLayout x:Name="stack" AbsoluteLayout.LayoutBounds="300,150,150,AutoSize">
                    <Label x:Name="label" Text="Hello"/>
                    <Label x:Name="one" Text="One"/>
        """, Edited(response), StringComparison.Ordinal);
    }

    [Fact]
    public async Task SetPropertyWritesTextAndRefusesWhatTheTypeDoesNotHave()
    {
        HostResponse set = await RunAsync(View, new HostEdit { Kind = HostEditKind.SetProperty, Indexes = [4], Name = "Text", Text = "{}{Binding}" });
        Assert.Contains("""<Button x:Name="limited" AbsoluteLayout.LayoutBounds="260,20,80,30" Text="{}{Binding}"/>""", Edited(set), StringComparison.Ordinal);

        HostResponse refused = await RunAsync(View, new HostEdit { Kind = HostEditKind.SetProperty, Indexes = [5], Name = "Content", Text = "x" });
        Assert.True(refused.Ok);
        Assert.Equal("Rectangle has no settable property 'Content'.", refused.Error);
        Assert.Null(refused.Text);

        HostResponse invalid = await RunAsync(View, new HostEdit { Kind = HostEditKind.SetProperty, Indexes = [4], Name = "WidthRequest", Text = "wide" });
        Assert.Equal("'wide' is not a valid Double for WidthRequest.", invalid.Error);
    }

    [Fact]
    public async Task TheDesignSizeIsWrittenWithTheDesignNamespaces()
    {
        const string page = """
            <ContentPage xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                         xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml">
                <Label Text="Hi"/>
            </ContentPage>
            """;
        HostResponse response = await RunAsync(page, new HostEdit { Kind = HostEditKind.SetDesignSize, Target = 0, Text = "390,844" });
        Assert.Equal("""
            <ContentPage xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                         xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
                         xmlns:d="http://schemas.microsoft.com/dotnet/2021/maui/design"
                         xmlns:mc="http://schemas.openxmlformats.org/markup-compatibility/2006"
                         mc:Ignorable="d"
                         d:DesignWidth="390"
                         d:DesignHeight="844">
                <Label Text="Hi"/>
            </ContentPage>
            """, Edited(response));
    }

    [Fact]
    public async Task AGridTrackEditKeepsTheCompactForm()
    {
        // Column 1 of the Grid (x 120..220, *) split at x 170.
        HostResponse response = await RunAsync(View, new HostEdit { Kind = HostEditKind.GridTrack, Target = 2, Track = new HostTrack(false, "insert", 170, 0, 0) });
        Assert.Equal(View.Replace("ColumnDefinitions=\"100,*\"", "ColumnDefinitions=\"100,50*,50*\"", StringComparison.Ordinal), Edited(response));
        Assert.Equal("Add column", response.Description);
    }

    [Fact]
    public async Task TextEditFindsAButtonsTextAndRefusesAGrid()
    {
        MauiUi ui = await MauiUi.StartAsync();
        (HostResponse button, string? grid) = await ui.InvokeAsync(() =>
        {
            SurfaceHostMain.HostSurface surface = SurfaceHostMain.HostSurface.Create(ui, MauiXamlLoader.Load(View, null), path: null);
            try
            {
                surface.Renderer.UpdateLayout();
                string? refused = null;
                try
                {
                    surface.Design!.TextEdit(2, 2);
                }
                catch (ArgumentException e)
                {
                    refused = e.Message;
                }

                return (surface.Design!.TextEdit(1, 4), refused);
            }
            finally
            {
                ui.Application.Close(surface.Renderer.Host);
            }
        });

        HostTextEdit edit = Assert.IsType<HostTextEdit>(button.TextEdit);
        Assert.Equal(("Text", "Limited"), (edit.Property, edit.Text));
        Assert.Equal((260d, 20d, 80d, 30d), (edit.X, edit.Y, edit.Width, edit.Height));
        Assert.Equal("Grid has no text to edit on the surface.", grid);
    }
}
