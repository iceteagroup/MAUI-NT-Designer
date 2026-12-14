// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Globalization;
using System.Reflection;
using System.Text;
using MauiNT.Designer.Serialization.Xaml;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;

namespace MauiNT.Designer.Model;

/// <summary>
/// Visual Studio's resource commands as MAUI has them: Edit Style and Edit Template (Edit a Copy, Create Empty) and
/// Convert to New Resource. Resources go into the document root's <c>Resources</c>; the element refers to them with
/// <c>{StaticResource key}</c> (with <c>{DynamicResource key}</c> on the root itself, whose attributes MAUI reads before
/// its own resources exist).
/// </summary>
/// <remarks>
/// MAUI's controls are drawn by platform handlers, not by templates: only templated views (<c>ContentView</c>,
/// <c>ContentPage</c>, <c>TemplatedView</c>, <c>RadioButton</c>) have a <c>ControlTemplate</c>, and none has a default one
/// written in XAML. So a template copy is made only of a template written in XAML (this document's, or App.xaml's or a
/// dictionary's, as the server passes it); otherwise it is refused, and Create Empty makes one with a
/// <c>ContentPresenter</c>. Styles likewise have no theme default: a copy is of the element's style as written in this
/// document or the application's resources, else of the live style's setters when each has a text form.
/// </remarks>
public sealed partial class DesignCommands
{
    /// <summary>
    /// Creates a style or template resource for an element and makes it use it: <c>styleCopy</c> (its current style),
    /// <c>styleEmpty</c>, <c>templateCopy</c> (its current template, as written) or <c>templateEmpty</c>. A style with a
    /// null key applies to every element of the type and is not set on the element.
    /// </summary>
    /// <param name="index">The element.</param>
    /// <param name="kind">styleCopy, styleEmpty, templateCopy or templateEmpty.</param>
    /// <param name="key">The key, or null for a generated one (or, with <paramref name="applyToAll"/>, none).</param>
    /// <param name="applyToAll">Whether a style is implicit (no key).</param>
    /// <param name="externalKeys">
    /// For a resource defined in another file (App.xaml or a resource dictionary), the keys used there: the markup is
    /// returned instead of inserted (written with <c>x:</c> and MAUI's namespace as the default, as that file has
    /// them), and only the reference is written here. Null for this document.
    /// </param>
    /// <param name="templateProperty">For the template kinds, the template property (<c>ItemTemplate</c>); null (or <c>Template</c>) for <c>ControlTemplate</c>.</param>
    /// <param name="sourceMarkup">For a copy, the text of the style or template where another file defines it, copied as it is.</param>
    /// <returns>The result, the key used and, for another file, the resource's markup.</returns>
    public (CommandResult Result, string? Key, string? Markup) CreateStyleResource(int index, string kind, string? key, bool applyToAll, IReadOnlySet<string>? externalKeys = null, string? templateProperty = null, string? sourceMarkup = null)
    {
        ArgumentNullException.ThrowIfNull(kind);
        if (kind is not ("styleCopy" or "styleEmpty" or "templateCopy" or "templateEmpty"))
        {
            throw new ArgumentException($"'{kind}' is not a style or template resource.", nameof(kind));
        }

        XamlModelItem item = model.ItemAt(index);
        bool template = kind.StartsWith("template", StringComparison.Ordinal);
        bool copy = kind.EndsWith("Copy", StringComparison.Ordinal);
        RequireMauiDocument();
        bool external = externalKeys is not null;
        string property = !template ? "Style" : templateProperty is null or "Template" ? "ControlTemplate" : templateProperty;
        Type templateType = template ? TemplateType(item, property) : typeof(Style);

        string defaultKey = item.ItemType.Name + (!template ? "Style" : property == "ControlTemplate" ? "Template" : property) + "1";
        string? resourceKey = applyToAll && !template ? null : Unique(string.IsNullOrWhiteSpace(key) ? defaultKey : key.Trim(), externalKeys);
        string x = external ? "x" : model.XamlPrefix!;
        string keyAttribute = resourceKey is null ? string.Empty : $" {x}:Key=\"{XamlEditor.EscapeAttribute(resourceKey, '"')}\"";

        // Where the element's current value is written in this document (a resource it refers to, or a property
        // element), to copy and, for a property element, to replace by the reference.
        (XamlElement? written, XamlElement? inline) = Written(item, property);
        string markup;
        if (!copy)
        {
            string typeText = external && MauiTypes.IsMauiType(item.ItemType) ? item.ItemType.Name : item.Element.Name;
            string targetType = $" TargetType=\"{XamlEditor.EscapeAttribute(typeText, '"')}\"";
            markup = !template ? $"<Style{keyAttribute}{targetType}/>"
                : templateType == typeof(ControlTemplate) ? $"<ControlTemplate{keyAttribute}>\n    <ContentPresenter/>\n</ControlTemplate>"
                : IsCellTemplate(item, property) ? $"<{templateType.Name}{keyAttribute}>\n    <ViewCell>\n        <Grid/>\n    </ViewCell>\n</{templateType.Name}>"
                : $"<{templateType.Name}{keyAttribute}>\n    <Grid/>\n</{templateType.Name}>";
            markup = external ? markup : model.WithMauiPrefix(markup);
        }
        else
        {
            string? text = sourceMarkup ?? (written is null ? null : MarkupText.CopyWithoutKey(model.Document, written));
            if (text is null && !template && item.Element.Attribute("Style") is null && ImplicitStyle(item) is { } implicitStyle)
            {
                text = MarkupText.CopyWithoutKey(model.Document, implicitStyle);
            }

            text ??= template ? throw NoTemplateToCopy(item, property) : LiveStyleMarkup(item);
            markup = WithKey(text, keyAttribute);
        }

        string description = (template ? "Edit template of " : "Edit style of ") + item.ItemType.Name;
        CommandResult result = Run(description, [item], () =>
        {
            if (inline is not null)
            {
                RemovePropertyElement(item, inline);
            }

            if (!external)
            {
                model.InsertResource(markup);
            }

            if (resourceKey is not null)
            {
                item.SetAttribute(property, Reference(item, resourceKey, external));
            }
        });
        return (result, resourceKey, external ? markup : null);
    }

