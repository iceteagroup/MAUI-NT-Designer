// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;
using System.Globalization;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using MauiNT.Designer.Extensibility;
using MauiNT.Designer.Extensibility.Model;
using MauiNT.Designer.Serialization.Xaml;

namespace MauiNT.Designer.Model;

/// <summary>
/// A model item over an object element. It tracks its element by source offset across edits; a new item (from
/// <see cref="ModelService.CreateItem"/>) keeps its properties until it is inserted into the document.
/// </summary>
public sealed class XamlModelItem : ModelItem
{
    private readonly XamlModelService service;
    private readonly Type? newType;
    private readonly bool initializeDefaults;
    private readonly List<KeyValuePair<string, string>> pending = [];
    private Type? type;
    private bool inserted;

    internal XamlModelItem(XamlModelService service, XamlElement element, int loadIndex)
    {
        this.service = service;
        Start = element.Span.Start;
        LoadIndex = loadIndex;
    }

    internal XamlModelItem(XamlModelService service, Type type, bool initializeDefaults)
    {
        this.service = service;
        newType = type;
        this.type = type;
        this.initializeDefaults = initializeDefaults;
        Start = -1;
        LoadIndex = -1;
    }

    /// <summary>
    /// Gets the index of the element in the document the live views were loaded from, or -1 for an item created since.
    /// </summary>
    public int LoadIndex { get; }

    /// <summary>Gets the element's offset in the current text, or -1.</summary>
    public int Start { get; internal set; }

    /// <summary>Gets a value indicating whether the item is in the document.</summary>
    public bool IsAttached => Start >= 0;

    /// <summary>Gets the element in the current document.</summary>
    public XamlElement Element => service.ElementOf(this);

    /// <inheritdoc/>
    public override Type ItemType => type ??= service.ResolveType(Element);

    /// <inheritdoc/>
    public override string? Name
    {
        get
        {
            // The x:Name directive, or the runtime name property of a type that has one (a VisualState's Name); a plain
            // Name property (a control's own) is no name.
            string? runtimeName = MauiTypes.RuntimeNameProperty(ItemType);
            if (!IsAttached)
            {
                return pending.FirstOrDefault(p => p.Key == "x:Name" || (runtimeName is not null && p.Key == runtimeName)).Value;
            }

            XamlElement e = Element;
            string? name = XamlNamespaces.Directive(e, "Name") ?? (runtimeName is null ? null : e.Attribute(runtimeName)?.Value);
            return string.IsNullOrEmpty(name) ? null : name;
        }
    }

    /// <inheritdoc/>
    public override ModelItem? Parent
    {
        get
        {
            if (!IsAttached)
            {
                return null;
            }

            if (Inherited is not null && service.InheritedParentOf(this) is { } inheritedParent)
            {
                return inheritedParent;
            }

            XamlElement? p = Element.Parent;
            while (p is not null && p.IsPropertyElement)
            {
                p = p.Parent;
            }

            return p is null ? null : service.ItemFor(p);
        }
    }

    /// <summary>Gets the element of the base class that this one stands for (visual inheritance), or null.</summary>
    public InheritedElement? Inherited => IsAttached && service.Document.Inherited.Count > 0 ? service.Document.InheritedBy(Element) : null;

    /// <summary>
    /// Gets the type of the element this one is in. The parent of an inherited element may have no name, and so no
    /// element in the document: <see cref="Parent"/> is then the nearest one that has.
    /// </summary>
    internal Type? ParentType =>
        Inherited is not null && View?.PlatformObject is Element { Parent: { } parent }
            ? parent.GetType()
            : Parent?.ItemType;

    /// <inheritdoc/>
    public override ModelItem Root => service.Root;

    /// <inheritdoc/>
    public override ModelPropertyCollection Properties => new PropertyCollection(this);

    /// <inheritdoc/>
    public override ModelItemCollection Content => new ContentCollection(this);

    /// <inheritdoc/>
    public override ViewItem? View => IsAttached && LoadIndex >= 0 ? service.ViewOf(this) : null;

    /// <inheritdoc/>
    public override EditingContext Context => service.Context;

    /// <inheritdoc/>
    public override bool IsValid => IsAttached || (newType is not null && !inserted);

    internal XamlModelService Service => service;

