// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;
using System.Globalization;
using MauiNT.Designer.Extensibility.Model;
using MauiNT.Designer.Extensibility.PropertyEditing;
using Microsoft.Maui.Controls;

namespace MauiNT.Designer.Design;

/// <summary>
/// The Text category's font block (Phase 16d), as in Visual Studio's Properties window: the font family and size, and
/// Bold and Italic toggles for <c>FontAttributes</c>. A box writes its value on Enter or when the focus leaves it; each
/// change is one undo step. Layout (design units): family box 8,8 180x24; size box 196,8 64x24; Bold 8,40 32x24;
/// Italic 48,40 32x24; the block is 268x72.
/// </summary>
public class TextCategoryEditor : CategoryEditor
{
    private static readonly string[] Consumed = ["FontFamily", "FontSize", "FontAttributes"];

    /// <inheritdoc/>
    public override string TargetCategory => "Text";

    /// <inheritdoc/>
    public override bool ConsumesProperty(PropertyIdentifier property) => property.DeclaringType is null && Consumed.Contains(property.Name);

    /// <inheritdoc/>
    public override View CreateEditor(ModelItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        AbsoluteLayout surface = EditorParts.Surface(268, 72);
        EditorParts.Place(surface, CategoryEditorParts.Box(item, "FontFamily", 180), 8, 8);
        EditorParts.Place(surface, CategoryEditorParts.Box(item, "FontSize", 64), 196, 8);
        EditorParts.Place(surface, CategoryEditorParts.Flag(item, "FontAttributes", "Bold", "B", FontAttributes.Bold), 8, 40);
        EditorParts.Place(surface, CategoryEditorParts.Flag(item, "FontAttributes", "Italic", "I", FontAttributes.Italic), 48, 40);
        return surface;
    }
}

/// <summary>
/// The Layout category's block (Phase 16d): the requested width and height, margin and padding, and the horizontal and
/// vertical options as buttons. A box writes its value on Enter or when the focus leaves it; a button writes its option;
/// each change is one undo step. Layout (design units): WidthRequest box 64,8 64x24; HeightRequest box 184,8 64x24;
/// Margin box 64,40 184x24; Padding box 64,72 184x24 (disabled when the element has no Padding); horizontal Start,
/// Center, End, Fill at 64,104, 110,104, 156,104, 202,104; vertical the same at y 136 (each 44x24); the block is 256x168.
/// </summary>
public class LayoutCategoryEditor : CategoryEditor
{
    private static readonly string[] Consumed = ["WidthRequest", "HeightRequest", "Margin", "Padding", "HorizontalOptions", "VerticalOptions"];

    /// <inheritdoc/>
    public override string TargetCategory => "Layout";

    /// <inheritdoc/>
    public override bool ConsumesProperty(PropertyIdentifier property) => property.DeclaringType is null && Consumed.Contains(property.Name);

    /// <inheritdoc/>
    public override View CreateEditor(ModelItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        AbsoluteLayout surface = EditorParts.Surface(256, 168);
        EditorParts.Place(surface, EditorParts.Label("Width"), 8, 12);
        EditorParts.Place(surface, CategoryEditorParts.Box(item, "WidthRequest", 64), 64, 8);
        EditorParts.Place(surface, EditorParts.Label("Height"), 136, 12);
        EditorParts.Place(surface, CategoryEditorParts.Box(item, "HeightRequest", 64), 184, 8);
        EditorParts.Place(surface, EditorParts.Label("Margin"), 8, 44);
        EditorParts.Place(surface, CategoryEditorParts.Box(item, "Margin", 184), 64, 40);
        EditorParts.Place(surface, EditorParts.Label("Padding"), 8, 76);
        Entry padding = CategoryEditorParts.Box(item, "Padding", 184);
        padding.IsEnabled = item.ItemType.GetProperty("Padding") is not null;
        EditorParts.Place(surface, padding, 64, 72);
        EditorParts.Place(surface, EditorParts.Label("Horizontal"), 8, 108);
        EditorParts.Place(surface, EditorParts.Label("Vertical"), 8, 140);
        string[] options = ["Start", "Center", "End", "Fill"];
        for (int i = 0; i < options.Length; i++)
        {
            EditorParts.Place(surface, CategoryEditorParts.Choice(item, "HorizontalOptions", options[i]), 64 + (i * 46), 104);
            EditorParts.Place(surface, CategoryEditorParts.Choice(item, "VerticalOptions", options[i]), 64 + (i * 46), 136);
        }

        return surface;
    }
}

/// <summary>The parts the built-in category editors are made of.</summary>
internal static class CategoryEditorParts
{
    /// <summary>
    /// The key a marked button (a set toggle, the current option) carries in its <see cref="Element.ClassId"/>: the
    /// editor surface draws it in the selection colours of its theme.
    /// </summary>
    public const string Marked = "designer-marked";

