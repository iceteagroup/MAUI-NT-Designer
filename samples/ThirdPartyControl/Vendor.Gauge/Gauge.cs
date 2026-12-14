// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;

// The vendor's XAML namespace: the designer writes a dropped gauge as <vg:Gauge> with this URI declared, unless the
// document already maps the CLR namespace (GaugeView.xaml's clr-namespace v).
[assembly: Microsoft.Maui.Controls.XmlnsDefinition("urn:vendor:gauge", "Vendor")]
[assembly: Microsoft.Maui.Controls.XmlnsPrefix("urn:vendor:gauge", "vg")]

namespace Vendor;

/// <summary>A horizontal bar gauge: a grey track filled in green up to <see cref="Value"/> of <see cref="Maximum"/>.</summary>
public class Gauge : GraphicsView
{
    /// <summary>Identifies <see cref="Value"/>.</summary>
    public static readonly BindableProperty ValueProperty = BindableProperty.Create(
        nameof(Value), typeof(double), typeof(Gauge), 0.0, propertyChanged: (b, _, _) => ((Gauge)b).Invalidate());

    /// <summary>Identifies <see cref="Maximum"/>.</summary>
    public static readonly BindableProperty MaximumProperty = BindableProperty.Create(
        nameof(Maximum), typeof(double), typeof(Gauge), 100.0, propertyChanged: (b, _, _) => ((Gauge)b).Invalidate());

    /// <summary>Initializes a new instance of the <see cref="Gauge"/> class.</summary>
    public Gauge()
    {
        HeightRequest = 16;
        Drawable = new Bar(this);
    }

    /// <summary>Gets or sets the value.</summary>
    public double Value
    {
        get => (double)GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    /// <summary>Gets or sets the maximum.</summary>
    public double Maximum
    {
        get => (double)GetValue(MaximumProperty);
        set => SetValue(MaximumProperty, value);
    }

    private sealed class Bar(Gauge gauge) : IDrawable
    {
        public void Draw(ICanvas canvas, RectF dirtyRect)
        {
            canvas.FillColor = Colors.LightGray;
            canvas.FillRectangle(0, 0, (float)gauge.Width, (float)gauge.Height);
            double fraction = gauge.Maximum > 0 ? Math.Clamp(gauge.Value / gauge.Maximum, 0, 1) : 0;
            canvas.FillColor = Colors.SeaGreen;
            canvas.FillRectangle(0, 0, (float)(gauge.Width * fraction), (float)gauge.Height);
        }
    }
}

/// <summary>An absolute layout whose designer throws on purpose (the sample's fault-isolation demo).</summary>
public class BrokenPanel : AbsoluteLayout
{
}
