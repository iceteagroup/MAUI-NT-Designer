// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Globalization;

namespace MauiNT.Designer.Serialization.Xaml;

/// <summary>
/// The design size of a document (Phase 9e): <c>d:DesignWidth</c> and <c>d:DesignHeight</c> on the root, which size
/// the root on the surface only when it sets no <c>Width</c> or <c>Height</c> of its own (a user control or page sized
/// by its container at run time). Setting them declares the <c>d</c> and <c>mc</c> namespaces when missing.
/// </summary>
public static class DesignSize
{
    /// <summary>Reads the design size and whether the root fixes its own size.</summary>
    /// <param name="model">The document source.</param>
    /// <returns>The design width and height (null when not set), and whether the root sets WidthRequest or HeightRequest.</returns>
    public static (double? Width, double? Height, bool Fixed) Get(XamlDocument model)
    {
        ArgumentNullException.ThrowIfNull(model);
        XamlElement root = model.Root;
        return (Value(root, "DesignWidth"), Value(root, "DesignHeight"), root.Attribute("WidthRequest") is not null || root.Attribute("HeightRequest") is not null);
    }

    private static double? Value(XamlElement root, string name) =>
        DesignAttribute(root, name) is { } a && double.TryParse(a.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : null;

    private static XamlAttribute? DesignAttribute(XamlElement root, string name) =>
        root.Attributes.FirstOrDefault(a =>
        {
            int colon = a.Name.IndexOf(':', StringComparison.Ordinal);
            return colon > 0 && a.Name[(colon + 1)..] == name && !a.Name.StartsWith("xmlns", StringComparison.Ordinal)
                && XamlDesignTime.IsDesignNamespace(XamlNamespaces.Resolve(root, a.Name[..colon]));
        });
}
