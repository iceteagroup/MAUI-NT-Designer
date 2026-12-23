// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Layouts;

namespace MauiNT.Designer.Design;

/// <summary>
/// A list of text rows with one selected row, for the designer's own editors (MAUI has no list control that takes the
/// keyboard): a click selects a row, and the editor surface gives it the arrow keys while it has the focus (the last
/// click was on it). Its colours are the editor theme's (<see cref="SetColors"/>).
/// </summary>
public sealed class EditorListView : ContentView
{
    private readonly VerticalStackLayout rows = new();
    private readonly List<string> items = [];
    private readonly Border frame;
    private Color background = Colors.White;
    private Color foreground = Colors.Black;
    private Color selection = Color.FromArgb("#cce4f7");
    private Color selectionText = Colors.Black;
    private int selectedIndex = -1;

    /// <summary>Initializes a new instance of the <see cref="EditorListView"/> class.</summary>
    public EditorListView()
    {
        frame = new Border
        {
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 4 },
            Stroke = Color.FromArgb("#cccedb"),
            Padding = new Microsoft.Maui.Thickness(1),
            Content = new ScrollView { Content = rows },
        };
        Content = frame;
    }

    /// <summary>Raised when the selected row changes.</summary>
    public event EventHandler? SelectionChanged;

    /// <summary>Gets the rows' texts.</summary>
    public IReadOnlyList<string> Items => items;

    /// <summary>Gets or sets the selected row (-1: none).</summary>
    public int SelectedIndex
    {
        get => selectedIndex;
        set
        {
            int index = value < -1 || value >= items.Count ? -1 : value;
            if (index == selectedIndex)
            {
                return;
            }

            selectedIndex = index;
            Paint();
            SelectionChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Adds a row.</summary>
    /// <param name="text">The row's text.</param>
    public void Add(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        int index = items.Count;
        items.Add(text);
        var row = new Label { Text = text, Padding = new Microsoft.Maui.Thickness(4, 2), FontSize = 12, LineBreakMode = Microsoft.Maui.LineBreakMode.TailTruncation };
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) => SelectedIndex = index;
        row.GestureRecognizers.Add(tap);
        rows.Add(row);
        Paint();
    }

    /// <summary>Handles a key while the list has the focus: the arrows, Home and End move the selection.</summary>
    /// <param name="key">The key, as the client names it (<c>ArrowDown</c>).</param>
    /// <returns>Whether the list used the key.</returns>
    public bool HandleKey(string key)
    {
        int last = items.Count - 1;
        int? next = key switch
        {
            "ArrowDown" => Math.Min(last, selectedIndex + 1),
            "ArrowUp" => Math.Max(0, selectedIndex - 1),
            "Home" => 0,
            "End" => last,
            _ => null,
        };
        if (next is not int index || last < 0)
        {
            return false;
        }

        SelectedIndex = index;
        return true;
    }

    /// <summary>Draws the list in an editor theme's colours.</summary>
    /// <param name="back">The list's background.</param>
    /// <param name="text">The text colour.</param>
    /// <param name="border">The border.</param>
    /// <param name="selected">The selected row's background.</param>
    /// <param name="selectedText">The selected row's text colour.</param>
    public void SetColors(Color back, Color text, Color border, Color selected, Color selectedText)
    {
        background = back;
        foreground = text;
        selection = selected;
        selectionText = selectedText;
        frame.Stroke = border;
        Paint();
    }

    private void Paint()
    {
        frame.BackgroundColor = background;
        for (int i = 0; i < rows.Count; i++)
        {
            if (rows[i] is Label row)
            {
                row.BackgroundColor = i == selectedIndex ? selection : background;
                row.TextColor = i == selectedIndex ? selectionText : foreground;
            }
        }
    }
}

/// <summary>The parts the built-in editors are made of.</summary>
internal static class EditorParts
{
    /// <summary>The <c>ClassId</c> of an editor's main button, which the editor surface fills with the theme's accent.</summary>
    public const string Primary = "designer-primary";

    /// <summary>An editor's surface: an absolute layout of a fixed size.</summary>
    public static AbsoluteLayout Surface(double width, double height) => new() { WidthRequest = width, HeightRequest = height };

    /// <summary>Places a view at a position, with its requested size (else its natural size).</summary>
    public static void Place(AbsoluteLayout layout, View view, double left, double top)
    {
        layout.Add(view);
        AbsoluteLayout.SetLayoutBounds(view, new Rect(
            left,
            top,
            view.WidthRequest >= 0 ? view.WidthRequest : AbsoluteLayout.AutoSize,
            view.HeightRequest >= 0 ? view.HeightRequest : AbsoluteLayout.AutoSize));
        AbsoluteLayout.SetLayoutFlags(view, AbsoluteLayoutFlags.None);
    }

    /// <summary>A text box.</summary>
    public static Entry Box(double width, string text = "") => new() { Text = text, WidthRequest = width, HeightRequest = 24, MinimumHeightRequest = 0, FontSize = 12 };

    /// <summary>A button.</summary>
    public static Button Button(string text, double width, double height = 24) => new()
    {
        Text = text,
        WidthRequest = width,
        HeightRequest = height,
        MinimumHeightRequest = 0,
        FontSize = 12,
        Padding = new Microsoft.Maui.Thickness(2, 0),
        CornerRadius = 2,
        BorderWidth = 1,
    };

    /// <summary>A label.</summary>
    public static Label Label(string text) => new() { Text = text, FontSize = 11 };
}