    /// <summary>
    /// Moves a property's local value into a new resource and refers to it with <c>{StaticResource key}</c> (Visual
    /// Studio's Convert to New Resource): an attribute value becomes an element of the property's type (a brush a
    /// <c>SolidColorBrush</c>, a colour a <c>Color</c>, numbers and text XAML's language primitives <c>x:Double</c>,
    /// <c>x:String</c>), an object written as a property element moves as it is.
    /// </summary>
    /// <param name="index">The element.</param>
    /// <param name="property">The property (the element's own, not attached).</param>
    /// <param name="key">The key, or null for a generated one.</param>
    /// <param name="externalKeys">For a resource defined in another file, the keys used there (see <see cref="CreateStyleResource"/>).</param>
    /// <returns>The result, the key used and, for another file, the resource's markup.</returns>
    public (CommandResult Result, string Key, string? Markup) ConvertToResource(int index, string property, string? key, IReadOnlySet<string>? externalKeys = null)
    {
        ArgumentNullException.ThrowIfNull(property);
        XamlModelItem item = model.ItemAt(index);
        RequireMauiDocument();
        bool external = externalKeys is not null;
        PropertyInfo info = item.ItemType.GetProperty(property, BindingFlags.Public | BindingFlags.Instance)
            ?? throw new ArgumentException($"{item.ItemType.Name} has no property '{property}'.", nameof(property));
        XamlElement element = item.Element;
        XamlAttribute? attribute = element.Attribute(property);
        XamlElement? propertyElement = element.Elements.FirstOrDefault(e => e.IsPropertyElement && e.LocalName == $"{element.LocalName}.{property}");

        string body;
        string typeName;
        bool primitive = false;
        if (attribute is not null)
        {
            string text = attribute.Value;
            if (text.TrimStart().StartsWith('{') && !text.TrimStart().StartsWith("{}", StringComparison.Ordinal))
            {
                throw new InvalidOperationException($"{property} is set by a markup extension ({text}); only a value can become a resource.");
            }

            (typeName, body, primitive) = ValueResource(info.PropertyType, text.StartsWith("{}", StringComparison.Ordinal) ? text[2..] : text);
            if (!external)
            {
                body = model.WithMauiPrefix(body);
            }
        }
        else if (propertyElement?.Elements.Where(e => !e.IsPropertyElement).ToArray() is [XamlElement value])
        {
            typeName = value.LocalName;
            body = Unindented(value);
        }
        else
        {
            throw new InvalidOperationException($"{property} has no local value to convert.");
        }

        string resourceKey = Unique(string.IsNullOrWhiteSpace(key) ? typeName + "1" : key.Trim(), externalKeys);
        string keyAttribute = $" {(external ? "x" : model.XamlPrefix)}:Key=\"{XamlEditor.EscapeAttribute(resourceKey, '"')}\"";
        string markup = WithKey(body, keyAttribute);
        CommandResult result = Run($"Convert {property} to a resource", [item], () =>
        {
            if (propertyElement is not null)
            {
                RemovePropertyElement(item, propertyElement);
            }

            if (!external)
            {
                // XAML's language primitives are in the 2009 namespace; a document with only 2006's gets it declared.
                model.InsertResource(primitive ? markup.Replace(PrimitiveMarker, model.PrimitivePrefix() + ":", StringComparison.Ordinal) : markup);
            }

            item.SetAttribute(property, Reference(item, resourceKey, external));
        });
        return (result, resourceKey, external ? markup.Replace(PrimitiveMarker, "x:", StringComparison.Ordinal) : null);
    }

