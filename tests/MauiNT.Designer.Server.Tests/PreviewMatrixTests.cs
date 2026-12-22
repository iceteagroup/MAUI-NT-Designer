// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Reflection;
using MauiNT.Designer.Core.Rendering;

namespace MauiNT.Designer.Server.Tests;

/// <summary>
/// M5's screenshot matrix: one page rendered on every kind of device in every MAUI NT theme family, light and dark,
/// through <c>--render-out</c> with the preview options, which give the surface host the same environment the live
/// preview does. Each shot has the device's size, sees the device's platform and idiom (OnPlatform, OnIdiom), and is
/// drawn in its app theme; the shots are written as PNGs next to the tests (<c>preview-matrix/</c>) for people.
/// </summary>
public sealed class PreviewMatrixTests : IDisposable
{
    private const string Page = """
        <ContentPage xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                     xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml">
            <VerticalStackLayout>
                <BoxView HeightRequest="40" Color="{OnPlatform Default=Gray, Android=Green, iOS=Blue, WinUI=Purple, MacCatalyst=Orange}"/>
                <BoxView HeightRequest="40" Color="{OnIdiom Default=Gray, Phone=Red, Tablet=Teal, Desktop=Navy}"/>
                <Button Text="Accent" Margin="20"/>
                <Label Text="The quick brown fox jumps over the lazy dog." Margin="20,0"/>
                <ChipLabel Text="Modern" Tone="Success" Margin="20"/>
                <MeterBar Value="60" Margin="20,0"/>
            </VerticalStackLayout>
        </ContentPage>
        """;

    private static readonly string ServerDll = typeof(PreviewMatrixTests).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>().Single(a => a.Key == "ServerDll").Value!;

    // MAUI NT's own platform is the operating system's: WinUI (Purple) on Windows, MacCatalyst (Orange) on macOS, else the
    // page's default (Gray).
    private static readonly (byte, byte, byte) OwnPlatform =
        OperatingSystem.IsWindows() ? ((byte)128, (byte)0, (byte)128) : OperatingSystem.IsMacOS() ? ((byte)0, (byte)165, (byte)255) : ((byte)128, (byte)128, (byte)128);

    // Device, its size, the platform's and the idiom's colours (B, G, R) in the page.
    private static readonly (string Device, int Width, int Height, (byte, byte, byte) Platform, (byte, byte, byte) Idiom)[] Devices =
    [
        ("desktop", 1024, 768, OwnPlatform, (128, 0, 0)),              // the design size; MAUI NT's own platform, Desktop (Navy)
        ("phone-android", 412, 915, (0, 128, 0), (0, 0, 255)),         // Green, Red
        ("tablet-ios", 820, 1180, (255, 0, 0), (128, 128, 0)),         // Blue, Teal
        ("desktop-mac", 1440, 900, (0, 165, 255), (128, 0, 0)),        // Orange, Navy
    ];

    // Every built-in family, light and dark in turn.
    private static readonly (string Theme, string AppTheme)[] Themes =
    [
        ("Fluent", "Light"), ("Material", "Dark"), ("iOS", "Light"), ("Bootstrap", "Dark"), ("Breeze", "Light"), ("Aero2", "Dark"),
    ];

    private readonly string dir = Directory.CreateTempSubdirectory("designer-preview-matrix-").FullName;

    public void Dispose() => Directory.Delete(dir, recursive: true);

