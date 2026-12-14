// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Text.RegularExpressions;
using MauiNT.Designer.Serialization.Xaml;

namespace MauiNT.Designer.Server.Editing;

/// <summary>
/// Where a property is written in the source (the property grid's Go To Source), and where the resource a property's
/// value refers to is defined in the document (Edit Resource; Phase 16n).
/// </summary>
internal static partial class PropertyLocator
{
    /// <summary>The span of the attribute or property element, or of the resource's element; null when there is none.</summary>
    public static TextSpan? Find(XamlDocument document, XamlElement element, string name, bool resource)
    {
        XamlAttribute? attribute = Attribute(element, name);
        if (!resource)
        {
            return attribute?.Span ?? PropertyElement(element, name)?.Span;
        }

        if (attribute is null || ResourceKey().Match(attribute.Value) is not { Success: true } match)
        {
            return null;
        }

        string key = match.Groups[1].Value;
        // The nearest definition: the element's own resources, then its ancestors'.
        foreach (XamlElement scope in document.Elements
            .Where(e => e.Span.Start <= element.Span.Start && e.Span.End >= element.Span.End)
            .OrderByDescending(e => e.Span.Start))
        {
            IEnumerable<XamlElement> holders = scope.Elements.Where(e => e.IsPropertyElement && e.LocalName.EndsWith(".Resources", StringComparison.Ordinal));
            if (scope == document.Root && scope.LocalName == "ResourceDictionary")
            {
                holders = holders.Append(scope);
            }

            foreach (XamlElement holder in holders)
            {
                IEnumerable<XamlElement> entries = holder.Elements.Where(e => !e.IsPropertyElement);
                // <X.Resources><ResourceDictionary>…</ResourceDictionary></X.Resources>
                entries = entries.SelectMany(e => e.LocalName == "ResourceDictionary" && holder != scope ? e.Elements.Where(c => !c.IsPropertyElement) : [e]);
                if (entries.FirstOrDefault(e => e.Attributes.Any(a => a.Name.EndsWith(":Key", StringComparison.Ordinal) && a.Value == key)) is { } found)
                {
                    return found.Span;
                }
            }
        }

        return null;
    }

    private static XamlAttribute? Attribute(XamlElement element, string name)
    {
        // A plain Name is a control's own property when written so, else the x:Name directive.
        if (name == "Name" && element.Attribute("Name") is { } plain)
        {
            return plain;
        }

        if (name is "Name" or "x:Name" || name.StartsWith("x:", StringComparison.Ordinal))
        {
            string local = name == "Name" ? name : name[2..];
            return element.Attributes.FirstOrDefault(a => XamlNamespaces.IsDirective(element, a.Name, local));
        }

        // An attached property may be written with a prefix (local:Badge.Kind).
        return element.Attribute(name)
            ?? (name.Contains('.', StringComparison.Ordinal) ? element.Attributes.FirstOrDefault(a => a.Name.EndsWith(":" + name, StringComparison.Ordinal)) : null);
    }

    private static XamlElement? PropertyElement(XamlElement element, string name) =>
        element.Elements.FirstOrDefault(e => e.IsPropertyElement && (e.LocalName == $"{element.LocalName}.{name}" || e.LocalName == name));

    [GeneratedRegex(@"^\{\s*(?:\w+:)?(?:Static|Dynamic)Resource\s+(?:ResourceKey\s*=\s*)?([^}\s,]+)\s*\}$")]
    private static partial Regex ResourceKey();
}
