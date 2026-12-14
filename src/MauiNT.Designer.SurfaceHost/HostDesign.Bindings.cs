// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using MauiNT.Designer.Core.Hosting;
using MauiNT.Designer.Model;
using MauiNT.Designer.Serialization.Xaml;

namespace MauiNT.Designer.SurfaceHost;

/// <summary>Data binding and resources of a document (M4): queries of the binding editor and the data panel, and their edits.</summary>
internal sealed partial class HostDesign
{
    // The key of the resource the last Resource edit created (the property an ApplyResource set), and its markup when it
    // goes to another file.
    private string? lastResourceKey;
    private string? lastResourceMarkup;

    /// <summary>
    /// The keyed resources in scope of an element (converters and sources for the binding editor, values for a
    /// property): the document's, nearest first, then the application's (App.xaml's own, then those of the dictionaries
    /// merged into them, the last merged first, as lookups go), each with the file it is defined in. A key hidden by a
    /// nearer one is left out.
    /// </summary>
    /// <remarks>
    /// With <paramref name="includeSystem"/> WPF lists its system resources (SystemColors, SystemFonts,
    /// SystemParameters) as well. MAUI has none: its platform colours and fonts are not resources an element can look up
    /// by key (AppThemeBinding and the platform-specifics are markup, not keys), so there is nothing to add.
    /// </remarks>
    public HostResponse BindingResources(long id, int index, string? propertyName = null, bool includeSystem = false)
    {
        _ = includeSystem; // no system resources in MAUI (see remarks)
        XamlModelItem item = Model.ItemAt(index);
        Type? type = string.IsNullOrEmpty(propertyName) ? null
            : PropertyWriter.Resolve(item, Features, propertyName)?.Type ?? item.ItemType.GetProperty(propertyName)?.PropertyType ?? typeof(void);
        List<HostResource> resources = [.. DataBindings.Resources(item, type).Select(r => new HostResource(r.Key, r.TypeName, r.IsConverter))];
        var seen = new HashSet<string>(resources.Select(r => r.Key), StringComparer.Ordinal);
        if (AppResources.AppliedPath is { } application && Application.Current?.Resources is { } dictionary)
        {
            AddApplicationResources(dictionary, Path.GetFileName(application), type, seen, resources);
        }

        return new() { Id = id, Ok = true, Binding = new HostBindingResult { Resources = [.. resources] } };
    }

    private static void AddApplicationResources(ResourceDictionary dictionary, string source, Type? assignableTo, HashSet<string> seen, List<HostResource> resources)
    {
        foreach (KeyValuePair<string, object> entry in dictionary)
        {
            // An implicit style is stored under its target type's full name: it has no key to refer to.
            if (seen.Contains(entry.Key) || entry.Value is null || (entry.Value is Style style && style.TargetType.FullName == entry.Key)
                || (assignableTo is not null && !DataBindings.Fits(entry.Value.GetType(), assignableTo)))
            {
                continue;
            }

            seen.Add(entry.Key);
            resources.Add(new HostResource(entry.Key, entry.Value.GetType().Name, entry.Value is IValueConverter, Source: source));
        }

        // The designer's own NT theme is merged in too: its resources are not the application's.
        foreach (ResourceDictionary merged in dictionary.MergedDictionaries.Reverse().Where(d => !AppResources.IsTheme(d)))
        {
            string file = merged.Source is { } uri ? Path.GetFileName(uri.IsAbsoluteUri ? uri.LocalPath : uri.OriginalString.Split(';')[0]) : source;
            AddApplicationResources(merged, file, assignableTo, seen, resources);
        }
    }

    /// <summary>
    /// A data binding query: the members at a path of the data context an element sees, of a source element's own type
    /// (<c>Source={x:Reference name}</c>, or <c>RelativeSource Self</c>), of an ancestor's type
    /// (<c>RelativeSource AncestorType</c>) or of a resource's object (<c>Source={StaticResource key}</c>).
    /// </summary>
    public HostResponse BindingMembers(long id, int index, string memberPath, int? sourceIndex, string? ancestorType = null, int ancestorLevel = 1, string? resourceKey = null)
    {
        Type? root;
        HostBindingResult result;
        if (ancestorType is not null)
        {
            root = AncestorOf(index, ancestorType, ancestorLevel) ?? throw new InvalidOperationException($"The element has no {ancestorType} above it on the surface.");
            result = new HostBindingResult { ContextType = root.FullName, Source = "ancestor", DeclaredOn = -1 };
        }
        else if (resourceKey is not null)
        {
            object? resource = FindLiveResource(index, resourceKey);
            root = resource?.GetType() ?? throw new InvalidOperationException($"The element finds no resource '{resourceKey}'.");
            result = new HostBindingResult { ContextType = root.FullName, Source = "resource", DeclaredOn = -1 };
        }
        else if (sourceIndex is int source)
        {
            root = Model.ItemAt(source).ItemType;
            result = new HostBindingResult { ContextType = root.FullName, Source = "element", DeclaredOn = source };
        }
        else
        {
            DataContextInfo context = DataBindings.ContextOf(Model.ItemAt(index));
            root = context.Type;
            result = new HostBindingResult { ContextType = root?.FullName, Source = context.Source, DeclaredOn = context.DeclaredOn };
        }

        Type? at = root is null ? null : DataBindings.TypeAt(root, memberPath);
        BindingMember[] members = at is null ? [] : DataBindings.Members(at);
        return new HostResponse
        {
            Id = id,
            Ok = true,
            Binding = result with
            {
                PathType = at is null ? null : DataBindings.Friendly(at),
                Members = [.. members.Select(m => new HostBindingMember(m.Name, m.TypeName, m.Kind, m.ItemTypeName, m.IsReadOnly))],
            },
        };
    }

