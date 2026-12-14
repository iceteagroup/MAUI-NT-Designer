// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Text.RegularExpressions;

namespace MauiNT.Designer.Serialization.Xaml;

/// <summary>
/// Questions about XAML text the server asks without the live tree (from the WPF-NT Designer's ViewState and
/// TemplateScope, docs/UPSTREAM.md): which element of a new text an element of the old one became, and keyed templates.
/// </summary>
public static partial class XamlTextQueries
{
    /// <summary>
    /// Follows elements from one text of a document to the next (Phase 16c): the texts differ in one region,
    /// between a common prefix and suffix, as after a designer edit or typing. An element before or after the region keeps
    /// its place (shifted after it); an element around the region is the same element when the element at its place in
    /// the new text is around the new region too, and either keeps its start tag (changed content) or had only its start
    /// tag edited with no element added or removed (an attribute edit). The region can be placed two ways when the edit's
    /// ends repeat nearby text (deleting, putting back or moving one of two similar siblings); both are tried, and when
    /// they disagree the element is not followed. Anything else was replaced or removed (null). Edits in several places
    /// make one wider region, so elements between them lose their state: dropping a state is preferred to moving it.
    /// </summary>
    public static Func<XamlElement, XamlElement?> Follow(XamlDocument before, XamlDocument after)
    {
        string a = before.Text, b = after.Text;
        var starts = new Dictionary<int, XamlElement>();
        foreach (XamlElement e in after.Elements)
        {
            starts.TryAdd(e.Span.Start, e);
        }

        (int Prefix, int Suffix)[] regions = [Region(a, b, prefixFirst: true), Region(a, b, prefixFirst: false)];
        bool sameShape = before.Elements.Count == after.Elements.Count;
        return element =>
        {
            XamlElement?[] found = [.. regions.Select(r => Follow(element, r.Prefix, r.Suffix))];
            return found[0] is null ? found[1] : found[1] is null || found[1] == found[0] ? found[0] : null;
        };

        XamlElement? Follow(XamlElement element, int prefix, int suffix)
        {
            int start = element.Span.Start;
            int end = element.Span.End;
            int changedEndA = a.Length - suffix;
            int changedEndB = b.Length - suffix;
            bool around = start < prefix && end >= changedEndA;
            int? moved = end <= prefix || around ? start : start >= changedEndA ? start + (b.Length - a.Length) : null;
            if (moved is not int at || !starts.TryGetValue(at, out XamlElement? found) || found.LocalName != element.LocalName
                || (around && found.Span.End < changedEndB))
            {
                return null;
            }

            bool sameTag = StartTag(a, element) == StartTag(b, found);
            bool ownAttributes = around && sameShape && changedEndA <= element.StartTag.End && changedEndB <= found.StartTag.End;
            return sameTag || ownAttributes ? found : null;
        }

        // The start tag without its end: an empty element that gets its first child (`<Menu/>` to `<Menu>…</Menu>`, an
        // editor's first item) or loses its last one keeps its tag.
        static string StartTag(string text, XamlElement e) => text.Substring(e.StartTag.Start, e.StartTag.Length).TrimEnd('>', '/', ' ', '\t', '\r', '\n');
    }

    // The common prefix and suffix of two texts (the changed region lies between them), the prefix or the suffix taken
    // as long as it goes first.
    private static (int Prefix, int Suffix) Region(string a, string b, bool prefixFirst)
    {
        int shortest = Math.Min(a.Length, b.Length);
        int prefix = 0;
        int suffix = 0;
        for (int pass = 0; pass < 2; pass++)
        {
            if ((pass == 0) == prefixFirst)
            {
                while (prefix < shortest - suffix && a[prefix] == b[prefix])
                {
                    prefix++;
                }
            }
            else
            {
                while (suffix < shortest - prefix && a[a.Length - 1 - suffix] == b[b.Length - 1 - suffix])
                {
                    suffix++;
                }
            }
        }

        return (prefix, suffix);
    }

    /// <summary>
    /// Finds the ControlTemplate element of a key (Phase 15h): a keyed ControlTemplate, or the template in the Template
    /// setter of a keyed Style (following BasedOn).
    /// </summary>
    public static XamlElement? TemplateByKey(XamlDocument document, string key)
    {
        if (document.Elements.FirstOrDefault(e => IsControlTemplate(e) && KeyOf(e) == key) is { } template)
        {
            return template;
        }

        return document.Elements.FirstOrDefault(e => e.LocalName == "Style" && KeyOf(e) == key) is { } style ? TemplateOfStyle(document, style) : null;
    }

    /// <summary>
    /// The key a control's template is found by when it is not in the document (Phase 15h): its ControlTemplate's
    /// resource key, else its Style's.
    /// </summary>
    public static string? ReferencedKey(XamlElement control)
    {
        foreach (string property in new[] { "ControlTemplate", "Style" })
        {
            if (control.Attribute(property)?.Value is { } value && ResourceReference().Match(value) is { Success: true } m)
            {
                return m.Groups["key"].Value;
            }
        }

        return null;
    }

    /// <summary>
    /// Finds the ControlTemplate element a templated view uses (Phase 15g): written inline
    /// (<c>&lt;ContentView.ControlTemplate&gt;</c>), referred to with <c>ControlTemplate="{StaticResource key}"</c> or
    /// <c>{DynamicResource key}</c>, or set by its Style (keyed, or implicit for its type) with a ControlTemplate setter.
    /// Returns null when the template is not in this document.
    /// </summary>
    public static XamlElement? FindTemplate(XamlDocument document, XamlElement control)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(control);
        if (control.Elements.FirstOrDefault(e => e.LocalName == $"{control.LocalName}.ControlTemplate") is { } inline)
        {
            return inline.Elements.FirstOrDefault(IsControlTemplate);
        }