    /// <summary>
    /// Whether the element's style is written in this document (a resource of the document it refers to, a property
    /// element, or an implicit style in scope): else Edit a Copy needs the style's text from the application's resources.
    /// </summary>
    /// <param name="index">The element.</param>
    /// <returns>True when this document has it.</returns>
    public bool StyleWrittenHere(int index)
    {
        XamlModelItem item = model.ItemAt(index);
        return Written(item, "Style").Written is not null || (item.Element.Attribute("Style") is null && ImplicitStyle(item) is not null);
    }

    // Removes a property element of an element; one left with nothing but whitespace becomes empty again.
    private void RemovePropertyElement(XamlModelItem item, XamlElement propertyElement)
    {
        model.Apply(XamlEditor.RemoveElement(model.Document, model.Document.Elements.First(e => e.Span.Start == propertyElement.Span.Start)));
        XamlElement e = item.Element;
        if (e.EndTag is { } end && e.Children.All(c => c is XamlText t && string.IsNullOrWhiteSpace(t.Value)))
        {
            int close = e.StartTag.Start + e.StartTag.Length - 1;
            model.Apply([new SourceEdit(close, end.Start + end.Length - close, "/>")]);
        }
    }

    // Stands for the prefix of XAML's language primitives (x:Double) until the document's is known.
    private const string PrimitiveMarker = "\u0001x:";

    // {StaticResource key}; the document's root refers to its own resources with {DynamicResource key}.
    private string Reference(XamlModelItem item, string key, bool external)
    {
        string extension = item.Parent is null && !external ? "DynamicResource" : "StaticResource";
        return $"{{{model.MauiQualifier}{extension} {key}}}";
    }

    // The resource element for an attribute value of a property type: its element name, its markup (without the key)
    // and whether it is one of XAML's language primitives (written with PrimitiveMarker).
    private static bool IsColorBrush(string text)
    {
        try
        {
            return new BrushTypeConverter().ConvertFromInvariantString(text) is SolidColorBrush;
        }
        catch (Exception e) when (e is FormatException or InvalidOperationException or ArgumentException or NotSupportedException)
        {
            return false;
        }
    }