    // The live object of an element, or null.
    private Element? LiveElement(int index) => load.Objects.TryGetValue(index, out object? found) ? found as Element : null;

    // What a key finds from an element on the surface, as {StaticResource} looks: up its parents' resources, then the
    // application's (merged dictionaries included).
    private object? FindLiveResource(int index, string key)
    {
        for (Element? e = LiveElement(index) ?? load.Root as Element; e is not null; e = e.Parent)
        {
            if (e is VisualElement { Resources: { } resources } && resources.TryGetValue(key, out object? value))
            {
                return value;
            }
        }

        return Application.Current?.Resources is { } application && application.TryGetValue(key, out object? found) ? found : null;
    }

    // The type of the level-th ancestor of an element whose type (or a base type) has the name (an optional prefix is
    // ignored), as {RelativeSource AncestorType={x:Type T}, AncestorLevel=n} finds it: up the live tree to the
    // document's root; else up the XAML.
    private Type? AncestorOf(int index, string typeName, int level)
    {
        string name = typeName[(typeName.IndexOf(':', StringComparison.Ordinal) + 1)..].Trim();
        if (MarkupText.ParseExtension(typeName) is { } extension)
        {
            // {x:Type local:Thing}, as the binding writes it.
            string written = extension.Positional.FirstOrDefault() ?? extension.Named.FirstOrDefault(n => n.Key == "TypeName").Value ?? string.Empty;
            name = written[(written.IndexOf(':', StringComparison.Ordinal) + 1)..].Trim();
        }

        level = Math.Max(1, level);
        bool Matches(Type t)
        {
            for (Type? b = t; b is not null; b = b.BaseType)
            {
                if (b.Name == name || b.FullName == name)
                {
                    return true;
                }
            }

            return false;
        }

        int found = 0;
        if (LiveElement(index) is { } element && !ReferenceEquals(element, load.Root))
        {
            for (Element? p = element.Parent; p is not null; p = ReferenceEquals(p, load.Root) ? null : p.Parent)
            {
                if (Matches(p.GetType()) && ++found == level)
                {
                    return p.GetType();
                }
            }

            return null;
        }

        found = 0;
        for (XamlElement? e = index < Model.Document.Elements.Count ? Model.Document.Elements[index].Parent : null; e is not null; e = e.Parent)
        {
            if (!e.IsPropertyElement && Model.ItemFor(e).ItemType is { } type && Matches(type) && ++found == level)
            {
                return type;
            }
        }

        return null;
    }

    // Edit Style / Edit Template / Convert to New Resource.
    private CommandResult CreateResource(HostEdit edit)
    {
        HostResourceEdit r = edit.Resource ?? throw new ArgumentException("No resource to create.");
        int index = edit.Target ?? -1;
        IReadOnlySet<string>? external = r.ExternalKeys is null ? null : new HashSet<string>(r.ExternalKeys, StringComparer.Ordinal);
        string? sourceMarkup = r.SourceMarkup;
        if (r.Kind == "styleCopy" && sourceMarkup is null && !Commands.StyleWrittenHere(index))
        {
            // The style the element uses is the application's (App.xaml or a dictionary merged into it): its text there.
            XamlModelItem item = Model.ItemAt(index);
            string? key = MarkupText.ResourceKeyOf(item.Element.Attribute("Style")?.Value);
            (sourceMarkup, string? problem) = AppResources.StyleMarkup(key, MauiTypes.IsMauiType(item.ItemType) ? item.ItemType.Name : item.Element.Name, Model.Document);
            if (problem is not null)
            {
                throw new InvalidOperationException(problem);
            }
        }

        (CommandResult result, string? resourceKey, string? markup) = r.Kind == "convert"
            ? Commands.ConvertToResource(index, r.Property ?? throw new ArgumentException("Name the property to convert."), r.Key, external)
            : Commands.CreateStyleResource(index, r.Kind, r.Key, r.ApplyToAll, external, r.Kind.StartsWith("template", StringComparison.Ordinal) ? r.Property : null, sourceMarkup);
        lastResourceKey = resourceKey;
        lastResourceMarkup = markup;
        return result;
    }

