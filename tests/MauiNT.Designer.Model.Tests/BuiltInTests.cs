// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using MauiNT.Designer.Extensibility.Interaction;
using MauiNT.Designer.Extensibility.Metadata;
using MauiNT.Designer.Extensibility.Model;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Graphics;
using IOPath = System.IO.Path;

namespace MauiNT.Designer.Model.Tests;

/// <summary>
/// The built-in designers (MauiNT.Designer.Design) through the public API, on a live laid-out tree: placement in an
/// AbsoluteLayout, in a Grid, in stacks, defaults on drop, and the fault isolation of extension code.
/// </summary>
public sealed class BuiltInTests
{
    // AbsoluteLayout 400x300: Button "b" at 20,30 80x24; Entry "t" at 150,30 100x24; Grid "g" at 20,100 300x150 with
    // columns 100/* and rows 50/* (edges at x 20,120,320 and y 100,150,250); VerticalStackLayout "s" with two children.
    private const string Form = """
        <AbsoluteLayout xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                        xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
                        WidthRequest="400" HeightRequest="300">
            <Button x:Name="b" AbsoluteLayout.LayoutBounds="20,30,80,24"/>
            <Entry x:Name="t" AbsoluteLayout.LayoutBounds="150,30,100,24"/>
            <Grid x:Name="g" AbsoluteLayout.LayoutBounds="20,100,300,150" ColumnDefinitions="100,*" RowDefinitions="50,*">
                <Entry x:Name="cell" Grid.Column="1" Grid.Row="1" HorizontalOptions="Start" VerticalOptions="Start" WidthRequest="100" HeightRequest="24"/>
            </Grid>
            <VerticalStackLayout x:Name="s" AbsoluteLayout.LayoutBounds="340,30,50,AutoSize">
                <Button x:Name="one" HeightRequest="20"/>
                <Button x:Name="two" HeightRequest="20"/>
            </VerticalStackLayout>
        </AbsoluteLayout>
        """;

    // A Grid of two 300-wide columns whose Label fills the first one less its margin.
    private const string Stretched = """
        <Grid xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
              xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
              WidthRequest="600" HeightRequest="200" ColumnDefinitions="300,300">
            <Label x:Name="footer" Grid.Column="0" Margin="5" Text="Footer"/>
        </Grid>
        """;

    // A Grid of columns 100/* and rows 50/* whose Label has its row, row span and margin written as markup extensions.
    private const string Expressions = """
        <Grid xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
              xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
              WidthRequest="300" HeightRequest="200" ColumnDefinitions="100,*" RowDefinitions="50,*">
            <Grid.Resources>
                <x:Int32 x:Key="Second">1</x:Int32>
                <x:Int32 x:Key="One">1</x:Int32>
                <Thickness x:Key="Pad">10</Thickness>
            </Grid.Resources>
            <Label x:Name="tag" Grid.Row="{StaticResource Second}" Grid.RowSpan="{StaticResource One}" Margin="{StaticResource Pad}" HorizontalOptions="Start" VerticalOptions="Start" WidthRequest="50" HeightRequest="20"/>
        </Grid>
        """;

    private static void Has(string expected, string text) =>
        Assert.True(text.Contains(expected.ReplaceLineEndings("\n"), StringComparison.Ordinal), $"Expected:\n{expected}\nin:\n{text}");

    [Fact]
    public Task AbsoluteLayoutPlacementWritesTheLayoutBounds() => LiveDocument.RunAsync(Form, doc =>
    {
        CommandResult r = doc.Commands.Move([new Placement(doc.IndexOf("t"), new Rect(170.4, 61.6, 100, 24))], null);
        Has("<Entry x:Name=\"t\" AbsoluteLayout.LayoutBounds=\"170,62,100,24\"/>", doc.Text);
        Assert.Equal("Move Entry", r.Commit!.Description);
        Assert.Equal([doc.IndexOf("t")], r.Selection);
        return true;
    });

    [Fact]
    public Task GridPlacementPicksTheCellAndAMargin() => LiveDocument.RunAsync(Form, doc =>
    {
        CommandResult r = doc.Commands.Add(typeof(Button), doc.IndexOf("g"), new Rect(130, 160, 60, 20), new Size(96, 40));
        Has("<Button Text=\"Button\" Grid.Column=\"1\" Grid.Row=\"1\" Margin=\"10,10,0,0\" HorizontalOptions=\"Start\" VerticalOptions=\"Start\" WidthRequest=\"60\" HeightRequest=\"20\"/>", doc.Text);
        Assert.Single(r.Selection);
        return true;
    });

