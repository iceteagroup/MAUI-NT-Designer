// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Globalization;
using MauiNT.Designer.Extensibility;
using MauiNT.Designer.Extensibility.Interaction;
using MauiNT.Designer.Extensibility.Metadata;
using MauiNT.Designer.Extensibility.Model;
using MauiNT.Designer.Extensibility.PropertyEditing;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Vendor.Design;

[assembly: ProvideMetadata(typeof(GaugeMetadata))]

namespace Vendor.Design;

/// <summary>Attaches the gauge's designers (the runtime assembly knows nothing about them).</summary>
public sealed class GaugeMetadata : IProvideAttributeTable
{
    /// <inheritdoc/>
    public AttributeTable AttributeTable
    {
        get
        {
            var b = new AttributeTableBuilder();
            b.AddCustomAttributes(
                typeof(Gauge),
                new FeatureAttribute(typeof(GaugeInitializer)),
                new FeatureAttribute(typeof(GaugeActions)),
                new FeatureAttribute(typeof(GaugeAdorner)),
                new FeatureAttribute(typeof(GaugeMenu)));
            b.AddCustomAttributes(typeof(Gauge), nameof(Gauge.Value), new PropertyValueEditorAttribute(typeof(GaugeValueEditor)));
            b.AddCustomAttributes(typeof(BrokenPanel), new FeatureAttribute(typeof(BrokenPanelPlacement)));
            return b.CreateTable();
        }
    }
}

/// <summary>A dropped gauge starts half full.</summary>
public sealed class GaugeInitializer : DefaultInitializer
{
    /// <inheritdoc/>
    public override void InitializeDefaults(ModelItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        item.Properties[nameof(Gauge.Value)].SetValue(50.0);
        item.Properties[nameof(Gauge.Maximum)].SetValue(100.0);
    }
}

/// <summary>The gauge's smart tag.</summary>
public sealed class GaugeActions : ActionProvider
{
    /// <inheritdoc/>
    public override IEnumerable<DesignerAction> GetActions(ModelItem item)
    {
        yield return new DesignerActionHeader("Gauge");
        yield return new DesignerActionMethod("Fill", gauge => gauge.Properties[nameof(Gauge.Value)].SetValue(Maximum(gauge))) { Description = "Sets the value to the maximum." };
        yield return new DesignerActionMethod("Empty", gauge => gauge.Properties[nameof(Gauge.Value)].SetValue(0.0));
        yield return new DesignerActionProperty("Value", PropertyIdentifier.Of(nameof(Gauge.Value)));
        yield return new DesignerActionText("Vendor sample designer");
    }

    private static double Maximum(ModelItem gauge) =>
        double.TryParse(gauge.Properties[nameof(Gauge.Maximum)].SourceText, NumberStyles.Float, CultureInfo.InvariantCulture, out double max) ? max : 100;
}

/// <summary>
/// The gauge's context menu entry: Reset needle puts every selected gauge back to its default value (one undo step). It
/// is unavailable while a toolbox item is being placed (the designer's <see cref="Tool"/> context item).
/// </summary>
public sealed class GaugeMenu : ContextMenuProvider
{
    /// <inheritdoc/>
    public override IEnumerable<MenuAction> GetItems(IReadOnlyList<ModelItem> selection)
    {
        ArgumentNullException.ThrowIfNull(selection);
        bool anySet = selection.Any(g => g.ItemType == typeof(Gauge) && g.Properties[nameof(Gauge.Value)].IsSet);
        bool placing = selection.Count > 0 && selection[0].Context.Items.GetValue<Tool>().CreationToolboxItemId is not null;
        yield return new MenuAction("Reset needle", Reset) { Enabled = anySet && !placing };
    }

    private static void Reset(ModelItem[] items)
    {
        foreach (ModelItem gauge in items.Where(i => i.ItemType == typeof(Gauge)))
        {
            gauge.Properties[nameof(Gauge.Value)].ClearValue();
        }
    }
}

/// <summary>Edits <see cref="Gauge.Value"/> with a slider.</summary>
public sealed class GaugeValueEditor : PropertyValueEditor
{
    /// <inheritdoc/>
    public override View CreateInlineEditor(PropertyValue value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return new Slider
        {
            Minimum = 0,
            Maximum = 100,
            Value = value.Value is double d ? d : 0,
            WidthRequest = 160,
            HeightRequest = 24,
        };
    }
}

/// <summary>A gold badge with the value below the selected gauge.</summary>
public sealed class GaugeAdorner : AdornerProvider
{
    /// <inheritdoc/>
    protected override void OnActivated(ModelItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        Adorners.Clear();
        var badge = new Border
        {
            BackgroundColor = Colors.Gold,
            StrokeThickness = 0,
            Padding = new Thickness(4, 0, 4, 0),
            Content = new Label { Text = $"{item.Properties[nameof(Gauge.Value)].SourceText ?? "0"} %", FontSize = 11, TextColor = Colors.Black },
        };
        AdornerPanel.SetPlacement(badge, new AdornerPlacement(AdornerAnchor.Start, AdornerAnchor.After, new Point(0, 4), new Size(48, 16)));
        Adorners.Add(badge);
    }

    /// <inheritdoc/>
    protected override void OnDeactivated() => Adorners.Clear();
}

/// <summary>Always fails: the designer must fall back to the base placement and keep the session alive.</summary>
public sealed class BrokenPanelPlacement : PlacementAdapter
{
    /// <inheritdoc/>
    public override bool IsFreeForm => true;

    /// <inheritdoc/>
    public override void SetPosition(ModelItem panel, PlacementRequest request) =>
        throw new InvalidOperationException("BrokenPanel's designer fails on purpose.");
}
