// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using MauiNT.Designer.Extensibility.Model;
using MauiNT.Designer.SurfaceHost;

namespace MauiNT.Designer.Model.Tests;

/// <summary>
/// A document loaded and laid out like the surface host does it (headless MAUI NT), with the built-in features. Use
/// <see cref="RunAsync{T}"/>: the work runs on the UI thread and the document's window is closed afterwards.
/// </summary>
internal sealed class LiveDocument
{
    static LiveDocument() => Environment.SetEnvironmentVariable("MAUINT_PLATFORM", "headless");

    private LiveDocument(HostDesign design, Action layout) => (Design, Layout) = (design, layout);

    public HostDesign Design { get; }

    /// <summary>Lays the document's window out again.</summary>
    public Action Layout { get; }

    public FeatureHost Features => Design.Features;

    public XamlModelService Model => Design.Model;

    public DesignCommands Commands => Design.Commands;

    public string Text => Model.Document.Text;

    public int IndexOf(string name) => ((XamlModelItem)Model.FromName(name)!).Element.Index;

    /// <summary>Loads the text, lays it out and runs the work on it, on the UI thread.</summary>
    /// <param name="allowProblems">Whether the document may report problems (a Shell's pages of the project, M6).</param>
    public static async Task<T> RunAsync<T>(string xaml, Func<LiveDocument, T> work, Action<FeatureHost>? configure = null, bool allowProblems = false)
    {
        MauiUi ui = await MauiUi.StartAsync();
        return await ui.InvokeAsync(() =>
        {
            LoadedDocument load = MauiXamlLoader.Load(xaml.ReplaceLineEndings("\n"), null);
            if (!allowProblems)
            {
                Assert.Empty(load.Diagnostics);
            }

            SurfaceHostMain.HostSurface surface = SurfaceHostMain.HostSurface.Create(ui, load, path: null);
            try
            {
                surface.Renderer.UpdateLayout();
                FeatureHost features = HostDesign.BuiltInFeatures();
                configure?.Invoke(features);
                return work(new LiveDocument(new HostDesign(load.Document!, load, features), surface.Renderer.UpdateLayout));
            }
            finally
            {
                ui.Application.Close(surface.Renderer.Host);
            }
        });
    }
}
