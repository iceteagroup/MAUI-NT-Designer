// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using MauiNT.Designer.Serialization.Xaml;

namespace MauiNT.Designer.SurfaceHost;

internal sealed partial class HostDesign
{
    /// <summary>
    /// The designer shadows <c>IsVisible</c> (WPF's Visibility): elements whose source sets it to False are shown on the
    /// surface while <paramref name="show"/> is true (the default), and get their source value otherwise. A
    /// <c>d:IsVisible</c> value is what the surface uses in place of the real one, and <c>d:IsHidden</c> wins over
    /// both. Only the live view changes; the source and the property grid keep the written value. Returns whether
    /// anything changed.
    /// </summary>
    public bool ShowHidden(bool show)
    {
        if (load.Document is not { } document)
        {
            return false;
        }

        bool changed = false;
        foreach ((int index, object instance) in load.Objects)
        {
            if (instance is not VisualElement element || index < 0 || index >= document.Elements.Count)
            {
                continue;
            }

            XamlElement node = document.Elements[index];
            if (XamlDesignTime.IsDesignFlagSet(node, "IsHidden"))
            {
                continue;
            }

            string? written = (XamlDesignTime.DesignOverrideAttribute(node, "IsVisible") ?? node.Attribute("IsVisible"))?.Value.Trim();
            if (string.Equals(written, "False", StringComparison.OrdinalIgnoreCase) && element.IsVisible != show)
            {
                element.IsVisible = show;
                changed = true;
            }
        }

        return changed;
    }
}
