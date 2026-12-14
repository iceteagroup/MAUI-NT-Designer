// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Text;
using MauiNT.Designer.Serialization.Xaml;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;

namespace MauiNT.Designer.Model;

/// <summary>A member of a data type, as the data panel and the binding editor list it.</summary>
/// <param name="Name">The property name.</param>
/// <param name="TypeName">The type as C# writes it (<c>string</c>, <c>List&lt;Order&gt;</c>).</param>
/// <param name="Kind"><c>scalar</c> (bound to one control), <c>object</c> (has members) or <c>collection</c>.</param>
/// <param name="ItemTypeName">The item type of a collection, if known.</param>
/// <param name="IsReadOnly">Whether the property has no public setter.</param>
public sealed record BindingMember(string Name, string TypeName, string Kind, string? ItemTypeName, bool IsReadOnly);

/// <summary>The data context (MAUI's <c>BindingContext</c>) an element sees at design time.</summary>
/// <param name="Type">The context's type, or null when it is not known.</param>
/// <param name="Source">
/// <c>designInstance</c> (a <c>d:</c> BindingContext property element: the object the designer creates),
/// <c>dataType</c> (<c>x:DataType</c>: the type compiled bindings are checked against, no object), <c>object</c> (a
/// <c>BindingContext</c> object element), <c>binding</c> (a <c>BindingContext</c> binding into the outer context),
/// <c>resource</c> (<c>BindingContext="{StaticResource key}"</c>), <c>template</c> (an item template's item),
/// <c>unknown</c> (another <c>BindingContext</c> value) or <c>none</c>.
/// </param>
/// <param name="DeclaredOn">The element that sets it, or -1.</param>
/// <param name="Top">The element whose context the binding paths start from (the nearest one that is not a binding), or -1.</param>
/// <param name="Prefix">The path from <paramref name="Top"/>'s context to this one (empty when they are the same).</param>
public sealed record DataContextInfo(Type? Type, string Source, int DeclaredOn, int Top, string Prefix);

/// <summary>A keyed resource in scope of an element: for the binding editor's converter and source lists.</summary>
/// <param name="Key">The <c>x:Key</c>.</param>
/// <param name="TypeName">The resource's type name, as written.</param>
/// <param name="IsConverter">Whether the type implements MAUI's <see cref="IValueConverter"/>.</param>
/// <param name="DeclaredOn">The element whose resources hold it.</param>
public sealed record ResourceEntry(string Key, string TypeName, bool IsConverter, int DeclaredOn);

/// <summary>
/// Data binding at design time, as MAUI has it: the <c>BindingContext</c> an element sees (from a design-time
/// <c>&lt;d:ContentPage.BindingContext&gt;</c> object, <c>x:DataType</c>, a <c>BindingContext</c> object element, a
/// <c>BindingContext</c> binding into the outer context or a resource, or an item template's item), the members of a
/// data type, setting the design-time context with minimal edits, and the markup of controls bound to a member.
/// </summary>
/// <remarks>
/// MAUI has no <c>d:DesignInstance</c>: its design namespace maps to MAUI's own types, and MAUI's loader applies a
/// <c>d:</c> property in place of the real one in design mode only (the compiler and the app skip it, <c>mc:Ignorable</c>).
/// So the design-time context is written as a <c>d:</c> property element holding the object the designer creates:
/// <c>&lt;d:ContentPage.BindingContext&gt;&lt;local:OrderViewModel/&gt;&lt;/d:ContentPage.BindingContext&gt;</c>.
/// <c>x:DataType</c> is read too (it types compiled bindings), but never written: it changes how the app's bindings compile.
/// </remarks>
public static class DataBindings
{
    /// <summary>The design-time namespace (<c>d:</c>) the designer writes.</summary>
    public const string DesignNamespace = XamlDesignTime.DesignNamespace;

    /// <summary>The data context an element sees.</summary>
    /// <param name="item">The element.</param>
    /// <returns>The context.</returns>
    public static DataContextInfo ContextOf(XamlModelItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return ContextOf(item.Service, item.Element);
    }

    /// <summary>
    /// The item type of an items view's <c>ItemsSource</c> (or a layout's <c>BindableLayout.ItemsSource</c>) binding,
    /// from the data context it sees, or null when it is not known.
    /// </summary>
    /// <param name="owner">The items view or layout.</param>
    /// <returns>The item type.</returns>
    public static Type? ItemsSourceItemType(XamlModelItem owner)
    {
        ArgumentNullException.ThrowIfNull(owner);
        return ItemsSourceItemType(owner.Service, owner.Element);
    }

