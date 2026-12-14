// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using MauiNT.Designer.Core.Hosting;
using MauiNT.Designer.Serialization.Xaml;
using Microsoft.Maui.Controls;

namespace MauiNT.Designer.SurfaceHost.Tests;

/// <summary>The project's code failing, or running late, on the surface.</summary>
public sealed class HostRobustnessTests
{
    private const string Maui = "http://schemas.microsoft.com/dotnet/2021/maui";

    static HostRobustnessTests() => Environment.SetEnvironmentVariable("MAUINT_PLATFORM", "headless");

    // A DataTemplate is inflated when its items are realized, at layout, after the load returned: an unqualified
    // clr-namespace still names the project (it named MAUI's assembly, so the items were empty), and a template that
    // fails is reported with the document's problems instead of being dropped.
    [Fact]
    public async Task ATemplateInflatedAtLayoutUsesTheProjectAndReportsItsProblems()
    {
        const string view = $$"""
            <ContentView xmlns="{{Maui}}" xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
                         xmlns:local="clr-namespace:MauiNT.Designer.SurfaceHost.Tests"
                         WidthRequest="300" HeightRequest="300">
              <VerticalStackLayout>
                <CollectionView HeightRequest="150">
                  <CollectionView.ItemsSource>
                    <x:Array Type="{x:Type x:String}"><x:String>One</x:String><x:String>Two</x:String></x:Array>
                  </CollectionView.ItemsSource>
                  <CollectionView.ItemTemplate>
                    <DataTemplate><local:TestBadge Caption="Item" HeightRequest="30" /></DataTemplate>
                  </CollectionView.ItemTemplate>
                </CollectionView>
                <CollectionView HeightRequest="150">
                  <CollectionView.ItemsSource>
                    <x:Array Type="{x:Type x:String}"><x:String>Three</x:String></x:Array>
                  </CollectionView.ItemsSource>
                  <CollectionView.ItemTemplate>
                    <DataTemplate><local:NoSuchBadge /></DataTemplate>
                  </CollectionView.ItemTemplate>
                </CollectionView>
              </VerticalStackLayout>
            </ContentView>
            """;
        MauiUi ui = await MauiUi.StartAsync();
        System.Reflection.Assembly? previous = MauiXamlLoader.LocalAssembly;
        MauiXamlLoader.LocalAssembly = typeof(TestBadge).Assembly;
        try
        {
            (int badges, HostDiagnostic[] atLoad, HostDiagnostic[] problems) = await ui.InvokeAsync(() =>
            {
                LoadedDocument load = MauiXamlLoader.Load(view, "View.xaml");
                SurfaceHostMain.HostSurface surface = SurfaceHostMain.HostSurface.Create(ui, load, null);
                try
                {
                    HostDiagnostic[] diagnostics = surface.Diagnostics();
                    return (Descendants(surface.Load.Page).OfType<TestBadge>().Count(b => b.Caption == "Item"), load.Diagnostics, diagnostics);
                }
                finally
                {
                    ui.Application.Close(surface.Renderer.Host);
                }
            });

            Assert.Equal(2, badges);
            Assert.DoesNotContain(atLoad, d => d.Message.Contains("NoSuchBadge", StringComparison.Ordinal));
            Assert.Contains(problems, d => d.Message.Contains("NoSuchBadge", StringComparison.Ordinal));
            Assert.DoesNotContain(problems, d => d.Message.Contains("TestBadge", StringComparison.Ordinal));
        }
        finally
        {
            MauiXamlLoader.LocalAssembly = previous;
        }
    }

    // A page whose code throws when its window shows it: the error page instead, and no window is left behind.
    [Fact]
    public async Task APageThatThrowsWhenShownIsTheErrorPageAndLeavesNoWindow()
    {
        const string view = $$"""
            <ContentPage xmlns="{{Maui}}" xmlns:local="clr-namespace:MauiNT.Designer.SurfaceHost.Tests">
              <local:ThrowsWhenShown />
            </ContentPage>
            """;
        const string fine = $$"""<ContentPage xmlns="{{Maui}}"><Label Text="Fine" /></ContentPage>""";
        MauiUi ui = await MauiUi.StartAsync();
        System.Reflection.Assembly? previous = MauiXamlLoader.LocalAssembly;
        MauiXamlLoader.LocalAssembly = typeof(TestBadge).Assembly;
        try
        {
            (int windowsBefore, int windowsAfter, bool hasDesign, HostDiagnostic[] problems, bool reloadedHasDesign, HostDiagnostic[] reloadProblems) = await ui.InvokeAsync(() =>
            {
                int before = ui.Application.WindowCount;
                SurfaceHostMain.HostSurface surface = SurfaceHostMain.HostSurface.Create(ui, MauiXamlLoader.Load(view, null), null);
                int after = ui.Application.WindowCount;

                // A reload of a page that throws is shown the same way, in the same window.
                SurfaceHostMain.HostSurface shown = surface.Reload(MauiXamlLoader.Load(fine, null));
                SurfaceHostMain.HostSurface reloaded = shown.ReloadKeepingView(MauiXamlLoader.Load(view, null));
                ui.Application.Close(surface.Renderer.Host);
                return (before, after, surface.Design is not null, surface.Load.Diagnostics, reloaded.Design is not null, reloaded.Load.Diagnostics);
            });

            Assert.Equal(windowsBefore + 1, windowsAfter);
            Assert.False(hasDesign);
            Assert.Contains(problems, d => d.Code == "document-load" && d.Message.Contains("Shown.", StringComparison.Ordinal));
            Assert.False(reloadedHasDesign);
            Assert.Contains(reloadProblems, d => d.Code == "document-load" && d.Message.Contains("Shown.", StringComparison.Ordinal));
        }
        finally
        {
            MauiXamlLoader.LocalAssembly = previous;
        }
    }

    // A ShellContent's DataTemplateSelector is the project's code: one that throws shows a placeholder page.
    [Fact]
    public async Task AShellContentSelectorThatThrowsShowsAPlaceholder()
    {
        MauiUi ui = await MauiUi.StartAsync();
        string? message = await ui.InvokeAsync(() =>
        {
            var content = new ShellContent { ContentTemplate = new ThrowingSelector() };
            var shell = new Shell();
            shell.Items.Add(content);
            PageRoots.Prepare(XamlDocument.Parse($"""<Shell xmlns="{Maui}" />"""), shell, new Dictionary<int, object> { [0] = shell });
            return ((content.ContentTemplate.CreateContent() as ContentPage)?.Content as Border)?.Content is Label label ? label.Text : null;
        });

        Assert.Equal("The page could not be created: Selector failed.", message);
    }

    private static IEnumerable<Element> Descendants(Element element)
    {
        foreach (Microsoft.Maui.IVisualTreeElement child in ((Microsoft.Maui.IVisualTreeElement)element).GetVisualChildren())
        {
            if (child is Element e)
            {
                yield return e;
                foreach (Element below in Descendants(e))
                {
                    yield return below;
                }
            }
        }
    }
}

/// <summary>A control whose code throws when it is shown (its handler is set).</summary>
public sealed class ThrowsWhenShown : ContentView
{
    protected override void OnHandlerChanged()
    {
        base.OnHandlerChanged();
        if (Handler is not null)
        {
            throw new InvalidOperationException("Shown.");
        }
    }
}

/// <summary>A template selector that throws.</summary>
public sealed class ThrowingSelector : DataTemplateSelector
{
    protected override DataTemplate OnSelectTemplate(object item, BindableObject container) => throw new InvalidOperationException("Selector failed.");
}
