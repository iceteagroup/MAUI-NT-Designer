// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

namespace MauiNT.Designer.Serialization.Xaml;

/// <summary>
/// The design-time (<c>d:</c>) attributes of a XAML text: flags the designer reads itself and property overrides. Text
/// only, no framework (from the WPF-NT Designer's XamlLoader, docs/UPSTREAM.md).
/// </summary>
public static class XamlDesignTime
{
    /// <summary>
    /// The design-time namespace (<c>d:</c>) of .NET MAUI: the one MAUI's XAML loader applies <c>d:</c> property overrides
    /// from, and the one MAUI project templates declare. The designer writes this one.
    /// </summary>
    public const string DesignNamespace = "http://schemas.microsoft.com/dotnet/2021/maui/design";

    /// <summary>The Blend design-time namespace, as written in WPF and Xamarin.Forms XAML; read as well as <see cref="DesignNamespace"/>.</summary>
    public const string BlendDesignNamespace = "http://schemas.microsoft.com/expression/blend/2008";

    /// <summary>The markup compatibility namespace (<c>mc:</c>).</summary>
    public const string CompatibilityNamespace = "http://schemas.openxmlformats.org/markup-compatibility/2006";

    // d: attributes the designer reads itself: they are not property overrides.
    private static readonly HashSet<string> DesignerAttributes = new(StringComparer.Ordinal)
    {
        "DesignWidth", "DesignHeight", "DataContext", "BindingContext", "DesignSource", "DesignData", "DesignInstance", "IsHidden", "IsLocked", "SnapLines", "DesignStyle",
    };

    /// <summary>
    /// Whether an element sets a design-time flag to true (<c>d:IsHidden="True"</c>, <c>d:IsLocked="True"</c>; Phase
    /// 16m): an attribute of that name in the design-time namespace, whatever its prefix.
    /// </summary>
    /// <param name="element">The element.</param>
    /// <param name="name">The flag's local name: IsHidden or IsLocked.</param>
    /// <returns>True when the flag is set to True on the element itself.</returns>
    public static bool IsDesignFlagSet(XamlElement element, string name)
    {
        ArgumentNullException.ThrowIfNull(element);
        return DesignFlagAttribute(element, name) is { } a && bool.TryParse(a.Value.Trim(), out bool on) && on;
    }

    /// <summary>Whether an element or one of its ancestors sets a design-time flag (a hidden panel hides its children).</summary>
    /// <param name="element">The element.</param>
    /// <param name="name">The flag's local name: IsHidden or IsLocked.</param>
    /// <returns>True when the element or an ancestor sets the flag.</returns>
    public static bool IsDesignFlagInherited(XamlElement element, string name)
    {
        for (XamlElement? e = element; e is not null; e = e.Parent)
        {
            if (IsDesignFlagSet(e, name))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The attribute of a design-time flag on an element (any prefix bound to the design namespace), or null.</summary>
    /// <param name="element">The element.</param>
    /// <param name="name">The flag's local name.</param>
    /// <returns>The attribute, or null.</returns>
    public static XamlAttribute? DesignFlagAttribute(XamlElement element, string name)
    {
        ArgumentNullException.ThrowIfNull(element);
        return element.Attributes.FirstOrDefault(a =>
        {
            int colon = a.Name.IndexOf(':', StringComparison.Ordinal);
            return colon > 0 && a.Name[(colon + 1)..] == name && !a.Name.StartsWith("xmlns", StringComparison.Ordinal)
                && IsDesignNamespace(NamespaceOf(element, a.Name[..colon]));
        });
    }

    /// <summary>
    /// The <c>d:</c> property override of a property on an element (<c>d:Text</c> for <c>Text</c>; Visual Studio 2019
    /// 16.7 and later), or null: an attribute of that name in the design-time namespace, whatever its prefix. The
    /// designer's own attributes (<c>d:DesignWidth</c>, <c>d:IsHidden</c> and so on) are not overrides.
    /// </summary>
    /// <param name="element">The element.</param>
    /// <param name="property">The property, as written without a prefix (<c>Text</c>, <c>Grid.Row</c>).</param>
    /// <returns>The attribute, or null.</returns>
    public static XamlAttribute? DesignOverrideAttribute(XamlElement element, string property)
    {
        ArgumentNullException.ThrowIfNull(element);
        ArgumentNullException.ThrowIfNull(property);
        return DesignerAttributes.Contains(property) ? null : DesignFlagAttribute(element, property);
    }

    /// <summary>Whether a namespace is a design-time namespace: MAUI's or Blend's.</summary>
    /// <param name="ns">The namespace, or null.</param>
    /// <returns>True for <see cref="DesignNamespace"/> and <see cref="BlendDesignNamespace"/>.</returns>
    public static bool IsDesignNamespace(string? ns) => ns is DesignNamespace or BlendDesignNamespace;

    private static string? NamespaceOf(XamlElement element, string prefix) => XamlNamespaces.Resolve(element, prefix);
}
