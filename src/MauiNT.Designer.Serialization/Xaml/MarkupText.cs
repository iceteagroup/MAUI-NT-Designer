// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

namespace MauiNT.Designer.Serialization.Xaml;

/// <summary>
/// Markup extensions and resources in XAML text (from the WPF-NT Designer's model, docs/UPSTREAM.md): text only, no
/// framework.
/// </summary>
public static partial class MarkupText
{
    /// <summary>The MAUI XAML namespace, the default of a MAUI page.</summary>
    public const string Presentation = "http://schemas.microsoft.com/dotnet/2021/maui";

    /// <summary>The XAML language namespace (<c>x:</c>).</summary>
    public const string XamlLanguage = "http://schemas.microsoft.com/winfx/2009/xaml";

    /// <summary>Stands for the System namespace's prefix in resource markup, until the document's prefix is known.</summary>
    public const string SystemPrefixMarker = "\u0001sys";

    /// <summary>
    /// Splits a markup extension (<c>{Binding Name, Mode=TwoWay}</c>) into its name, positional arguments and named
    /// arguments (values as written, nested extensions kept whole), or null when the text is not one.
    /// </summary>
    /// <param name="text">The attribute value.</param>
    /// <returns>The parts.</returns>
    public static (string Name, string[] Positional, (string Key, string Value)[] Named)? ParseExtension(string text)
    {
        string t = (text ?? string.Empty).Trim();
        if (t.Length < 2 || t[0] != '{' || t[^1] != '}' || t.StartsWith("{}", StringComparison.Ordinal))
        {
            return null;
        }

        string body = t[1..^1].Trim();
        int space = 0;
        while (space < body.Length && !char.IsWhiteSpace(body[space]) && body[space] != ',')
        {
            space++;
        }

        string name = body[..space];
        var positional = new List<string>();
        var named = new List<(string, string)>();
        foreach (string part in SplitTopLevel(body[space..]))
        {
            int eq = TopLevelEquals(part);
            if (eq < 0)
            {
                positional.Add(Unquote(part));
            }
            else
            {
                named.Add((part[..eq].Trim(), Unquote(part[(eq + 1)..].Trim())));
            }
        }

        return (name, [.. positional], [.. named]);
    }

    private static IEnumerable<string> SplitTopLevel(string text)
    {
        int depth = 0;
        char quote = '\0';
        int start = 0;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (quote != '\0')
            {
                if (c == quote)
                {
                    quote = '\0';
                }

                continue;
            }

            switch (c)
            {
                case '\'' or '"':
                    quote = c;
                    break;
                case '{':
                    depth++;
                    break;
                case '}':
                    depth--;
                    break;
                case ',' when depth == 0:
                    if (text[start..i].Trim() is { Length: > 0 } piece)
                    {
                        yield return piece;
                    }

                    start = i + 1;
                    break;
            }
        }

