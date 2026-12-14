// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Graphics;

namespace MauiNtApp.Controls;

/// <summary>A code-only custom control: a rounded badge whose colour follows its status.</summary>
public class StatusBadge : ContentView
{
    public static readonly BindableProperty StatusProperty = BindableProperty.Create(
        nameof(Status), typeof(string), typeof(StatusBadge), "Open", propertyChanged: (b, _, _) => ((StatusBadge)b).Update());

    private readonly Border border;
    private readonly Label label;

    public StatusBadge()
    {
        label = new Label { TextColor = Colors.White, FontSize = 12, HorizontalTextAlignment = TextAlignment.Center };
        border = new Border
        {
            StrokeThickness = 0,
            Padding = new Thickness(10, 4),
            StrokeShape = new RoundRectangle { CornerRadius = 10 },
            Content = label,
        };
        Content = border;
        Update();
    }

    public string Status
    {
        get => (string)GetValue(StatusProperty);
        set => SetValue(StatusProperty, value);
    }

    private void Update()
    {
        label.Text = Status;
        border.BackgroundColor = Status switch
        {
            "Shipped" => Color.FromArgb("#2E7D32"),
            "Late" => Color.FromArgb("#C62828"),
            _ => Color.FromArgb("#1565C0"),
        };
    }
}