        if (control.Attribute("ControlTemplate")?.Value is { } reference)
        {
            return Keyed(document, reference, IsControlTemplate);
        }

        XamlElement? style = control.Attribute("Style")?.Value is { } styleReference
            ? Keyed(document, styleReference, e => e.LocalName == "Style")
            : document.Elements.LastOrDefault(e => e.LocalName == "Style" && KeyOf(e) is null && TargetsType(e, control.LocalName) && Precedes(e, control));
        return style is null ? null : TemplateOfStyle(document, style);
    }

    /// <summary>
    /// Finds the template element of one of a view's template properties (Edit Additional Templates; Phase 16q: a
    /// CollectionView's ItemTemplate): written inline (<c>&lt;CollectionView.ItemTemplate&gt;</c>) or referred to with a
    /// StaticResource or DynamicResource of this document. Returns null when it is not in this document.
    /// </summary>
    public static XamlElement? FindPropertyTemplate(XamlDocument document, XamlElement control, string property)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(control);
        static bool IsTemplate(XamlElement e) => e.LocalName is "DataTemplate";
        if (control.Elements.FirstOrDefault(e => e.LocalName == $"{control.LocalName}.{property}") is { } inline)
        {
            return inline.Elements.FirstOrDefault(IsTemplate);
        }

        return control.Attribute(property)?.Value is { } reference ? Keyed(document, reference, IsTemplate) : null;
    }

    /// <summary>The element's position as child numbers from the root, which edits inside a template do not change.</summary>
    public static int[] PathOf(XamlElement element)
    {
        ArgumentNullException.ThrowIfNull(element);
        var path = new List<int>();
        for (XamlElement e = element; e.Parent is { } parent; e = parent)
        {
            path.Insert(0, parent.Elements.ToList().IndexOf(e));
        }

        return [.. path];
    }

    /// <summary>The element at a path from <see cref="PathOf"/>, or null when the document no longer has it.</summary>
    public static XamlElement? AtPath(XamlDocument document, int[] path)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(path);
        XamlElement e = document.Root;
        foreach (int i in path)
        {
            if (e.Elements.ElementAtOrDefault(i) is not { } child)
            {
                return null;
            }

            e = child;
        }

        return e;
    }

    /// <summary>The <c>x:Name</c> (or <c>Name</c>) of an element, or null.</summary>
    public static string? NameOfElement(XamlElement element) => NameOf(element);

    private static XamlElement? TemplateOfStyle(XamlDocument document, XamlElement style)
    {
        foreach (XamlElement setter in style.Elements.Where(e => e.LocalName == "Setter" && e.Attribute("Property")?.Value.Trim() is "ControlTemplate" or "TemplatedView.ControlTemplate" or "ContentView.ControlTemplate"))
        {
            if (setter.Attribute("Value")?.Value is { } value)
            {
                return Keyed(document, value, IsControlTemplate);
            }

            if (setter.Elements.FirstOrDefault(e => e.LocalName == "Setter.Value")?.Elements.FirstOrDefault(IsControlTemplate) is { } template)
            {
                return template;
            }
        }

        // A style based on another one gets its template from there when it sets none itself.
        return style.Attribute("BasedOn")?.Value is { } basedOn && Keyed(document, basedOn, e => e.LocalName == "Style") is { } baseStyle && baseStyle != style
            ? TemplateOfStyle(document, baseStyle)
            : null;
    }

    private static bool IsControlTemplate(XamlElement e) => e.LocalName == "ControlTemplate";

    private static XamlElement? Keyed(XamlDocument document, string reference, Func<XamlElement, bool> kind) =>
        ResourceReference().Match(reference) is { Success: true } m
            ? document.Elements.FirstOrDefault(e => kind(e) && KeyOf(e) == m.Groups["key"].Value)
            : null;

    private static string? KeyOf(XamlElement e) => XamlNamespaces.Directive(e, "Key");

    // The name an element is found by: its x:Name, or the runtime name property of a type that has one (a VisualState's
    // Name); a plain Name property is no name.
    private static string? NameOf(XamlElement e) =>
        XamlNamespaces.Directive(e, "Name") ?? (e.LocalName is "VisualState" or "VisualStateGroup" ? e.Attribute("Name")?.Value : null);

    private static bool TargetsType(XamlElement style, string typeName) =>
        style.Attribute("TargetType")?.Value.Trim() is { } target
        && (target == typeName || TypeExtension().Match(target) is { Success: true } m && m.Groups["type"].Value == typeName);

    // An implicit style applies to elements after it in the document (resources of an ancestor or of the root).
    private static bool Precedes(XamlElement style, XamlElement control) => style.Index < control.Index;

    [GeneratedRegex(@"^\{\s*(?:StaticResource|DynamicResource)\s+(?:ResourceKey\s*=\s*)?(?<key>[^\s,}]+)\s*\}$")]
    private static partial Regex ResourceReference();

    [GeneratedRegex(@"^\{\s*\w+:Type\s+(?:TypeName\s*=\s*)?(?:\w+:)?(?<type>[\w.]+)\s*\}$")]
    private static partial Regex TypeExtension();
}
