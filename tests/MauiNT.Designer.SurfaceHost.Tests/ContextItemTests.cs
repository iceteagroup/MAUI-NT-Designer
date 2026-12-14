// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using MauiNT.Designer.Core.Rendering;
using MauiNT.Designer.Extensibility;
using MauiNT.Designer.Model;

namespace MauiNT.Designer.SurfaceHost.Tests;

/// <summary>
/// The WPF-NT Designer's ContextItemTests (M8): the surface host publishes the server's state as context items of the
/// document's EditingContext: the selection (from the Adorners request that <c>selection/set</c> sends), the tool
/// (<c>tool/set</c>) and the view (the viewport of each frame and the template scope); after a reload the tool and the
/// view carry over.
/// </summary>
public sealed class ContextItemTests
{
    private const string View = """
        <AbsoluteLayout xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                        xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
                        WidthRequest="400" HeightRequest="300">
            <Button x:Name="ok" AbsoluteLayout.LayoutBounds="20,20,80,24" Text="OK"/>
            <Button x:Name="cancel" AbsoluteLayout.LayoutBounds="120,20,80,24" Text="Cancel"/>
        </AbsoluteLayout>
        """;

    static ContextItemTests() => Environment.SetEnvironmentVariable("MAUINT_PLATFORM", "headless");

    [Fact]
    public async Task TheHostPublishesSelectionToolAndViewAndCarriesToolAndViewOverAReload()
    {
        MauiUi ui = await MauiUi.StartAsync();
        string[] log = await ui.InvokeAsync(() =>
        {
            SurfaceHostMain.HostSurface surface = SurfaceHostMain.HostSurface.Create(ui, MauiXamlLoader.Load(View, null), path: null);
            try
            {
                surface.Renderer.UpdateLayout();
                var features = new FeatureHost();
                var design = new HostDesign(surface.Load.Document!, surface.Load, features);
                var seen = new List<string>();
                design.Context.Items.Subscribe<Selection>(s => seen.Add("selection " + string.Join(",", s.SelectedObjects.Select(i => i.Name))));
                design.Context.Items.Subscribe<Tool>(t => seen.Add("tool " + (t.CreationToolboxItemId ?? "pointer")));
                design.Context.Items.Subscribe<DesignView>(v => seen.Add($"view {v.Zoom} {v.VisibleArea.X},{v.VisibleArea.Y},{v.VisibleArea.Width},{v.VisibleArea.Height}"));
                int ok = surface.Load.Document!.Elements.First(e => e.Attribute("x:Name")?.Value == "ok").Index;
                int cancel = surface.Load.Document.Elements.First(e => e.Attribute("x:Name")?.Value == "cancel").Index;
                var viewport = new RenderViewport { Zoom = 2, Dpr = 1, ScrollX = 10, ScrollY = 5, Width = 400, Height = 200 };

                // The Adorners request of selection/set: the whole selection, primary first, and the viewport.
                design.Adorners(cancel, viewport, [cancel]);
                design.Adorners(cancel, viewport, [cancel, ok]);
                design.SetTool("maui:Button");
                design.ShowViewport(viewport); // the same again: no change

                var next = new HostDesign(surface.Load.Document, surface.Load, features);
                HostDesign.CarryOver(design, next, surface.Renderer.UpdateLayout);
                seen.Add($"after reload: tool {next.Context.Items.GetValue<Tool>().CreationToolboxItemId}, zoom {next.Context.Items.GetValue<DesignView>().Zoom}, selection {next.Context.Items.GetValue<Selection>().SelectedObjects.Count}");
                return seen.ToArray();
            }
            finally
            {
                ui.Application.Close(surface.Renderer.Host);
            }
        });

        Assert.Equal(
            ["selection cancel", "view 2 10,5,200,100", "selection cancel,ok", "tool maui:Button", "after reload: tool maui:Button, zoom 2, selection 0"],
            log);
    }

    // A subscriber that always throws is reported until it is disabled (FailureLimit), then no longer called; the
    // failures reach the next request that reports them once, and the host keeps a bounded list.
    [Fact]
    public async Task AThrowingViewSubscriberIsCalledAtMostFailureLimitTimesAndReportedOnce()
    {
        MauiUi ui = await MauiUi.StartAsync();
        (int calls, int reported, int disabled, int takenAgain, int bounded) = await ui.InvokeAsync(() =>
        {
            SurfaceHostMain.HostSurface surface = SurfaceHostMain.HostSurface.Create(ui, MauiXamlLoader.Load(View, null), path: null);
            try
            {
                var features = new FeatureHost();
                var design = new HostDesign(surface.Load.Document!, surface.Load, features);
                int count = 0;
                design.Context.Items.Subscribe<DesignView>(_ =>
                {
                    count++;
                    throw new InvalidOperationException("a broken view subscriber");
                });
                for (int i = 0; i < 100; i++)
                {
                    design.ShowViewport(new RenderViewport { Zoom = 1, Dpr = 1, ScrollX = i, ScrollY = 0, Width = 400, Height = 200 });
                }

                FeatureFailure[] first = design.TakeDeferredFailures();
                int again = design.TakeDeferredFailures().Length;
                for (int i = 0; i < 500; i++)
                {
                    features.ReportFailure(typeof(object).Assembly.GetTypes()[i], new InvalidOperationException("other"));
                }

                return (count, first.Length, first.Count(f => f.Disabled), again, features.Failures.Count);
            }
            finally
            {
                ui.Application.Close(surface.Renderer.Host);
            }
        });

        Assert.Equal(FeatureHost.FailureLimit, calls);
        Assert.Equal(FeatureHost.FailureLimit, reported);
        Assert.Equal(1, disabled);
        Assert.Equal(0, takenAgain);
        Assert.Equal(FeatureHost.MaxReported, bounded);
    }
}
