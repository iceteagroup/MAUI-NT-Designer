// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using MauiNT.Designer.Core.Rendering;
using MauiNT.Designer.Extensibility.Interaction;
using MauiNt;

namespace MauiNT.Designer.SurfaceHost;

/// <summary>
/// The glyph layer of extension adorners (<see cref="AdornerProvider"/>, as the WPF-NT Designer's HostDesign.Adorners):
/// the adorners of the primary selection placed on a transparent absolute layout as large as the document, in a headless
/// window of its own away from the documents and editors, and rendered with the document's viewport. One layer serves
/// every document (requests run one at a time on the UI thread). Use on the UI thread.
/// </summary>
internal sealed class AdornerLayer
{
    private readonly AbsoluteLayout canvas = new() { BackgroundColor = Colors.Transparent };
    private readonly ContentPage page;
    private readonly Window window;
    private readonly SurfaceRenderer renderer;

    public AdornerLayer(MauiUi ui)
    {
        ArgumentNullException.ThrowIfNull(ui);
        page = new ContentPage { Content = canvas, Padding = 0, BackgroundColor = Colors.Transparent };
        // Off the documents' and the editors' places on the headless screen: it takes no input.
        window = new Window(page) { Width = 1, Height = 1, X = 0, Y = -100_000, Title = "MAUI NT Designer adorners" };
        renderer = new SurfaceRenderer(ui.Application.Open(window));
        // Only the adorners are drawn, not the window's background (MAUI-NT's designer hook).
        renderer.Root.PaintsBackground = false;
    }

    /// <summary>
    /// Places adorners around an element and renders them, or returns null when there are none.
    /// </summary>
    /// <param name="adorners">The adorners and the bounds (root coordinates) of the element they adorn.</param>
    /// <param name="size">The document's size in design units.</param>
    /// <param name="viewport">The document's viewport.</param>
    public PixelBuffer? Render(IReadOnlyList<(VisualElement Adorner, Rect Bounds)> adorners, (double Width, double Height) size, RenderViewport viewport)
    {
        canvas.Children.Clear();
        if (adorners.Count == 0)
        {
            return null;
        }

        window.Width = Math.Max(1, size.Width);
        window.Height = Math.Max(1, size.Height);
        foreach ((VisualElement adorner, Rect bounds) in adorners)
        {
            if (adorner is not View view)
            {
                continue;
            }

            if (view.Parent is Layout old)
            {
                old.Children.Remove(view);
            }

            AbsoluteLayout.SetLayoutBounds(view, Place(view, bounds, AdornerPanel.GetPlacement(view)));
            AbsoluteLayout.SetLayoutFlags(view, Microsoft.Maui.Layouts.AbsoluteLayoutFlags.None);
            canvas.Children.Add(view);
        }

        if (canvas.Children.Count == 0)
        {
            return null;
        }

        renderer.UpdateLayout();
        PixelBuffer pixels = renderer.Render(viewport);
        canvas.Children.Clear();
        return pixels;
    }

    // Where an adorner goes: its anchors on the element's bounds, its size (the placement's, the element's when
    // stretched, else what it wants), then the offset.
    private static Rect Place(View adorner, Rect bounds, AdornerPlacement placement)
    {
        Size wanted = placement.Size is { } given ? given : ((IView)adorner).Measure(double.PositiveInfinity, double.PositiveInfinity);
        double width = placement.Horizontal == AdornerAnchor.Stretch ? bounds.Width : wanted.Width;
        double height = placement.Vertical == AdornerAnchor.Stretch ? bounds.Height : wanted.Height;
        static double At(AdornerAnchor anchor, double start, double length, double size) => anchor switch
        {
            AdornerAnchor.End => start + length - size,
            AdornerAnchor.Before => start - size,
            AdornerAnchor.After => start + length,
            AdornerAnchor.Center => start + ((length - size) / 2),
            _ => start,
        };
        return new Rect(
            At(placement.Horizontal, bounds.X, bounds.Width, width) + placement.Offset.X,
            At(placement.Vertical, bounds.Y, bounds.Height, height) + placement.Offset.Y,
            width,
            height);
    }
}
