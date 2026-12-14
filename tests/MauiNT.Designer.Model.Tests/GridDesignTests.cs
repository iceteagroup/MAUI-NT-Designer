// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using MauiNT.Designer.Core.Hosting;
using MauiNT.Designer.Design;
using MauiNT.Designer.Extensibility.Model;

namespace MauiNT.Designer.Model.Tests;

/// <summary>
/// M4: a Grid's rows and columns as the rails edit them (insert, insert next to, move, delete, resize, size kind), in
/// both forms MAUI writes them, and the alignment pins, through the surface host's edits on live laid-out documents.
/// </summary>
public sealed class GridDesignTests
{
    // AbsoluteLayout 400x300 > Grid "g" at 20,100 300x150 with columns 100/* and rows 50/* written as property
    // elements (edges at x 20,120,320 and y 100,150,250) > BoxView "cell" in column 1, row 1 (120,150 100x24).
    private const string Form = """
        <AbsoluteLayout xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                        xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
                        WidthRequest="400" HeightRequest="300">
            <Grid x:Name="g" AbsoluteLayout.LayoutBounds="20,100,300,150">
                <Grid.ColumnDefinitions>
                    <ColumnDefinition Width="100"/>
                    <ColumnDefinition/>
                </Grid.ColumnDefinitions>
                <Grid.RowDefinitions>
                    <RowDefinition Height="50"/>
                    <RowDefinition/>
                </Grid.RowDefinitions>
                <BoxView x:Name="cell" Grid.Column="1" Grid.Row="1" HorizontalOptions="Start" VerticalOptions="Start" WidthRequest="100" HeightRequest="24"/>
            </Grid>
            <Grid x:Name="p" AbsoluteLayout.LayoutBounds="20,20,100,40"/>
        </AbsoluteLayout>
        """;

    // The same Grid in the compact form, with a space after the commas, and a Grid with columns only.
    private const string Compact = """
        <AbsoluteLayout xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                        xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
                        WidthRequest="400" HeightRequest="300">
            <Grid x:Name="g" AbsoluteLayout.LayoutBounds="20,100,300,150" ColumnDefinitions="100, *" RowDefinitions="50, *">
                <BoxView x:Name="cell" Grid.Column="1" Grid.Row="1" HorizontalOptions="Start" VerticalOptions="Start" WidthRequest="100" HeightRequest="24"/>
            </Grid>
            <Grid x:Name="half" AbsoluteLayout.LayoutBounds="20,20,100,40" ColumnDefinitions="*,*"/>
        </AbsoluteLayout>
        """;

    // A 400-wide Grid with a 300-wide star column and a 100-wide pixel column; the Label fills the first one less its margin.
    private const string Stretched = """
        <Grid xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
              xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
              WidthRequest="400" HeightRequest="200" ColumnDefinitions="2*,100">
            <Label x:Name="footer" Margin="5" Text="Footer"/>
        </Grid>
        """;

    private static string Golden(string text) => text.ReplaceLineEndings("\n");

    // A rail gesture or menu command on a Grid, through the surface host (one undo step).
    private static HostResponse Track(LiveDocument doc, string grid, bool rows, string action, double position = 0, int index = 0, double size = 0, string? kind = null) =>
        doc.Design.Run(1, new HostEdit { Kind = HostEditKind.GridTrack, Target = grid == "e0" ? 0 : doc.IndexOf(grid), Track = new HostTrack(rows, action, position, index, size, kind) });

    private static string Edited(HostResponse response)
    {
        Assert.True(response.Ok);
        Assert.Null(response.Error);
        return Assert.IsType<string>(response.Text);
    }

