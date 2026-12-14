// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using MauiNT.Designer.Extensibility.Metadata;
using MauiNT.Designer.Extensibility.PropertyEditing;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Graphics;

[assembly: ProvideMetadata(typeof(CustomControls.Design.BadgeMetadata))]

namespace CustomControls.Design;

/// <summary>The designer metadata of the project's controls.</summary>
public sealed class BadgeMetadata : IProvideAttributeTable
{
    /// <inheritdoc/>
    public AttributeTable AttributeTable
    {
        get
        {
            var b = new AttributeTableBuilder();
            b.AddCustomAttributes(typeof(Badge), nameof(Badge.Shape), new PropertyValueEditorAttribute(typeof(BadgeShapeEditor)));
            return b.CreateTable();
        }
    }
}

/// <summary>
/// Edits <see cref="Badge.Shape"/> with a picture of each shape (an extended editor, opened from the row's "…").
/// Layout (design units): one button per shape at 8,8, 80,8 and 152,8, each 64x56, with the shape's picture above its
/// name.
/// </summary>
public sealed class BadgeShapeEditor : ExtendedPropertyValueEditor
{
    /// <inheritdoc/>
    public override View CreateInlineEditor(PropertyValue value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return new Label { Text = value.StringValue ?? nameof(BadgeShape.Rounded) };
    }

    /// <inheritdoc/>
    public override View CreateExtendedEditor(PropertyValue value)
    {
        ArgumentNullException.ThrowIfNull(value);
        string current = value.StringValue ?? nameof(BadgeShape.Rounded);
        var canvas = new AbsoluteLayout { WidthRequest = 224, HeightRequest = 72 };
        BadgeShape[] shapes = [BadgeShape.Rounded, BadgeShape.Square, BadgeShape.Pill];
        for (int i = 0; i < shapes.Length; i++)
        {
            BadgeShape shape = shapes[i];
            var button = new Button
            {
                Text = shape.ToString(),
                FontSize = 11,
                Padding = new Thickness(0, 28, 0, 0),
                BorderWidth = shape.ToString() == current ? 2 : 1,
            };
            ToolTipProperties.SetText(button, shape.ToString());
            button.Clicked += (_, _) => value.Value = shape;
            AbsoluteLayout.SetLayoutBounds(button, new Rect(8 + (i * 72), 8, 64, 56));
            canvas.Children.Add(button);

            // The shape's picture on the button's face; clicks go through to the button.
            var picture = new Border
            {
                BackgroundColor = Color.FromRgb(0xDC, 0x14, 0x3C),
                StrokeThickness = 0,
                InputTransparent = true,
                StrokeShape = new RoundRectangle
                {
                    CornerRadius = shape switch
                    {
                        BadgeShape.Square => 0,
                        BadgeShape.Pill => 12,
                        _ => 5,
                    },
                },
            };
            AbsoluteLayout.SetLayoutBounds(picture, new Rect(8 + (i * 72) + 10, 14, 44, 24));
            canvas.Children.Add(picture);
        }

        return canvas;
    }
}
