// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using MauiNT.Designer.Design;
using MauiNT.Designer.Extensibility.Metadata;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;

[assembly: ProvideMetadata(typeof(BuiltInMetadata))]

namespace MauiNT.Designer.Design;

/// <summary>Attaches the built-in designers to the MAUI controls, the same way a third-party design assembly does.</summary>
/// <remarks>
/// M3 (docs/PLAN.md) ports placement, parenting and the toolbox defaults; M4 the Grid's tracks (rails), alignment pins,
/// smart tags, the collection and category editors; a ScrollView brings the selection into view. M5 the toolbox
/// defaults of MAUI NT's modern controls.
/// </remarks>
public sealed class BuiltInMetadata : IProvideAttributeTable
{
    /// <inheritdoc/>
    public AttributeTable AttributeTable
    {
        get
        {
            var b = new AttributeTableBuilder();

            // Layout. Lookup takes the most derived type, so AbsoluteLayout and Grid win over Layout.
            b.AddCustomAttributes(typeof(Layout), new FeatureAttribute(typeof(FlowPlacementAdapter)), new FeatureAttribute(typeof(LayoutParentAdapter)));
            b.AddCustomAttributes(typeof(AbsoluteLayout), new FeatureAttribute(typeof(AbsoluteLayoutPlacementAdapter)));
            b.AddCustomAttributes(typeof(Grid), new FeatureAttribute(typeof(GridPlacementAdapter)));
            foreach (Type single in new[] { typeof(ContentPage), typeof(ContentView), typeof(Border), typeof(ScrollView) })
            {
                b.AddCustomAttributes(single, new FeatureAttribute(typeof(ContentPlacementAdapter)), new FeatureAttribute(typeof(SingleChildParentAdapter)));
            }

            // Design-time views that follow the selection.
            b.AddCustomAttributes(typeof(ScrollView), new FeatureAttribute(typeof(ScrollViewSelection)));

            // Smart tags: every view's layout actions, then those of its own type (most specific first).
            b.AddCustomAttributes(typeof(View), new FeatureAttribute(typeof(LayoutActions)));

            // Context menu entries: Edit Additional Templates (Phase 16q).
            b.AddCustomAttributes(typeof(View), new FeatureAttribute(typeof(AdditionalTemplatesMenu)));
            b.AddCustomAttributes(typeof(StackBase), new FeatureAttribute(typeof(StackActions)));
            b.AddCustomAttributes(typeof(FlexLayout), new FeatureAttribute(typeof(FlexLayoutActions)));
            b.AddCustomAttributes(typeof(Grid), new FeatureAttribute(typeof(GridActions)));

            // Collection editors (Phase 7): a layout's children, a Grid's tracks, a view's gesture recognizers, an
            // element's behaviors and triggers, a gradient's stops and a menu flyout's items.
            b.AddCustomAttributes(typeof(Layout), "Children", new PropertyValueEditorAttribute(typeof(CollectionEditor)));
            b.AddCustomAttributes(typeof(Grid), "RowDefinitions", new PropertyValueEditorAttribute(typeof(GridRowsEditor)));
            b.AddCustomAttributes(typeof(Grid), "ColumnDefinitions", new PropertyValueEditorAttribute(typeof(GridColumnsEditor)));
            b.AddCustomAttributes(typeof(View), "GestureRecognizers", new PropertyValueEditorAttribute(typeof(GestureRecognizersEditor)));
            b.AddCustomAttributes(typeof(VisualElement), "Behaviors", new PropertyValueEditorAttribute(typeof(BehaviorsEditor)));
            b.AddCustomAttributes(typeof(VisualElement), "Triggers", new PropertyValueEditorAttribute(typeof(TriggersEditor)));
            b.AddCustomAttributes(typeof(GradientBrush), "GradientStops", new PropertyValueEditorAttribute(typeof(GradientStopsEditor)));
            b.AddCustomAttributes(typeof(MenuFlyout), "Items", new PropertyValueEditorAttribute(typeof(MenuItemsEditor)));
            b.AddCustomAttributes(typeof(MenuFlyoutSubItem), "Items", new PropertyValueEditorAttribute(typeof(MenuItemsEditor)));

            // Category editors (Phase 16d): the Layout block of every view, the Text block of the views with fonts.
            b.AddCustomAttributes(typeof(View), new CategoryEditorAttribute(typeof(LayoutCategoryEditor)));
            foreach (Type text in new[] { typeof(Label), typeof(Button), typeof(Entry), typeof(Editor), typeof(SearchBar), typeof(Picker), typeof(DatePicker), typeof(TimePicker), typeof(RadioButton), typeof(Span) })
            {
                b.AddCustomAttributes(text, new CategoryEditorAttribute(typeof(TextCategoryEditor)));
            }

            // Defaults when dropped from the toolbox.
            foreach (Type text in new[] { typeof(Button), typeof(Label), typeof(Entry), typeof(Editor) })
            {
                b.AddCustomAttributes(text, new FeatureAttribute(typeof(TextInitializer)));
            }

            b.AddCustomAttributes(typeof(RadioButton), new FeatureAttribute(typeof(ContentInitializer)));
            b.AddCustomAttributes(typeof(SearchBar), new FeatureAttribute(typeof(PlaceholderInitializer)));
            b.AddCustomAttributes(typeof(ProgressBar), new FeatureAttribute(typeof(ProgressBarInitializer)));
            b.AddCustomAttributes(typeof(ActivityIndicator), new FeatureAttribute(typeof(ActivityIndicatorInitializer)));
            b.AddCustomAttributes(typeof(Border), new FeatureAttribute(typeof(BorderInitializer)));
            b.AddCustomAttributes(typeof(BoxView), new FeatureAttribute(typeof(BoxViewInitializer)));
            b.AddCustomAttributes(typeof(Rectangle), new FeatureAttribute(typeof(RectangleInitializer)));
            b.AddCustomAttributes(typeof(Ellipse), new FeatureAttribute(typeof(EllipseInitializer)));
            b.AddCustomAttributes(typeof(Line), new FeatureAttribute(typeof(LineInitializer)));
            b.AddCustomAttributes(typeof(Polygon), new FeatureAttribute(typeof(PolygonInitializer)));
            b.AddCustomAttributes(typeof(Polyline), new FeatureAttribute(typeof(PolylineInitializer)));
            b.AddCustomAttributes(typeof(Microsoft.Maui.Controls.Shapes.Path), new FeatureAttribute(typeof(PathInitializer)));

            // MAUI NT's modern controls (M5): enough content to show what they are.
            b.AddCustomAttributes(typeof(MauiNt.Modern.ChipLabel), new FeatureAttribute(typeof(ChipLabelInitializer)));
            b.AddCustomAttributes(typeof(MauiNt.Modern.Avatar), new FeatureAttribute(typeof(AvatarInitializer)));
            b.AddCustomAttributes(typeof(MauiNt.Modern.MeterBar), new FeatureAttribute(typeof(MeterBarInitializer)));
            b.AddCustomAttributes(typeof(MauiNt.Modern.RadialGauge), new FeatureAttribute(typeof(RadialGaugeInitializer)));
            b.AddCustomAttributes(typeof(MauiNt.Modern.KpiPanel), new FeatureAttribute(typeof(KpiPanelInitializer)));
            b.AddCustomAttributes(typeof(MauiNt.Modern.InfoBar), new FeatureAttribute(typeof(InfoBarInitializer)));
            b.AddCustomAttributes(typeof(MauiNt.Modern.RatingControl), new FeatureAttribute(typeof(RatingControlInitializer)));
            b.AddCustomAttributes(typeof(MauiNt.Modern.AutoSuggestBox), new FeatureAttribute(typeof(PlaceholderInitializer)));

            // Page roots (M6): Shell, TabbedPage and FlyoutPage show what is selected; their items are added, moved and
            // converted from smart tags, the context menu and collection editors; tabs and flyout rows are dragged in order.
            b.AddCustomAttributes(typeof(Shell), new FeatureAttribute(typeof(ShellSelection)), new FeatureAttribute(typeof(ShellActions)), new FeatureAttribute(typeof(PageRootMenu)), new FeatureAttribute(typeof(AdditionalTemplatesMenu)));
            b.AddCustomAttributes(typeof(TabbedPage), new FeatureAttribute(typeof(TabbedPageSelection)), new FeatureAttribute(typeof(TabbedPageActions)), new FeatureAttribute(typeof(PageRootMenu)));
            b.AddCustomAttributes(typeof(FlyoutPage), new FeatureAttribute(typeof(FlyoutPageSelection)), new FeatureAttribute(typeof(FlyoutPageActions)), new FeatureAttribute(typeof(PageRootMenu)));
            b.AddCustomAttributes(typeof(Page), new FeatureAttribute(typeof(PageActions)), new FeatureAttribute(typeof(PageRootMenu)));
            b.AddCustomAttributes(typeof(BaseShellItem), new FeatureAttribute(typeof(ShellItemActions)), new FeatureAttribute(typeof(PageRootMenu)));
            b.AddCustomAttributes(typeof(MenuItem), new FeatureAttribute(typeof(MenuItemActions)), new FeatureAttribute(typeof(PageRootMenu)));
            foreach (Type root in new[] { typeof(Shell), typeof(ShellItem), typeof(ShellSection), typeof(TabbedPage) })
            {
                b.AddCustomAttributes(root, new FeatureAttribute(typeof(PageRootParentAdapter)));
            }

            b.AddCustomAttributes(typeof(ShellContent), new FeatureAttribute(typeof(ShellContentParentAdapter)));
            b.AddCustomAttributes(typeof(MenuBarItem), new FeatureAttribute(typeof(MenuParentAdapter)));
            b.AddCustomAttributes(typeof(MenuFlyoutSubItem), new FeatureAttribute(typeof(MenuParentAdapter)));
            foreach (Type created in new[] { typeof(BaseShellItem), typeof(MenuItem), typeof(MenuBarItem) })
            {
                b.AddCustomAttributes(created, new FeatureAttribute(typeof(PageRootInitializer)));
            }

            b.AddCustomAttributes(typeof(Shell), "Items", new PropertyValueEditorAttribute(typeof(ShellItemsEditor)));
            b.AddCustomAttributes(typeof(ShellItem), "Items", new PropertyValueEditorAttribute(typeof(ShellItemsEditor)));
            b.AddCustomAttributes(typeof(ShellSection), "Items", new PropertyValueEditorAttribute(typeof(ShellItemsEditor)));
            b.AddCustomAttributes(typeof(TabbedPage), "Children", new PropertyValueEditorAttribute(typeof(TabbedPageChildrenEditor)));
            b.AddCustomAttributes(typeof(Page), "ToolbarItems", new PropertyValueEditorAttribute(typeof(ToolbarItemsEditor)));
            b.AddCustomAttributes(typeof(Page), "MenuBarItems", new PropertyValueEditorAttribute(typeof(MenuBarItemsEditor)));
            b.AddCustomAttributes(typeof(MenuBarItem), "Items", new PropertyValueEditorAttribute(typeof(MenuItemsEditor)));
            b.AddCustomAttributes(typeof(BaseShellItem), "Route", new PropertyValueEditorAttribute(typeof(ShellRoutesEditor)));

            return b.CreateTable();
        }
    }
}
