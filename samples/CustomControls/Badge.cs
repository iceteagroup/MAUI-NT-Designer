// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Graphics;

namespace CustomControls;

/// <summary>The outline of a <see cref="Badge"/>.</summary>
public enum BadgeShape
{
    /// <summary>Rounded corners (the default).</summary>
    Rounded,

    /// <summary>Square corners.</summary>
    Square,

    /// <summary>Fully rounded ends.</summary>
    Pill,
}

/// <summary>A badge: a coloured, rounded box with a level number. Tests change its colour and rebuild.</summary>
[System.ComponentModel.Description("A coloured badge with a level number.")]
[System.Drawing.ToolboxBitmap(typeof(Badge), "Badge.png")]
public class Badge : Border
{
    /// <summary>The badge level.</summary>
    public static readonly BindableProperty LevelProperty = BindableProperty.Create(
        nameof(Level), typeof(int), typeof(Badge), 3, propertyChanged: (b, _, n) => ((Badge)b).label.Text = n.ToString());

    /// <summary>The badge's outline.</summary>
    public static readonly BindableProperty ShapeProperty = BindableProperty.Create(
        nameof(Shape), typeof(BadgeShape), typeof(Badge), BadgeShape.Rounded, propertyChanged: (b, _, n) => ((Badge)b).StrokeShape = Outline((BadgeShape)n));

    private readonly Label label = new() { Text = "3", TextColor = Colors.White, FontSize = 24, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center };

    /// <summary>Initializes a new instance of the <see cref="Badge"/> class.</summary>
    public Badge()
    {
        WidthRequest = 160;
        HeightRequest = 80;
        StrokeShape = Outline(BadgeShape.Rounded);
        BackgroundColor = Color.FromRgb(0xDC, 0x14, 0x3C); // BadgeColor
        Stroke = Colors.Black;
        StrokeThickness = 2;
        Content = label;
    }

    /// <summary>Gets or sets the badge level.</summary>
    public int Level
    {
        get => (int)GetValue(LevelProperty);
        set => SetValue(LevelProperty, value);
    }

    /// <summary>Gets or sets the badge's outline.</summary>
    public BadgeShape Shape
    {
        get => (BadgeShape)GetValue(ShapeProperty);
        set => SetValue(ShapeProperty, value);
    }

    private static RoundRectangle Outline(BadgeShape shape) => new()
    {
        CornerRadius = shape switch
        {
            BadgeShape.Square => 0,
            BadgeShape.Pill => 40,
            _ => 12,
        },
    };
}