    [Fact]
    public Task GridPlacementBackToTheFirstCellRemovesRowAndColumn() => LiveDocument.RunAsync(Form, doc =>
    {
        doc.Commands.Move([new Placement(doc.IndexOf("cell"), new Rect(25, 105, 100, 24))], null);

        // Its 100 units now reach into the second column, so it spans it.
        Has("<Entry x:Name=\"cell\" HorizontalOptions=\"Start\" VerticalOptions=\"Start\" WidthRequest=\"100\" HeightRequest=\"24\" Grid.ColumnSpan=\"2\" Margin=\"5,5,0,0\"/>", doc.Text);
        return true;
    });

    [Fact]
    public Task GridPlacementKeepsTheCellsAndMarginWrittenAsMarkupExtensionsItDoesNotChange() => LiveDocument.RunAsync(Expressions, doc =>
    {
        Rect b = doc.Model.FromName("tag")!.View!.Bounds;

        // A resize: the row, the span and the margin are what they were.
        doc.Commands.Resize([new Placement(doc.IndexOf("tag"), new Rect(b.X, b.Y, 70, b.Height))]);
        Has("<Label x:Name=\"tag\" Grid.Row=\"{StaticResource Second}\" Grid.RowSpan=\"{StaticResource One}\" Margin=\"{StaticResource Pad}\" HorizontalOptions=\"Start\" VerticalOptions=\"Start\" WidthRequest=\"70\" HeightRequest=\"20\"/>", doc.Text);

        // A move to the next column in the same row, at the same offset: only the column is written.
        doc.Commands.Move([new Placement(doc.IndexOf("tag"), new Rect(b.X + 100, b.Y, 70, b.Height))], null);
        Has("<Label x:Name=\"tag\" Grid.Row=\"{StaticResource Second}\" Grid.RowSpan=\"{StaticResource One}\" Margin=\"{StaticResource Pad}\" HorizontalOptions=\"Start\" VerticalOptions=\"Start\" WidthRequest=\"70\" HeightRequest=\"20\" Grid.Column=\"1\"/>", doc.Text);

        // A move to another row and offset replaces the row and the margin.
        doc.Commands.Move([new Placement(doc.IndexOf("tag"), new Rect(b.X + 105, b.Y - 50, 70, b.Height))], null);
        Has("<Label x:Name=\"tag\" Grid.RowSpan=\"{StaticResource One}\" Margin=\"15,10,10,10\" HorizontalOptions=\"Start\" VerticalOptions=\"Start\" WidthRequest=\"70\" HeightRequest=\"20\" Grid.Column=\"1\"/>", doc.Text);
        return true;
    });

    [Fact]
    public Task StacksReorderOnMoveAndSizeOnResize() => LiveDocument.RunAsync(Form, doc =>
    {
        Assert.False(doc.Commands.IsFreeForm(doc.Model.FromName("s")!));

        // Dropping "one" with its centre past the centre of "two" reorders; nothing else changes.
        Rect two = doc.Model.FromName("two")!.View!.Bounds;
        doc.Commands.Move([new Placement(doc.IndexOf("one"), new Rect(two.X, two.Center.Y - 5, two.Width, 20))], null);
        Has("<Button x:Name=\"two\" HeightRequest=\"20\"/>\n        <Button x:Name=\"one\" HeightRequest=\"20\"/>", doc.Text);
        return true;
    });

    [Fact]
    public Task AResizeInAStackWritesTheSize() => LiveDocument.RunAsync(Form, doc =>
    {
        doc.Commands.Resize([new Placement(doc.IndexOf("two"), new Rect(340, 50, 40, 30))]);
        Has("<Button x:Name=\"two\" HeightRequest=\"30\" WidthRequest=\"40\"/>", doc.Text);
        return true;
    });

    [Fact]
    public Task ReparentingDropsTheOldLayoutsAttachedProperties() => LiveDocument.RunAsync(Form, doc =>
    {
        doc.Commands.Move([new Placement(doc.IndexOf("b"), new Rect(345, 100, 80, 24))], doc.IndexOf("s"));
        Has("<Button x:Name=\"two\" HeightRequest=\"20\"/>\n        <Button x:Name=\"b\"/>\n    </VerticalStackLayout>", doc.Text);
        return true;
    });