    /// <inheritdoc/>
    public override ModelEditingScope BeginEdit(string description) => service.BeginEdit(description);

    internal void Detach() => Start = -1;

    /// <summary>Raises <see cref="ModelItem.PropertyChanged"/> (the model tells it once a scope completed).</summary>
    internal void NotifyPropertyChanged(string propertyName, Func<Type, Exception, bool>? failed) => OnPropertyChanged(propertyName, failed);

    /// <summary>
    /// The identifier of a member as written on the element (an attribute's name, <c>Grid.Row</c>), as
    /// <see cref="Properties"/> enumerates them: an attached property's owner is resolved through the schema.
    /// </summary>
    internal static PropertyIdentifier IdentifierOf(XamlModelItem item, string name)
    {
        int dot = name.IndexOf('.', StringComparison.Ordinal);
        int colon = name.IndexOf(':', StringComparison.Ordinal);
        if (dot < 0)
        {
            return PropertyIdentifier.Of(name);
        }

        string ownerName = name[(colon + 1)..dot];
        Type? owner = item.IsAttached ? item.service.ResolveOwner(item.Element, name[..Math.Max(colon, 0)], ownerName) : null;
        return owner is null ? PropertyIdentifier.Of(name) : PropertyIdentifier.Attached(owner, name[(dot + 1)..]);
    }

    /// <inheritdoc/>
    public override void ChangeType(Type itemType)
    {
        ArgumentNullException.ThrowIfNull(itemType);
        EnsureValid();
        if (!IsAttached)
        {
            throw new InvalidOperationException("Insert the item into the document before changing its type.");
        }

        if (itemType == ItemType)
        {
            return;
        }

        if (Inherited is not null)
        {
            throw new InvalidOperationException($"The type of the inherited element '{Name}' cannot be changed.");
        }

        Type oldType = ItemType;
        service.Change($"Change {oldType.Name} to {itemType.Name}", () =>
        {
            // The prefix first: declaring a namespace on the root moves every offset after it.
            string prefix = service.PrefixFor(itemType);
            XamlElement e = Element;
            string oldOwner = e.LocalName;
            var edits = new List<SourceEdit>();
            foreach (XamlAttribute attribute in e.Attributes)
            {
                // Prefixed (x:Name, d:, mc:, xmlns) and attached (Grid.Row) attributes belong to no type: kept.
                if (!attribute.Name.Contains(':', StringComparison.Ordinal) && !attribute.Name.Contains('.', StringComparison.Ordinal)
                    && attribute.Name != "xmlns" && attribute.Name != XamlModelService.Marker && !XamlModelService.HasMember(itemType, attribute.Name))
                {
                    edits.AddRange(XamlEditor.RemoveAttribute(service.Document, e, attribute.Name));
                }
            }

            // Property elements: the element's own (<Old.X>) are renamed to the new type when it has X, with the new type's
            // prefix; those qualified by a base class of the old type (<Layout.Padding>) stay when the new type has that
            // base class and the member; the others of the old type's hierarchy go. Attached
            // property elements (<Grid.Row>) and unknown owners are kept.
            bool removedElement = false;
            string qualifier = prefix.Length == 0 ? string.Empty : prefix + ":";
            foreach (XamlElement child in e.Elements.Where(c => c.IsPropertyElement))
            {
                int dot = child.LocalName.LastIndexOf('.');
                string ownerName = child.LocalName[..dot];
                string member = child.LocalName[(dot + 1)..];
                Type? owner = ownerName == oldOwner ? oldType : service.ResolveTypeName(child.NamespaceUri ?? XamlModelService.MauiNamespace, ownerName);
                if (owner is null || !owner.IsAssignableFrom(oldType))
                {
                    continue;
                }

                bool fits = owner.IsAssignableFrom(itemType) || ownerName == oldOwner;
                if (fits && XamlModelService.HasMember(itemType, member))
                {
                    if (ownerName == oldOwner)
                    {
                        edits.AddRange(XamlEditor.RenameElement(service.Document, child, $"{qualifier}{itemType.Name}.{member}"));
                    }

                    // Its own triggers and style name the old type as their TargetType: the new one now.
                    if (member is "Triggers" or "Style")
                    {
                        // And a style's own triggers (<Style.Triggers><Trigger TargetType="Old">).
                        IEnumerable<XamlElement> styleTriggers = child.Elements.Where(c => !c.IsPropertyElement)
                            .SelectMany(c => c.Elements.Where(p => p.IsPropertyElement && p.LocalName.EndsWith(".Triggers", StringComparison.Ordinal)))
                            .SelectMany(p => p.Elements);
                        foreach (XamlElement target in child.Elements.Concat(styleTriggers).Where(c => !c.IsPropertyElement && NamesType(c.Attribute("TargetType")?.Value, c, oldType)))
                        {
                            edits.AddRange(XamlEditor.SetAttribute(service.Document, target, "TargetType", qualifier + itemType.Name));
                        }
                    }
                }
                else
                {
                    edits.AddRange(XamlEditor.RemoveElement(service.Document, child));
                    removedElement = true;
                }
            }

            edits.AddRange(XamlEditor.RenameElement(service.Document, e, prefix.Length == 0 ? itemType.Name : $"{prefix}:{itemType.Name}"));
            service.Apply(edits);
            type = null;

            // Left with nothing but whitespace after its property elements went: an empty element, as before the
            // designer expanded it.
            e = Element;
            if (removedElement && e.EndTag is { } end && e.Children.All(c => c is XamlText t && string.IsNullOrWhiteSpace(t.Value)))
            {
                int close = e.StartTag.Start + e.StartTag.Length - 1;
                service.Apply([new SourceEdit(close, end.Start + end.Length - close, "/>")]);
            }
        });
    }

