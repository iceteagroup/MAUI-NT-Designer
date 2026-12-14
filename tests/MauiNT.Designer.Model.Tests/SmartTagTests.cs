// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using MauiNT.Designer.Core.Hosting;
using MauiNT.Designer.Extensibility.Interaction;
using MauiNT.Designer.Extensibility.Metadata;
using MauiNT.Designer.Extensibility.Model;
using Microsoft.Maui.Controls;

namespace MauiNT.Designer.Model.Tests;

/// <summary>
/// M4: smart tags (the built-in actions of MAUI views and layouts, and a vendor's through the attribute table) and the
/// context menu entries of designer extensions, through the surface host on live documents: listed, run as one undo
/// step, and isolated when extension code throws.
/// </summary>
public sealed class SmartTagTests
{
    private const string Form = """
        <AbsoluteLayout xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                        xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
                        WidthRequest="400" HeightRequest="300">
            <Grid x:Name="g" AbsoluteLayout.LayoutBounds="20,100,300,150" ColumnDefinitions="100,*" RowDefinitions="50,*"/>
            <StackLayout x:Name="stack" AbsoluteLayout.LayoutBounds="20,20,100,60" Spacing="4">
                <Label Text="One"/>
            </StackLayout>
            <VerticalStackLayout x:Name="vertical" AbsoluteLayout.LayoutBounds="150,20,100,60" Spacing="6">
                <Label Text="Two"/>
            </VerticalStackLayout>
            <BoxView x:Name="box" AbsoluteLayout.LayoutBounds="340,20,40,30" WidthRequest="40" Margin="2" Color="Red"/>
        </AbsoluteLayout>
        """;

    private static string Golden(string text) => text.ReplaceLineEndings("\n");

    private static string[] Names(HostResponse response) => [.. response.Actions!.Select(a => $"{a.Kind}:{a.DisplayName}")];

    private static HostResponse Invoke(LiveDocument doc, string name, string title)
    {
        HostAction action = doc.Design.Actions(1, doc.IndexOf(name)).Actions!.Single(a => a.DisplayName == title);
        return doc.Design.Run(1, new HostEdit { Kind = HostEditKind.Invoke, Target = doc.IndexOf(name), ActionId = action.Id });
    }

    [Fact]
    public Task TheGridAndTheLayoutsListTheirOwnActionsFirst() => LiveDocument.RunAsync(Form, doc =>
    {
        Assert.Equal(
            ["header:Grid", "method:Add row", "method:Add column", "method:Remove last row", "method:Remove last column", "property:RowSpacing", "property:ColumnSpacing",
                "header:Layout", "method:Reset size", "method:Fill parent"],
            Names(doc.Design.Actions(1, doc.IndexOf("g"))));
        Assert.Equal(
            ["header:Stack layout", "property:Orientation", "method:Arrange horizontally", "method:Arrange vertically", "property:Spacing", "header:Layout", "method:Reset size", "method:Fill parent"],
            Names(doc.Design.Actions(1, doc.IndexOf("stack"))));
        Assert.Equal(
            ["header:Vertical stack layout", "method:Arrange horizontally", "property:Spacing", "header:Layout", "method:Reset size", "method:Fill parent"],
            Names(doc.Design.Actions(1, doc.IndexOf("vertical"))));
        Assert.Equal(["0:0", "0:1", "0:2"], doc.Design.Actions(1, doc.IndexOf("vertical")).Actions!.Take(3).Select(a => a.Id));
        Assert.True(doc.Design.HasActions(doc.IndexOf("box")));

        // A property entry names the property it edits; the other entries name none.
        Assert.Equal("RowSpacing", doc.Design.Actions(1, doc.IndexOf("g")).Actions!.Single(a => a.DisplayName == "RowSpacing").Property);
        Assert.Null(doc.Design.Actions(1, doc.IndexOf("g")).Actions!.Single(a => a.DisplayName == "Add row").Property);
        return true;
    });

    [Fact]
    public Task AddRowSplitsTheLastRowAsOneUndoStep() => LiveDocument.RunAsync(Form, doc =>
    {
        // The last row (y 150..250, *) split in two 50* rows; the compact form stays. Removing the last of two columns
        // leaves one, which is the same as none.
        HostResponse added = Invoke(doc, "g", "Add row");
        Assert.Equal("Add row", added.Description);
        Assert.False(added.ViewChanged);
        Assert.Equal(Golden(Form).Replace("RowDefinitions=\"50,*\"", "RowDefinitions=\"50,50*,50*\"", StringComparison.Ordinal), added.Text);
        Assert.Equal(
            Golden(Form).Replace("ColumnDefinitions=\"100,*\" RowDefinitions=\"50,*\"", "RowDefinitions=\"50,50*,50*\"", StringComparison.Ordinal),
            Invoke(doc, "g", "Remove last column").Text);
        return true;
    });

