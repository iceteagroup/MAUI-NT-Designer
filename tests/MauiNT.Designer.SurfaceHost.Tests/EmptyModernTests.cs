// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

namespace MauiNT.Designer.SurfaceHost.Tests;

/// <summary>
/// The modern controls that draw nothing of their extent while empty get the dotted design border until they have items;
/// a modern control that always shows its extent, and a control built on ContentView, get none.
/// </summary>
public sealed class EmptyModernTests
{
    static EmptyModernTests() => Environment.SetEnvironmentVariable("MAUINT_PLATFORM", "headless");

    private static Microsoft.Maui.Controls.Element Create(string name) => (Microsoft.Maui.Controls.Element)Activator.CreateInstance(Type.GetType($"MauiNt.Modern.{name}, MauiNt.Modern", throwOnError: true)!)!;

    [Fact]
    public async Task EmptyModernControlsAreOutlinedUntilTheyHaveItems()
    {
        MauiUi ui = await MauiUi.StartAsync();
        await ui.InvokeAsync(() =>
        {
            foreach (string name in (string[])["ActivityTimeline", "ApprovalTrail", "AvatarGroup", "ChartView", "ChipGroup", "KanbanBoard", "OrgChart", "ProgressStepper", "SegmentedButton", "Sparkline"])
            {
                Assert.True(LayoutCapture.HasNoBorder(Create(name)), name);
            }

            foreach (string name in (string[])["ActionCard", "MapView", "RadialGauge", "QueryBuilder", "NumericUpDown"])
            {
                Assert.False(LayoutCapture.HasNoBorder(Create(name)), name);
            }

            Assert.True(LayoutCapture.HasNoBorder(new Microsoft.Maui.Controls.ContentView()));
            Microsoft.Maui.Controls.Element sparkline = Create("Sparkline");
            sparkline.GetType().GetProperty("Values")!.SetValue(sparkline, new double[] { 1, 2, 3 });
            Assert.False(LayoutCapture.HasNoBorder(sparkline));
            return 0;
        });
    }
}