    // Whether TargetType text (Label, local:Badge) names a type where it is written; not a markup extension.
    private bool NamesType(string? text, XamlElement where, Type type)
    {
        if (text is null || text.TrimStart().StartsWith('{'))
        {
            return false;
        }

        int colon = text.IndexOf(':', StringComparison.Ordinal);
        return service.ResolveOwner(where, colon < 0 ? string.Empty : text[..colon].Trim(), text[(colon + 1)..].Trim()) == type;
    }

    /// <summary>
    /// The attribute name a property is written under: the one the element has for it (under any prefix in scope that
    /// stands for the owner's namespace), else a new one, whose owner's namespace is declared on the root when missing.
    /// Only for writes; reads use <see cref="ExistingAttributeName"/>.
    /// </summary>
    internal string AttributeName(PropertyIdentifier id)
    {
        if (id.DeclaringType is null)
        {
            return id.Name;
        }

        if (ExistingAttributeName(id) is { } existing)
        {
            return existing;
        }

        string prefix = service.PrefixFor(id.DeclaringType);
        return prefix.Length == 0 ? $"{id.DeclaringType.Name}.{id.Name}" : $"{prefix}:{id.DeclaringType.Name}.{id.Name}";
    }

    /// <summary>
    /// The name of the attribute the element (or a new item's pending values) has for a property, or null; it changes
    /// nothing. An attached property's attribute may have any prefix that stands for its owner's namespace where it is
    /// written, except the design-time namespace (<c>d:</c>).
    /// </summary>
    internal string? ExistingAttributeName(PropertyIdentifier id)
    {
        if (id.DeclaringType is not { } owner)
        {
            return id.Name;
        }

        string local = $"{owner.Name}.{id.Name}";
        IEnumerable<string> names = IsAttached ? Element.Attributes.Select(a => a.Name) : pending.Select(p => p.Key);
        foreach (string name in names)
        {
            int colon = name.IndexOf(':', StringComparison.Ordinal);
            if (name[(colon + 1)..] != local || name.StartsWith("xmlns", StringComparison.Ordinal))
            {
                continue;
            }

            string? ns = IsAttached ? XamlNamespaces.Resolve(Element, colon < 0 ? string.Empty : name[..colon]) : null;
            // Not the design-time namespace's: d:Grid.Row is the designer's value, not the property's.
            if (!IsAttached || (ns is not null && !XamlDesignTime.IsDesignNamespace(ns) && service.ResolveTypeName(ns, owner.Name) == owner))
            {
                return name;
            }
        }

        return null;
    }

    internal string? GetAttribute(string name)
    {
        EnsureValid();
        return IsAttached ? Element.Attribute(name)?.Value : pending.FirstOrDefault(p => p.Key == name).Value;
    }