    [Fact]
    public Task MovingARowSwapsTheDefinitionsAndTheChildrenAndDeletingAColumnRemovesTheLastDefinition() => LiveDocument.RunAsync(Form, doc =>
    {
        // Rows 50 and * swap; "cell" (row 1) goes to row 0.
        HostResponse moved = Track(doc, "g", rows: true, "moveBefore", index: 1);
        Assert.Equal("Move row", moved.Description);
        Assert.Equal(Golden(Form)
            .Replace("<RowDefinition Height=\"50\"/>\n            <RowDefinition/>", "<RowDefinition/>\n            <RowDefinition Height=\"50\"/>", StringComparison.Ordinal)
            .Replace(" Grid.Row=\"1\"", string.Empty, StringComparison.Ordinal), Edited(moved));

        // Deleting column 1 moves "cell" to column 0; one column left is the same as none, so the definitions go.
        Assert.Equal(Golden("""
            <AbsoluteLayout xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                            xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
                            WidthRequest="400" HeightRequest="300">
                <Grid x:Name="g" AbsoluteLayout.LayoutBounds="20,100,300,150">
                    <Grid.RowDefinitions>
                        <RowDefinition/>
                        <RowDefinition Height="50"/>
                    </Grid.RowDefinitions>
                    <BoxView x:Name="cell" HorizontalOptions="Start" VerticalOptions="Start" WidthRequest="100" HeightRequest="24"/>
                </Grid>
                <Grid x:Name="p" AbsoluteLayout.LayoutBounds="20,20,100,40"/>
            </AbsoluteLayout>
            """), Edited(Track(doc, "g", rows: false, "delete", index: 1)));
        return true;
    });

    [Fact]
    public Task AClickOnTheRailSplitsTheStarColumnUnderIt() => LiveDocument.RunAsync(Form, doc =>
    {
        // Column 1 (star, x 120..320) split at x 220: both halves 100*. "cell" starts at 120, so it stays in column 1.
        HostResponse added = Track(doc, "g", rows: false, "insert", position: 220);
        Assert.Equal("Add column", added.Description);
        Assert.Equal(Golden(Form).Replace(
            "<ColumnDefinition Width=\"100\"/>\n            <ColumnDefinition/>",
            "<ColumnDefinition Width=\"100\"/>\n            <ColumnDefinition Width=\"100*\"/>\n            <ColumnDefinition Width=\"100*\"/>",
            StringComparison.Ordinal), Edited(added));
        return true;
    });

    [Fact]
    public Task RemovingTheFirstColumnMovesItsChildrenAndAResizedStarRowWithoutOtherStarsGetsPixels() => LiveDocument.RunAsync(Form, doc =>
    {
        Track(doc, "g", rows: false, "remove", index: 0);
        string text = Edited(Track(doc, "g", rows: true, "resize", index: 1, size: 80));
        Assert.Equal(Golden("""
            <AbsoluteLayout xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                            xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
                            WidthRequest="400" HeightRequest="300">
                <Grid x:Name="g" AbsoluteLayout.LayoutBounds="20,100,300,150">
                    <Grid.RowDefinitions>
                        <RowDefinition Height="50"/>
                        <RowDefinition Height="80"/>
                    </Grid.RowDefinitions>
                    <BoxView x:Name="cell" Grid.Row="1" HorizontalOptions="Start" VerticalOptions="Start" WidthRequest="100" HeightRequest="24"/>
                </Grid>
                <Grid x:Name="p" AbsoluteLayout.LayoutBounds="20,20,100,40"/>
            </AbsoluteLayout>
            """), text);
        return true;
    });

    [Fact]
    public Task AGridWithoutDefinitionsGetsTwoRowsAndLosesThemWithTheSecond() => LiveDocument.RunAsync(Form, doc =>
    {
        // "p" (y 20..60): a click 10 below its top splits its one implicit row into 10* and 30*, as property elements.
        Assert.Contains("""
                <Grid x:Name="p" AbsoluteLayout.LayoutBounds="20,20,100,40">
                    <Grid.RowDefinitions>
                        <RowDefinition Height="10*"/>
                        <RowDefinition Height="30*"/>
                    </Grid.RowDefinitions>
                </Grid>
            """.ReplaceLineEndings("\n"), Edited(Track(doc, "p", rows: true, "insert", position: 30)), StringComparison.Ordinal);
        Edited(Track(doc, "p", rows: true, "remove", index: 1));
        Assert.Empty(doc.Model.FromName("p")!.Properties["RowDefinitions"].Collection);
        Assert.Equal(0, GridTracks.Count(doc.Model.FromName("p")!, rows: true));
        return true;
    });