    /// <summary>A box showing a property's value (the source text, else the effective value); Enter or leaving it writes what was typed.</summary>
    public static Entry Box(ModelItem item, string name, double width)
    {
        ModelProperty property = item.Properties[name];
        string shown = property.SourceText ?? Text(item, name, property.ComputedValue);
        if (shown.Length == 0 && name == "FontFamily")
        {
            // No family of its own: MAUI NT draws it in the UI font.
            shown = Microsoft.Maui.Platform.MauiGraphics.MgFonts.DefaultFamily ?? string.Empty;
        }

        Entry box = EditorParts.Box(width, shown);
        void Commit()
        {
            string text = (box.Text ?? string.Empty).Trim();
            if (text == shown || !Valid(item, name, text))
            {
                return;
            }

            shown = text;
            if (text.Length == 0)
            {
                property.ClearValue();
            }
            else
            {
                property.SetValue(text);
            }
        }

        box.Completed += (_, _) => Commit();
        box.Unfocused += (_, _) => Commit();
        return box;
    }

    /// <summary>A toggle for one flag of a flags value (FontAttributes' Bold, Italic): on adds the flag, off removes it.</summary>
    public static Button Flag(ModelItem item, string name, string tip, string glyph, FontAttributes flag)
    {
        ModelProperty property = item.Properties[name];
        FontAttributes current = Parse(property.SourceText ?? Text(item, name, property.ComputedValue));
        bool on = current.HasFlag(flag);
        Button button = EditorParts.Button(glyph, 32);
        button.FontAttributes = flag;
        SemanticProperties.SetDescription(button, tip);
        Mark(button, on);
        button.Clicked += (_, _) =>
        {
            FontAttributes next = on ? current & ~flag : current | flag;
            if (next == FontAttributes.None)
            {
                property.ClearValue();
            }
            else
            {
                property.SetValue(Write(next));
            }
        };
        return button;
    }

    /// <summary>A button that writes one value of a property (an option); the current one is marked.</summary>
    public static Button Choice(ModelItem item, string name, string value)
    {
        ModelProperty property = item.Properties[name];
        bool current = string.Equals(property.SourceText ?? Text(item, name, property.ComputedValue), value, StringComparison.OrdinalIgnoreCase);
        Button button = EditorParts.Button(value, 44);
        button.FontSize = 10;
        SemanticProperties.SetDescription(button, $"{name}: {value}");
        Mark(button, current);
        button.Clicked += (_, _) => property.SetValue(value);
        return button;
    }

    private static void Mark(Button button, bool marked)
    {
        if (marked)
        {
            button.ClassId = Marked;
            button.BorderWidth = 2;
        }
    }

    private static FontAttributes Parse(string text)
    {
        FontAttributes result = FontAttributes.None;
        foreach (string part in text.Split([',', '|', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (Enum.TryParse(part, ignoreCase: true, out FontAttributes flag))
            {
                result |= flag;
            }
        }

        return result;
    }

    private static string Write(FontAttributes value) => value switch
    {
        FontAttributes.Bold | FontAttributes.Italic => "Bold,Italic",
        _ => value.ToString(),
    };

    // The effective value as text: options by their name (Fill, not LayoutOptions), others by their converter.
    private static string Text(ModelItem item, string name, object? value)
    {
        switch (value)
        {
            case null:
                return string.Empty;
            case LayoutOptions options:
                return options.Alignment switch
                {
                    LayoutAlignment.Start => "Start",
                    LayoutAlignment.Center => "Center",
                    LayoutAlignment.End => "End",
                    _ => "Fill",
                } + (options.Expands ? "AndExpand" : string.Empty);
            case double d when double.IsNaN(d) || d < 0:
                return string.Empty;
            case Microsoft.Maui.Thickness t:
                return t.Left == t.Right && t.Top == t.Bottom
                    ? t.Left == t.Top ? Number(t.Left) : $"{Number(t.Left)},{Number(t.Top)}"
                    : $"{Number(t.Left)},{Number(t.Top)},{Number(t.Right)},{Number(t.Bottom)}";
            case FontAttributes f:
                return f == FontAttributes.None ? string.Empty : Write(f);
            case IFormattable formattable:
                return formattable.ToString(null, CultureInfo.InvariantCulture);
            default:
                return value.ToString() ?? string.Empty;
        }
    }

    private static string Number(double value) => value.ToString(CultureInfo.InvariantCulture);

    // Text the property's type cannot convert is not written (the box keeps it, so it can be corrected).
    private static bool Valid(ModelItem item, string name, string text)
    {
        if (text.Length == 0 || text.StartsWith('{'))
        {
            return true;
        }

        Type? type = item.ItemType.GetProperty(name)?.PropertyType;
        try
        {
            if (type == typeof(double))
            {
                return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out _);
            }

            if (type == typeof(Microsoft.Maui.Thickness))
            {
                return text.Split(',').All(p => double.TryParse(p, NumberStyles.Float, CultureInfo.InvariantCulture, out _)) && text.Split(',').Length is 1 or 2 or 4;
            }

            if (type is not null && TypeDescriptor.GetConverter(type) is { } converter && converter.CanConvertFrom(typeof(string)) && type != typeof(string))
            {
                _ = converter.ConvertFromInvariantString(text);
            }

            return true;
        }
        catch (Exception e) when (e is FormatException or NotSupportedException or ArgumentException or InvalidOperationException or OverflowException)
        {
            return false;
        }
    }
}