    // A resource dropped on an element from the Resources panel: what the key finds from the element on the surface
    // (its own, its ancestors', App.xaml's resources) decides the property. A brush or colour sets Background (or Fill for
    // a shape; BackgroundColor for a colour); a style sets Style when its TargetType fits. Anything else is refused.
    private CommandResult ApplyResource(HostEdit edit)
    {
        XamlModelItem item = Model.ItemAt(edit.Target ?? -1);
        string key = edit.Name ?? string.Empty;
        if (key.Length == 0 || key.Any(c => char.IsWhiteSpace(c) || c is '{' or '}' or ',' or '=' or '"' or '\''))
        {
            throw new ArgumentException($"'{key}' cannot be written as a StaticResource key.");
        }

        if (item.View is null)
        {
            throw new InvalidOperationException($"{item.ItemType.Name} is not on the surface.");
        }

        bool shape = typeof(Microsoft.Maui.Controls.Shapes.Shape).IsAssignableFrom(item.ItemType);
        string property = FindLiveResource(item.Element.Index, key) switch
        {
            null => throw new ArgumentException($"'{key}' is not a resource in scope of {item.ItemType.Name}."),
            Brush => shape ? "Fill" : typeof(VisualElement).IsAssignableFrom(item.ItemType) ? "Background" : throw new ArgumentException($"{item.ItemType.Name} has neither a Background nor a Fill."),
            Color => shape ? "Fill" : typeof(VisualElement).IsAssignableFrom(item.ItemType) ? "BackgroundColor" : throw new ArgumentException($"{item.ItemType.Name} has neither a BackgroundColor nor a Fill."),
            Style style when !style.TargetType.IsAssignableFrom(item.ItemType) => throw new ArgumentException($"The style '{key}' is for {style.TargetType.Name}, not {item.ItemType.Name}."),
            Style => "Style",
            { } value => throw new ArgumentException($"'{key}' is a {value.GetType().Name}: only brushes, colours and styles can be dropped on an element."),
        };

        lastResourceKey = property;
        return InScope($"Set {property}", [item], items => items[0].SetAttributeText(property, $"{{{Model.MauiQualifier}StaticResource {key}}}"));
    }

    // A control bound to a data member, dropped into a parent; the path is rebased onto the parent's data context.
    private CommandResult AddBound(HostEdit edit)
    {
        int parentIndex = edit.Target ?? throw new ArgumentException("The edit names no parent.");
        int listedFor = edit.Indexes.Length > 0 ? edit.Indexes[0] : parentIndex;
        DataContextInfo listed = DataBindings.ContextOf(Model.ItemAt(listedFor));
        DataContextInfo target = DataBindings.ContextOf(Model.ItemAt(parentIndex));
        string memberPath = DataBindings.Rebase(listed, edit.Name ?? string.Empty, target);
        Type? contextType = listed.Top == target.Top ? target.Type : listed.Type;
        string? sourceKey = null;
        if (listed.Top != target.Top && target.Type is not null)
        {
            // The target's context comes from elsewhere (an item template, a resource): the path from its own context,
            // else the listed resource as the binding's Source; else the member cannot be bound there.
            (contextType, memberPath, sourceKey) = DataBindings.RebaseOutside(Model.ItemAt(listedFor), edit.Name ?? string.Empty, Model.ItemAt(parentIndex))
                ?? throw new InvalidOperationException(
                    $"'{edit.Name}' of {listed.Type?.Name ?? "the listed data context"} cannot be bound here: this element's data context ({target.Type.Name}) does not start from that context, "
                    + "and that context is not a resource the binding could name as its Source. Drop it where that context applies, or list the members of this element's context.");
        }

        if (contextType is null)
        {
            throw new InvalidOperationException("The element has no design-time data context; set one in the Data panel first.");
        }

        if (DataBindings.BoundMarkup(contextType, memberPath, XamlEditor.IndentUnit(Model.Document), sourceKey) is not { } bound)
        {
            throw new InvalidOperationException($"{contextType.Name} has no member '{memberPath}'.");
        }

        // Written again inside the step with x:DataType on an item template or a BindingContext-scoped grid, so that
        // compiled bindings inside resolve against the bound type; that may declare the type's namespace.
        HostPlacement? box = edit.Items.Length > 0 ? edit.Items[0] : null;
        string indent = XamlEditor.IndentUnit(Model.Document);
        return Commands.AddMarkup(
            bound.Description,
            () => DataBindings.BoundMarkup(contextType, memberPath, indent, sourceKey, Model.DataTypeAttribute)!.Value.Markup,
            parentIndex,
            box is null ? default : new Rect(box.X, box.Y, box.Width, box.Height),
            bound.Size);
    }
}