    [Fact]
    public Task TheCompactFormStaysCompact() => LiveDocument.RunAsync(Compact, doc =>
    {
        // The rail click splits column 1; the separator stays ", ".
        Assert.Equal(
            Golden(Compact).Replace("ColumnDefinitions=\"100, *\"", "ColumnDefinitions=\"100, 100*, 100*\"", StringComparison.Ordinal),
            Edited(Track(doc, "g", rows: false, "insert", position: 220)));

        // Insert Row Before row 1 copies its size ("*"); "cell" moves to row 2.
        Assert.Equal(
            Golden(Compact)
                .Replace("ColumnDefinitions=\"100, *\"", "ColumnDefinitions=\"100, 100*, 100*\"", StringComparison.Ordinal)
                .Replace("RowDefinitions=\"50, *\"", "RowDefinitions=\"50, *, *\"", StringComparison.Ordinal)
                .Replace("Grid.Row=\"1\"", "Grid.Row=\"2\"", StringComparison.Ordinal),
            Edited(Track(doc, "g", rows: true, "insertBefore", index: 1)));

        // Move Row After: rows 0 and 1 trade places, so does nothing in them; Delete: back to two columns.
        Track(doc, "g", rows: true, "moveAfter", index: 0);
        Track(doc, "g", rows: false, "delete", index: 2);
        Assert.Equal(
            Golden(Compact)
                .Replace("ColumnDefinitions=\"100, *\"", "ColumnDefinitions=\"100, 100*\"", StringComparison.Ordinal)
                .Replace("RowDefinitions=\"50, *\"", "RowDefinitions=\"*, 50, *\"", StringComparison.Ordinal)
                .Replace("Grid.Row=\"1\"", "Grid.Row=\"2\"", StringComparison.Ordinal),
            doc.Text);

        // Removing all but one row removes the attribute.
        Track(doc, "g", rows: true, "delete", index: 0);
        Track(doc, "g", rows: true, "delete", index: 0);
        Assert.DoesNotContain("RowDefinitions", doc.Text, StringComparison.Ordinal);
        return true;
    });

    [Fact]
    public Task AGridWithoutRowsTakesTheFormOfItsColumns() => LiveDocument.RunAsync(Compact, doc =>
    {
        // "half" (y 20..60) has compact columns: its first rows are written compact too.
        Assert.Equal(
            Golden(Compact).Replace("ColumnDefinitions=\"*,*\"", "ColumnDefinitions=\"*,*\" RowDefinitions=\"*,*\"", StringComparison.Ordinal),
            Edited(Track(doc, "half", rows: true, "insertAfter", index: 0)));
        return true;
    });

    [Fact]
    public Task ARailClickOnAnAutoTrackAddsAnAutoTrack() => LiveDocument.RunAsync(Compact, doc =>
    {
        // Row 0 (y 100..150) Auto, then split at y 120: two Auto rows, not stars; "cell" (row 1, y 150) moves to row 2.
        Track(doc, "g", rows: true, "setKind", index: 0, kind: "auto");
        Assert.Contains("RowDefinitions=\"Auto, *\"", doc.Text, StringComparison.Ordinal);
        Assert.Equal(
            Golden(Compact).Replace("RowDefinitions=\"50, *\"", "RowDefinitions=\"Auto, Auto, *\"", StringComparison.Ordinal)
                .Replace("Grid.Row=\"1\"", "Grid.Row=\"2\"", StringComparison.Ordinal),
            Edited(Track(doc, "g", rows: true, "insert", position: 120)));
        return true;
    });

    [Fact]
    public Task SizeKindsKeepTheLaidOutSize() => LiveDocument.RunAsync(Compact, doc =>
    {
        // Column 1 (200 wide) made pixels; row 0 (50) Auto; then column 0 (100 wide, next to no other star) a star.
        Track(doc, "g", rows: false, "setKind", index: 1, kind: "pixel");
        Track(doc, "g", rows: true, "setKind", index: 0, kind: "auto");
        HostResponse star = Track(doc, "g", rows: false, "setKind", index: 0, kind: "star");
        Assert.Equal("Change size of column", star.Description);
        Assert.Equal(
            Golden(Compact)
                .Replace("ColumnDefinitions=\"100, *\"", "ColumnDefinitions=\"*, 200\"", StringComparison.Ordinal)
                .Replace("RowDefinitions=\"50, *\"", "RowDefinitions=\"Auto, *\"", StringComparison.Ordinal),
            Edited(star));
        Assert.Equal("'big' is not a track size kind (pixel, star or auto).", Track(doc, "g", rows: false, "setKind", index: 0, kind: "big").Error);
        return true;
    });

