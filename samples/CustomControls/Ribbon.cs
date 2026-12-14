// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Graphics;

namespace CustomControls;

/// <summary>A ribbon: a coloured strip. Its toolbox icon is the embedded <c>CustomControls.Ribbon.Icon.png</c> (Visual Studio's naming convention).</summary>
public class Ribbon : Border
{
    /// <summary>Initializes a new instance of the <see cref="Ribbon"/> class.</summary>
    public Ribbon()
    {
        HeightRequest = 24;
        BackgroundColor = Colors.DodgerBlue;
        StrokeThickness = 0;
        StrokeShape = new RoundRectangle { CornerRadius = 4 };
    }
}
