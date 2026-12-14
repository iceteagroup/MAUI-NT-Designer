// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using MauiNT.Designer.Extensibility.Interaction;
using MauiNT.Designer.Extensibility.Model;

namespace MauiNT.Designer.Design;

/// <summary>Sets properties of a new element to fixed values (the built-in defaults are of this kind).</summary>
public abstract class PropertyInitializer : DefaultInitializer
{
    private readonly (string Name, string Value)[] values;

    /// <summary>Initializes a new instance of the <see cref="PropertyInitializer"/> class.</summary>
    /// <param name="values">Property names and values.</param>
    protected PropertyInitializer(params (string Name, string Value)[] values) => this.values = values;

    /// <inheritdoc/>
    public override void InitializeDefaults(ModelItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        foreach ((string name, string value) in values)
        {
            item.Properties[name].SetValue(value);
        }
    }
}

/// <summary>Views that show text get their type name as text (Button, Label, Entry, Editor).</summary>
public sealed class TextInitializer : DefaultInitializer
{
    /// <inheritdoc/>
    public override void InitializeDefaults(ModelItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        item.Properties["Text"].SetValue(item.ItemType.Name);
    }
}

/// <summary>A radio button gets its type name as content.</summary>
public sealed class ContentInitializer : DefaultInitializer
{
    /// <inheritdoc/>
    public override void InitializeDefaults(ModelItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        item.Properties["Content"].SetValue(item.ItemType.Name);
    }
}

/// <summary>A search bar gets a placeholder.</summary>
public sealed class PlaceholderInitializer : DefaultInitializer
{
    /// <inheritdoc/>
    public override void InitializeDefaults(ModelItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        item.Properties["Placeholder"].SetValue(item.ItemType.Name);
    }
}

/// <summary>A progress bar starts half full.</summary>
public sealed class ProgressBarInitializer() : PropertyInitializer(("Progress", "0.5"));

/// <summary>An activity indicator starts running, so it shows.</summary>
public sealed class ActivityIndicatorInitializer() : PropertyInitializer(("IsRunning", "True"));

/// <summary>A border starts with a thin black line.</summary>
public sealed class BorderInitializer() : PropertyInitializer(("Stroke", "Black"), ("StrokeThickness", "1"));

/// <summary>A box view starts coloured.</summary>
public sealed class BoxViewInitializer() : PropertyInitializer(("Color", "SteelBlue"));

/// <summary>A rectangle starts filled.</summary>
public sealed class RectangleInitializer() : PropertyInitializer(("Fill", "SteelBlue"));

/// <summary>An ellipse starts filled.</summary>
public sealed class EllipseInitializer() : PropertyInitializer(("Fill", "Orange"));

/// <summary>A line starts as a diagonal with a stroke.</summary>
public sealed class LineInitializer() : PropertyInitializer(("X1", "0"), ("Y1", "0"), ("X2", "100"), ("Y2", "50"), ("Stroke", "Black"));

/// <summary>A polygon starts as a triangle with a stroke.</summary>
public sealed class PolygonInitializer() : PropertyInitializer(("Points", "0,50 50,0 100,50"), ("Stroke", "Black"));

/// <summary>A polyline starts as a two-segment line with a stroke.</summary>
public sealed class PolylineInitializer() : PropertyInitializer(("Points", "0,0 50,50 100,0"), ("Stroke", "Black"));

/// <summary>A path starts as a diagonal line with a stroke.</summary>
public sealed class PathInitializer() : PropertyInitializer(("Data", "M0,0 L50,50"), ("Stroke", "Black"));

/// <summary>A chip starts with its type name as text.</summary>
public sealed class ChipLabelInitializer() : PropertyInitializer(("Text", "Chip"));

/// <summary>An avatar starts with a name, which gives its initials.</summary>
public sealed class AvatarInitializer() : PropertyInitializer(("Name", "Ada Lovelace"));

/// <summary>A meter bar starts at 60 of 100.</summary>
public sealed class MeterBarInitializer() : PropertyInitializer(("Value", "60"));

/// <summary>A radial gauge starts at 60 of 100.</summary>
public sealed class RadialGaugeInitializer() : PropertyInitializer(("Value", "60"));

/// <summary>A KPI panel starts with a title, a value and a trend.</summary>
public sealed class KpiPanelInitializer() : PropertyInitializer(("Title", "Revenue"), ("Value", "$12,400"), ("Trend", "0.08"));

/// <summary>An info bar starts with a title and a message.</summary>
public sealed class InfoBarInitializer() : PropertyInitializer(("Title", "InfoBar"), ("Message", "A message."));

/// <summary>A rating starts at three stars.</summary>
public sealed class RatingControlInitializer() : PropertyInitializer(("Value", "3"));