    /// <summary>
    /// The keyed resources in scope of an element: its own and its ancestors' <c>Resources</c> (nearest first; a key
    /// hidden by a nearer one is left out), and a <c>ResourceDictionary</c> document's own.
    /// </summary>
    /// <param name="item">The element.</param>
    /// <param name="assignableTo">When set, only resources whose type fits a property of this type.</param>
    /// <returns>The resources.</returns>
    public static ResourceEntry[] Resources(XamlModelItem item, Type? assignableTo = null)
    {
        ArgumentNullException.ThrowIfNull(item);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var result = new List<ResourceEntry>();
        for (XamlElement? e = item.Element; e is not null; e = ObjectParent(e))
        {
            foreach ((string key, XamlElement value) in KeyedResources(e))
            {
                if (!seen.Add(key))
                {
                    continue;
                }

                Type type = item.Service.ResolveType(value);
                if (assignableTo is not null && !Fits(type, assignableTo))
                {
                    continue;
                }

                result.Add(new ResourceEntry(key, value.LocalName, typeof(IValueConverter).IsAssignableFrom(type), e.Index));
            }
        }

        return [.. result];
    }

    /// <summary>
    /// Whether a resource of a type can be the value of a property of another: assignable, or a colour for a brush
    /// (MAUI converts a <see cref="Color"/> to a <see cref="SolidColorBrush"/>).
    /// </summary>
    /// <param name="resource">The resource's type.</param>
    /// <param name="property">The property's type.</param>
    /// <returns>True when it fits.</returns>
    public static bool Fits(Type resource, Type property)
    {
        ArgumentNullException.ThrowIfNull(resource);
        ArgumentNullException.ThrowIfNull(property);
        Type target = Nullable.GetUnderlyingType(property) ?? property;
        return target.IsAssignableFrom(resource) || (typeof(Color).IsAssignableFrom(resource) && target.IsAssignableFrom(typeof(SolidColorBrush)));
    }

