// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

namespace MauiNT.Designer.Serialization.Xaml;

/// <summary>
/// The XAML namespaces of a MAUI document, with MAUI's implicit ones: MAUI's XAML reader binds the default namespace to
/// <see cref="MauiGlobal"/> and the prefixes its assemblies suggest (<c>x</c>, <c>d</c>, <c>maui</c>) to their namespaces
/// when a document does not declare them (.NET 10's implicit xmlns). Every read of a prefix goes through here.
/// </summary>
public static class XamlNamespaces
{
    /// <summary>MAUI's global namespace: the implicit default namespace.</summary>
    public const string MauiGlobal = "http://schemas.microsoft.com/dotnet/maui/global";

    /// <summary>MAUI's namespace.</summary>
    public const string Maui = "http://schemas.microsoft.com/dotnet/2021/maui";

    /// <summary>The 2009 XAML language namespace (<c>x:</c>).</summary>
    public const string Xaml2009 = "http://schemas.microsoft.com/winfx/2009/xaml";

    /// <summary>The 2006 XAML language namespace, which MAUI reads as well.</summary>
    public const string Xaml2006 = "http://schemas.microsoft.com/winfx/2006/xaml";

    /// <summary>The namespaces MAUI binds when a document does not declare them, by prefix ("" for the default).</summary>
    public static IReadOnlyDictionary<string, string> Implicit { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        [string.Empty] = MauiGlobal,
        ["x"] = Xaml2009,
        ["d"] = XamlDesignTime.DesignNamespace,
        ["maui"] = Maui,
    };

    /// <summary>Whether a namespace is the XAML language namespace (2009 or 2006).</summary>
    /// <param name="ns">The namespace, or null.</param>
    /// <returns>True for the XAML language.</returns>
    public static bool IsXamlLanguage(string? ns) => ns is Xaml2009 or Xaml2006;

    /// <summary>Whether a namespace is MAUI's (its own or the global one).</summary>
    /// <param name="ns">The namespace, or null.</param>
    /// <returns>True for MAUI's namespaces.</returns>
    public static bool IsMaui(string? ns) => ns is Maui or MauiGlobal;

    /// <summary>
    /// The namespace a prefix stands for on an element: the nearest declaration in scope, else MAUI's implicit one, else
    /// null.
    /// </summary>
    /// <param name="element">The element the prefix is used on.</param>
    /// <param name="prefix">The prefix ("" for the default namespace).</param>
    /// <returns>The namespace, or null.</returns>
    public static string? Resolve(XamlElement element, string prefix)
    {
        ArgumentNullException.ThrowIfNull(element);
        ArgumentNullException.ThrowIfNull(prefix);
        string name = prefix.Length == 0 ? "xmlns" : "xmlns:" + prefix;
        for (XamlElement? e = element; e is not null; e = e.Parent)
        {
            if (e.Attribute(name) is { } a)
            {
                return a.Value;
            }
        }

        return Implicit.TryGetValue(prefix, out string? uri) ? uri : null;
    }

    /// <summary>The prefix of a qualified name (<c>x</c> of <c>x:Name</c>), or "" when it has none.</summary>
    /// <param name="name">The name.</param>
    /// <returns>The prefix.</returns>
    public static string PrefixOf(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        int colon = name.IndexOf(':', StringComparison.Ordinal);
        return colon < 0 ? string.Empty : name[..colon];
    }

    /// <summary>
    /// Whether an attribute of an element is a XAML language directive (<c>x:Name</c>, <c>x:Key</c>, <c>x:DataType</c>):
    /// its local name, with a prefix bound to the XAML language namespace (declared or implicit).
    /// </summary>
    /// <param name="element">The element.</param>
    /// <param name="attribute">The attribute's qualified name.</param>
    /// <param name="local">The directive's local name.</param>
    /// <returns>True for the directive.</returns>
    public static bool IsDirective(XamlElement element, string attribute, string local)
    {
        ArgumentNullException.ThrowIfNull(attribute);
        int colon = attribute.IndexOf(':', StringComparison.Ordinal);
        return colon > 0 && attribute.AsSpan(colon + 1).SequenceEqual(local) && attribute[..colon] != "xmlns"
            && IsXamlLanguage(Resolve(element, attribute[..colon]));
    }

    /// <summary>The value of a XAML language directive on an element (<c>x:Name</c>), or null.</summary>
    /// <param name="element">The element.</param>
    /// <param name="local">The directive's local name.</param>
    /// <returns>The value, or null.</returns>
    public static string? Directive(XamlElement element, string local)
    {
        ArgumentNullException.ThrowIfNull(element);
        return element.Attributes.FirstOrDefault(a => IsDirective(element, a.Name, local))?.Value;
    }

    /// <summary>
    /// The prefix a namespace is written with on an element: a declaration in scope ("" for the default namespace), else
    /// the implicit prefix MAUI binds to it when no declaration hides that prefix, else null.
    /// </summary>
    /// <param name="element">The element (the root for the document's prefix).</param>
    /// <param name="matches">Whether a namespace is the one wanted.</param>
    /// <returns>The prefix, or null.</returns>
    public static string? PrefixFor(XamlElement element, Func<string, bool> matches)
    {
        ArgumentNullException.ThrowIfNull(element);
        ArgumentNullException.ThrowIfNull(matches);
        var hidden = new HashSet<string>(StringComparer.Ordinal);
        for (XamlElement? e = element; e is not null; e = e.Parent)
        {
            foreach (XamlAttribute a in e.Attributes)
            {
                string? prefix = a.Name == "xmlns" ? string.Empty : a.Name.StartsWith("xmlns:", StringComparison.Ordinal) ? a.Name[6..] : null;
                if (prefix is not null && hidden.Add(prefix) && matches(a.Value))
                {
                    return prefix;
                }
            }
        }

        foreach ((string prefix, string uri) in Implicit)
        {
            if (!hidden.Contains(prefix) && matches(uri))
            {
                return prefix;
            }
        }

        return null;
    }

    /// <summary>
    /// Whether a document relies on MAUI's implicit namespaces: its root declares no default namespace. Such a document
    /// may use the implicit prefixes without declaring them; the designer writes them so.
    /// </summary>
    /// <param name="document">The document.</param>
    /// <returns>True when the root has no <c>xmlns</c>.</returns>
    public static bool UsesImplicit(XamlDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        return document.Root.Attribute("xmlns") is null;
    }
}