    [Fact]
    public Task AStackLayoutTurnsByItsOrientationAndAVerticalStackLayoutByItsType() => LiveDocument.RunAsync(Form, doc =>
    {
        Assert.Equal(
            Golden(Form).Replace("Spacing=\"4\">", "Spacing=\"4\" Orientation=\"Horizontal\">", StringComparison.Ordinal),
            Invoke(doc, "stack", "Arrange horizontally").Text);
        Assert.Equal(
            Golden(Form)
                .Replace("Spacing=\"4\">", "Spacing=\"4\" Orientation=\"Horizontal\">", StringComparison.Ordinal)
                .Replace("<VerticalStackLayout x:Name=\"vertical\"", "<HorizontalStackLayout x:Name=\"vertical\"", StringComparison.Ordinal)
                .Replace("</VerticalStackLayout>", "</HorizontalStackLayout>", StringComparison.Ordinal),
            Invoke(doc, "vertical", "Arrange horizontally").Text);

        // The changed element has the other type's actions.
        Assert.Equal("header:Horizontal stack layout", Names(doc.Design.Actions(1, doc.IndexOf("vertical")))[0]);
        return true;
    });

    [Fact]
    public Task TheLayoutActionsOfAnAbsoluteLayoutChild() => LiveDocument.RunAsync(Form, doc =>
    {
        Assert.Equal(
            Golden(Form).Replace(
                "<BoxView x:Name=\"box\" AbsoluteLayout.LayoutBounds=\"340,20,40,30\" WidthRequest=\"40\" Margin=\"2\" Color=\"Red\"/>",
                "<BoxView x:Name=\"box\" AbsoluteLayout.LayoutBounds=\"340,20,AutoSize,AutoSize\" Margin=\"2\" Color=\"Red\"/>",
                StringComparison.Ordinal),
            Invoke(doc, "box", "Reset size").Text);
        Assert.Equal(
            Golden(Form).Replace(
                "<BoxView x:Name=\"box\" AbsoluteLayout.LayoutBounds=\"340,20,40,30\" WidthRequest=\"40\" Margin=\"2\" Color=\"Red\"/>",
                "<BoxView x:Name=\"box\" AbsoluteLayout.LayoutBounds=\"0,0,1,1\" Color=\"Red\" AbsoluteLayout.LayoutFlags=\"All\"/>",
                StringComparison.Ordinal),
            Invoke(doc, "box", "Fill parent").Text);
        return true;
    });

    [Fact]
    public Task AnActionThatIsNotACommandIsRefused() => LiveDocument.RunAsync(Form, doc =>
    {
        HostResponse header = doc.Design.Run(1, new HostEdit { Kind = HostEditKind.Invoke, Target = doc.IndexOf("g"), ActionId = "0:0" });
        Assert.Equal("'0:0' is not a command of Grid.", header.Error);
        Assert.Equal(Golden(Form), doc.Text);
        return true;
    });

    [Fact]
    public Task AVendorsActionsComeFirstAndItsFailuresAreIsolated() => LiveDocument.RunAsync(
        Form,
        doc =>
        {
            HostResponse listed = doc.Design.Actions(1, doc.IndexOf("box"));

            // The throwing provider adds nothing and is reported; the vendor's actions come before the built-in ones.
            Assert.Equal(["header:Gauge", "method:Make blue", "method:Explode", "header:Layout", "method:Reset size", "method:Fill parent"], Names(listed));
            Assert.Contains(listed.Failures!, f => f.Message.Contains(nameof(ThrowingActions), StringComparison.Ordinal));

            Assert.Equal(Golden(Form).Replace("Color=\"Red\"", "Color=\"Blue\"", StringComparison.Ordinal), Invoke(doc, "box", "Make blue").Text);

            // A command that throws: what it changed is reverted, the failure is reported against its provider.
            HostResponse exploded = Invoke(doc, "box", "Explode");
            Assert.Null(exploded.Text);
            Assert.Null(exploded.Error);
            Assert.Contains(exploded.Failures!, f => f.Message.Contains($"{nameof(VendorActions)} failed", StringComparison.Ordinal));
            Assert.Equal(Golden(Form).Replace("Color=\"Red\"", "Color=\"Blue\"", StringComparison.Ordinal), doc.Text);
            return true;
        },
        features =>
        {
            var builder = new AttributeTableBuilder();
            builder.AddCustomAttributes(typeof(BoxView), new FeatureAttribute(typeof(VendorActions)), new FeatureAttribute(typeof(ThrowingActions)));
            features.AddTable(builder.CreateTable());
        });