    private static (string TypeName, string Markup, bool Primitive) ValueResource(Type type, string text)
    {
        Type t = Nullable.GetUnderlyingType(type) ?? type;
        string escaped = System.Security.SecurityElement.Escape(text) ?? text;
        if (typeof(Brush).IsAssignableFrom(t))
        {
            // A colour is a SolidColorBrush; a gradient written as CSS text (linear-gradient(...)) is not.
            if (!IsColorBrush(text))
            {
                throw new InvalidOperationException("Only a brush written as a colour can become a resource this way; write the gradient as a property element first.");
            }

            return ("SolidColorBrush", $"<SolidColorBrush Color=\"{XamlEditor.EscapeAttribute(text, '"')}\"/>", false);
        }

        string? primitive = t == typeof(object) || t == typeof(string) ? "String"
            : t == typeof(bool) ? "Boolean"
            : t == typeof(TimeSpan) ? "TimeSpan"
            : t == typeof(DateTime) ? "DateTime"
            : t.IsPrimitive || t == typeof(decimal) ? t.Name
            : null;
        if (primitive is not null)
        {
            return (primitive, $"<{PrimitiveMarker}{primitive}>{escaped}</{PrimitiveMarker}{primitive}>", true);
        }

        // MAUI's value types written as text (Color, Thickness, CornerRadius, enumerations): an element with the text.
        if (!IsMauiValueType(t))
        {
            throw new InvalidOperationException($"A {t.Name} value cannot be written as a resource here.");
        }

        return (t.Name, $"<{t.Name}>{escaped}</{t.Name}>", false);
    }

    // A type of MAUI's XAML namespace (Microsoft.Maui, Microsoft.Maui.Graphics, Microsoft.Maui.Controls) with a text form.
    private static bool IsMauiValueType(Type t) =>
        (t.Namespace is "Microsoft.Maui" or "Microsoft.Maui.Graphics" or "Microsoft.Maui.Controls")
        && (t.IsValueType || t == typeof(Color))
        && MauiTypes.Resolve(MauiTypes.MauiNamespace, t.Name) == t;

    // The type of a template property of an element: refused for elements without it (most MAUI controls).
    private static Type TemplateType(XamlModelItem item, string property)
    {
        PropertyInfo? info = item.ItemType.GetProperty(property, BindingFlags.Public | BindingFlags.Instance);
        if (info is not null && typeof(ElementTemplate).IsAssignableFrom(info.PropertyType))
        {
            return info.PropertyType;
        }

        throw property == "ControlTemplate"
            ? new InvalidOperationException($"{item.ItemType.Name} has no ControlTemplate: MAUI draws it with its platform handler, not a template. Only templated views (ContentView, ContentPage, TemplatedView, RadioButton) take one.")
            : new ArgumentException($"{item.ItemType.Name} has no template property '{property}'.", nameof(property));
    }

    // A ListView's ItemTemplate makes cells: an empty one is a ViewCell with a Grid.
#pragma warning disable CS0618 // ListView is obsolete in MAUI, but pages still use it
    private static bool IsCellTemplate(XamlModelItem item, string property) => property == "ItemTemplate" && typeof(ListView).IsAssignableFrom(item.ItemType);
#pragma warning restore CS0618

    private static InvalidOperationException NoTemplateToCopy(XamlModelItem item, string property) =>
        PropertyGrid.LiveObject(item) is { } live && live.GetType().GetProperty(property)?.GetValue(live) is not null
            ? new InvalidOperationException($"The {property} of {item.ItemType.Name} is set in code or by a resource the designer cannot read, so there is no XAML to copy; use Create Empty.")
            : new InvalidOperationException($"{item.ItemType.Name} has no {property} to copy: MAUI controls have no default template written in XAML. Use Create Empty.");

    // Where the element's value of a property is written in this document: a resource of this document it refers to
    // ({StaticResource key}), or the one object of a property element (which the resource replaces).
    private (XamlElement? Written, XamlElement? Inline) Written(XamlModelItem item, string property)
    {
        XamlElement element = item.Element;
        if (MarkupText.ResourceKeyOf(element.Attribute(property)?.Value) is { } key)
        {
            return (DataBindings.FindResource(element, key), null);
        }

        XamlElement? propertyElement = element.Elements.FirstOrDefault(e => e.IsPropertyElement && e.LocalName == $"{element.LocalName}.{property}");
        return propertyElement?.Elements.Where(e => !e.IsPropertyElement).ToArray() is [XamlElement value] ? (value, propertyElement) : (null, null);
    }

    // The implicit style (no x:Key) for the element's type in its own or its ancestors' resources in this document.
    private static XamlElement? ImplicitStyle(XamlModelItem item)
    {
        for (XamlElement? e = item.Element; e is not null; e = DataBindings.ObjectParent(e))
        {
            foreach (XamlElement holder in e.Elements.Where(c => c.IsPropertyElement && c.LocalName.EndsWith(".Resources", StringComparison.Ordinal)))
            {
                IEnumerable<XamlElement> entries = holder.Elements.ToArray() is [{ LocalName: "ResourceDictionary" } dictionary] ? dictionary.Elements : holder.Elements;
                XamlElement? style = entries.LastOrDefault(s => s.LocalName == "Style" && DataBindings.KeyOf(s) is null
                    && (s.Attribute("TargetType")?.Value.Trim() is { } target && (target == item.Element.Name || target == $"{{x:Type {item.Element.Name}}}")));
                if (style is not null)
                {
                    return style;
                }
            }
        }

        return null;
    }

    // The live style of an element (its Style, else the implicit one MAUI found for it), its setters written as XAML;
    // refused when a setter's value has no text form (a VisualStateGroupList, an AppThemeBinding).
    private static string LiveStyleMarkup(XamlModelItem item)
    {
        if (PropertyGrid.LiveObject(item) is not VisualElement live)
        {
            throw new InvalidOperationException($"{item.ItemType.Name} is not on the surface, so it has no style to copy.");
        }

        Style? style = live.Style ?? ImplicitLiveStyle(live);
        if (style is null)
        {
            throw new InvalidOperationException($"{item.ItemType.Name} has no style to copy: MAUI controls have no theme style unless the application's resources define one. Use Create Empty.");
        }

        var text = new StringBuilder();
        text.Append(CultureInfo.InvariantCulture, $"<Style TargetType=\"{XamlEditor.EscapeAttribute(item.Element.Name, '"')}\">");
        foreach (Setter setter in style.Setters)
        {
            BindableProperty? p = setter.Property;
            object? value = setter.Value;
            string? written = value is null or BindingBase || p is null ? null : PropertyGrid.Display(value, p.ReturnType);
            if (p is null || written is null || (written == value!.GetType().Name && value is not string))
            {
                throw new InvalidOperationException($"The style of {item.ItemType.Name} sets {p?.PropertyName ?? "a property"} to {(value is null ? "nothing" : $"a {value.GetType().Name}")}, which has no text form, and its XAML is not in this document or the application's resources; copy it by hand.");
            }

            string name = p.DeclaringType.IsAssignableFrom(style.TargetType) ? p.PropertyName : $"{p.DeclaringType.Name}.{p.PropertyName}";
            text.Append(CultureInfo.InvariantCulture, $"\n    <Setter Property=\"{name}\" Value=\"{XamlEditor.EscapeAttribute(written, '"')}\"/>");
        }

        return style.Setters.Count == 0 ? text.ToString()[..^1] + "/>" : text.Append("\n</Style>").ToString();
    }

    // The implicit style MAUI applies to an element: keyed by its type's full name in the resources up its parents and
    // the application's (the nearest base type that has one when the style applies to derived types). The designer's own
    // theme (MAUI NT's look, merged into the application without a Source) stands in for the platform's look: it is no
    // resource of the project, so it is not copied.
    private static Style? ImplicitLiveStyle(Element live)
    {
        for (Type? t = live.GetType(); t is not null && t != typeof(Element); t = t.BaseType)
        {
            bool Fits(object? found) => found is Style style && (t == live.GetType() || style.ApplyToDerivedTypes);
            for (Element? e = live; e is not null; e = e.Parent)
            {
                if (e is VisualElement { Resources: { } resources } && resources.TryGetValue(t.FullName!, out object? found) && Fits(found))
                {
                    return (Style)found!;
                }
            }

            if (Application.Current?.Resources is { } application && ProjectStyle(application, t.FullName!) is { } s && Fits(s))
            {
                return s;
            }
        }

        return null;
    }

    // A style of the application's own resources or of a dictionary merged from a file (merged ones last first).
    private static Style? ProjectStyle(ResourceDictionary dictionary, string key)
    {
        if (dictionary.FirstOrDefault(e => e.Key == key).Value is Style own)
        {
            return own;
        }

        foreach (ResourceDictionary merged in dictionary.MergedDictionaries.Reverse().Where(m => m.Source is not null))
        {
            if (ProjectStyle(merged, key) is { } style)
            {
                return style;
            }
        }

        return null;
    }

    // The markup with the key as the first attribute of its root element.
    private static string WithKey(string markup, string keyAttribute)
    {
        int nameEnd = markup.IndexOfAny([' ', '/', '>', '\n', '\t'], 1);
        return markup.Insert(nameEnd, keyAttribute);
    }

    // Resources need the XAML namespace declared (x:Key), and MAUI's must not be hidden by another default namespace.
    private void RequireMauiDocument()
    {
        if (model.XamlPrefix is null || model.MauiPrefix is null)
        {
            throw new InvalidOperationException("Resources are created in documents that declare the MAUI and XAML namespaces.");
        }
    }

    // A key not used in the document (or the other file the resource goes to) yet: ButtonStyle1, ButtonStyle2, ...
    private string Unique(string key, IReadOnlySet<string>? externalKeys = null)
    {
        HashSet<string> used = model.Keys();
        used.UnionWith(externalKeys ?? new HashSet<string>());
        if (!used.Contains(key))
        {
            return key;
        }

        string stem = key.TrimEnd("0123456789".ToCharArray());
        for (int n = 1; ; n++)
        {
            string candidate = stem + n.ToString(CultureInfo.InvariantCulture);
            if (!used.Contains(candidate))
            {
                return candidate;
            }
        }
    }

    // An element's text with the indentation of its own line taken off its other lines.
    private string Unindented(XamlElement element)
    {
        string text = model.Document.Text[element.Span.Start..element.Span.End].Replace("\r\n", "\n", StringComparison.Ordinal);
        int lineStart = model.Document.Text.LastIndexOf('\n', Math.Max(0, element.Span.Start - 1)) + 1;
        string indent = model.Document.Text[lineStart..element.Span.Start];
        return string.IsNullOrWhiteSpace(indent) && indent.Length > 0
            ? string.Join('\n', text.Split('\n').Select((l, i) => i > 0 && l.StartsWith(indent, StringComparison.Ordinal) ? l[indent.Length..] : l))
            : text;
    }
}
