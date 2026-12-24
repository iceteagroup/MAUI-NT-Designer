// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;
using System.Reflection;
using MauiNT.Designer.Extensibility.Interaction;
using MauiNT.Designer.Extensibility.Model;
using MauiNT.Designer.Serialization.Xaml;
using Microsoft.Maui.Controls;

namespace MauiNT.Designer.Model;

/// <summary>
/// Writes property values as text, as the designer's property edits do (in-place text, the property boxes, a drop's
/// values): the property is checked against the element's type, the value against the property's type converter, and
/// a content property written as the element's text is replaced in place.
/// </summary>
/// <remarks>The listing is <see cref="PropertyGrid"/>'s.</remarks>
public static class PropertyWriter
{
    /// <summary>Sets or resets a property of elements (an attribute is written or removed).</summary>
    /// <param name="items">The elements.</param>
    /// <param name="features">The features (to resolve the parent's attached layout properties).</param>
    /// <param name="name">The property name: <c>Text</c>, an attached <c>Grid.Row</c>, or <c>x:Name</c>.</param>
    /// <param name="text">The new value as text, or null to reset.</param>
    public static void Set(IReadOnlyList<XamlModelItem> items, FeatureHost features, string name, string? text)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(features);
        ArgumentException.ThrowIfNullOrEmpty(name);
        // x:Name is the name; a plain Name is the element's own property when its type has one (a control's Name), and
        // the name otherwise.
        if (name == "x:Name" || (name == "Name" && items.All(i => Resolve(i, features, name) is null)))
        {
            SetName(items, text);
            return;
        }