    [Fact]
    public Task ResizingAStarTrackBeforeAPixelTrackKeepsTheStar() => LiveDocument.RunAsync(Stretched, doc =>
    {
        // Column 0 (2*, 300 wide) to 200: the pixel column takes the 100.
        Assert.Equal(
            Golden(Stretched).Replace("ColumnDefinitions=\"2*,100\"", "ColumnDefinitions=\"2*,200\"", StringComparison.Ordinal),
            Edited(Track(doc, "e0", rows: false, "resize", index: 0, size: 200)));
        return true;
    });

    [Fact]
    public Task TwoStarTracksAreResizedTogether() => LiveDocument.RunAsync(Compact, doc =>
    {
        // "half" has two * columns of 50: the gridline dragged to 30 makes them 0.6* and 1.4* (the total weight stays 2).
        Assert.Equal(
            Golden(Compact).Replace("ColumnDefinitions=\"*,*\"", "ColumnDefinitions=\"0.6*,1.4*\"", StringComparison.Ordinal),
            Edited(Track(doc, "half", rows: false, "resize", index: 0, size: 30)));
        return true;
    });

    [Fact]
    public Task AddingATrackThroughAnElementSpansIt() => LiveDocument.RunAsync(Stretched, doc =>
    {
        // The Label (x 5..295) crosses the click at x 150: it spans the new column too.
        Assert.Equal(
            Golden(Stretched)
                .Replace("ColumnDefinitions=\"2*,100\"", "ColumnDefinitions=\"150*,150*,100\"", StringComparison.Ordinal)
                .Replace("Text=\"Footer\"/>", "Text=\"Footer\" Grid.ColumnSpan=\"2\"/>", StringComparison.Ordinal),
            Edited(Track(doc, "e0", rows: false, "insert", position: 150)));
        return true;
    });

    [Fact]
    public Task TheSpacingBetweenTracksIsInNoTrack() => LiveDocument.RunAsync(
        Stretched.Replace("ColumnDefinitions=\"2*,100\"", "ColumnDefinitions=\"100,*\" ColumnSpacing=\"10\"", StringComparison.Ordinal),
        doc =>
        {
            // Column 1 starts at 110 and is 290 wide: a click at 255 splits it in two 145* halves.
            Assert.Contains("ColumnDefinitions=\"100,145*,145*\" ColumnSpacing=\"10\"", Edited(Track(doc, "e0", rows: false, "insert", position: 255)), StringComparison.Ordinal);
            return true;
        });

    [Fact]
    public Task TrackEditsAreRefusedForOtherElementsAndTracksThatAreNotThere() => LiveDocument.RunAsync(Form, doc =>
    {
        Assert.Equal("BoxView is not a Grid.", Track(doc, "cell", rows: true, "insert").Error);
        Assert.Equal("Track 0 of 2 rows cannot move before.", Track(doc, "g", rows: true, "moveBefore", index: 0).Error);
        Assert.Equal("The Grid has 2 columns.", Track(doc, "g", rows: false, "delete", index: 5).Error);
        Assert.Equal("'explode' is not a Grid track action.", Track(doc, "g", rows: false, "explode").Error);
        Assert.Equal(Golden(Form), doc.Text);
        return true;
    });

    [Fact]
    public Task ATrackSetByAMarkupExtensionIsLeftToTheXaml() => LiveDocument.RunAsync(
        """
        <ContentView xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                     xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
                     WidthRequest="400" HeightRequest="200">
            <ContentView.Resources>
                <RowDefinitionCollection x:Key="Rows">
                    <RowDefinition Height="40"/>
                    <RowDefinition/>
                </RowDefinitionCollection>
            </ContentView.Resources>
            <Grid x:Name="g" RowDefinitions="{StaticResource Rows}"/>
        </ContentView>
        """,
        doc =>
        {
            Assert.Equal("The Grid's RowDefinitions are set by a markup extension: edit them in the XAML.", Track(doc, "g", rows: true, "insert", position: 100).Error);
            return true;
        });

    // ------------------------------------------------------------ alignment pins

    private static HostResponse Pin(LiveDocument doc, string name, string side) =>
        doc.Design.Run(1, new HostEdit { Kind = HostEditKind.Pin, Target = doc.IndexOf(name), Name = side });