        if (text[start..].Trim() is { Length: > 0 } last)
        {
            yield return last;
        }
    }

    private static int TopLevelEquals(string part)
    {
        int depth = 0;
        for (int i = 0; i < part.Length; i++)
        {
            switch (part[i])
            {
                case '{':
                    depth++;
                    break;
                case '}':
                    depth--;
                    break;
                case '=' when depth == 0:
                    return i;
            }
        }

        return -1;
    }

    private static string Unquote(string value)
    {
        string v = value.Trim();
        return v.Length >= 2 && (v[0] == '\'' || v[0] == '"') && v[^1] == v[0] ? v[1..^1] : v;
    }

    /// <summary>The key of a <c>{StaticResource key}</c> or <c>{DynamicResource key}</c> value, or null.</summary>
    /// <param name="reference">The attribute value.</param>
    /// <returns>The key.</returns>
    public static string? ResourceKeyOf(string? reference) =>
        reference is not null && ParseExtension(reference) is { } extension
            && extension.Name[(extension.Name.IndexOf(':', StringComparison.Ordinal) + 1)..] is "StaticResource" or "DynamicResource"
            ? extension.Positional.FirstOrDefault() ?? extension.Named.FirstOrDefault(n => n.Key == "ResourceKey").Value
            : null;

    /// <summary>
    /// The text of a keyed template or style of another file (App.xaml or a resource dictionary; Phase 16q) for Edit a
    /// Copy, without its key and unindented, or a problem: its namespace prefixes (other than the MAUI default and
    /// <c>x</c>) must be declared in it or, with the same URIs, on <paramref name="target"/>'s root.
    /// </summary>
    /// <param name="source">The other file.</param>
    /// <param name="key">The resource's key.</param>
    /// <param name="target">The document the copy goes to.</param>
    /// <returns>The markup, or null with a problem (null, null when the file has no such resource).</returns>
    public static (string? Markup, string? Problem) ExternalTemplateMarkup(XamlDocument source, string key, XamlDocument target)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(target);
        XamlElement? element = source.Elements.LastOrDefault(e => !e.IsPropertyElement && IsTemplateOrStyle(e)
            && e.Attributes.Any(a => a.Name.EndsWith(":Key", StringComparison.Ordinal) && a.Value == key && XamlNamespaces.IsXamlLanguage(NamespaceOf(e, a.Name[..a.Name.IndexOf(':', StringComparison.Ordinal)]))));
        if (element is null)
        {
            return (null, null);
        }

        return CopyFor(source, element, $"'{key}'", target);
    }

    /// <summary>
    /// The text of the last implicit style (a <c>Style</c> without <c>x:Key</c>) for a type in another file (App.xaml or a
    /// resource dictionary), unindented, for Edit a Copy; or a problem, as <see cref="ExternalTemplateMarkup"/> has them.
    /// </summary>
    /// <param name="source">The other file.</param>
    /// <param name="targetType">The style's <c>TargetType</c> as written (<c>Button</c>, <c>local:Badge</c>).</param>
    /// <param name="target">The document the copy goes to.</param>
    /// <returns>The markup, or null with a problem (null, null when the file has no such style).</returns>
    public static (string? Markup, string? Problem) ExternalImplicitStyleMarkup(XamlDocument source, string targetType, XamlDocument target)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(targetType);
        ArgumentNullException.ThrowIfNull(target);
        XamlElement? element = source.Elements.LastOrDefault(e => !e.IsPropertyElement && e.LocalName == "Style"
            && !e.Attributes.Any(a => a.Name.EndsWith(":Key", StringComparison.Ordinal))
            && TypeNameOf(e.Attribute("TargetType")?.Value) == targetType);
        return element is null ? (null, null) : CopyFor(source, element, $"The implicit {targetType} style", target);
    }

    /// <summary>An element's text as written, without the <c>x:Key</c> on its own start tag (keys inside it stay), unindented.</summary>
    /// <param name="document">The document.</param>
    /// <param name="element">The element.</param>
    /// <returns>The text.</returns>
    public static string CopyWithoutKey(XamlDocument document, XamlElement element)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(element);
        return CopyAsWritten(document, element);
    }

    // TargetType="Button" or TargetType="{x:Type Button}": the type as written.
    private static string? TypeNameOf(string? value) =>
        value is null ? null : ParseExtension(value) is { } ext ? ext.Positional.FirstOrDefault() ?? ext.Named.FirstOrDefault(n => n.Key == "TypeName").Value : value.Trim();

    // A copy that reads the same in the target: both use MAUI's namespace as the default, and every other prefix is
    // declared in the copy or the same way on the target's root.
    private static (string? Markup, string? Problem) CopyFor(XamlDocument source, XamlElement element, string what, XamlDocument target)
    {
        string text = CopyAsWritten(source, element);
        // MAUI's own namespace reads the same under the global one (which includes it), not the other way round.
        string? from = NamespaceOf(element, string.Empty);
        string? to = NamespaceOf(target.Root, string.Empty);
        if (!XamlNamespaces.IsMaui(from) || !XamlNamespaces.IsMaui(to) || (from == XamlNamespaces.MauiGlobal && to != XamlNamespaces.MauiGlobal))
        {
            return (null, $"{what} and this document do not both use MAUI's namespace as the default, so its copy would not read the same here.");
        }

        foreach (string prefix in Prefixes().Matches(text).Select(m => m.Groups["p"].Value).Distinct(StringComparer.Ordinal))
        {
            if (prefix is "xml" or "xmlns" or "http" or "https" || text.Contains($"xmlns:{prefix}=", StringComparison.Ordinal))
            {
                continue;
            }

            string? uri = NamespaceOf(element, prefix);
            if (uri is null || NamespaceOf(target.Root, prefix) != uri)
            {
                return (null, $"{what} uses the prefix '{prefix}', which this document does not declare the same way; declare xmlns:{prefix} first, or copy it by hand.");
            }
        }

        return (text, null);
    }

    private static bool IsTemplateOrStyle(XamlElement e) => e.LocalName is "DataTemplate" or "ControlTemplate" or "Style";

    // The declaration in scope, else MAUI's implicit namespaces (x, d, maui and the global default).
    private static string? NamespaceOf(XamlElement e, string prefix) => XamlNamespaces.Resolve(e, prefix);

    // An element's text as written, without the key on its own start tag (keys of resources inside it stay), unindented.
    private static string CopyAsWritten(XamlDocument document, XamlElement element)
    {
        int start = element.Span.Start;
        string text = document.Text[start..element.Span.End];
        if (element.Attributes.FirstOrDefault(a => a.Name.EndsWith(":Key", StringComparison.Ordinal)) is { } own)
        {
            int from = own.LeadingWhitespace.Start - start;
            text = text[..from] + text[(own.Span.End - start)..];
        }

        text = text.Replace("\r\n", "\n", StringComparison.Ordinal);
        int lineStart = document.Text.LastIndexOf('\n', Math.Max(0, start - 1)) + 1;
        string indent = document.Text[lineStart..start];
        return string.IsNullOrWhiteSpace(indent) && indent.Length > 0
            ? string.Join('\n', text.Split('\n').Select((l, i) => i > 0 && l.StartsWith(indent, StringComparison.Ordinal) ? l[indent.Length..] : l))
            : text;
    }

    // Prefixes in element and attribute names and in markup extension values ({x:Type local:Thing}).
    [System.Text.RegularExpressions.GeneratedRegex(@"(?<![\w.:/])(?<p>[A-Za-z_][\w]*):(?=[A-Za-z_])")]
    private static partial System.Text.RegularExpressions.Regex Prefixes();
}