        foreach (XamlModelItem item in items)
        {
            (PropertyIdentifier id, Type type, TypeConverter? converter) = Resolve(item, features, name)
                ?? throw new ArgumentException($"{item.ItemType.Name} has no settable property '{name}'.", nameof(name));
            if (text is not null && !text.StartsWith('{') && type != typeof(object) && type != typeof(string))
            {
                Check(converter ?? TypeDescriptor.GetConverter(type), type, name, text);
            }

            if (id.DeclaringType is null && (text is null || !text.StartsWith('{') || text.StartsWith("{}", StringComparison.Ordinal)) && ContentText(item, name) is { } written)
            {
                // The content property written as the element's text (<Label>Hello</Label>): the text is replaced in
                // place, never doubled by an attribute. Element text is never a markup extension, so the attribute escape
                // {} is dropped; spaces at the ends and line breaks would not survive XAML's whitespace rules there, so
                // such a value is refused.
                string value = text is not null && text.StartsWith("{}", StringComparison.Ordinal) ? text[2..] : text ?? string.Empty;
                if (value != value.Trim() || value.Contains('\n', StringComparison.Ordinal) || value.Contains('\r', StringComparison.Ordinal))
                {
                    throw new ArgumentException($"{item.ItemType.Name}'s {name} is written as its text, which cannot keep spaces at its ends or line breaks: edit it in the XAML.", nameof(text));
                }

                string raw = item.Service.Document.Text.Substring(written.Span.Start, written.Span.Length);
                int start = written.Span.Start + (raw.Length - raw.TrimStart().Length);
                int length = raw.Trim().Length;
                string escaped = value.Replace("&", "&amp;", StringComparison.Ordinal).Replace("<", "&lt;", StringComparison.Ordinal).Replace(">", "&gt;", StringComparison.Ordinal);
                item.Service.Change($"Set {name}", () => item.Service.Apply([new SourceEdit(start, length, escaped)]));
                continue;
            }

            if (text is null)
            {
                item.Properties.Find(id).ClearValue();
            }
            else
            {
                item.Properties.Find(id).SetValue(text);
            }
        }
    }

    /// <summary>Writes (or with null markup, removes) a property of elements as a property element holding object markup.</summary>
    /// <param name="items">The elements.</param>
    /// <param name="features">The features.</param>
    /// <param name="name">The property name (an element's own property).</param>
    /// <param name="markup">The object markup (<c>&lt;LinearGradientBrush ...&gt;</c>), or null to remove it.</param>
    public static void SetMarkup(IReadOnlyList<XamlModelItem> items, FeatureHost features, string name, string? markup)
    {
        ArgumentNullException.ThrowIfNull(items);
        foreach (XamlModelItem item in items)
        {
            (PropertyIdentifier id, Type _, TypeConverter? _) = Resolve(item, features, name)
                ?? throw new ArgumentException($"{item.ItemType.Name} has no settable property '{name}'.", nameof(name));
            if (id.DeclaringType is not null)
            {
                throw new ArgumentException($"{name} cannot be written as a property element here.", nameof(name));
            }

            item.SetPropertyElement(id, markup);
        }
    }

    /// <summary>
    /// Resolves a property name for an element: its own public settable property, or an attached property of its
    /// parent's layout (<c>Grid.Row</c>) or of MAUI (<c>AbsoluteLayout.LayoutBounds</c>, <c>Grid.Column</c>), with its
    /// type and the converter its text goes through.
    /// </summary>
    /// <param name="item">The element.</param>
    /// <param name="features">The features.</param>
    /// <param name="name">The name.</param>
    /// <returns>The property, or null.</returns>
    public static (PropertyIdentifier Id, Type Type, TypeConverter? Converter)? Resolve(XamlModelItem item, FeatureHost features, string name)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(features);
        ArgumentNullException.ThrowIfNull(name);
        int dot = name.IndexOf('.', StringComparison.Ordinal);
        if (dot < 0)
        {
            PropertyInfo? p = item.ItemType.GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
            if (p is null || p.SetMethod is not { IsPublic: true } || p.GetIndexParameters().Length > 0)
            {
                return null;
            }

            return (PropertyIdentifier.Of(name), p.PropertyType, ConverterOf(p.GetCustomAttribute<TypeConverterAttribute>()));
        }

        string ownerName = name[..dot];
        string member = name[(dot + 1)..];
        PropertyIdentifier? id = null;
        if (item.Parent is { } parent && features.Get<PlacementAdapter>(parent.ItemType) is { Count: > 0 } adapters)
        {
            id = adapters[0].GetAttachedProperties(parent).Cast<PropertyIdentifier?>().FirstOrDefault(i => i!.Value.ToString() == name);
        }

        Type? owner = id?.DeclaringType ?? MauiTypes.Resolve(null, ownerName) ?? NtAttachedOwner(ownerName);
        if (owner is null || XamlModelItem.BindablePropertyOf(owner, member) is not { } property)
        {
            return null;
        }

        MethodInfo? getter = owner.GetMethod("Get" + member, BindingFlags.Public | BindingFlags.Static);
        TypeConverter? converter = ConverterOf(getter?.ReturnParameter.GetCustomAttribute<TypeConverterAttribute>() ?? getter?.GetCustomAttribute<TypeConverterAttribute>());
        return (PropertyIdentifier.Attached(owner, member), property.ReturnType, converter);
    }

    /// <summary>
    /// MAUI NT's own attached-property owners the designer writes by name: <c>MgSemanticProperties</c> (the Tab order,
    /// <c>MgSemanticProperties.TabIndex</c>, which .NET MAUI has no property for). They are written with a
    /// <c>clr-namespace</c> prefix (<c>mg</c>), as MAUI NT's backend reads them.
    /// </summary>
    private static Type? NtAttachedOwner(string name) => name switch
    {
        nameof(Microsoft.Maui.Platform.MauiGraphics.MgSemanticProperties) => typeof(Microsoft.Maui.Platform.MauiGraphics.MgSemanticProperties),
        _ => null,
    };

    private static TypeConverter? ConverterOf(TypeConverterAttribute? attribute) =>
        attribute is null || Type.GetType(attribute.ConverterTypeName) is not { } type ? null : Activator.CreateInstance(type) as TypeConverter;

    private static void Check(TypeConverter converter, Type type, string name, string text)
    {
        Type value = Nullable.GetUnderlyingType(type) ?? type;
        try
        {
            if (value.IsEnum)
            {
                // Flags may be written as a list (XProportional,YProportional).
                foreach (string part in text.Split(',', StringSplitOptions.TrimEntries))
                {
                    if (!Enum.TryParse(value, part, ignoreCase: true, out _))
                    {
                        throw new FormatException();
                    }
                }

                return;
            }

            if (converter.CanConvertFrom(typeof(string)))
            {
                _ = converter.ConvertFromInvariantString(text);
            }
        }
        catch (Exception e) when (e is FormatException or NotSupportedException or ArgumentException or InvalidOperationException or OverflowException or InvalidCastException)
        {
            throw new ArgumentException($"'{text}' is not a valid {value.Name} for {name}.", nameof(text), e);
        }
    }

    // The text of an element whose content property (`name`) is written as its only content: one text node, no elements.
    private static XamlText? ContentText(XamlModelItem item, string name)
    {
        if (!item.IsAttached || item.ItemType.GetCustomAttribute<ContentPropertyAttribute>(inherit: true)?.Name != name)
        {
            return null;
        }

        XamlElement e = item.Element;
        if (e.Children.Any(c => c is XamlElement { IsPropertyElement: false } or XamlMarkup))
        {
            return null;
        }

        XamlText[] texts = [.. e.Children.OfType<XamlText>().Where(t => !t.IsWhitespace)];
        return texts.Length == 1 && e.Attribute(name) is null ? texts[0] : null;
    }

    // The C# keywords a field of the generated code cannot be named.
    private static readonly HashSet<string> CSharpKeywords = new(StringComparer.Ordinal)
    {
        "abstract", "as", "base", "bool", "break", "byte", "case", "catch", "char", "checked", "class", "const", "continue",
        "decimal", "default", "delegate", "do", "double", "else", "enum", "event", "explicit", "extern", "false", "finally",
        "fixed", "float", "for", "foreach", "goto", "if", "implicit", "in", "int", "interface", "internal", "is", "lock",
        "long", "namespace", "new", "null", "object", "operator", "out", "override", "params", "private", "protected",
        "public", "readonly", "ref", "return", "sbyte", "sealed", "short", "sizeof", "stackalloc", "static", "string",
        "struct", "switch", "this", "throw", "true", "try", "typeof", "uint", "ulong", "unchecked", "unsafe", "ushort",
        "using", "virtual", "void", "volatile", "while",
    };

    // The template whose content an element is in (the nearest DataTemplate or ControlTemplate above it: MAUI gives each
    // template's content a name scope of its own), or null for the document's name scope.
    private static XamlElement? NameScopeOf(XamlModelService service, XamlElement element)
    {
        for (XamlElement? e = element.Parent; e is not null; e = e.Parent)
        {
            if (!e.IsPropertyElement && typeof(ElementTemplate).IsAssignableFrom(service.ResolveType(e)))
            {
                return e;
            }
        }

        return null;
    }

    // An existing x:Name is rewritten in place; a new name is written as x:Name (with the document's prefix of the XAML
    // namespace) right after the element's name, as Visual Studio writes it.
    private static void SetName(IReadOnlyList<XamlModelItem> items, string? text)
    {
        string? value = string.IsNullOrWhiteSpace(text) ? null : text.Trim();
        if (items.FirstOrDefault(i => i.Inherited is not null && i.Name != value) is { } inherited)
        {
            throw new ArgumentException($"'{inherited.Name}' is inherited; its name cannot be changed.", nameof(text));
        }

        if (value is not null && !System.Text.RegularExpressions.Regex.IsMatch(value, @"^[\p{L}_][\p{L}\p{Nd}_]*$"))
        {
            throw new ArgumentException($"'{value}' is not a valid name: use letters, digits and underscores, starting with a letter or underscore.", nameof(text));
        }

        if (value is not null && CSharpKeywords.Contains(value))
        {
            throw new ArgumentException($"'{value}' is a C# keyword and cannot be a name.", nameof(text));
        }

        if (value is not null && items.Count > 1)
        {
            throw new ArgumentException("Several elements cannot have the same name.", nameof(text));
        }

        if (value is not null && items.Count == 1)
        {
            // Unique in its name scope: the document's, or a template's content.
            XamlModelService service = items[0].Service;
            XamlElement? scope = NameScopeOf(service, items[0].Element);
            if (service.Document.Elements.Any(e => e.Span.Start != items[0].Start && XamlNamespaces.Directive(e, "Name") == value && NameScopeOf(service, e) == scope))
            {
                throw new ArgumentException($"The name '{value}' is already used in this {(scope is null ? "document" : "template")}.", nameof(text));
            }
        }

        foreach (XamlModelItem item in items)
        {
            XamlElement e = item.Element;
            // The x:Name directive, else the runtime name property a type names itself by (a VisualState's Name="Normal").
            string? attribute = e.Attributes.FirstOrDefault(a => XamlNamespaces.IsDirective(e, a.Name, "Name"))?.Name
                ?? (MauiTypes.RuntimeNameProperty(item.ItemType) is { } runtimeName && e.Attribute(runtimeName) is not null ? runtimeName : null);
            if (attribute is not null || value is null)
            {
                if (attribute is not null)
                {
                    item.SetAttributeText(attribute, value);
                }

                continue;
            }

            string prefix = item.Service.XamlPrefix ?? throw new ArgumentException("The document does not declare the XAML namespace (x:) for x:Name.", nameof(text));
            item.Service.Change("Set Name", () =>
                item.Service.Apply([new SourceEdit(item.Element.NameSpan.End, 0, $" {prefix}:Name=\"{XamlEditor.EscapeAttribute(value, '"')}\"")]));
        }
    }
}
