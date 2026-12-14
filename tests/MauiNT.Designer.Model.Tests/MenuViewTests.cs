// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using MauiNT.Designer.Core.Hosting;
using MauiNT.Designer.SurfaceHost;
using Microsoft.Maui.Controls;

namespace MauiNT.Designer.Model.Tests;

/// <summary>Context flyouts: "New" writes one, and the surface shows it open while its owner or one of its items is selected.</summary>
public sealed class MenuViewTests
{
    private const string View = """
        <AbsoluteLayout xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                        xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
                        WidthRequest="500" HeightRequest="400">
            <Button x:Name="ok" Text="OK" AbsoluteLayout.LayoutBounds="20,20,80,30">
                <FlyoutBase.ContextFlyout>
                    <MenuFlyout>
                        <MenuFlyoutItem x:Name="copy" Text="Copy"/>
                        <MenuFlyoutSeparator/>
                        <MenuFlyoutSubItem x:Name="more" Text="More">
                            <MenuFlyoutItem x:Name="paste" Text="Paste"/>
                        </MenuFlyoutSubItem>
                    </MenuFlyout>
                </FlyoutBase.ContextFlyout>
            </Button>
            <Label x:Name="label" AbsoluteLayout.LayoutBounds="300,20,100,20" Text="A"/>
        </AbsoluteLayout>
        """;

    private static int IndexOf(LiveDocument doc, string localName) => doc.Model.Document.Elements.First(e => e.LocalName == localName).Index;

    [Fact]
    public Task TheOwnersFlyoutIsShownBelowItAndClosesWithAnotherSelection() => LiveDocument.RunAsync(View, doc =>
    {
        int ok = doc.IndexOf("ok"), menu = IndexOf(doc, "MenuFlyout"), copy = doc.IndexOf("copy"), paste = doc.IndexOf("paste");
        Assert.True(doc.Design.ShowMenusFor(ok, doc.Layout));
        Assert.False(doc.Design.ShowMenusFor(ok, doc.Layout));

        HostElementLayout[] layout = LayoutCapture.Capture(doc.Design.Load, doc.Design);
        HostElementLayout card = Assert.Single(layout, e => e.Index == menu);
        Assert.Equal((ok, true, "MenuFlyout", 20d, 50d), (card.ParentIndex, card.InMenu, card.TypeName, card.X, card.Y));
        HostElementLayout item = Assert.Single(layout, e => e.Index == copy);
        Assert.Equal((menu, "MenuFlyoutItem"), (item.ParentIndex, item.TypeName));
        Assert.True(item.Y >= card.Y && item.Height > 0);
        Assert.DoesNotContain(layout, e => e.Index == paste);

        // The property grid reads the flyout's own objects; the bounds are the stand-in's.
        Assert.IsType<MenuFlyoutItem>(doc.Model.ItemAt(copy).View!.PlatformObject);

        Assert.True(doc.Design.ShowMenusFor(doc.IndexOf("label"), doc.Layout));
        Assert.DoesNotContain(LayoutCapture.Capture(doc.Design.Load, doc.Design), e => e.InMenu);
        return true;
    });

    [Fact]
    public Task ASelectedSubmenuItemOpensItsSubmenuToTheRight() => LiveDocument.RunAsync(View, doc =>
    {
        int more = doc.IndexOf("more"), paste = doc.IndexOf("paste");
        Assert.True(doc.Design.ShowMenusFor(paste, doc.Layout));
        HostElementLayout[] layout = LayoutCapture.Capture(doc.Design.Load, doc.Design);
        HostElementLayout row = Assert.Single(layout, e => e.Index == more);
        HostElementLayout inner = Assert.Single(layout, e => e.Index == paste);
        Assert.Equal(more, inner.ParentIndex);
        Assert.True(inner.X >= row.X + row.Width - 1);
        Assert.Equal(doc.Model.Document.Elements[paste].Parent!.Index, more);
        return true;
    });

    [Fact]
    public Task NewWritesAContextFlyoutAsAnAttachedPropertyElement() => LiveDocument.RunAsync(View, doc =>
    {
        XamlModelItem label = doc.Model.ItemAt(doc.IndexOf("label"));
        PropertyRow row = Assert.Single(PropertyGrid.List([label], doc.Features, withEvents: false).Properties, r => r.Name == "FlyoutBase.ContextFlyout");
        Assert.True(row.CanCreate);
        Assert.Contains(PropertyCommands.NewTypes(label, doc.Features, "FlyoutBase.ContextFlyout", []), t => t.Name == "MenuFlyout");

        using (Extensibility.Model.ModelEditingScope scope = label.BeginEdit("New"))
        {
            PropertyCommands.New([label], doc.Features, "FlyoutBase.ContextFlyout", typeof(MenuFlyout));
            scope.Complete();
        }

        Assert.Contains("""
                <Label x:Name="label" AbsoluteLayout.LayoutBounds="300,20,100,20" Text="A">
                    <FlyoutBase.ContextFlyout>
                        <MenuFlyout/>
                    </FlyoutBase.ContextFlyout>
                </Label>
            """.ReplaceLineEndings("\n"), doc.Text, StringComparison.Ordinal);
        return true;
    });
}