    [Fact]
    public Task AMoveInsideTheGridKeepsAFillingElementFilling() => LiveDocument.RunAsync(Stretched, doc =>
    {
        // Column 0 is 300 wide; the Label fills it less its margin: 5,5 .. 295,195. Nudged 1 right and 1 down.
        doc.Commands.Move([new Placement(doc.IndexOf("footer"), new Rect(6, 6, 290, 190))], null);
        Has("<Label x:Name=\"footer\" Grid.Column=\"0\" Margin=\"6,6,4,4\" Text=\"Footer\"/>", doc.Text);
        Assert.DoesNotContain("WidthRequest=\"290\"", doc.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("HorizontalOptions", doc.Text, StringComparison.Ordinal);
        return true;
    });

    [Fact]
    public Task AResizeOfAFillingElementChangesItsMarginAndSpan() => LiveDocument.RunAsync(Stretched, doc =>
    {
        doc.Commands.Resize([new Placement(doc.IndexOf("footer"), new Rect(5, 5, 340, 190))]);
        Has("<Label x:Name=\"footer\" Grid.Column=\"0\" Margin=\"5,5,255,5\" Text=\"Footer\" Grid.ColumnSpan=\"2\"/>", doc.Text);
        return true;
    });

    [Fact]
    public Task SingleChildContainersTakeOneChild() => LiveDocument.RunAsync("""
        <AbsoluteLayout xmlns="http://schemas.microsoft.com/dotnet/2021/maui" xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml">
            <Border x:Name="empty" AbsoluteLayout.LayoutBounds="0,0,50,50"/>
            <Border x:Name="full" AbsoluteLayout.LayoutBounds="60,0,50,50"><Button/></Border>
        </AbsoluteLayout>
        """, doc =>
    {
        Assert.True(doc.Commands.CanParent(doc.Model.FromName("empty")!, typeof(Button)));
        Assert.False(doc.Commands.CanParent(doc.Model.FromName("full")!, typeof(Button)));
        Assert.False(doc.Commands.CanParent(doc.Model.FromName("empty")!, typeof(string)));
        return true;
    });

    [Fact]
    public Task AThrowingExtensionFallsBackRevertsItsChangesAndIsDisabled() => LiveDocument.RunAsync(
        Form,
        doc =>
        {
            Assert.IsType<ThrowingAbsoluteLayoutAdapter>(doc.Features.Get<PlacementAdapter>(typeof(AbsoluteLayout))[0]);
            for (int i = 1; i <= FeatureHost.FailureLimit; i++)
            {
                doc.Commands.Move([new Placement(doc.IndexOf("t"), new Rect(160 + i, 40, 100, 24))], null);

                // The built-in AbsoluteLayout adapter placed it; the extension's half-done change was reverted.
                Has($"<Entry x:Name=\"t\" AbsoluteLayout.LayoutBounds=\"{160 + i},40,100,24\"/>", doc.Text);
                Assert.DoesNotContain("AutomationId=", doc.Text, StringComparison.Ordinal);
            }

            Assert.Equal(FeatureHost.FailureLimit, doc.Features.Failures.Count);
            FeatureFailure last = doc.Features.Failures[^1];
            Assert.True(last.Disabled);
            Assert.Contains(nameof(ThrowingAbsoluteLayoutAdapter), last.Provider, StringComparison.Ordinal);
            Assert.Contains(nameof(ThrowingAbsoluteLayoutAdapter.SetPosition), last.StackTrace, StringComparison.Ordinal);

            // Disabled for the session: the built-in is used directly from now on.
            Assert.IsType<MauiNT.Designer.Design.AbsoluteLayoutPlacementAdapter>(doc.Features.Get<PlacementAdapter>(typeof(AbsoluteLayout))[0]);
            return true;
        },
        features =>
        {
            var builder = new AttributeTableBuilder();
            builder.AddCustomAttributes(typeof(AbsoluteLayout), new FeatureAttribute(typeof(ThrowingAbsoluteLayoutAdapter)));
            features.AddTable(builder.CreateTable());
        });

    [Fact]
    public Task AFailingDefaultInitializerIsSkipped() => LiveDocument.RunAsync(
        Form,
        doc =>
        {
            doc.Commands.Add(typeof(Button), 0, new Rect(10, 260, 0, 0), new Size(96, 40));
            Has("<Button Text=\"Button\" AbsoluteLayout.LayoutBounds=\"10,260,96,40\"/>", doc.Text);
            Assert.Single(doc.Features.Failures);
            return true;
        },
        features =>
        {
            var builder = new AttributeTableBuilder();
            builder.AddCustomAttributes(typeof(Button), new FeatureAttribute(typeof(ThrowingInitializer)));
            features.AddTable(builder.CreateTable());
        });

    // A project control keeps its constructor's defaults; the built-in initializer of its MAUI base class does not run.
    [Fact]
    public Task AProjectControlDoesNotGetItsBuiltInBaseClassesDefaults() => LiveDocument.RunAsync(Form, doc =>
    {
        doc.Commands.Add(typeof(ProjectBadge), 0, new Rect(10, 200, 0, 0), new Size(120, 40), null, place: true, AddSizing.Auto);
        string line = doc.Text.Split('\n').Single(l => l.Contains(":ProjectBadge", StringComparison.Ordinal)).Trim();
        Assert.DoesNotContain("Stroke", line, StringComparison.Ordinal);
        Assert.DoesNotContain("WidthRequest", line, StringComparison.Ordinal);
        Assert.Contains("AbsoluteLayout.LayoutBounds=\"10,200,AutoSize,AutoSize\"", line, StringComparison.Ordinal);

        // A MAUI Border still gets them.
        doc.Commands.Add(typeof(Border), 0, new Rect(10, 250, 0, 0), new Size(100, 100));
        Has("<Border Stroke=\"Black\" StrokeThickness=\"1\"", doc.Text);
        return true;
    });

    [Fact]
    public Task DroppedShapesGetTheirDefaults() => LiveDocument.RunAsync(Form, doc =>
    {
        doc.Commands.Add(typeof(Rectangle), 0, new Rect(200, 200, 40, 30), new Size(100, 60));
        Has("<Rectangle Fill=\"SteelBlue\" AbsoluteLayout.LayoutBounds=\"200,200,40,30\"/>", doc.Text);
        return true;
    });

    [Fact]
    public void DesignAssembliesAreFoundNextToTheRuntimeAssemblyOrInThePackage()
    {
        string root = Directory.CreateTempSubdirectory("designer-locate-").FullName;
        try
        {
            string bin = Directory.CreateDirectory(IOPath.Combine(root, "bin")).FullName;
            File.WriteAllText(IOPath.Combine(bin, "Local.dll"), string.Empty);
            File.WriteAllText(IOPath.Combine(bin, "Local.Design.dll"), string.Empty);
            string lib = Directory.CreateDirectory(IOPath.Combine(root, "pkg", "lib", "net10.0")).FullName;
            File.WriteAllText(IOPath.Combine(lib, "Vendor.dll"), string.Empty);
            string design = Directory.CreateDirectory(IOPath.Combine(root, "pkg", "design")).FullName;
            File.WriteAllText(IOPath.Combine(design, "Vendor.Design.dll"), string.Empty);
            File.WriteAllText(IOPath.Combine(bin, "Plain.dll"), string.Empty);

            IReadOnlyList<string> found = DesignAssemblyLocator.Find(
                [IOPath.Combine(bin, "Local.dll"), IOPath.Combine(lib, "Vendor.dll"), IOPath.Combine(bin, "Plain.dll"), IOPath.Combine(bin, "Local.Design.dll")]);
            Assert.Equal([IOPath.Combine(bin, "Local.Design.dll"), IOPath.Combine(design, "Vendor.Design.dll")], found);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>Starts a change, then throws: the change must be reverted and the built-in used.</summary>
    public sealed class ThrowingAbsoluteLayoutAdapter : PlacementAdapter
    {
        /// <inheritdoc/>
        public override bool IsFreeForm => true;

        /// <inheritdoc/>
        public override void SetPosition(ModelItem panel, PlacementRequest request)
        {
            request.Item.Properties["AutomationId"].SetValue("half done");
            throw new InvalidOperationException("Vendor bug");
        }
    }

    /// <summary>A default initializer that fails.</summary>
    public sealed class ThrowingInitializer : DefaultInitializer
    {
        /// <inheritdoc/>
        public override void InitializeDefaults(ModelItem item) => throw new InvalidOperationException("Vendor bug");
    }
}

/// <summary>A project control derived from a MAUI control, with its own defaults.</summary>
public sealed class ProjectBadge : Border
{
    /// <summary>Initializes a new instance of the <see cref="ProjectBadge"/> class.</summary>
    public ProjectBadge()
    {
        WidthRequest = 160;
        HeightRequest = 80;
        StrokeThickness = 2;
    }
}