    [Fact]
    public Task AnExtensionsMenuEntriesAreListedAndRunAsOneUndoStep() => LiveDocument.RunAsync(
        Form,
        doc =>
        {
            int box = doc.IndexOf("box");
            HostMenuItem[] items = doc.Design.MenuItems(1, [box]).MenuItems!;
            Assert.Equal(
                ["0:0 - Reset color True", "0:1 - Tint True", "0:1/0 0:1 Green True", "0:1/1 0:1 Blue True", "0:2 - Locked False", "0:2/0 0:2 Never True", "0:3 - Properties True", "1:0 - Edit Additional Templates False"],
                items.Select(m => $"{m.Id} {m.ParentId ?? "-"} {m.Title} {m.Enabled}"));

            // The vendor's entries, then the built-in Edit Additional Templates (disabled: a BoxView has no template).
            Assert.All(items[..^1], m => Assert.False(m.BuiltIn));
            Assert.True(items[^1].BuiltIn);
            Assert.Equal("properties", items[^2].Command);

            HostResponse green = doc.Design.Run(1, new HostEdit { Kind = HostEditKind.MenuCommand, Indexes = [box], ActionId = "0:1/0" });
            Assert.Equal("Green", green.Description);
            Assert.Equal([box], green.Selection!);
            Assert.Equal(Golden(Form).Replace("Color=\"Red\"", "Color=\"Green\"", StringComparison.Ordinal), green.Text);

            // A submenu, an entry in a disabled submenu and a designer command do not run here.
            Assert.Equal("'Tint' cannot be run.", doc.Design.Run(1, new HostEdit { Kind = HostEditKind.MenuCommand, Indexes = [box], ActionId = "0:1" }).Error);
            Assert.Equal("'Never' cannot be run.", doc.Design.Run(1, new HostEdit { Kind = HostEditKind.MenuCommand, Indexes = [box], ActionId = "0:2/0" }).Error);
            Assert.Equal("'Properties' cannot be run.", doc.Design.Run(1, new HostEdit { Kind = HostEditKind.MenuCommand, Indexes = [box], ActionId = "0:3" }).Error);
            Assert.Equal("'9:9' is not a context menu entry of the selection.", doc.Design.Run(1, new HostEdit { Kind = HostEditKind.MenuCommand, Indexes = [box], ActionId = "9:9" }).Error);

            // Reset color: one undo step that the entry throws in the middle of is reverted and reported.
            HostResponse reset = doc.Design.Run(1, new HostEdit { Kind = HostEditKind.MenuCommand, Indexes = [box], ActionId = "0:0" });
            Assert.Null(reset.Text);
            Assert.Contains(reset.Failures!, f => f.Message.Contains($"{nameof(VendorMenu)} failed", StringComparison.Ordinal));
            Assert.Equal(Golden(Form).Replace("Color=\"Red\"", "Color=\"Green\"", StringComparison.Ordinal), doc.Text);

            // Another type has none of them, only the built-in entry; an empty selection has none at all.
            Assert.Equal(["Edit Additional Templates"], doc.Design.MenuItems(1, [doc.IndexOf("g")]).MenuItems!.Select(m => m.Title));
            Assert.Empty(doc.Design.MenuItems(1, []).MenuItems!);
            return true;
        },
        features =>
        {
            var builder = new AttributeTableBuilder();
            builder.AddCustomAttributes(typeof(BoxView), new FeatureAttribute(typeof(VendorMenu)));
            features.AddTable(builder.CreateTable());
        });

    /// <summary>A vendor's smart tag: a command that works, and one that changes the source and then throws.</summary>
    public sealed class VendorActions : ActionProvider
    {
        /// <inheritdoc/>
        public override IEnumerable<DesignerAction> GetActions(ModelItem item)
        {
            yield return new DesignerActionHeader("Gauge");
            yield return new DesignerActionMethod("Make blue", e => e.Properties["Color"].SetValue("Blue"));
            yield return new DesignerActionMethod("Explode", e =>
            {
                e.Properties["Color"].SetValue("Black");
                throw new InvalidOperationException("Vendor bug");
            });
        }
    }

    /// <summary>A smart-tag provider that fails while listing.</summary>
    public sealed class ThrowingActions : ActionProvider
    {
        /// <inheritdoc/>
        public override IEnumerable<DesignerAction> GetActions(ModelItem item) => throw new InvalidOperationException("Vendor bug");
    }

    /// <summary>A vendor's context menu entries: a command, a submenu, a disabled submenu and a designer command.</summary>
    public sealed class VendorMenu : ContextMenuProvider
    {
        /// <inheritdoc/>
        public override IEnumerable<MenuAction> GetItems(IReadOnlyList<ModelItem> selection)
        {
            yield return new MenuAction("Reset color", items =>
            {
                items[0].Properties["Color"].ClearValue();
                throw new InvalidOperationException("Vendor bug");
            });
            var tint = new MenuAction("Tint");
            tint.Children.Add(new MenuAction("Green", items => items[0].Properties["Color"].SetValue("Green")));
            tint.Children.Add(new MenuAction("Blue", items => items[0].Properties["Color"].SetValue("Blue")));
            yield return tint;
            var locked = new MenuAction("Locked") { Enabled = false };
            locked.Children.Add(new MenuAction("Never", items => items[0].Properties["Color"].SetValue("Black")));
            yield return locked;
            yield return new MenuAction("Properties") { DesignerCommand = "properties" };
        }
    }
}
