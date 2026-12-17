// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using MauiNT.Designer.Core.Editing;
using MauiNT.Designer.Core.Hosting;
using MauiNT.Designer.Extensibility.Interaction;
using MauiNT.Designer.Extensibility.Metadata;
using MauiNT.Designer.Extensibility.Model;
using MauiNT.Designer.Model;
using Microsoft.Maui.Controls;
using DragLine = MauiNT.Designer.Protocol.Messages.SnapLine;
using SnapLine = MauiNT.Designer.Extensibility.Interaction.SnapLine;

namespace MauiNT.Designer.SurfaceHost.Tests;

/// <summary>
/// A control's <see cref="SnapLineProvider"/> declares snap lines of its own, as a WinForms ControlDesigner's
/// SnapLines: its lines reach the layout snapshot and the drag's snap lines, its baseline replaces the measured one,
/// and a provider that throws is reported and leaves the element with the designer's own lines.
/// </summary>
public sealed class SnapLineProviderTests
{
    private const string View = """
        <AbsoluteLayout xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                        xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
                        WidthRequest="400" HeightRequest="300">
            <Button x:Name="ok" AbsoluteLayout.LayoutBounds="20,20,80,24" Text="OK"/>
            <Entry x:Name="name" AbsoluteLayout.LayoutBounds="120,20,100,24" Text="Name"/>
        </AbsoluteLayout>
        """;

    static SnapLineProviderTests() => Environment.SetEnvironmentVariable("MAUINT_PLATFORM", "headless");

    [Fact]
    public async Task DeclaredLinesReachTheDragAndTheirBaselineReplacesTheMeasuredOne()
    {
        (HostElementLayout button, double? measured, DragLine[] lines, _) = await CaptureAsync(typeof(PaddedButtonLines));

        Assert.Equal([("left", 6.0), ("baseline", 15.0), ("right", 74.0)], button.SnapLines!.Select(l => (l.Type, l.Offset)));
        Assert.Equal(15, button.Baseline);
        Assert.NotEqual(15, measured);
        string id = ComponentIds.Of(button.Index);
        Assert.Equal(
            [("left", button.X + 6), ("right", button.X + 74)],
            lines.Where(l => l.ComponentId == id && l.Filter == "custom").Select(l => (l.Type, l.Offset)));
        Assert.Contains(lines, l => l.ComponentId == id && l.Type == "baseline" && l.Offset == Math.Round(button.Y + 15, 2));
    }

    [Fact]
    public async Task AThrowingProviderIsReportedAndTheMeasuredBaselineStays()
    {
        (HostElementLayout button, double? measured, _, int failures) = await CaptureAsync(typeof(BrokenLines));

        Assert.Null(button.SnapLines);
        Assert.Equal(measured, button.Baseline);
        Assert.Equal(1, failures);
    }

    private static async Task<(HostElementLayout Button, double? Measured, DragLine[] Lines, int Failures)> CaptureAsync(Type provider)
    {
        MauiUi ui = await MauiUi.StartAsync();
        return await ui.InvokeAsync(() =>
        {
            SurfaceHostMain.HostSurface surface = SurfaceHostMain.HostSurface.Create(ui, MauiXamlLoader.Load(View, null), path: null);
            try
            {
                surface.Renderer.UpdateLayout();
                var features = new FeatureHost();
                var builder = new AttributeTableBuilder();
                builder.AddCustomAttributes(typeof(Button), new FeatureAttribute(provider));
                features.AddTable(builder.CreateTable());
                var failures = new List<FeatureFailure>();
                features.Failed += failures.Add;
                var design = new HostDesign(surface.Load.Document!, surface.Load, features);
                int ok = surface.Load.Document!.Elements.First(e => e.Attribute("x:Name")?.Value == "ok").Index;
                int name = surface.Load.Document.Elements.First(e => e.Attribute("x:Name")?.Value == "name").Index;
                HostElementLayout[] layout = LayoutCapture.Capture(surface.Load, design);
                double? measured = LayoutCapture.Capture(surface.Load).Single(e => e.Index == ok).Baseline;
                return (layout.Single(e => e.Index == ok), measured, SnapLineBuilder.Build(new LayoutSnapshot(layout), [name], 0), failures.Count);
            }
            finally
            {
                ui.Application.Close(surface.Renderer.Host);
            }
        });
    }

    /// <summary>A button whose text sits 6 units in from either side, with a baseline of its own and one more ignored.</summary>
    public sealed class PaddedButtonLines : SnapLineProvider
    {
        public override IEnumerable<SnapLine> GetSnapLines(ModelItem item)
        {
            double width = item.View!.Bounds.Width;
            return [new SnapLine(SnapLineType.Left, 6), new SnapLine(SnapLineType.Baseline, 15), new SnapLine(SnapLineType.Right, width - 6), new SnapLine(SnapLineType.Baseline, 99)];
        }
    }

    /// <summary>A provider that throws.</summary>
    public sealed class BrokenLines : SnapLineProvider
    {
        public override IEnumerable<SnapLine> GetSnapLines(ModelItem item) => throw new InvalidOperationException("broken");
    }
}
