// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

namespace MauiNT.Designer.Core.Samples;

/// <summary>
/// Built-in documents, opened as <c>sample:&lt;name&gt;</c>, for rendering and streaming tests without a project. They
/// are XAML text (the surface host loads them like a file), so this assembly needs no MAUI. Every sample has an opaque
/// background so that rendered pixels compare exactly after the client converts them to straight alpha.
/// </summary>
public static class SampleSurfaces
{
    /// <summary>The URI scheme prefix of sample documents.</summary>
    public const string Prefix = "sample:";

    /// <summary>Gets the names of the samples.</summary>
    public static IReadOnlyList<string> Names { get; } = ["basic", "large"];

    /// <summary>The XAML of a sample.</summary>
    /// <param name="name">The sample name (see <see cref="Names"/>).</param>
    /// <returns>The XAML, or null for an unknown name.</returns>
    public static string? Xaml(string name) => name switch
    {
        "basic" => Basic,
        "large" => Large(),
        _ => null,
    };

    // 800 × 600: shapes, text and common controls.
    private const string Basic = """
        <ContentView xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                     xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
                     WidthRequest="800" HeightRequest="600" BackgroundColor="White">
          <Grid ColumnDefinitions="*,*">
            <VerticalStackLayout Margin="24" Spacing="8">
              <Label Text="Customer" FontSize="20" FontAttributes="Bold" Margin="0,0,0,12" />
              <Label Text="Name" />
              <Entry x:Name="NameEntry" Text="Ada Lovelace" WidthRequest="240" HorizontalOptions="Start" />
              <HorizontalStackLayout Spacing="8">
                <CheckBox IsChecked="True" />
                <Label Text="Active" VerticalOptions="Center" />
              </HorizontalStackLayout>
              <Slider WidthRequest="240" Maximum="10" Value="4" HorizontalOptions="Start" />
              <HorizontalStackLayout Spacing="8" Margin="0,24,0,0">
                <Button Text="Save" WidthRequest="96" />
                <Button Text="Cancel" WidthRequest="96" />
              </HorizontalStackLayout>
            </VerticalStackLayout>
            <AbsoluteLayout Grid.Column="1" Margin="24" BackgroundColor="#F3F6FA">
              <Rectangle AbsoluteLayout.LayoutBounds="24,24,160,100" Fill="SteelBlue" Stroke="Navy" StrokeThickness="2" />
              <Ellipse AbsoluteLayout.LayoutBounds="180,160,120,120" Fill="Orange" />
              <Label AbsoluteLayout.LayoutBounds="24,320,300,40" Text="MAUI NT designer" FontSize="18" TextColor="#202020" />
            </AbsoluteLayout>
          </Grid>
        </ContentView>
        """;

    // 3000 × 2000: a grid of labelled tiles, for scrolling and partial frames.
    private static string Large()
    {
        var tiles = new System.Text.StringBuilder();
        for (int row = 0; row < 10; row++)
        {
            for (int column = 0; column < 15; column++)
            {
                string colour = (row + column) % 2 == 0 ? "#DCE6F2" : "#F2E6DC";
                tiles.Append(System.Globalization.CultureInfo.InvariantCulture, $"""
                        <Border AbsoluteLayout.LayoutBounds="{(column * 200) + 8},{(row * 200) + 8},184,184" BackgroundColor="{colour}" StrokeThickness="0"><Label Text="{row},{column}" HorizontalOptions="Center" VerticalOptions="Center" /></Border>

                    """);
            }
        }

        return $"""
            <ContentView xmlns="http://schemas.microsoft.com/dotnet/2021/maui" WidthRequest="3000" HeightRequest="2000" BackgroundColor="White">
              <AbsoluteLayout>
            {tiles}  </AbsoluteLayout>
            </ContentView>
            """;
    }
}