    private void EnsureValid()
    {
        if (!IsValid)
        {
            throw new InvalidOperationException($"The model item {ItemType.Name} is no longer in the document.");
        }
    }

    internal bool HasPropertyElement(PropertyIdentifier id)
    {
        if (!IsAttached)
        {
            return false;
        }

        XamlElement e = Element;
        return e.Elements.Any(c => service.IsPropertyElementOf(c, e, ItemType, id));
    }

    /// <summary>The markup of a property set with a property element (its one object element, dedented), or null.</summary>
    internal string? PropertyElementMarkup(PropertyIdentifier id)
    {
        if (PropertyElementOf(id)?.Elements.ToArray() is not [{ } value])
        {
            return null;
        }

        string text = service.Document.Text.Substring(value.Span.Start, value.Span.Length).Replace("\r\n", "\n", StringComparison.Ordinal);
        int lineStart = service.Document.Text.LastIndexOf('\n', Math.Max(0, value.Span.Start - 1)) + 1;
        string indent = service.Document.Text[lineStart..value.Span.Start];
        return string.Join('\n', text.Split('\n').Select((l, i) => i > 0 && l.StartsWith(indent, StringComparison.Ordinal) ? l[indent.Length..] : l));
    }

    /// <summary>The one object element of a property set with a property element (Phase 16n's sub-rows), or null.</summary>
    internal XamlElement? PropertyElementObject(PropertyIdentifier id) =>
        PropertyElementOf(id)?.Elements.ToArray() is [{ IsPropertyElement: false } value] ? value : null;

    /// <summary>
    /// Sets a property to an object written as a property element (a gradient brush), replacing an attribute or an
    /// earlier property element; null removes it. The markup's nested lines are indented one level per depth with
    /// the document's indentation.
    /// </summary>
    internal void SetPropertyElement(PropertyIdentifier id, string? markup)
    {
        EnsureValid();
        service.Change($"Set {id.Name}", () =>
        {
            if (ExistingAttributeName(id) is { } attribute && Element.Attribute(attribute) is not null)
            {
                service.Apply(XamlEditor.RemoveAttribute(service.Document, Element, attribute));
            }

            if (PropertyElementOf(id) is { } existing)
            {
                service.Apply(XamlEditor.RemoveElement(service.Document, existing));
                if (markup is null)
                {
                    // Left with nothing but whitespace: back to an empty element, as it was before the designer
                    // expanded it for the property element.
                    XamlElement e = Element;
                    if (e.EndTag is { } end && e.Children.All(c => c is XamlText t && string.IsNullOrWhiteSpace(t.Value)))
                    {
                        int close = e.StartTag.Start + e.StartTag.Length - 1;
                        service.Apply([new SourceEdit(close, end.Start + end.Length - close, "/>")]);
                    }
                }
            }

            if (markup is null)
            {
                return;
            }

            string unit = XamlEditor.IndentUnit(service.Document);
            string prefix = Element.Prefix.Length == 0 ? string.Empty : Element.Prefix + ":";
            string name = prefix + PropertyElementName(id);
            // Nested lines come indented with a tab or four spaces per level; the document's own unit replaces them.
            IEnumerable<string> lines = markup.Replace("\r\n", "\n", StringComparison.Ordinal).Trim().Split('\n')
                .Select(l => unit + string.Concat(Enumerable.Repeat(unit, Depth(l))) + l.Trim());
            service.Apply(XamlEditor.InsertElement(service.Document, Element, 0, $"<{name}>\n{string.Join('\n', lines)}\n</{name}>"));
        });
    }

    private static int Depth(string line)
    {
        int depth = 0;
        int spaces = 0;
        foreach (char c in line)
        {
            if (c == '\t')
            {
                depth++;
            }
            else if (c == ' ' && ++spaces == 4)
            {
                depth++;
                spaces = 0;
            }
            else if (c != ' ')
            {
                break;
            }
        }

        return depth;
    }

    private string PropertyElementName(PropertyIdentifier id) => id.DeclaringType is null ? $"{Element.LocalName}.{id.Name}" : $"{id.DeclaringType.Name}.{id.Name}";

