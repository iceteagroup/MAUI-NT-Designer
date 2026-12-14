// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Reflection;
using MauiNT.Designer.Core.Hosting;
using MauiNT.Designer.Core.Rendering;

namespace MauiNT.Designer.SurfaceHost.Tests;

/// <summary>
/// M3: every page of the MAUI corpus (tests/MauiNT.Designer.Serialization.Tests/Corpus/maui) opens in the surface host
/// and renders. The only problems are the types and resources of the pages' own projects, which the corpus does not have.
/// </summary>
public sealed class CorpusRenderTests
{
    // What a page needs from its own project (not in the corpus): the problems the host reports for it. The gallery's
    // pages need nothing: their controls are MAUI NT's modern controls (MauiNt.Modern, M5), which the host loads.
    private static readonly Dictionary<string, string[]> ProjectParts = new()
    {
        ["App.xaml"] = ["Resource 'Resources/Styles/Colors.xaml' not found."],
        ["Bindings-DataType.xaml"] = ["Type BoolToColorConverter not found in xmlns clr-namespace:Corpus.Converters", "StaticResource not found for key BoolToColor"],
        ["Templates-ResourceDictionary.xaml"] = ["Type PersonTemplateSelector not found in xmlns clr-namespace:Corpus.Templates", "Resource 'Colors.xaml' not found."],
        ["HelloMauiNt-MainPage.xaml"] = ["StaticResource not found for key Percent"],

        // M6: a Shell's and a FlyoutPage's pages of the project show as placeholders that name them.
        ["AppShell.xaml"] = ["Could not locate type for pages:", "Cannot assign property \"ContentTemplate\""],
        ["FlyoutPage.xaml"] = ["Type ContactsPage not found in xmlns clr-namespace:Corpus"],
    };

    static CorpusRenderTests() => Environment.SetEnvironmentVariable("MAUINT_PLATFORM", "headless");

    private static readonly string Corpus = Path.Combine(
        typeof(CorpusRenderTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().Single(a => a.Key == "RepoRoot").Value!,
        "tests", "MauiNT.Designer.Serialization.Tests", "Corpus", "maui");

    public static TheoryData<string> Files()
    {
        var data = new TheoryData<string>();
        foreach (string file in Directory.EnumerateFiles(Corpus, "*.xaml").Order(StringComparer.Ordinal))
        {
            data.Add(Path.GetFileName(file));
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Files))]
    public async Task EveryPageOpensAndRenders(string name)
    {
        MauiUi ui = await MauiUi.StartAsync();
        (HostDiagnostic[] diagnostics, int painted) = await ui.InvokeAsync(() =>
        {
            LoadedDocument load = MauiXamlLoader.Load(File.ReadAllBytes(Path.Combine(Corpus, name)), Path.Combine(Corpus, name));
            SurfaceHostMain.HostSurface surface = SurfaceHostMain.HostSurface.Create(ui, load, null);
            try
            {
                surface.Renderer.UpdateLayout();
                (double width, double height) = surface.Renderer.RootSize;
                PixelBuffer pixels = surface.Renderer.Render(new RenderViewport { Zoom = 1, Dpr = 1, ScrollX = 0, ScrollY = 0, Width = Math.Max(1, width), Height = Math.Max(1, height) }, null);
                return (load.Diagnostics, pixels.Width * pixels.Height);
            }
            finally
            {
                ui.Application.Close(surface.Renderer.Host);
            }
        });

        Assert.True(painted > 0);
        if (ProjectParts.TryGetValue(name, out string[]? expected))
        {
            Assert.All(diagnostics, d => Assert.Contains(expected, e => d.Message.Contains(e, StringComparison.Ordinal)));
            // App.xaml's Resources/Styles/*.xaml are found when another test of this process loaded a project that
            // has them (MAUI keeps merged dictionaries by their source; a real host serves one project).
            if (name != "App.xaml")
            {
                Assert.NotEmpty(diagnostics);
            }
        }
        else
        {
            Assert.True(diagnostics.Length == 0, string.Join("\n", diagnostics.Select(d => $"{d.Code}: {d.Message}")));
        }
    }
}