    /// <summary>The members of a data type: properties of plain types in declaration order, of bindable objects by name.</summary>
    /// <param name="type">The type.</param>
    /// <returns>The members.</returns>
    public static BindingMember[] Members(Type type)
    {
        ArgumentNullException.ThrowIfNull(type);
        IEnumerable<PropertyInfo> properties = type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.GetIndexParameters().Length == 0 && p.GetMethod is { IsPublic: true });
        properties = typeof(BindableObject).IsAssignableFrom(type)
            ? properties.OrderBy(p => p.Name, StringComparer.Ordinal)
            : properties.OrderBy(p => Depth(p.DeclaringType!)).ThenBy(p => p.MetadataToken);
        return [.. properties
            .GroupBy(p => p.Name, StringComparer.Ordinal)
            .Select(g => g.First())
            .Select(p =>
            {
                string kind = KindOf(p.PropertyType, out Type? itemType);
                return new BindingMember(p.Name, Friendly(p.PropertyType), kind, itemType is null ? null : Friendly(itemType), p.SetMethod is not { IsPublic: true });
            })];
    }

    /// <summary>The type at a property path (<c>Customer.Orders[0].Total</c>), or null when a step is not found.</summary>
    /// <param name="root">The type the path starts from.</param>
    /// <param name="path">The path; empty (or <c>.</c>) is the root.</param>
    /// <returns>The type.</returns>
    public static Type? TypeAt(Type root, string path)
    {
        ArgumentNullException.ThrowIfNull(root);
        Type? type = root;
        foreach (string raw in (path ?? string.Empty).Split('.', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            string step = raw;
            int indexers = 0;
            while (step.EndsWith(']') && step.LastIndexOf('[') is int open && open >= 0)
            {
                step = step[..open];
                indexers++;
            }

            if (step.Length > 0)
            {
                PropertyInfo? p = type!.GetProperty(step, BindingFlags.Public | BindingFlags.Instance);
                type = p?.PropertyType;
            }

            for (int i = 0; i < indexers && type is not null; i++)
            {
                _ = KindOf(type, out Type? item);
                type = item;
            }

            if (type is null)
            {
                return null;
            }
        }

        return type;
    }

    /// <summary>
    /// Sets (or with a null type removes) the element's design-time data context: a <c>d:</c> property element with an
    /// object of the type, <c>&lt;d:ContentPage.BindingContext&gt;&lt;local:OrderViewModel/&gt;&lt;/d:ContentPage.BindingContext&gt;</c>,
    /// which MAUI's loader applies in place of <c>BindingContext</c> in the designer only. The root gets the <c>d</c> and
    /// <c>mc</c> namespaces and <c>mc:Ignorable="d"</c> when it does not have them, and the type's CLR namespace when it
    /// is not declared; each is one attribute added, nothing else changes.
    /// </summary>
    /// <param name="item">The element.</param>
    /// <param name="type">The data type, or null to remove the design-time context.</param>
    /// <exception cref="ArgumentException">The type cannot be created by the designer (abstract, or no public parameterless constructor).</exception>
    public static void SetDesignContext(XamlModelItem item, Type? type)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (type is not null && (type.IsAbstract || type.IsGenericTypeDefinition || type.GetConstructor(Type.EmptyTypes) is null))
        {
            throw new ArgumentException(
                $"{type.Name} has no public parameterless constructor, so the designer cannot create one as the design-time BindingContext. "
                + $"Give it one, or set x:DataType=\"{type.Name}\" in the XAML to type the bindings without design-time data.",
                nameof(type));
        }

        XamlModelService s = item.Service;
        s.Change(type is null ? "Remove design-time data context" : $"Set design-time data context to {type.Name}", () =>
        {
            RemoveDesignContext(s, item);
            if (type is null)
            {
                return;
            }

            string d = s.EnsureDesignNamespace();
            string prefix = s.PrefixFor(type);
            string reference = prefix.Length == 0 ? type.Name : $"{prefix}:{type.Name}";

            // d: maps to MAUI's own types, so the property element names the nearest MAUI type of the element.
            Type owner = item.ItemType;
            while (owner.BaseType is not null && !MauiTypes.IsMauiType(owner))
            {
                owner = owner.BaseType;
            }

            string name = $"{d}:{(MauiTypes.IsMauiType(owner) ? owner.Name : nameof(BindableObject))}.BindingContext";
            s.Apply(XamlEditor.InsertElement(s.Document, item.Element, 0, $"<{name}>\n{XamlEditor.IndentUnit(s.Document)}<{reference}/>\n</{name}>"));
        });
    }

    // The element's own design-time context (an attribute or a property element in a design namespace), removed; an
    // element left with nothing but whitespace becomes empty again.
    private static void RemoveDesignContext(XamlModelService s, XamlModelItem item)
    {
        if (item.Element.Attributes.FirstOrDefault(a => IsDesignAttribute(item.Element, a, "BindingContext") || IsDesignAttribute(item.Element, a, "DataContext")) is { } attribute)
        {
            s.Apply(XamlEditor.RemoveAttribute(s.Document, item.Element, attribute.Name));
        }

        if (DesignContextElement(item.Element) is not { } existing)
        {
            return;
        }

        s.Apply(XamlEditor.RemoveElement(s.Document, existing));
        XamlElement e = item.Element;
        if (e.EndTag is { } end && e.Children.All(c => c is XamlText t && string.IsNullOrWhiteSpace(t.Value)))
        {
            int close = e.StartTag.Start + e.StartTag.Length - 1;
            s.Apply([new SourceEdit(close, end.Start + end.Length - close, "/>")]);
        }
    }

    /// <summary>
    /// The markup of a control bound to a member of a data type: an <c>Entry</c> (a <c>Label</c> when read-only), a
    /// <c>CheckBox</c> for a Boolean, a <c>DatePicker</c> or <c>TimePicker</c> for a date or time, a <c>Button</c> for a
    /// command, a <c>CollectionView</c> (with an item template showing each scalar member of an object item) for a
    /// collection, and for an object (or the empty path: the context itself) a grid of labels and inputs, one row per
    /// scalar member.
    /// </summary>
    /// <param name="contextType">The type of the data context the path starts from.</param>
    /// <param name="path">The path of the member; empty for the context itself.</param>
    /// <param name="indent">One level of indentation, as the document uses.</param>
    /// <param name="sourceKey">A resource the binding reads from (<c>Source={StaticResource key}</c>), or null for the data context.</param>
    /// <param name="dataType">
    /// The <c>x:DataType</c> attribute for a type (for example <c>x:DataType="local:Item"</c>, or <c>"{x:Null}"</c> for a
    /// type XAML cannot name), or null for none; written on an item template and on a grid whose <c>BindingContext</c>
    /// binds deeper, so that compiled bindings inside resolve against the right type. Null writes none.
    /// </param>
    /// <returns>The markup, the size of the new element and the undo description; null when the path is not found.</returns>
    public static (string Markup, Size Size, string Description)? BoundMarkup(Type contextType, string path, string indent, string? sourceKey = null, Func<Type, string?>? dataType = null)
    {
        ArgumentNullException.ThrowIfNull(contextType);
        ArgumentNullException.ThrowIfNull(indent);
        path = (path ?? string.Empty).Trim();
        Type? type = TypeAt(contextType, path);
        if (type is null)
        {
            return null;
        }

        string name = path.Length == 0 ? contextType.Name : path[(path.LastIndexOf('.') + 1)..];
        PropertyInfo? property = path.Length == 0 ? null : PropertyAt(contextType, path);
        bool readOnly = property is not null && property.SetMethod is not { IsPublic: true };
        string binding = sourceKey is null ? $"{{Binding {path}}}" : $"{{Binding {path}, Source={{StaticResource {sourceKey}}}}}";
        string oneWay = binding.Insert(binding.Length - 1, ", Mode=OneWay");
        string kind = KindOf(type, out Type? itemType);
        Type u = Nullable.GetUnderlyingType(type) ?? type;
        if (path.Length > 0 && typeof(System.Windows.Input.ICommand).IsAssignableFrom(u))
        {
            return ($"<Button Text=\"{Escape(Label(name))}\" Command=\"{Escape(binding)}\"/>", new Size(120, 44), $"Bind {name}");
        }

        if (path.Length > 0 && kind == "scalar")
        {
            return u == typeof(bool)
                ? ($"<CheckBox IsChecked=\"{Escape(readOnly ? oneWay : binding)}\"{(readOnly ? " IsEnabled=\"False\"" : string.Empty)}/>", new Size(40, 40), $"Bind {name}")
                : readOnly
                    ? ($"<Label Text=\"{Escape(binding)}\"/>", new Size(120, 20), $"Bind {name}")
                    : u == typeof(DateTime) || u == typeof(DateOnly)
                        ? ($"<DatePicker Date=\"{Escape(binding)}\"/>", new Size(160, 44), $"Bind {name}")
                        : u == typeof(TimeSpan) || u == typeof(TimeOnly)
                            ? ($"<TimePicker Time=\"{Escape(binding)}\"/>", new Size(160, 44), $"Bind {name}")
                            : ($"<Entry Text=\"{Escape(binding)}\"/>", new Size(160, 44), $"Bind {name}");
        }

        if (kind == "collection")
        {
            BindingMember[] columns = itemType is null || KindOf(itemType, out _) != "object" ? [] : [.. Members(itemType).Where(m => m.Kind == "scalar")];
            if (columns.Length == 0)
            {
                return ($"<CollectionView ItemsSource=\"{Escape(binding)}\"/>", new Size(160, 100), $"Bind {name}");
            }

            // A row per item: a label per scalar member, side by side.
            var list = new StringBuilder();
            list.Append(CultureInfo.InvariantCulture, $"<CollectionView ItemsSource=\"{Escape(binding)}\">\n");
            list.Append(CultureInfo.InvariantCulture, $"{indent}<CollectionView.ItemTemplate>\n");
            list.Append(CultureInfo.InvariantCulture, $"{indent}{indent}<DataTemplate{DataTypeAttribute(itemType!)}>\n");
            list.Append(CultureInfo.InvariantCulture, $"{indent}{indent}{indent}<Grid ColumnDefinitions=\"{string.Join(",", columns.Select(_ => "*"))}\" Padding=\"5\">\n");
            for (int column = 0; column < columns.Length; column++)
            {
                string c = column.ToString(CultureInfo.InvariantCulture);
                list.Append(CultureInfo.InvariantCulture, $"{indent}{indent}{indent}{indent}<Label Grid.Column=\"{c}\" Text=\"{Escape($"{{Binding {columns[column].Name}}}")}\"/>\n");
            }

            list.Append(CultureInfo.InvariantCulture, $"{indent}{indent}{indent}</Grid>\n{indent}{indent}</DataTemplate>\n{indent}</CollectionView.ItemTemplate>\n</CollectionView>");
            return (list.ToString(), new Size(300, 160), $"Bind {name}");
        }

        // Details: a label and an input per scalar member, in a two-column grid.
        BindingMember[] fields = [.. Members(type).Where(m => m.Kind == "scalar")];
        if (fields.Length == 0)
        {
            return ($"<Label Text=\"{Escape(binding)}\"/>", new Size(120, 20), $"Bind {name}");
        }

        var details = new StringBuilder();
        string rows = string.Join(",", fields.Select(_ => "Auto"));
        details.Append(path.Length == 0
            ? $"<Grid ColumnDefinitions=\"Auto,*\" RowDefinitions=\"{rows}\">\n"
            : $"<Grid BindingContext=\"{Escape(binding)}\"{DataTypeAttribute(type)} ColumnDefinitions=\"Auto,*\" RowDefinitions=\"{rows}\">\n");
        for (int row = 0; row < fields.Length; row++)
        {
            BindingMember m = fields[row];
            string r = row.ToString(CultureInfo.InvariantCulture);
            string field = Escape($"{{Binding {m.Name}}}");
            Type? mt = type.GetProperty(m.Name)?.PropertyType;
            Type? mu = mt is null ? null : Nullable.GetUnderlyingType(mt) ?? mt;
            string input = mu == typeof(bool)
                ? m.IsReadOnly
                    ? $"<CheckBox Grid.Row=\"{r}\" Grid.Column=\"1\" IsEnabled=\"False\" IsChecked=\"{Escape($"{{Binding {m.Name}, Mode=OneWay}}")}\"/>"
                    : $"<CheckBox Grid.Row=\"{r}\" Grid.Column=\"1\" IsChecked=\"{field}\"/>"
                : m.IsReadOnly
                    ? $"<Label Grid.Row=\"{r}\" Grid.Column=\"1\" Margin=\"3\" VerticalOptions=\"Center\" Text=\"{field}\"/>"
                    : $"<Entry Grid.Row=\"{r}\" Grid.Column=\"1\" Margin=\"3\" Text=\"{field}\"/>";
            details.Append(CultureInfo.InvariantCulture, $"{indent}<Label Grid.Row=\"{r}\" Grid.Column=\"0\" Margin=\"3\" VerticalOptions=\"Center\" Text=\"{Escape(Label(m.Name))}:\"/>\n");
            details.Append(CultureInfo.InvariantCulture, $"{indent}{input}\n");
        }

        details.Append("</Grid>");
        return (details.ToString(), new Size(280, (fields.Length * 44) + 4), path.Length == 0 ? $"Add details of {name}" : $"Bind {name}");

        string DataTypeAttribute(Type t) => dataType?.Invoke(t) is { } attribute ? " " + attribute : string.Empty;
    }

    /// <summary>
    /// The path to bind from an element, for a member listed for another element (the data panel lists the context
    /// of the selection; the drop target may be inside an element whose <c>BindingContext</c> binds deeper). Returns
    /// the path unchanged when the two contexts do not start from the same element.
    /// </summary>
    /// <param name="listedFor">The context the member was listed for.</param>
    /// <param name="path">The member's path from that context.</param>
    /// <param name="target">The context of the element the binding goes on.</param>
    /// <returns>The path from the target's context.</returns>
    public static string Rebase(DataContextInfo listedFor, string path, DataContextInfo target)
    {
        ArgumentNullException.ThrowIfNull(listedFor);
        ArgumentNullException.ThrowIfNull(target);
        path ??= string.Empty;
        if (listedFor.Top != target.Top)
        {
            return path;
        }

        string full = Join(listedFor.Prefix, path);
        if (target.Prefix.Length == 0)
        {
            return full;
        }

        return full == target.Prefix ? string.Empty
            : full.StartsWith(target.Prefix + ".", StringComparison.Ordinal) ? full[(target.Prefix.Length + 1)..]
            : path;
    }

    /// <summary>
    /// Where a dropped member binds from when the drop target's data context does not start from the context it was
    /// listed for: inside an item template whose items are the listed collection (<c>Lines[0].Product</c> into the
    /// ItemTemplate of <c>ItemsSource="{Binding Lines}"</c>), the path from the item; a member the target's own
    /// context has, its path there; else, when the listed context is a resource, the path with
    /// <c>Source={StaticResource key}</c>. Null when it cannot be reached.
    /// </summary>
    /// <param name="item">The element the member was listed for.</param>
    /// <param name="path">The member's path from that element's context.</param>
    /// <param name="target">The element the bound control goes into.</param>
    /// <returns>The context type the path starts from, the path and the resource key of a Source, or null.</returns>
    public static (Type Context, string Path, string? SourceKey)? RebaseOutside(XamlModelItem item, string path, XamlModelItem target)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(target);
        XamlModelService s = item.Service;
        path ??= string.Empty;
        DataContextInfo listed = ContextOf(s, item.Element);
        DataContextInfo to = ContextOf(s, target.Element);
        string full = Join(listed.Prefix, path);

        // The item template of an items view whose ItemsSource is a collection of the listed context.
        if (to.Source == "template" && to.Type is not null && to.DeclaredOn >= 0)
        {
            XamlElement template = s.Document.Elements[to.DeclaredOn];
            for (XamlElement? owner = ObjectParent(template); owner is not null; owner = ObjectParent(owner))
            {
                if (ItemsSourceAttribute(owner)?.Value is not { } items)
                {
                    continue;
                }

                DataContextInfo ownerContext = ContextOf(s, owner);
                if (BindingPath(items) is string itemsPath && ownerContext.Top == listed.Top)
                {
                    string collection = Join(ownerContext.Prefix, itemsPath);
                    foreach (string step in new[] { "[0].", "." })
                    {
                        if (full.StartsWith(collection + step, StringComparison.Ordinal) && full[(collection.Length + step.Length)..] is { Length: > 0 } rest && TypeAt(to.Type, rest) is not null)
                        {
                            return (to.Type, rest, null);
                        }
                    }
                }

                break;
            }
        }

        // The same member of the same type (or of a base or derived one), reached from the target's own context; a member
        // that only has the same name (Order.Name into a Customer context) is not it.
        if (to.Type is not null && listed.Type is not null && path.Length > 0
            && (to.Type.IsAssignableFrom(listed.Type) || listed.Type.IsAssignableFrom(to.Type)) && TypeAt(to.Type, path) is not null)
        {
            return (to.Type, path, null);
        }

        if (listed.Type is not null && listed.Source == "resource" && listed.DeclaredOn >= 0
            && MarkupText.ResourceKeyOf(BindingContextAttribute(s.Document.Elements[listed.DeclaredOn])?.Value) is string key
            && TypeAt(listed.Type, full) is not null)
        {
            return (listed.Type, full, key);
        }

        return null;
    }

    // ------------------------------------------------------------ context resolution

    private static DataContextInfo ContextOf(XamlModelService s, XamlElement element)
    {
        for (XamlElement? e = element; e is not null; e = ObjectParent(e))
        {
            // Inside an item template the context is the item: the template's x:DataType, or the item type of the
            // ItemsSource of the items view (or bindable layout) that owns the template.
            if (e != element && e.LocalName == "DataTemplate")
            {
                return new DataContextInfo(TemplateItemType(s, e), "template", e.Index, e.Index, string.Empty);
            }

            // The designer's object: <d:ContentPage.BindingContext><local:Vm/></d:ContentPage.BindingContext>.
            if (DesignContextElement(e) is { } design)
            {
                XamlElement? value = design.Elements.FirstOrDefault(c => !c.IsPropertyElement);
                Type? type = value is null ? null : s.ResolveType(value);
                return new DataContextInfo(type == typeof(object) ? null : type, "designInstance", e.Index, e.Index, string.Empty);
            }

            if (BindingContextAttribute(e) is { } attribute)
            {
                if (BindingPath(attribute.Value) is string path)
                {
                    XamlElement? outer = ObjectParent(e);
                    DataContextInfo parent = outer is null ? new DataContextInfo(null, "none", -1, -1, string.Empty) : ContextOf(s, outer);
                    Type? type = parent.Type is null ? null : TypeAt(parent.Type, path);
                    return new DataContextInfo(type, "binding", e.Index, parent.Top, Join(parent.Prefix, path));
                }

                if (MarkupText.ResourceKeyOf(attribute.Value) is string key && FindResource(e, key) is { } value)
                {
                    Type type = s.ResolveType(value);
                    return new DataContextInfo(type == typeof(object) ? null : type, "resource", e.Index, e.Index, string.Empty);
                }

                return new DataContextInfo(DataTypeOf(s, e), "unknown", e.Index, e.Index, string.Empty);
            }

            XamlElement? property = e.Elements.FirstOrDefault(c => c.IsPropertyElement && c.LocalName.EndsWith(".BindingContext", StringComparison.Ordinal) && !XamlDesignTime.IsDesignNamespace(c.NamespaceUri));
            if (property is not null)
            {
                XamlElement? value = property.Elements.FirstOrDefault(c => !c.IsPropertyElement);
                Type? type = value is null ? null : s.ResolveType(value);
                return new DataContextInfo(type == typeof(object) ? null : type, value is null ? "unknown" : "object", e.Index, e.Index, string.Empty);
            }

            // x:DataType: the type the bindings are compiled against (no object at design time).
            if (DataTypeOf(s, e) is { } dataType)
            {
                return new DataContextInfo(dataType, "dataType", e.Index, e.Index, string.Empty);
            }
        }

        return new DataContextInfo(null, "none", -1, -1, string.Empty);
    }

    private static Type? TemplateItemType(XamlModelService s, XamlElement template)
    {
        if (DataTypeOf(s, template) is { } dataType)
        {
            return dataType;
        }

        // The nearest ancestor that binds ItemsSource (CollectionView, ListView, CarouselView, Picker, or a layout's
        // BindableLayout.ItemsSource).
        for (XamlElement? owner = ObjectParent(template); owner is not null; owner = ObjectParent(owner))
        {
            if (ItemsSourceAttribute(owner) is not null)
            {
                return ItemsSourceItemType(s, owner);
            }
        }

        return null;
    }

    private static Type? ItemsSourceItemType(XamlModelService s, XamlElement owner)
    {
        if (ItemsSourceAttribute(owner) is not { } items)
        {
            return null;
        }

        DataContextInfo context = ContextOf(s, owner);
        if (BindingPath(items.Value) is not string path || context.Type is null)
        {
            return null;
        }

        Type? collection = TypeAt(context.Type, path);
        return collection is not null && KindOf(collection, out Type? item) == "collection" ? item : null;
    }

    // ItemsSource, or the attached BindableLayout.ItemsSource (with any prefix).
    private static XamlAttribute? ItemsSourceAttribute(XamlElement e) =>
        e.Attribute("ItemsSource") ?? e.Attributes.FirstOrDefault(a => a.Name == "BindableLayout.ItemsSource" || a.Name.EndsWith(":BindableLayout.ItemsSource", StringComparison.Ordinal));

    private static XamlAttribute? BindingContextAttribute(XamlElement e) => e.Attribute("BindingContext");

    // x:DataType="local:Vm" or x:DataType="{x:Type local:Vm}".
    private static Type? DataTypeOf(XamlModelService s, XamlElement e)
    {
        XamlAttribute? attribute = e.Attributes.FirstOrDefault(a => a.Name.EndsWith(":DataType", StringComparison.Ordinal)
            && NamespaceOf(e, a.Name[..a.Name.IndexOf(':', StringComparison.Ordinal)]) is MarkupText.XamlLanguage or "http://schemas.microsoft.com/winfx/2006/xaml");
        if (attribute is null)
        {
            return null;
        }

        string reference = MarkupText.ParseExtension(attribute.Value) is { } ext
            ? ext.Positional.FirstOrDefault() ?? ext.Named.FirstOrDefault(n => n.Key == "TypeName").Value ?? string.Empty
            : attribute.Value.Trim();
        return reference.Length == 0 ? null : ResolveReference(s, e, reference);
    }

    private static Type? ResolveReference(XamlModelService s, XamlElement scope, string reference)
    {
        int colon = reference.IndexOf(':', StringComparison.Ordinal);
        string? ns = NamespaceOf(scope, colon < 0 ? string.Empty : reference[..colon]) ?? (colon < 0 ? MauiTypes.MauiNamespace : null);
        return ns is null ? null : s.ResolveTypeName(ns, colon < 0 ? reference : reference[(colon + 1)..]);
    }

    // The design-time context's property element of an element: <d:ContentPage.BindingContext> (a design namespace).
    private static XamlElement? DesignContextElement(XamlElement e) =>
        e.Elements.FirstOrDefault(c => c.IsPropertyElement && c.LocalName.EndsWith(".BindingContext", StringComparison.Ordinal) && XamlDesignTime.IsDesignNamespace(c.NamespaceUri));

    /// <summary>The keyed entries of an element's <c>Resources</c> (and of a <c>ResourceDictionary</c> element itself).</summary>
    internal static IEnumerable<(string Key, XamlElement Value)> KeyedResources(XamlElement e)
    {
        IEnumerable<XamlElement> holders = e.Elements.Where(c => c.IsPropertyElement && c.LocalName.EndsWith(".Resources", StringComparison.Ordinal));
        foreach (XamlElement property in e.LocalName == "ResourceDictionary" && !e.IsPropertyElement && e.Parent is null ? holders.Prepend(e) : holders)
        {
            IEnumerable<XamlElement> entries = property != e && property.Elements.ToArray() is [{ LocalName: "ResourceDictionary" } dictionary] ? dictionary.Elements : property.Elements;
            foreach (XamlElement entry in entries.Where(x => !x.IsPropertyElement))
            {
                if (KeyOf(entry) is { } key)
                {
                    yield return (key, entry);
                }
            }
        }
    }

    /// <summary>The <c>x:Key</c> of an element, or null.</summary>
    internal static string? KeyOf(XamlElement entry) =>
        entry.Attributes.FirstOrDefault(a => a.Name.EndsWith(":Key", StringComparison.Ordinal)
            && NamespaceOf(entry, a.Name[..a.Name.IndexOf(':', StringComparison.Ordinal)]) is MarkupText.XamlLanguage or "http://schemas.microsoft.com/winfx/2006/xaml")?.Value;

    /// <summary>The resource a key finds from an element, up its ancestors' resources, in this document; or null.</summary>
    internal static XamlElement? FindResource(XamlElement from, string key)
    {
        for (XamlElement? e = from; e is not null; e = ObjectParent(e))
        {
            foreach ((string k, XamlElement value) in KeyedResources(e))
            {
                if (k == key)
                {
                    return value;
                }
            }
        }

        return null;
    }

    private static bool IsDesignAttribute(XamlElement e, XamlAttribute a, string name)
    {
        int colon = a.Name.IndexOf(':', StringComparison.Ordinal);
        return colon > 0 && a.Name[(colon + 1)..] == name && !a.Name.StartsWith("xmlns", StringComparison.Ordinal)
            && XamlDesignTime.IsDesignNamespace(NamespaceOf(e, a.Name[..colon]));
    }

    /// <summary>The nearest ancestor that is an object element (property elements are skipped).</summary>
    internal static XamlElement? ObjectParent(XamlElement e)
    {
        XamlElement? p = e.Parent;
        while (p is not null && p.IsPropertyElement)
        {
            p = p.Parent;
        }

        return p;
    }

    private static string? NamespaceOf(XamlElement e, string prefix) => XamlNamespaces.Resolve(e, prefix);

    // The path of a {Binding} into the data context: not one with a Source (x:Reference, a resource) or a RelativeSource.
    private static string? BindingPath(string value)
    {
        if (MarkupText.ParseExtension(value) is not { } ext || ext.Name[(ext.Name.IndexOf(':', StringComparison.Ordinal) + 1)..] != "Binding" || ext.Named.Any(n => n.Key is "RelativeSource" or "Source"))
        {
            return null;
        }

        string path = ext.Named.FirstOrDefault(n => n.Key == "Path").Value ?? ext.Positional.FirstOrDefault() ?? string.Empty;
        return path.Trim() == "." ? string.Empty : path.Trim();
    }

    // ------------------------------------------------------------ types

    private static string KindOf(Type type, out Type? itemType)
    {
        itemType = null;
        Type u = Nullable.GetUnderlyingType(type) ?? type;
        if (u.IsPrimitive || u.IsEnum || u == typeof(string) || u == typeof(decimal) || u == typeof(DateTime) || u == typeof(DateTimeOffset)
            || u == typeof(TimeSpan) || u == typeof(Guid) || u == typeof(Uri) || u == typeof(object) || u == typeof(DateOnly) || u == typeof(TimeOnly)
            || typeof(System.Windows.Input.ICommand).IsAssignableFrom(u)
            || u.Namespace?.StartsWith("Microsoft.Maui", StringComparison.Ordinal) == true)
        {
            return "scalar";
        }

        if (typeof(IEnumerable).IsAssignableFrom(u))
        {
            itemType = u.IsArray ? u.GetElementType()
                : u.GetInterfaces().Append(u).FirstOrDefault(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IEnumerable<>))?.GetGenericArguments()[0];
            return "collection";
        }

        return "object";
    }

    private static PropertyInfo? PropertyAt(Type root, string path)
    {
        int dot = path.LastIndexOf('.');
        Type? owner = dot < 0 ? root : TypeAt(root, path[..dot]);
        string last = dot < 0 ? path : path[(dot + 1)..];
        return last.Contains('[', StringComparison.Ordinal) ? null : owner?.GetProperty(last, BindingFlags.Public | BindingFlags.Instance);
    }

    private static int Depth(Type t)
    {
        int depth = 0;
        for (Type? b = t.BaseType; b is not null; b = b.BaseType)
        {
            depth++;
        }

        return -depth;
    }

    /// <summary>A type as C# writes it: <c>string</c>, <c>int?</c>, <c>List&lt;Order&gt;</c>.</summary>
    /// <param name="t">The type.</param>
    /// <returns>The name.</returns>
    public static string Friendly(Type t)
    {
        ArgumentNullException.ThrowIfNull(t);
        if (Nullable.GetUnderlyingType(t) is { } u)
        {
            return Friendly(u) + "?";
        }

        if (t.IsArray)
        {
            return Friendly(t.GetElementType()!) + "[]";
        }

        if (t.IsGenericType)
        {
            string name = t.Name[..t.Name.IndexOf('`', StringComparison.Ordinal)];
            return $"{name}<{string.Join(", ", t.GetGenericArguments().Select(Friendly))}>";
        }

        return Type.GetTypeCode(t) switch
        {
            TypeCode.Boolean => "bool",
            TypeCode.Byte => "byte",
            TypeCode.Char => "char",
            TypeCode.Decimal => "decimal",
            TypeCode.Double => "double",
            TypeCode.Int16 => "short",
            TypeCode.Int32 => "int",
            TypeCode.Int64 => "long",
            TypeCode.SByte => "sbyte",
            TypeCode.Single => "float",
            TypeCode.String => "string",
            TypeCode.UInt16 => "ushort",
            TypeCode.UInt32 => "uint",
            TypeCode.UInt64 => "ulong",
            _ => t == typeof(object) ? "object" : t.Name,
        };
    }

    // "FirstName" -> "First Name"
    private static string Label(string name)
    {
        var b = new StringBuilder();
        for (int i = 0; i < name.Length; i++)
        {
            if (i > 0 && char.IsUpper(name[i]) && (char.IsLower(name[i - 1]) || (i + 1 < name.Length && char.IsLower(name[i + 1]) && char.IsUpper(name[i - 1]))))
            {
                b.Append(' ');
            }

            b.Append(name[i]);
        }

        return b.ToString();
    }

    private static string Join(string prefix, string path) =>
        prefix.Length == 0 ? path : path.Length == 0 ? prefix : $"{prefix}.{path}";

    private static string Escape(string value) => XamlEditor.EscapeAttribute(value, '"');
}