    private XamlElement? PropertyElementOf(PropertyIdentifier id)
    {
        if (!IsAttached)
        {
            return null;
        }

        XamlElement e = Element;
        return e.Elements.FirstOrDefault(c => service.IsPropertyElementOf(c, e, ItemType, id));
    }

    /// <summary>Sets an attribute by its qualified name (for example <c>d:DesignWidth</c>).</summary>
    /// <param name="name">The qualified attribute name.</param>
    /// <param name="value">The value, or null to remove it.</param>
    public void SetAttributeText(string name, string? value) => SetAttribute(name, value);

    internal void SetAttribute(string name, string? value)
    {
        EnsureValid();
        if (!IsAttached)
        {
            pending.RemoveAll(p => p.Key == name);
            if (value is not null)
            {
                pending.Add(new(name, value));
            }

            return;
        }

        service.Change($"Set {name}", () =>
        {
            XamlElement e = Element;
            service.Apply(value is null ? XamlEditor.RemoveAttribute(service.Document, e, name) : XamlEditor.SetAttribute(service.Document, e, name, value));
        });
    }

    /// <summary>The markup of a new item: <c>&lt;Type a="v"/&gt;</c> with its pending properties.</summary>
    internal string Markup(string mark)
    {
        string prefix = service.PrefixFor(newType!);
        string tag = prefix.Length == 0 ? newType!.Name : $"{prefix}:{newType!.Name}";
        IEnumerable<string> attributes = pending.Append(new(XamlModelService.Marker, mark))
            .Select(p => $" {p.Key}=\"{XamlEditor.EscapeAttribute(p.Value, '"')}\"");
        return $"<{tag}{string.Concat(attributes)}/>";
    }

    /// <summary>Called after a new item was inserted and re-attached.</summary>
    internal void OnInserted()
    {
        inserted = true;
        pending.Clear();
        if (initializeDefaults)
        {
            service.RunInitializer(this);
        }
    }

    /// <summary>Formats a value as XAML attribute text (MAUI's spelling of thicknesses, rectangles, points and colors).</summary>
    internal static string? ToXaml(object? value) => value switch
    {
        null => null,
        string s => s,
        bool b => b ? "True" : "False",
        double d => Number(d),
        float f => f.ToString(CultureInfo.InvariantCulture),
        int or long or short or byte or decimal => Convert.ToString(value, CultureInfo.InvariantCulture),
        Enum e => e.ToString(),
        Thickness t => t.Left == t.Right && t.Top == t.Bottom
            ? (t.Left == t.Top ? Number(t.Left) : $"{Number(t.Left)},{Number(t.Top)}")
            : $"{Number(t.Left)},{Number(t.Top)},{Number(t.Right)},{Number(t.Bottom)}",
        Rect r => $"{Number(r.X)},{Number(r.Y)},{Number(r.Width)},{Number(r.Height)}",
        Point p => $"{Number(p.X)},{Number(p.Y)}",
        Size z => $"{Number(z.Width)},{Number(z.Height)}",
        Color c => c.ToArgbHex(includeAlpha: true),
        _ => TypeDescriptor.GetConverter(value).ConvertToInvariantString(value) ?? value.ToString(),
    };

    private static string Number(double value) => value.ToString(CultureInfo.InvariantCulture);

    /// <summary>The bindable property <c>NameProperty</c> a type (or a base type) declares, or null.</summary>
    internal static BindableProperty? BindablePropertyOf(Type type, string name) =>
        type.GetField(name + "Property", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.FlattenHierarchy)?.GetValue(null) as BindableProperty;

    private sealed class Property(XamlModelItem item, PropertyIdentifier id) : ModelProperty
    {
        public override PropertyIdentifier Identifier => id;

        public override ModelItem Parent => item;

        public override bool IsSet => SourceText is not null || item.HasPropertyElement(id) || HasTextContent;

        // The content property written as the element's text (<Label>Hello</Label>).
        private bool HasTextContent =>
            id.DeclaringType is null && item.IsAttached
            && item.ItemType.GetCustomAttributes(typeof(ContentPropertyAttribute), inherit: true).OfType<ContentPropertyAttribute>().FirstOrDefault()?.Name == id.Name
            && XamlEditor.HasTextContent(item.service.Document, item.Element);

        public override string? SourceText => item.ExistingAttributeName(id) is { } name ? item.GetAttribute(name) : null;

        public override object? ComputedValue
        {
            get
            {
                if (item.View?.PlatformObject is not { } live)
                {
                    return null;
                }

                if (live is BindableObject bindable && BindablePropertyOf(id.DeclaringType ?? live.GetType(), id.Name) is { } property)
                {
                    return bindable.GetValue(property);
                }

                return id.DeclaringType is null ? live.GetType().GetProperty(id.Name, System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance)?.GetValue(live) : null;
            }
        }

        public override object? Value
        {
            get
            {
                if (item.PropertyElementObject(id) is { } element)
                {
                    // The one item of a collection property (<Grid.RowDefinitions> with one RowDefinition) is not its
                    // value, any more than its items are when it has several.
                    XamlModelItem child = item.service.ItemFor(element);
                    return PropertyType is { } collection && collection != typeof(string) && typeof(System.Collections.IEnumerable).IsAssignableFrom(collection)
                        && !collection.IsAssignableFrom(child.ItemType) ? null : child;
                }

                // An attribute, or the content property written as the element's text.
                string? source = SourceText ?? (HasTextContent ? XamlEditor.TextContentOf(item.service.Document, item.Element) : null);
                if (source is not { } text || text.StartsWith('{') || PropertyType is not { } type || type == typeof(string) || type == typeof(object))
                {
                    return source;
                }

                Type target = Nullable.GetUnderlyingType(type) ?? type;
                try
                {
                    if (target.IsEnum)
                    {
                        return Enum.Parse(target, text.Replace(' ', ','), ignoreCase: true);
                    }

                    TypeConverter converter = ConverterOf() ?? TypeDescriptor.GetConverter(target);
                    return converter.CanConvertFrom(typeof(string)) ? converter.ConvertFromInvariantString(text) : text;
                }
                catch (Exception e) when (e is FormatException or NotSupportedException or ArgumentException or InvalidOperationException or OverflowException or InvalidCastException)
                {
                    return text;
                }
            }
        }

        public override void SetValue(object? value)
        {
            if (value is ModelItem element)
            {
                SetItem(element);
                return;
            }

            if (value is Type type)
            {
                // A type (a TargetType) as XAML names it, its namespace declared in the same step.
                item.service.Change($"Set {id.Name}", () => SetValue(item.service.TypeName(type)));
                return;
            }

            string? text;
            try
            {
                text = ToXaml(value);
            }
            catch (NotSupportedException e)
            {
                // Its converter has no text form (a Brush, a stream image source).
                throw new ArgumentException($"A {value!.GetType().Name} has no text form for {id}: set a ModelItem (ModelFactory.CreateItem) instead.", nameof(value), e);
            }

            if (value is not null and not string && text == value.GetType().ToString())
            {
                // Its converter knows no text form, only the type's name: as text it would be wrong XAML.
                throw new ArgumentException($"A {value.GetType().Name} has no text form for {id}: set a ModelItem (ModelFactory.CreateItem) instead.", nameof(value));
            }

            if (HasTextContent)
            {
                // The content property written as text: an attribute (or a reset) replaces the text, never sets it twice.
                item.service.Change($"Set {id.Name}", () =>
                {
                    item.service.Apply(XamlEditor.RemoveTextContent(item.service.Document, item.Element));
                    if (text is not null)
                    {
                        item.SetAttribute(item.AttributeName(id), text);
                    }
                });
                return;
            }

            if (item.HasPropertyElement(id))
            {
                if (value is null)
                {
                    // Reset: the property element goes.
                    item.SetPropertyElement(id, null);
                    return;
                }

                // A value in place of a property element: the element goes, the attribute is written.
                item.service.Change($"Set {id.Name}", () =>
                {
                    item.SetPropertyElement(id, null);
                    item.SetAttribute(item.AttributeName(id), text);
                });
                return;
            }

            if (text is null)
            {
                // A reset removes the attribute the element has; it declares nothing.
                if (item.ExistingAttributeName(id) is { } existing)
                {
                    item.SetAttribute(existing, null);
                }

                return;
            }

            item.SetAttribute(item.AttributeName(id), text);
        }

        // A new item as the property's value: written as a property element holding it, in place of an attribute or an
        // earlier property element.
        private void SetItem(ModelItem value)
        {
            if (value is not XamlModelItem v || v.service != item.service || v.IsAttached || !v.IsValid)
            {
                throw new ArgumentException("Only a new item of this document (ModelFactory.CreateItem) can be set as a value.", nameof(value));
            }

            if (!item.IsAttached)
            {
                throw new InvalidOperationException("Insert the item into the document before setting an item as a property value.");
            }

            item.service.Change($"Set {id.Name}", () =>
            {
                item.SetPropertyElement(id, null);
                new PropertyElementCollection(item, id).Insert(0, value);
            });
        }

        // The converter the property names (a MAUI property's [TypeConverter]), or null.
        private TypeConverter? ConverterOf()
        {
            System.Reflection.ICustomAttributeProvider? member = id.DeclaringType is { } owner
                ? owner.GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static).FirstOrDefault(m => m.Name == "Get" + id.Name && m.GetParameters().Length == 1)
                : item.ItemType.GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance).FirstOrDefault(p => p.Name == id.Name && p.GetIndexParameters().Length == 0);
            TypeConverterAttribute? attribute = member?.GetCustomAttributes(typeof(TypeConverterAttribute), inherit: true).OfType<TypeConverterAttribute>().FirstOrDefault();
            return attribute is null || Type.GetType(attribute.ConverterTypeName) is not { } type ? null : Activator.CreateInstance(type) as TypeConverter;
        }