    [Fact]
    public Task PinningTheOtherSideMakesAnElementFillItsCellInPlace() => LiveDocument.RunAsync(Form, doc =>
    {
        // "cell" (120,150 100x24) in its cell (120,150 200x100), aligned Start: pinning the right side fills the
        // column with a right margin of 100, and the WidthRequest goes.
        HostResponse right = Pin(doc, "cell", "right");
        Assert.Equal("Change alignment", right.Description);
        Assert.Equal(
            Golden(Form).Replace(
                "HorizontalOptions=\"Start\" VerticalOptions=\"Start\" WidthRequest=\"100\" HeightRequest=\"24\"/>",
                "HorizontalOptions=\"Fill\" VerticalOptions=\"Start\" HeightRequest=\"24\" Margin=\"0,0,100,0\"/>",
                StringComparison.Ordinal),
            Edited(right));
        return true;
    });

    [Fact]
    public Task UnpinningTheOnlySideCentersAndUnpinningAFillingSideKeepsTheSize() => LiveDocument.RunAsync(Form, doc =>
    {
        // The left (only) side unpinned: Center, and the margin is all zero, so none is written.
        Assert.Equal(
            Golden(Form).Replace("HorizontalOptions=\"Start\"", "HorizontalOptions=\"Center\"", StringComparison.Ordinal),
            Edited(Pin(doc, "cell", "left")));
        return true;
    });

    [Fact]
    public Task AFillingChildOfAContentViewStopsFillingWithItsSize() => LiveDocument.RunAsync(
        """
        <AbsoluteLayout xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                        xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
                        WidthRequest="400" HeightRequest="300">
            <ContentView x:Name="frame" AbsoluteLayout.LayoutBounds="20,20,200,100" Padding="10">
                <BoxView x:Name="inner" Margin="0,0,30,0" HeightRequest="20" VerticalOptions="Start"/>
            </ContentView>
            <BoxView x:Name="free" AbsoluteLayout.LayoutBounds="250,20,50,50"/>
        </AbsoluteLayout>
        """,
        doc =>
        {
            // The content box is 30,30 180x80; "inner" fills it less 30 on the right (150 wide). Unpinning its left side
            // aligns it End and gives it its width.
            Assert.Contains(
                "<BoxView x:Name=\"inner\" Margin=\"0,0,30,0\" HeightRequest=\"20\" VerticalOptions=\"Start\" HorizontalOptions=\"End\" WidthRequest=\"150\"/>",
                Edited(Pin(doc, "inner", "left")),
                StringComparison.Ordinal);

            // An element in an AbsoluteLayout has no cell to align in.
            Assert.Equal("Alignment pins apply to elements in a Grid cell or a single-child container (ContentView, Border, ContentPage).", Pin(doc, "free", "top").Error);
            Assert.Equal("Unknown side 'middle'.", Pin(doc, "inner", "middle").Error);
            return true;
        });

    [Fact]
    public void TrackEditsLeaveCellsWrittenAsMarkupExtensionsAlone()
    {
        var model = new XamlModelService(Serialization.Xaml.XamlDocument.Parse(Golden("""
            <Grid xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                  xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
                  RowDefinitions="*,*,*">
                <Label Grid.Row="{OnIdiom Phone=1, Desktop=2}" Text="A"/>
                <Label Grid.Row="2" Grid.RowSpan="{Binding Span}" Text="B"/>
                <Label Grid.Row="2" Text="C"/>
            </Grid>
            """)), new Extensibility.EditingContext());
        // Each edit: the expression cell stays as written; a number cell moves with its row even when its span is an
        // expression, which is never rewritten.
        void Rows(string a, string b, string c)
        {
            string text = model.Document.Text;
            Assert.Contains($"<Label Grid.Row=\"{a}\" Text=\"A\"/>", text, StringComparison.Ordinal);
            Assert.Contains($"<Label Grid.Row=\"{b}\" Grid.RowSpan=\"{{Binding Span}}\" Text=\"B\"/>", text, StringComparison.Ordinal);
            Assert.Contains($"<Label Grid.Row=\"{c}\" Text=\"C\"/>", text, StringComparison.Ordinal);
        }

        const string A = "{OnIdiom Phone=1, Desktop=2}";
        GridTracks.InsertAt(model.Root, rows: true, 0, after: false);
        Rows(A, "3", "3");
        GridTracks.Move(model.Root, rows: true, 3, -1);
        Rows(A, "2", "2");
        GridTracks.Remove(model.Root, rows: true, 0);
        Rows(A, "1", "1");
    }
}
