// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Globalization;
using MauiNT.Designer.Serialization.Xaml;

namespace MauiNT.Designer.Model;

/// <summary>
/// Writes the design size of a document: <c>d:DesignWidth</c> and <c>d:DesignHeight</c> on the root, which size the
/// root on the surface only when it sets no <c>WidthRequest</c> or <c>HeightRequest</c> of its own (a view or page sized
/// by its container at run time). Setting them declares the <c>d</c> and <c>mc</c> namespaces when missing. Reading is
/// <see cref="Serialization.Xaml.DesignSize.Get"/>.
/// </summary>
public static class DesignSize
{
    /// <summary>Reads the design size and whether the root fixes its own size.</summary>
    /// <param name="model">The document source.</param>
    /// <returns>The design width and height (null when not set), and whether the root sets WidthRequest or HeightRequest.</returns>
    public static (double? Width, double? Height, bool Fixed) Get(XamlDocument model) => Serialization.Xaml.DesignSize.Get(model);

    /// <summary>Sets (or with nulls removes) the design size, in one undo step.</summary>
    /// <param name="model">The document.</param>
    /// <param name="width">The design width, or null to remove it.</param>
    /// <param name="height">The design height, or null to remove it.</param>
    public static void Set(XamlModelService model, double? width, double? height)
    {
        ArgumentNullException.ThrowIfNull(model);
        if (width is <= 0 || height is <= 0)
        {
            throw new ArgumentException("A design size must be positive.");
        }

        model.Change(width is null && height is null ? "Remove design size" : "Set design size", () =>
        {
            XamlModelItem root = model.ItemFor(model.Document.Root);
            if (width is null && height is null)
            {
                foreach (string name in new[] { "DesignWidth", "DesignHeight" })
                {
                    if (DesignAttribute(model.Document.Root, name) is { } existing)
                    {
                        root.SetAttribute(existing.Name, null);
                    }
                }

                return;
            }

            string d = model.EnsureDesignNamespace();
            foreach ((string name, double? value) in new[] { ("DesignWidth", width), ("DesignHeight", height) })
            {
                string attribute = DesignAttribute(model.Document.Root, name)?.Name ?? $"{d}:{name}";
                root.SetAttribute(attribute, value?.ToString(CultureInfo.InvariantCulture));
            }
        });
    }

    private static XamlAttribute? DesignAttribute(XamlElement root, string name) =>
        root.Attributes.FirstOrDefault(a =>
        {
            int colon = a.Name.IndexOf(':', StringComparison.Ordinal);
            return colon > 0 && a.Name[(colon + 1)..] == name && !a.Name.StartsWith("xmlns", StringComparison.Ordinal)
                && XamlDesignTime.IsDesignNamespace(XamlNamespaces.Resolve(root, a.Name[..colon]));
        });
}