        public override void ClearValue() => SetValue(null);

        public override ModelItemCollection Collection => new PropertyElementCollection(item, id);
    }

    /// <summary>The children of a property element such as &lt;Grid.RowDefinitions&gt;, created on first insert.</summary>
    private sealed class PropertyElementCollection(XamlModelItem owner, PropertyIdentifier id) : ModelItemCollection
    {
        private string LocalName => $"{(id.DeclaringType is null ? owner.Element.LocalName : id.DeclaringType.Name)}.{id.Name}";

        private XamlElement? PropertyElement => owner.IsAttached && owner.Element is var element
            ? element.Elements.FirstOrDefault(e => owner.service.IsPropertyElementOf(e, element, owner.ItemType, id))
            : null;

        private XamlElement[] Children => PropertyElement is { } p ? [.. p.Elements.Where(e => !e.IsPropertyElement)] : [];

        public override int Count => Children.Length;

        public override ModelItem this[int index] => owner.service.ItemFor(Children[index]);

        public override void Insert(int index, ModelItem child)
        {
            XamlModelService s = owner.service;
            s.Change($"Add to {id.Name}", () =>
            {
                if (PropertyElement is null)
                {
                    if (!owner.IsAttached)
                    {
                        throw new InvalidOperationException("Insert the element into the document before adding to its collections.");
                    }

                    string prefix = owner.Element.Prefix.Length == 0 ? string.Empty : owner.Element.Prefix + ":";
                    string name = prefix + LocalName;
                    s.Apply(XamlEditor.InsertElement(s.Document, owner.Element, 0, $"<{name}>\n</{name}>"));
                }

                var holder = s.ItemFor(PropertyElement!);
                holder.Content.Insert(index, child);
            });
        }

        public override bool Remove(ModelItem child)
        {
            if (PropertyElement is not { } p)
            {
                return false;
            }

            bool removed = false;
            owner.service.Change($"Remove from {id.Name}", () =>
            {
                removed = Holder(p).Content.Remove(child);
                if (removed && PropertyElement is { } left && !left.Elements.Any())
                {
                    // Created with the first item, removed with the last.
                    owner.service.Apply(XamlEditor.RemoveElement(owner.service.Document, left));
                }
            });
            return removed;
        }

        public override int IndexOf(ModelItem child) =>
            child is XamlModelItem c && c.IsAttached ? Array.FindIndex(Children, e => e.Span.Start == c.Start) : -1;

        public override IEnumerator<ModelItem> GetEnumerator() => Children.Select(owner.service.ItemFor).Cast<ModelItem>().GetEnumerator();

        private XamlModelItem Holder(XamlElement element) => owner.service.ItemFor(element);
    }

    private sealed class PropertyCollection(XamlModelItem item) : ModelPropertyCollection
    {
        public override ModelProperty Find(PropertyIdentifier identifier) => new Property(item, identifier);

        public override IEnumerator<ModelProperty> GetEnumerator()
        {
            IEnumerable<string> names = item.IsAttached
                ? item.Element.Attributes.Select(a => a.Name).Where(n => !n.StartsWith("xmlns", StringComparison.Ordinal) && n != XamlModelService.Marker)
                : item.pending.Select(p => p.Key);
            foreach (string name in names.ToArray())
            {
                int dot = name.IndexOf('.', StringComparison.Ordinal);
                int colon = name.IndexOf(':', StringComparison.Ordinal);
                if (dot < 0)
                {
                    yield return new Property(item, PropertyIdentifier.Of(colon < 0 ? name : name));
                    continue;
                }

                // Attached: resolve the owner type through the schema when possible.
                string ownerName = name[(colon + 1)..dot];
                Type? owner = item.IsAttached ? item.service.ResolveOwner(item.Element, name[..Math.Max(colon, 0)], ownerName) : null;
                yield return new Property(item, owner is null ? PropertyIdentifier.Of(name) : PropertyIdentifier.Attached(owner, name[(dot + 1)..]));
            }
        }
    }

    private sealed class ContentCollection(XamlModelItem item) : ModelItemCollection
    {
        private XamlElement[] Children => item.IsAttached ? [.. item.Element.Elements.Where(e => !e.IsPropertyElement)] : [];

        public override int Count => Children.Length;

        public override ModelItem this[int index] => item.service.ItemFor(Children[index]);

        public override void Insert(int index, ModelItem child)
        {
            ArgumentNullException.ThrowIfNull(child);
            if (child is not XamlModelItem c || c.service != item.service)
            {
                throw new ArgumentException("The item belongs to another document.", nameof(child));
            }

            if (!item.IsAttached)
            {
                throw new InvalidOperationException("Insert the parent into the document before adding children to it.");
            }

            XamlModelService s = item.service;
            string mark = $"i{Guid.NewGuid():N}";
            s.Change($"Add {c.ItemType.Name}", () =>
            {
                if (XamlEditor.HasTextContent(s.Document, item.Element))
                {
                    // A parent that shows text (its content property written as text) has the text replaced, which the
                    // designer asks the user about first.
                    if (c.IsAttached || !s.ReplaceTextContent)
                    {
                        // Only a new element the user confirmed replaces text; a move or a paste never deletes it.
                        throw new InvalidOperationException($"{item.Element.Name} has text content; elements cannot be added to it.");
                    }

                    s.Apply(XamlEditor.RemoveTextContent(s.Document, item.Element));
                }

                if (c.IsAttached)
                {
                    // A move removes the element and writes it again: the items inside follow it.
                    (XamlModelItem Item, int Ordinal)[] inside = s.TrackedWithin(c.Element);
                    s.Apply(XamlEditor.SetAttribute(s.Document, c.Element, XamlModelService.Marker, mark));
                    s.Apply(XamlEditor.MoveElement(s.Document, c.Element, item.Element, index));
                    s.Reattach(c, mark);
                    s.ReattachWithin(c.Element, inside);
                }
                else if (c.IsValid)
                {
                    // The markup first: it may declare a namespace on the root, which moves every offset after it.
                    string markup = c.Markup(mark);
                    s.Apply(XamlEditor.InsertElement(s.Document, item.Element, index, markup));
                    s.Reattach(c, mark);
                    c.OnInserted();
                }
                else
                {
                    throw new InvalidOperationException($"The model item {c} is no longer valid.");
                }
            });
        }

        public override bool Remove(ModelItem child)
        {
            if (child is not XamlModelItem c || !c.IsAttached || c.Element.Parent?.Span.Start != item.Start)
            {
                return false;
            }

            item.service.Change($"Delete {c.ItemType.Name}", () => item.service.Apply(XamlEditor.RemoveElement(item.service.Document, c.Element)));
            return true;
        }

        public override int IndexOf(ModelItem child) =>
            child is XamlModelItem c && c.IsAttached ? Array.FindIndex(Children, e => e.Span.Start == c.Start) : -1;

        public override IEnumerator<ModelItem> GetEnumerator() => Children.Select(item.service.ItemFor).Cast<ModelItem>().GetEnumerator();
    }
}