    [Fact]
    public async Task EveryDeviceInEveryThemeHasItsSizePlatformIdiomAndAppTheme()
    {
        string page = Path.Combine(dir, "Page.xaml");
        await File.WriteAllTextAsync(page, Page);
        string shots = Path.Combine(AppContext.BaseDirectory, "preview-matrix");
        Directory.CreateDirectory(shots);

        var cells = Devices.SelectMany(d => Themes.Select(t => (d, t))).ToArray();
        var rendered = new (string Name, int Width, int Height, byte[] Pixels, string Stderr)[cells.Length];
        await Parallel.ForEachAsync(Enumerable.Range(0, cells.Length), new ParallelOptions { MaxDegreeOfParallelism = 6 }, async (i, cancellation) =>
        {
            ((string device, _, _, _, _), (string theme, string appTheme)) = cells[i];
            string name = $"{device}-{theme}-{appTheme}";
            string output = Path.Combine(dir, name + ".bgra");
            using var server = new ServerProcess(ServerDll, ["--file", page, "--render-out", output, "--device", device, "--nt-theme", theme, "--app-theme", appTheme], token: null);
            Assert.True(await server.ExitAsync(TimeSpan.FromSeconds(120)) == 0, server.Stderr);
            byte[] data = await File.ReadAllBytesAsync(output);
            rendered[i] = (name, BitConverter.ToInt32(data, 4), BitConverter.ToInt32(data, 8), data[12..], server.Stderr);
        });

        for (int i = 0; i < cells.Length; i++)
        {
            ((_, int width, int height, var platform, var idiom), (_, string appTheme)) = cells[i];
            (string name, int w, int h, byte[] pixels, string stderr) = rendered[i];
            await File.WriteAllBytesAsync(Path.Combine(shots, name + ".png"), Png.FromPremultipliedBgra(pixels, w, h));

            Assert.True((width, height) == (w, h), $"{name}: {w}x{h}");
            Assert.True(platform == Pixel(pixels, w, 5, 5), $"{name}: platform {Pixel(pixels, w, 5, 5)}");
            Assert.True(idiom == Pixel(pixels, w, 5, 45), $"{name}: idiom {Pixel(pixels, w, 5, 45)}");

            // The page's background is the theme's window background, in the app theme's variant.
            (byte b, byte g, byte r) = Pixel(pixels, w, w - 5, h - 5);
            double luminance = (0.2126 * r) + (0.7152 * g) + (0.0722 * b);
            Assert.True(appTheme == "Light" ? luminance > 200 : luminance < 60, $"{name}: background {(r, g, b)}");

            // MAUI NT's modern controls load in MAUI's namespace.
            Assert.DoesNotContain("could not be loaded", stderr, StringComparison.Ordinal);
        }

        // Every shot is its own: the families and variants draw the controls differently on every device.
        Assert.Equal(cells.Length, rendered.Select(r => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(r.Pixels))).Distinct().Count());
    }

    [Fact]
    public async Task ARenderSizeLaysAPreviewedPageOutAtThatSize()
    {
        // F-22: the page is laid out at --render-size, not at the device's screen and then cropped: what sits at the
        // page's bottom (a Shell's tab bar, here a red box) is at the bottom of the shot.
        string page = Path.Combine(dir, "Bottom.xaml");
        await File.WriteAllTextAsync(page, """
            <ContentPage xmlns="http://schemas.microsoft.com/dotnet/2021/maui">
                <Grid RowDefinitions="*,40">
                    <BoxView Grid.Row="1" Color="Red"/>
                </Grid>
            </ContentPage>
            """);
        string output = Path.Combine(dir, "bottom.bgra");
        using var server = new ServerProcess(ServerDll, ["--file", page, "--render-out", output, "--device", "phone-android", "--render-size", "300x500"], token: null);
        Assert.True(await server.ExitAsync(TimeSpan.FromSeconds(120)) == 0, server.Stderr);
        byte[] data = await File.ReadAllBytesAsync(output);
        (int w, int h) = (BitConverter.ToInt32(data, 4), BitConverter.ToInt32(data, 8));
        Assert.Equal((300, 500), (w, h));
        Assert.Equal(((byte)0, (byte)0, (byte)255), Pixel(data[12..], w, 150, 480));
        Assert.NotEqual(((byte)0, (byte)0, (byte)255), Pixel(data[12..], w, 150, 440));
    }

    private static (byte B, byte G, byte R) Pixel(byte[] pixels, int width, int x, int y)
    {
        int at = ((y * width) + x) * 4;
        return (pixels[at], pixels[at + 1], pixels[at + 2]);
    }
}
