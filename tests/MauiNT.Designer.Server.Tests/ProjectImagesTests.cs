// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using MauiNT.Designer.Server.Editing;

namespace MauiNT.Designer.Server.Tests;

/// <summary>The image files an image source can name (Phase 9e).</summary>
public sealed class ProjectImagesTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("designer-images-").FullName;

    public void Dispose() => Directory.Delete(folder, recursive: true);

    // An SVG is named as the PNG MAUI's build makes of it: beside a PNG of that name it is one source, listed once.
    [Fact]
    public void AnSvgAndAPngOfTheSameNameAreOneSource()
    {
        File.WriteAllText(Path.Combine(folder, "logo.png"), "png");
        File.WriteAllText(Path.Combine(folder, "logo.svg"), "<svg/>");
        File.WriteAllText(Path.Combine(folder, "icon.svg"), "<svg/>");
        string document = Path.Combine(folder, "Page.xaml");

        var images = ProjectImages.List(document, null).Images;
        Assert.Equal(["icon.png", "logo.png"], images.Select(i => i.Path).Order(StringComparer.Ordinal));
        Assert.Equal("logo.png", images.Single(i => i.Path == "logo.png").Name);
    }
}
