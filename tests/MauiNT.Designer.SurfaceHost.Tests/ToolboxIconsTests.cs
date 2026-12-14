// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

namespace MauiNT.Designer.SurfaceHost.Tests;

/// <summary>The toolbox icons of project controls: [ToolboxBitmap] with an image file, else none.</summary>
public sealed class ToolboxIconsTests
{
    // Relative to the working directory, as the attribute's file is read.
    private const string Png = "mauint-toolbox-icon-test.png";

    [System.Drawing.ToolboxBitmap("/nonexistent/icon.png")]
    private sealed class Missing;

    private sealed class Plain;

    [Fact]
    public void AControlWithoutAnIconHasNone()
    {
        Assert.Null(ToolboxIcons.For(typeof(Plain), []));
        Assert.Null(ToolboxIcons.For(typeof(Missing), []));
    }

    [Fact]
    public void AFileOfTheAttributeIsADataUri()
    {
        byte[] bytes = [0x89, 0x50, 0x4E, 0x47, 1, 2, 3];
        File.WriteAllBytes(Png, bytes);
        try
        {
            Assert.Equal("data:image/png;base64," + Convert.ToBase64String(bytes), ToolboxIcons.For(typeof(WithFile), []));
        }
        finally
        {
            File.Delete(Png);
        }
    }

    [System.Drawing.ToolboxBitmap(Png)]
    private sealed class WithFile;
}
