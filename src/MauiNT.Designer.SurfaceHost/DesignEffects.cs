// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Runtime.CompilerServices;

namespace MauiNT.Designer.SurfaceHost;

/// <summary>
/// Effects rendering on or off (Phase 16p, Visual Studio's artboard toggle; WPF's Effect is MAUI's Shadow): with
/// effects off, every element of a surface that has a shadow (its own, a style's or a template's) draws without it;
/// turned on again, each gets back exactly what it had. Only the live view changes: the source, the property grid and
/// the run-time app keep the shadow. Call on the UI thread, before rendering.
/// </summary>
internal static class DesignEffects
{
    private static readonly ConditionalWeakTable<VisualElement, Suppressed> Off = [];
    // How many elements have their shadow taken away (a reloaded tree's are dropped with it, leaving the count high:
    // then only an extra walk happens).
    private static int suppressedCount;

    /// <summary>Applies the setting to the visual tree under <paramref name="root"/>.</summary>
    /// <param name="root">The surface's root (its page).</param>
    /// <param name="enabled">True to draw effects.</param>
    /// <returns>Whether an element changed.</returns>
    public static bool Apply(IVisualTreeElement? root, bool enabled)
    {
        if (root is null || (enabled && suppressedCount == 0))
        {
            return false;
        }

        bool changed = false;
        Walk(root, element =>
        {
            if (!enabled && element.Shadow is { } shadow)
            {
                if (!Off.TryGetValue(element, out _))
                {
                    suppressedCount++;
                }

                Off.AddOrUpdate(element, new Suppressed(shadow));
                element.Shadow = null!;
                changed = true;
            }
            else if (enabled && Off.TryGetValue(element, out Suppressed? suppressed))
            {
                Off.Remove(element);
                suppressedCount--;
                // Clearing gives back a style's shadow; a local one is set again.
                element.ClearValue(VisualElement.ShadowProperty);
                if (!ReferenceEquals(element.Shadow, suppressed.Shadow))
                {
                    element.Shadow = suppressed.Shadow;
                }

                changed = true;
            }
        });
        return changed;
    }

    private static void Walk(IVisualTreeElement node, Action<VisualElement> visit)
    {
        if (node is VisualElement element)
        {
            visit(element);
        }

        foreach (IVisualTreeElement child in node.GetVisualChildren())
        {
            Walk(child, visit);
        }
    }

    private sealed record Suppressed(Shadow Shadow);
}
