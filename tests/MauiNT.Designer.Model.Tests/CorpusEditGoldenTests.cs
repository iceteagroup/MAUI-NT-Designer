// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Reflection;
using MauiNT.Designer.Core.Hosting;
using MauiNT.Designer.Serialization.Xaml;

namespace MauiNT.Designer.Model.Tests;

/// <summary>
/// M3 done-when: the designer's own edits on the MAUI corpus (tests/MauiNT.Designer.Serialization.Tests/Corpus/maui),
/// run by the surface host on the live laid-out page as the designer runs them: Grid tracks in the compact and the
/// element form, AbsoluteLayout.LayoutBounds, values written over OnPlatform and OnIdiom, adding and deleting. Each
/// result is compared with a golden file (Golden/CorpusEdits/&lt;case&gt;.xaml; MAUINT_UPDATE_GOLDEN=1 rewrites them,
/// then review the diff), and the number of changed lines is checked: the rest of the page is kept byte for byte.
/// </summary>
public sealed class CorpusEditGoldenTests
{
    private static readonly string RepoRoot = typeof(CorpusEditGoldenTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().Single(a => a.Key == "RepoRoot").Value!;

    private sealed record Case(string Name, string Source, int ChangedLines, Func<LiveDocument, HostEdit> Edit);

    // The height the star rows of Grids.xaml's second Grid share (160 less its Auto row, whose Label's height depends on
    // the system's fonts).
    private static double StarSpace(LiveDocument doc)
    {
        int header = doc.Model.Document.Elements.First(e => e.LocalName == "Label" && e.Attribute("Text")?.Value == "Header").Index;
        return 160 - SurfaceHost.LayoutCapture.Capture(doc.Design.Load, doc.Design).Single(e => e.Index == header).Height;
    }

    // The index of the n-th element with a local name.
    private static int Nth(LiveDocument doc, string localName, int skip = 0) =>
        doc.Model.Document.Elements.Where(e => e.LocalName == localName).Skip(skip).First().Index;

    private static HostEdit Track(int grid, bool rows, string action, double position = 0, int index = 0, double size = 0, string? kind = null) =>
        new() { Kind = HostEditKind.GridTrack, Target = grid, Track = new HostTrack(rows, action, position, index, size, kind) };

    private static HostEdit Set(int index, string name, string text) => new() { Kind = HostEditKind.SetProperty, Indexes = [index], Name = name, Text = text };

    private static readonly Case[] Cases =
    [
        // Grids.xaml: the first Grid is compact (rows Auto,*,40; columns 2*,*,Auto), the second has property elements.
        new("grid-insert-row-compact", "Grids.xaml", 3, d => Track(Nth(d, "Grid"), rows: true, "insertAfter", index: 0)),
        new("grid-remove-column-compact", "Grids.xaml", 5, d => Track(Nth(d, "Grid"), rows: false, "remove", index: 1)),
        new("grid-move-row-compact", "Grids.xaml", 5, d => Track(Nth(d, "Grid"), rows: true, "moveAfter", index: 0)),
        new("grid-size-kind-compact", "Grids.xaml", 1, d => Track(Nth(d, "Grid"), rows: false, "setKind", index: 2, kind: "pixel")),
        new("grid-insert-row-element-form", "Grids.xaml", 3, d => Track(Nth(d, "Grid", 1), rows: true, "insertBefore", index: 2)),
        new("grid-remove-column-element-form", "Grids.xaml", 7, d => Track(Nth(d, "Grid", 1), rows: false, "remove", index: 0)),
        new("grid-resize-row-element-form", "Grids.xaml", 2, d => Track(Nth(d, "Grid", 1), rows: true, "resize", index: 1, size: 0.21 * StarSpace(d))),

        // Layouts-Shapes.xaml: an AbsoluteLayout's children by position, absolute and proportional.
        new("absolute-move-layout-bounds", "Layouts-Shapes.xaml", 1, d => Move(d, Nth(d, "BoxView"), 30, 20)),
        new("absolute-resize-layout-bounds", "Layouts-Shapes.xaml", 1, d => Resize(d, Nth(d, "BoxView"), 20, 10)),
        new("absolute-move-proportional", "Layouts-Shapes.xaml", 1, d => Move(d, Nth(d, "BoxView", 1), 10, 0)),
        new("set-property-flex-basis", "Layouts-Shapes.xaml", 1, d => Set(Nth(d, "Label"), "FlexLayout.Basis", "40%")),

        // OnPlatform-OnIdiom.xaml: a value written over an OnPlatform or OnIdiom markup extension replaces it; a property
        // element holding one is replaced by the attribute.
        new("onplatform-markup-replaced", "OnPlatform-OnIdiom.xaml", 1, d => Set(Nth(d, "Label"), "Text", "Hello everywhere")),
        new("onidiom-markup-replaced", "OnPlatform-OnIdiom.xaml", 1, d => Set(Nth(d, "Label"), "FontSize", "18")),
        new("onplatform-element-replaced", "OnPlatform-OnIdiom.xaml", 6, d => Set(Nth(d, "Border"), "Padding", "10")),
    ];

    // A move or resize by a delta, from the element's laid-out bounds.
    private static HostEdit Move(LiveDocument doc, int index, double dx, double dy) => Placed(doc, index, HostEditKind.Move, dx, dy, 0, 0);

    private static HostEdit Resize(LiveDocument doc, int index, double dw, double dh) => Placed(doc, index, HostEditKind.Resize, 0, 0, dw, dh);

    private static HostEdit Placed(LiveDocument doc, int index, HostEditKind kind, double dx, double dy, double dw, double dh)
    {
        HostElementLayout layout = SurfaceHost.LayoutCapture.Capture(doc.Design.Load, doc.Design).Single(e => e.Index == index);
        return new HostEdit { Kind = kind, Items = [new HostPlacement(index, layout.X + dx, layout.Y + dy, layout.Width + dw, layout.Height + dh)] };
    }

    public static TheoryData<string> Names()
    {
        var data = new TheoryData<string>();
        foreach (Case c in Cases)
        {
            data.Add(c.Name);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Names))]
    public async Task TheDesignersEditMatchesGoldenAndIsMinimal(string name)
    {
        Case c = Cases.Single(x => x.Name == name);
        string source = await File.ReadAllTextAsync(Path.Combine(RepoRoot, "tests", "MauiNT.Designer.Serialization.Tests", "Corpus", "maui", c.Source));
        HostResponse response = await LiveDocument.RunAsync(source, doc => doc.Design.Run(1, c.Edit(doc)));
        Assert.True(response.Ok, response.Error);
        Assert.Null(response.Error);
        string output = Assert.IsType<string>(response.Text);

        string golden = Path.Combine(RepoRoot, "tests", "MauiNT.Designer.Model.Tests", "Golden", "CorpusEdits", c.Name + ".xaml");
        if (Environment.GetEnvironmentVariable("MAUINT_UPDATE_GOLDEN") == "1")
        {
            await File.WriteAllTextAsync(golden, output);
        }

        Assert.True(File.Exists(golden), $"Golden file {c.Name}.xaml is missing; run with MAUINT_UPDATE_GOLDEN=1 and review it.");
        Assert.Equal(await File.ReadAllTextAsync(golden), output);
        Assert.Equal(c.ChangedLines, ChangedLines(source, output));
        Assert.Equal(output, XamlDocument.Parse(output).Text);
    }

    // Lines not unchanged on both sides (a simple LCS diff), as EditGoldenTests counts them.
    private static int ChangedLines(string before, string after)
    {
        string[] a = before.Split('\n');
        string[] b = after.Split('\n');
        int[,] lcs = new int[a.Length + 1, b.Length + 1];
        for (int i = a.Length - 1; i >= 0; i--)
        {
            for (int j = b.Length - 1; j >= 0; j--)
            {
                lcs[i, j] = a[i] == b[j] ? lcs[i + 1, j + 1] + 1 : Math.Max(lcs[i + 1, j], lcs[i, j + 1]);
            }
        }

        return Math.Max(a.Length - lcs[0, 0], b.Length - lcs[0, 0]);
    }
}
