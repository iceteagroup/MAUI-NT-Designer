// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;
using System.Globalization;
using System.Reflection;
using MauiNT.Designer.Extensibility.Interaction;
using MauiNT.Designer.Extensibility.Metadata;
using MauiNT.Designer.Extensibility.Model;
using MauiNT.Designer.Serialization.Xaml;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;

namespace MauiNT.Designer.Model;

/// <summary>A row of the property grid.</summary>
/// <param name="Name">The name as written in XAML (<c>WidthRequest</c>, <c>Grid.Row</c>).</param>
/// <param name="Category">The category.</param>
/// <param name="Type">The value type's name.</param>
/// <param name="DisplayValue">The value as text (the source text when set, else the effective value), or null when the elements differ.</param>
/// <param name="IsReadOnly">Whether it cannot be set.</param>
/// <param name="ValueSource">default, local, inherited (from the XAML of a base class), style or expression.</param>
/// <param name="HasEditor">Whether a property value editor is registered.</param>
/// <param name="StandardValues">Allowed values (enumerations, booleans, layout options), or null.</param>
/// <param name="FlagValues">For a [Flags] enumeration, the value of each of <paramref name="StandardValues"/>, in order (M3); else null.</param>
/// <param name="IsBindable">Whether a data binding can be set (a writable bindable property).</param>
/// <param name="Markup">The object markup when the value is written as a property element (a gradient brush), else null.</param>
/// <param name="ObjectIndex">The element index of the object the value is written as (a property element's one object element), or -1.</param>
/// <param name="ObjectType">That object's type name, or null.</param>
/// <param name="CanCreate">Whether "New" can create an object for the value.</param>
/// <param name="IsSet">Whether the source sets the property (on at least one element of a multi-selection).</param>
/// <param name="ExtendedEditor">Whether the registered editor is an extended editor.</param>
public sealed record PropertyRow(string Name, string Category, string Type, string? DisplayValue, bool IsReadOnly, string ValueSource, bool HasEditor, string[]? StandardValues, bool IsBindable = false, string? Markup = null, int ObjectIndex = -1, string? ObjectType = null, bool CanCreate = false, bool IsSet = false, bool ExtendedEditor = false, long[]? FlagValues = null);

/// <summary>An event of the property grid's events tab.</summary>
/// <param name="Name">The event name.</param>
/// <param name="Category">The category.</param>
/// <param name="Handler">The wired handler, or null (or when the elements differ).</param>
public sealed record EventRow(string Name, string Category, string? Handler);

/// <summary>A category editor of a component (Phase 16d) and the rows it takes over.</summary>
/// <param name="Id">The editor's id (its type's full name).</param>
/// <param name="Category">The category it replaces.</param>
/// <param name="Title">The title.</param>
/// <param name="Properties">The listed rows it shows.</param>
public sealed record CategoryEditorRow(string Id, string Category, string Title, string[] Properties);

/// <summary>
/// The property grid's data for MAUI: the settable properties of the selected elements (as the live objects have
/// them, through their bindable properties), the attached layout properties their parent's placement adapter owns,
/// the attached properties every view has (SemanticProperties, ToolTipProperties), and where each value comes from.
/// Values are written by <see cref="PropertyWriter"/>.
/// </summary>
public static class PropertyGrid
{
    private static readonly string[] CommonNames =
    [
        "Text", "Title", "Placeholder", "Source", "Command", "CommandParameter", "IsEnabled", "IsVisible", "Opacity", "IsChecked", "IsToggled",
        "Value", "Minimum", "Maximum", "Date", "Time", "SelectedIndex", "SelectedItem", "ItemsSource", "Content", "ClassId", "StyleId",
        "InputTransparent", "IsReadOnly", "IsPassword", "Keyboard", "MaxLength", "Increment", "Progress", "IsRunning", "Aspect",
    ];

    private static readonly string[] LayoutNames =
    [
        "WidthRequest", "HeightRequest", "MinimumWidthRequest", "MinimumHeightRequest", "MaximumWidthRequest", "MaximumHeightRequest",
        "Margin", "Padding", "HorizontalOptions", "VerticalOptions", "Spacing", "RowSpacing", "ColumnSpacing", "Orientation",
        "FlowDirection", "ZIndex", "IgnoreSafeArea", "IsClippedToBounds", "CascadeInputTransparent", "Direction", "Wrap",
        "JustifyContent", "AlignItems", "AlignContent", "Position",
    ];

    private static readonly string[] TransformNames =
        ["Rotation", "RotationX", "RotationY", "Scale", "ScaleX", "ScaleY", "TranslationX", "TranslationY", "AnchorX", "AnchorY"];

    private static readonly string[] TextNames =
        ["HorizontalTextAlignment", "VerticalTextAlignment", "LineBreakMode", "LineHeight", "MaxLines", "CharacterSpacing", "TextDecorations", "TextTransform", "TextType"];

    private static readonly string[] AppearanceNames = ["Shadow", "Clip", "Visual", "HasShadow", "Aspect", "Style", "StrokeShape"];

    // Settable properties that are no designer values: the runtime's plumbing, the parent and the binding context
    // (set by the data binding editor), collections and templates (their own editors).
    private static readonly string[] HiddenNames =
    [
        "Handler", "Parent", "RealParent", "Navigation", "BindingContext", "EffectControlProvider", "Behaviors", "Triggers",
        "Resources", "Effects", "StyleClass", "Class", "IsPlatformEnabled", "IsPlatformStateConsistent", "LogicalChildren",
        "Window", "Frame", "Bounds", "Batched", "DisableLayout", "IsInPlatformLayout", "ControlTemplate", "ItemTemplate",
        "ItemTemplateSelector", "GroupHeaderTemplate", "GroupFooterTemplate", "HeaderTemplate", "FooterTemplate",
        "EmptyViewTemplate", "ContentTemplate", "DataTemplate", "ToolbarItems", "MenuItems", "Gestures", "GestureRecognizers",
        "TitleView", "Transitions", "AutomationId",
    ];

    // The attached properties every view has, beside its parent layout's: the owner, the property and the category.
    private static readonly (Type Owner, string Name, string Category)[] Everywhere =
    [
        (typeof(SemanticProperties), "Description", "Accessibility"),
        (typeof(SemanticProperties), "Hint", "Accessibility"),
        (typeof(SemanticProperties), "HeadingLevel", "Accessibility"),
        (typeof(ToolTipProperties), "Text", "Miscellaneous"),
        (typeof(FlyoutBase), "ContextFlyout", "Miscellaneous"),
    ];

    // The attached properties of page roots (M6): Shell's on pages, Shell items and the Shell itself (its bars' colors,
    // whether they are shown, how a page is presented, the back button); whether a Shell item or menu item has a flyout
    // row; NavigationPage's on pages. The owner, the property, the category and the element types that take it.
    private static readonly (Type Owner, string Name, string Category, Type[] On)[] PageRootAttached =
    [
        (typeof(Shell), "NavBarIsVisible", "Shell", [typeof(Page)]),
        (typeof(Shell), "NavBarHasShadow", "Shell", [typeof(Page)]),
        (typeof(Shell), "TabBarIsVisible", "Shell", [typeof(Page), typeof(BaseShellItem)]),
        (typeof(Shell), "PresentationMode", "Shell", [typeof(Page)]),
        (typeof(Shell), "BackButtonBehavior", "Shell", [typeof(Page)]),
        (typeof(Shell), "TitleView", "Shell", [typeof(Page)]),
        (typeof(Shell), "FlyoutItemIsVisible", "Shell", [typeof(BaseShellItem), typeof(MenuItem)]),
        (typeof(Shell), "BackgroundColor", "Shell", [typeof(Page), typeof(BaseShellItem)]),
        (typeof(Shell), "ForegroundColor", "Shell", [typeof(Page), typeof(BaseShellItem)]),
        (typeof(Shell), "TitleColor", "Shell", [typeof(Page), typeof(BaseShellItem)]),
        (typeof(Shell), "DisabledColor", "Shell", [typeof(Page), typeof(BaseShellItem)]),
        (typeof(Shell), "UnselectedColor", "Shell", [typeof(Page), typeof(BaseShellItem)]),
        (typeof(Shell), "TabBarBackgroundColor", "Shell", [typeof(Page), typeof(BaseShellItem)]),
        (typeof(Shell), "TabBarForegroundColor", "Shell", [typeof(Page), typeof(BaseShellItem)]),
        (typeof(Shell), "TabBarTitleColor", "Shell", [typeof(Page), typeof(BaseShellItem)]),
        (typeof(Shell), "TabBarUnselectedColor", "Shell", [typeof(Page), typeof(BaseShellItem)]),
        (typeof(Shell), "TabBarDisabledColor", "Shell", [typeof(Page), typeof(BaseShellItem)]),
        (typeof(NavigationPage), "HasNavigationBar", "Navigation", [typeof(Page)]),
        (typeof(NavigationPage), "HasBackButton", "Navigation", [typeof(Page)]),
        (typeof(NavigationPage), "BackButtonTitle", "Navigation", [typeof(Page)]),
        (typeof(NavigationPage), "TitleIconImageSource", "Navigation", [typeof(Page)]),
        (typeof(NavigationPage), "IconColor", "Navigation", [typeof(Page)]),
        (typeof(NavigationPage), "TitleView", "Navigation", [typeof(Page)]),
    ];

    // Not the obsolete ...AndExpand ones (they do nothing in MAUI's layouts); a value written that way is still listed for its row.
    private static readonly string[] LayoutOptionNames = ["Start", "Center", "End", "Fill"];

    /// <summary>Lists the properties and events shared by elements.</summary>
    /// <param name="items">The elements.</param>
    /// <param name="features">The features (editors, placement adapters).</param>
    /// <param name="withEvents">Whether to list events (documents with a code-behind).</param>
    /// <returns>The rows, sorted by category and name.</returns>
    public static (PropertyRow[] Properties, EventRow[] Events) List(IReadOnlyList<XamlModelItem> items, FeatureHost features, bool withEvents)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(features);
        if (items.Count == 0)
        {
            return ([], []);
        }

        List<PropertyRow>[] perItem = [.. items.Select(i => InheritedRows(i, Rows(i, features)).ToList())];
        var shared = new List<PropertyRow>();
        foreach (PropertyRow row in perItem[0])
        {
            PropertyRow?[] others = [.. perItem.Skip(1).Select(list => list.FirstOrDefault(r => r.Name == row.Name))];
            if (others.Any(o => o is null))
            {
                continue;
            }

            bool same = others.All(o => o!.DisplayValue == row.DisplayValue);
            shared.Add(row with
            {
                DisplayValue = same ? row.DisplayValue : null,
                ValueSource = others.All(o => o!.ValueSource == row.ValueSource) ? row.ValueSource : "default",
                HasEditor = items.Count == 1 && row.HasEditor,
                ExtendedEditor = items.Count == 1 && row.ExtendedEditor,
                ObjectIndex = items.Count == 1 ? row.ObjectIndex : -1,
                Markup = items.Count == 1 ? row.Markup : null,
                ObjectType = others.All(o => o!.ObjectType == row.ObjectType) ? row.ObjectType : null,
                IsSet = row.IsSet || others.Any(o => o!.IsSet),
            });
        }

        EventRow[] events = [];
        if (withEvents)
        {
            List<EventRow>[] perItemEvents = [.. items.Select(i => Events(i).ToList())];
            events = [.. perItemEvents[0]
                .Where(e => perItemEvents.Skip(1).All(list => list.Any(o => o.Name == e.Name)))
                .Select(e => e with { Handler = perItemEvents.Skip(1).All(list => list.First(o => o.Name == e.Name).Handler == e.Handler) ? e.Handler : null })
                .OrderBy(e => e.Name, StringComparer.Ordinal)];
        }

        return ([.. shared.OrderBy(r => CategoryOrder(r.Category)).ThenBy(r => r.Name, StringComparer.Ordinal)], events);
    }

    // An element that the base class keeps private (visual inheritance) cannot be changed.
    private static IEnumerable<PropertyRow> InheritedRows(XamlModelItem item, IEnumerable<PropertyRow> rows) => item.Inherited is { IsReadOnly: true }
        ? rows.Select(r => r with { IsReadOnly = true, HasEditor = false, CanCreate = false, IsBindable = false })
        : rows;

    private static IEnumerable<PropertyRow> Rows(XamlModelItem item, FeatureHost features)
    {
        object? live = LiveObject(item);
        Type type = item.ItemType;
        var collections = new HashSet<string>(StringComparer.Ordinal);
        foreach (PropertyInfo p in type.GetProperties(BindingFlags.Public | BindingFlags.Instance).OrderBy(p => p.Name, StringComparer.Ordinal))
        {
            if (p.GetIndexParameters().Length > 0 || p.DeclaringType == typeof(object))
            {
                continue;
            }

            if (IsCollection(p.PropertyType) && features.GetAttributes<PropertyValueEditorAttribute>(type, p.Name).Count > 0 && collections.Add(p.Name))
            {
                // A collection (a layout's Children, a Grid's RowDefinitions, GestureRecognizers) appears when an editor
                // handles it, also when the grid hides it otherwise.
                yield return new PropertyRow(p.Name, "Common", TypeName(p.PropertyType), CollectionText(LiveValue(live, XamlModelItem.BindablePropertyOf(type, p.Name), p)), IsReadOnly: true, "default", HasEditor: true, null);
                continue;
            }

            if (HiddenNames.Contains(p.Name))
            {
                continue;
            }

            BindableProperty? bp = XamlModelItem.BindablePropertyOf(type, p.Name);
            if (IsEditable(p))
            {
                PropertyRow row = Row(item, features, PropertyIdentifier.Of(p.Name), p.PropertyType, live, bp, Category(p.Name, p.PropertyType));
                yield return p.PropertyType == typeof(object) || IsCreatableObject(p) ? row with { CanCreate = true } : row;
            }
            else if (p.PropertyType == typeof(System.Windows.Input.ICommand) && p.SetMethod is { IsPublic: true })
            {
                // A command: set from a binding or a resource.
                yield return Row(item, features, PropertyIdentifier.Of(p.Name), p.PropertyType, live, bp, Category(p.Name, p.PropertyType));
            }
            else if (IsObjectValued(p))
            {
                // An object without a text form (Shadow, Clip, Style, a gradient brush): its type, "New", and its
                // properties as sub-rows once it is written as an object element.
                PropertyRow row = Row(item, features, PropertyIdentifier.Of(p.Name), p.PropertyType, live, bp, Category(p.Name, p.PropertyType));
                yield return row with { DisplayValue = row.ObjectType ?? (row.ValueSource == "expression" ? row.DisplayValue : LiveValue(live, bp, p)?.GetType().Name), CanCreate = true };
            }
            else if (p.SetMethod is { IsPublic: true } && features.GetAttributes<PropertyValueEditorAttribute>(type, p.Name).Count > 0)
            {
                // Other values without a text form appear only when an editor handles them.
                yield return new PropertyRow(p.Name, "Common", TypeName(p.PropertyType), CollectionText(LiveValue(live, XamlModelItem.BindablePropertyOf(type, p.Name), p)), IsReadOnly: true, "default", HasEditor: true, null);
            }
        }

        // An element that is itself a list (a MenuFlyout's items): its "Items", when an editor handles them.
        if (typeof(System.Collections.IEnumerable).IsAssignableFrom(type) && type.GetProperty("Items") is null && !collections.Contains("Items")
            && features.GetAttributes<PropertyValueEditorAttribute>(type, "Items").Count > 0)
        {
            yield return new PropertyRow("Items", "Common", "Collection", CollectionText(live), IsReadOnly: true, "default", HasEditor: true, null);
        }

        var listed = new HashSet<string>(StringComparer.Ordinal);
        if (item.Parent is { } parent && features.Get<PlacementAdapter>(item.ParentType ?? parent.ItemType) is { Count: > 0 } adapters)
        {
            foreach (PropertyIdentifier id in adapters[0].GetAttachedProperties(parent))
            {
                listed.Add(id.ToString());
                BindableProperty? bp = XamlModelItem.BindablePropertyOf(id.DeclaringType!, id.Name);
                yield return Row(item, features, id, bp?.ReturnType ?? typeof(string), live, bp, "Layout");
            }
        }

        if (typeof(VisualElement).IsAssignableFrom(type))
        {
            foreach ((Type owner, string name, string category) in Everywhere)
            {
                PropertyIdentifier id = PropertyIdentifier.Attached(owner, name);
                if (listed.Add(id.ToString()) && XamlModelItem.BindablePropertyOf(owner, name) is { } bp)
                {
                    PropertyRow row = Row(item, features, id, bp.ReturnType, live, bp, category);
                    // A context flyout is an object: "New" writes a MenuFlyout as a property element.
                    yield return bp.ReturnType == typeof(FlyoutBase) ? row with { DisplayValue = row.ObjectType ?? row.DisplayValue, CanCreate = true } : row;
                }
            }
        }

        foreach ((Type owner, string name, string category, Type[] on) in PageRootAttached)
        {
            PropertyIdentifier id = PropertyIdentifier.Attached(owner, name);
            if (on.Any(t => t.IsAssignableFrom(type)) && listed.Add(id.ToString()) && XamlModelItem.BindablePropertyOf(owner, name) is { } bp)
            {
                PropertyRow row = Row(item, features, id, bp.ReturnType, live, bp, category);
                // A title view or a back button behavior is an object: "New" writes it as a property element.
                yield return bp.ReturnType == typeof(View) || bp.ReturnType == typeof(BackButtonBehavior)
                    ? row with { DisplayValue = row.ObjectType ?? row.DisplayValue, CanCreate = true }
                    : row;
            }
        }

        // x:Name is the header's box; AutomationId is listed under Accessibility.
        if (type.GetProperty("AutomationId") is { SetMethod.IsPublic: true })
        {
            yield return Row(item, features, PropertyIdentifier.Of("AutomationId"), typeof(string), live, XamlModelItem.BindablePropertyOf(type, "AutomationId"), "Accessibility");
        }
    }

    /// <summary>
    /// The live object of an item: its view's, or for an object written inside a property element (a Shadow, a brush)
    /// the value its owner's live object has there; null when there is none.
    /// </summary>
    /// <param name="item">The item.</param>
    /// <returns>The live object, or null.</returns>
    public static object? LiveObject(XamlModelItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.View?.PlatformObject is { } own)
        {
            return own;
        }

        if (!item.IsAttached || item.Parent is not XamlModelItem owner || LiveObject(owner) is not { } ownerLive)
        {
            return null;
        }

        int index = item.Element.Index;
        try
        {
            foreach (XamlElement holder in owner.Element.Elements.Where(e => e.IsPropertyElement))
            {
                XamlElement[] values = [.. holder.Elements.Where(e => !e.IsPropertyElement)];
                int position = Array.FindIndex(values, e => e.Index == index);
                if (position < 0)
                {
                    continue;
                }

                object? value = ownerLive.GetType().GetProperty(holder.LocalName[(holder.LocalName.LastIndexOf('.') + 1)..])?.GetValue(ownerLive);
                return values.Length == 1 && value is not System.Collections.IList ? value : value is System.Collections.IList list && position < list.Count ? list[position] : null;
            }

            // A content child of an object whose content is a collection (a gradient's stops).
            XamlElement[] content = [.. owner.Element.Elements.Where(e => !e.IsPropertyElement)];
            int at = Array.FindIndex(content, e => e.Index == index);
            if (at >= 0 && ownerLive.GetType().GetCustomAttribute<ContentPropertyAttribute>(true)?.Name is { } contentName
                && ownerLive.GetType().GetProperty(contentName)?.GetValue(ownerLive) is System.Collections.IList items && at < items.Count)
            {
                return items[at];
            }
        }
        catch (Exception e) when (e is TargetInvocationException or InvalidOperationException or ArgumentException)
        {
            return null;
        }

        return null;
    }

    /// <summary>
    ///  A collection's text in the grid: its number of items ("(3 Items)", "(1 Item)", "(0 Items)"), so a collection with
    ///  items does not look empty; "(Collection)" when it cannot be counted (no live view, not a collection).
    /// </summary>
    internal static string CollectionText(object? value)
    {
        try
        {
            int? count = value switch
            {
                System.Collections.ICollection c => c.Count,
                // The views' lists (a layout's Children, a Grid's RowDefinitions) are generic only: IList<IView>.
                not null => value.GetType().GetInterfaces()
                    .FirstOrDefault(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(ICollection<>))
                    ?.GetProperty(nameof(ICollection<object>.Count))?.GetValue(value) as int?,
                null => null,
            };
            return count switch
            {
                null => "(Collection)",
                1 => "(1 Item)",
                _ => string.Create(CultureInfo.InvariantCulture, $"({count} Items)"),
            };
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            return "(Collection)";
        }
    }

    private static object? LiveValue(object? live, BindableProperty? bp, PropertyInfo? p)
    {
        try
        {
            return live is BindableObject b && bp is not null && bp.DeclaringType.IsInstanceOfType(live) ? b.GetValue(bp)
                : live is not null && p?.DeclaringType?.IsInstanceOfType(live) == true ? p.GetValue(live)
                : null;
        }
        catch (Exception e) when (e is TargetInvocationException or InvalidOperationException or ArgumentException)
        {
            return null;
        }
    }

    private static PropertyRow Row(XamlModelItem item, FeatureHost features, PropertyIdentifier id, Type type, object? live, BindableProperty? bp, string category)
    {
        string name = id.ToString();
        string? source = item.Properties.Find(id).SourceText;
        bool attached = id.DeclaringType is not null;
        object? value = attached
            ? (live is BindableObject b && bp is not null ? b.GetValue(bp) : bp?.DefaultValue)
            : LiveValue(live, bp, live?.GetType().GetProperty(id.Name, BindingFlags.Public | BindingFlags.Instance));
        if (live is null && bp is not null && !attached)
        {
            // No live object (an object inside a property element the owner does not expose): the default.
            value = bp.DefaultValue;
        }

        string valueSource;
        if (source is not null)
        {
            // {x:Null} is a value, not an expression.
            valueSource = source.StartsWith('{') && !IsNull(source) ? "expression" : "local";
        }
        else if (live is BindableObject o && bp is not null && o.IsSet(bp) && !item.Properties.Find(id).IsSet && FromStyle(o, bp))
        {
            // Set, but not by this element's XAML: by a style (its setters, triggers, visual states). Inheritance shows
            // as the style's. A value MAUI sets itself (IsEnabled, InputTransparent, from the handler) is a default (B18).
            valueSource = "style";
        }
        else if (item.Inherited is not null && live is BindableObject changed && bp is not null && changed.IsSet(bp) && !item.Properties.Find(id).IsSet && FromBaseClass(changed, bp))
        {
            // Not written in this document: an inherited element has it from the XAML or the code of its base class.
            valueSource = "inherited";
        }
        else
        {
            valueSource = item.Properties.Find(id).IsSet ? "local" : "default";
        }

        Type? editorType = EditorType(item, features, attached ? name : id.Name, type);
        XamlElement? element = item.PropertyElementObject(id);
        string? display = source ?? (valueSource == "default" && IsUnsetSentinel(id.Name, value) ? null : Display(value, type));
        // FontFamily is a string in MAUI: the families installed on this machine are offered (the font editor lists
        // them), and any other name (an app font's alias) is still taken.
        string[]? standard = StandardValues(type) ?? (!attached && id.Name == "FontFamily" && type == typeof(string) ? SystemFonts.Families : null);
        if (standard is not null && display is not null && display.EndsWith("AndExpand", StringComparison.Ordinal) && !standard.Contains(display, StringComparer.Ordinal))
        {
            standard = [.. standard, display];
        }

        return new PropertyRow(name, category, TypeName(type), display, IsReadOnly: false, valueSource, editorType is not null,
            standard, IsBindable: bp is { IsReadOnly: false }, item.PropertyElementMarkup(id), element?.Index ?? -1, element?.LocalName,
            IsSet: source is not null || item.Properties.Find(id).IsSet,
            ExtendedEditor: typeof(Extensibility.PropertyEditing.ExtendedPropertyValueEditor).IsAssignableFrom(editorType),
            FlagValues: FlagValues(type));
    }

    // A default that means "not set, the platform decides" (B18): a Button's Padding of NaN, a BorderWidth or
    // CornerRadius of -1. Shown empty rather than as the raw number.
    private static bool IsUnsetSentinel(string name, object? value) => value switch
    {
        Thickness t => double.IsNaN(t.Left) || double.IsNaN(t.Top) || double.IsNaN(t.Right) || double.IsNaN(t.Bottom),
        double d => double.IsNaN(d) || (d == -1 && name is "BorderWidth" or "CornerRadius"),
        int i => i == -1 && name is "CornerRadius",
        _ => false,
    };

    // BindableObject.GetContext(property).Values.GetSpecificity(): who set the value. Internal in MAUI (NT), so read
    // by reflection; when that fails, a set value is taken as a style's, as before.
    private static readonly MethodInfo? GetContextMethod = typeof(BindableObject).GetMethod("GetContext", BindingFlags.NonPublic | BindingFlags.Instance, [typeof(BindableProperty)]);

    // Whether the element's XAML or code set a value: not MAUI itself, which does it for some properties (B18).
    private static bool FromBaseClass(BindableObject o, BindableProperty bp)
    {
        try
        {
            object? context = GetContextMethod?.Invoke(o, [bp]);
            object? values = context?.GetType().GetField("Values")?.GetValue(context);
            object? specificity = values?.GetType().GetMethod("GetSpecificity", Type.EmptyTypes)?.Invoke(values, null);
            return specificity?.GetType().GetProperty("IsHandler")?.GetValue(specificity) is not true
                && !Equals(o.GetValue(bp), bp.DefaultValue);
        }
        catch (Exception e) when (e is TargetInvocationException or InvalidOperationException or ArgumentException or MemberAccessException)
        {
            return false;
        }
    }

    private static bool FromStyle(BindableObject o, BindableProperty bp)
    {
        try
        {
            object? context = GetContextMethod?.Invoke(o, [bp]);
            object? values = context?.GetType().GetField("Values")?.GetValue(context);
            object? specificity = values?.GetType().GetMethod("GetSpecificity", Type.EmptyTypes)?.Invoke(values, null);
            if (specificity is null)
            {
                return true;
            }

            Type t = specificity.GetType();
            bool Flag(string name) => t.GetProperty(name)?.GetValue(specificity) is true;
            if (Flag("IsHandler") || Flag("IsManual") || Flag("IsDefault"))
            {
                return false;
            }

            return t.GetProperty("StyleInfo")?.GetValue(specificity) is not ValueTuple<ushort, byte, byte, byte> style
                || style.Item1 != 0 || Flag("IsVsm") || t.GetProperty("TriggerIndex")?.GetValue(specificity) is ushort and not 0
                || Flag("IsDynamicResource") || Flag("IsBinding");
        }
        catch (Exception e) when (e is TargetInvocationException or InvalidOperationException or ArgumentException or MemberAccessException)
        {
            return true;
        }
    }

    /// <summary>For a [Flags] enumeration, the value of each name <see cref="StandardValues"/> lists, in its order; else null.</summary>
    /// <param name="type">The property's type.</param>
    /// <returns>The values, or null.</returns>
    public static long[]? FlagValues(Type type)
    {
        ArgumentNullException.ThrowIfNull(type);
        Type t = Nullable.GetUnderlyingType(type) ?? type;
        return t.IsEnum && t.IsDefined(typeof(FlagsAttribute), inherit: false)
            ? [.. Enum.GetNames(t).Select(n => Convert.ToInt64(Enum.Parse(t, n), System.Globalization.CultureInfo.InvariantCulture))]
            : null;
    }

    /// <summary>Whether a property's type is a collection of items (not text, not a template).</summary>
    private static bool IsCollection(Type type) =>
        type != typeof(string) && typeof(System.Collections.IEnumerable).IsAssignableFrom(type) && !typeof(ElementTemplate).IsAssignableFrom(type);

    // One instance per editor type: editors are stateless, and vendor constructors run once.
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Type, Extensibility.PropertyEditing.CategoryEditor> CategoryEditorInstances = [];

    /// <summary>
    /// The category editors of a component (<see cref="CategoryEditorAttribute"/> on its type or a base type, from the
    /// metadata tables or the type itself), one per category: the most derived type's first, a design assembly's before
    /// the built-in ones. Each takes over the listed properties of its category it consumes. A failing editor is
    /// reported and left out.
    /// </summary>
    /// <param name="item">The component.</param>
    /// <param name="features">The features.</param>
    /// <param name="rows">The component's listed rows (name and category).</param>
    /// <returns>The editors.</returns>
    public static CategoryEditorRow[] CategoryEditors(XamlModelItem item, FeatureHost features, IEnumerable<(string Name, string Category)> rows)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(features);
        ArgumentNullException.ThrowIfNull(rows);
        (string Name, string Category)[] listed = [.. rows];
        var result = new List<CategoryEditorRow>();
        foreach ((Extensibility.PropertyEditing.CategoryEditor editor, string category) in CategoryEditorsOf(item, features))
        {
            var taken = new List<string>();
            try
            {
                foreach ((string name, string rowCategory) in listed)
                {
                    if (rowCategory == category && !name.Contains('.', StringComparison.Ordinal) && editor.ConsumesProperty(PropertyIdentifier.Of(name)))
                    {
                        taken.Add(name);
                    }
                }
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                // A failing editor is left out entirely: its category lists every row.
                features.ReportFailure(editor.GetType(), e);
                continue;
            }

            result.Add(new CategoryEditorRow(editor.GetType().FullName ?? editor.GetType().Name, category, category, [.. taken]));
        }

        return [.. result];
    }

    /// <summary>Creates the view of a component's category editor (Phase 16d), or null; names the editor's type.</summary>
    /// <param name="item">The component.</param>
    /// <param name="features">The features.</param>
    /// <param name="id">The editor's id (<see cref="CategoryEditorRow.Id"/>).</param>
    /// <param name="provider">The category editor's type, or null when there is none.</param>
    /// <returns>The editor's view, or null.</returns>
    public static View? CreateCategoryEditor(XamlModelItem item, FeatureHost features, string id, out Type? provider)
    {
        provider = null;
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(features);
        foreach ((Extensibility.PropertyEditing.CategoryEditor editor, string _) in CategoryEditorsOf(item, features))
        {
            if ((editor.GetType().FullName ?? editor.GetType().Name) != id)
            {
                continue;
            }

            provider = editor.GetType();
            try
            {
                return editor.CreateEditor(item);
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                features.ReportFailure(editor.GetType(), e);
                return null;
            }
        }

        return null;
    }

    private static IEnumerable<(Extensibility.PropertyEditing.CategoryEditor Editor, string Category)> CategoryEditorsOf(XamlModelItem item, FeatureHost features)
    {
        var categories = new HashSet<string>(StringComparer.Ordinal);
        foreach (CategoryEditorAttribute attribute in features.GetAttributes<CategoryEditorAttribute>(item.ItemType, null))
        {
            Extensibility.PropertyEditing.CategoryEditor editor;
            string category;
            try
            {
                editor = CategoryEditorInstances.GetValue(attribute.EditorType, t => (Extensibility.PropertyEditing.CategoryEditor)Activator.CreateInstance(t)!);
                category = editor.TargetCategory;
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                features.ReportFailure(attribute.EditorType, e is TargetInvocationException { InnerException: { } inner } ? inner : e);
                continue;
            }

            if (categories.Add(category))
            {
                yield return (editor, category);
            }
        }
    }

    /// <summary>The value editor registered for a property: on the property, else on its value type; null when there is none.</summary>
    /// <param name="item">The element.</param>
    /// <param name="features">The features.</param>
    /// <param name="member">The property's member name (<c>WidthRequest</c>, or <c>Grid.Row</c> for an attached property).</param>
    /// <param name="valueType">The property's value type, or null when unknown.</param>
    /// <returns>The editor type, or null.</returns>
    public static Type? EditorType(XamlModelItem item, FeatureHost features, string member, Type? valueType)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(features);
        return features.GetAttributes<PropertyValueEditorAttribute>(item.ItemType, member).FirstOrDefault()?.EditorType
            ?? (valueType is null ? null : features.GetAttributes<PropertyValueEditorAttribute>(valueType, null).FirstOrDefault()?.EditorType);
    }

    private static IEnumerable<EventRow> Events(XamlModelItem item)
    {
        foreach (EventInfo e in item.ItemType.GetEvents(BindingFlags.Public | BindingFlags.Instance))
        {
            if (e.GetCustomAttribute<BrowsableAttribute>() is { Browsable: false } || e.GetCustomAttribute<ObsoleteAttribute>() is not null
                || e.GetCustomAttribute<EditorBrowsableAttribute>() is { State: EditorBrowsableState.Never })
            {
                continue;
            }

            yield return new EventRow(e.Name, "Events", item.Element.Attribute(e.Name)?.Value);
        }
    }

    private static bool IsNull(string source) =>
        System.Text.RegularExpressions.Regex.IsMatch(source, @"^\{\s*([A-Za-z_][\w.-]*:)?Null\s*\}$");

    private static bool Hidden(PropertyInfo p) =>
        p.GetCustomAttribute<BrowsableAttribute>() is { Browsable: false } || p.GetCustomAttribute<ObsoleteAttribute>() is not null
        || p.GetCustomAttribute<EditorBrowsableAttribute>() is { State: EditorBrowsableState.Never };

    /// <summary>Whether a property has a text form the grid edits: strings, numbers, enumerations and values with a converter from text.</summary>
    /// <param name="p">The property.</param>
    /// <returns>Whether it is editable as text.</returns>
    public static bool IsEditable(PropertyInfo p)
    {
        ArgumentNullException.ThrowIfNull(p);
        if (p.SetMethod is not { IsPublic: true } || p.GetIndexParameters().Length > 0 || Hidden(p))
        {
            return false;
        }

        Type t = Nullable.GetUnderlyingType(p.PropertyType) ?? p.PropertyType;
        if (t == typeof(string) || t == typeof(object) || t.IsPrimitive || t.IsEnum || t == typeof(decimal) || t == typeof(DateTime) || t == typeof(TimeSpan))
        {
            return true;
        }

        if (typeof(System.Collections.IEnumerable).IsAssignableFrom(t) || typeof(DataTemplate).IsAssignableFrom(t) || typeof(ControlTemplate).IsAssignableFrom(t)
            || t == typeof(Style) || typeof(BindingBase).IsAssignableFrom(t) || t == typeof(ResourceDictionary) || typeof(Delegate).IsAssignableFrom(t))
        {
            return false;
        }

        // A converter on the property (FontSize's) or its type (Thickness, Color, LayoutOptions, Brush, ImageSource).
        if (p.GetCustomAttribute<TypeConverterAttribute>() is { } attribute && Type.GetType(attribute.ConverterTypeName) is { } converterType
            && Activator.CreateInstance(converterType) is TypeConverter own)
        {
            return own.CanConvertFrom(typeof(string));
        }

        return TypeDescriptor.GetConverter(t).CanConvertFrom(typeof(string));
    }

    // An object value that also has a text form (a Shadow, a Clip's Geometry): "New" writes it as an element. Colors,
    // brushes and image sources have pickers of their own, and keyboards and fonts are named values.
    private static bool IsCreatableObject(PropertyInfo p) =>
        p.SetMethod is { IsPublic: true } && (p.PropertyType == typeof(Shadow) || typeof(Microsoft.Maui.Controls.Shapes.Geometry).IsAssignableFrom(p.PropertyType));

    // A property whose value is an object without a text form (Shadow, Clip, Style).
    private static bool IsObjectValued(PropertyInfo p)
    {
        if (p.SetMethod is not { IsPublic: true } || p.GetIndexParameters().Length > 0 || Hidden(p))
        {
            return false;
        }

        // Shadow, Geometry and the like are Elements in MAUI; views (a ContentView's Content, a Border's content) are
        // children the outline edits, not values.
        Type t = p.PropertyType;
        return t.IsClass && t != typeof(string)
            && !typeof(System.Collections.IEnumerable).IsAssignableFrom(t) && !typeof(ElementTemplate).IsAssignableFrom(t)
            && !typeof(BindingBase).IsAssignableFrom(t) && t != typeof(ResourceDictionary) && !typeof(Delegate).IsAssignableFrom(t)
            && !typeof(IView).IsAssignableFrom(t) && !typeof(Page).IsAssignableFrom(t);
    }

    private static string Category(string name, Type type)
    {
        if (CommonNames.Contains(name))
        {
            return "Common";
        }

        if (LayoutNames.Contains(name))
        {
            return "Layout";
        }

        if (TransformNames.Contains(name))
        {
            return "Transform";
        }

        Type t = Nullable.GetUnderlyingType(type) ?? type;
        if (typeof(Brush).IsAssignableFrom(t) || t == typeof(Color))
        {
            return "Brush";
        }

        if (name.StartsWith("Font", StringComparison.Ordinal) || TextNames.Contains(name))
        {
            return "Text";
        }

        if (AppearanceNames.Contains(name) || name.StartsWith("Border", StringComparison.Ordinal) || name.StartsWith("Stroke", StringComparison.Ordinal)
            || name is "CornerRadius" or "Fill" or "Aspect")
        {
            return "Appearance";
        }

        return "Miscellaneous";
    }

    private static int CategoryOrder(string category) => category switch
    {
        "Common" => 0,
        "Layout" => 1,
        "Brush" => 2,
        "Appearance" => 3,
        "Text" => 4,
        "Transform" => 5,
        "Accessibility" => 6,
        _ => 7,
    };

    /// <summary>A type's name as the grid shows it (<c>Int32?</c> for a nullable).</summary>
    /// <param name="type">The type.</param>
    /// <returns>The name.</returns>
    public static string TypeName(Type type)
    {
        ArgumentNullException.ThrowIfNull(type);
        return Nullable.GetUnderlyingType(type) is { } inner ? inner.Name + "?" : type.Name;
    }

    /// <summary>A live value as the grid shows it, in its XAML spelling; null for none.</summary>
    /// <param name="value">The value.</param>
    /// <param name="type">The property's type.</param>
    /// <returns>The text, or null.</returns>
    public static string? Display(object? value, Type type)
    {
        ArgumentNullException.ThrowIfNull(type);
        switch (value)
        {
            case null:
                return null;
            case LayoutOptions options:
                return options.Alignment.ToString() + (options.Expands ? "AndExpand" : string.Empty);
            case SolidColorBrush { Color: { } color }:
                return color.ToArgbHex(includeAlpha: true);
            case SolidColorBrush:
                return null;
            case Brush brush:
                return brush.GetType().Name;
            case FileImageSource file:
                return file.File;
            case UriImageSource uri:
                return uri.Uri?.OriginalString;
            case FontImageSource font:
                return font.Glyph;
            case ImageSource source:
                return source.GetType().Name;
            case GridLength length:
                return length.IsAuto ? "Auto" : length.IsStar ? (length.Value == 1 ? "*" : $"{length.Value.ToString(CultureInfo.InvariantCulture)}*") : length.Value.ToString(CultureInfo.InvariantCulture);
            case DateTime date:
                return date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            case TimeSpan time:
                return time.ToString("c", CultureInfo.InvariantCulture);
            case Keyboard:
                return KeyboardName(value);
            case IVisual visual:
                // The names VisualTypeConverter reads (B18), not the marker's type name.
                return visual == VisualMarker.MatchParent ? "MatchParent" : visual == VisualMarker.Default ? "Default"
                    : visual.GetType().Name;
        }

        if (value.GetType().IsClass && value is not string && !HasTextForm(value.GetType()))
        {
            return value.GetType().Name;
        }

        try
        {
            return XamlModelItem.ToXaml(value);
        }
        catch (Exception e) when (e is NotSupportedException or InvalidCastException or ArgumentException)
        {
            return value.ToString();
        }
    }

    private static bool HasTextForm(Type t) => TypeDescriptor.GetConverter(t) is { } c && c.CanConvertTo(typeof(string)) && c.GetType() != typeof(TypeConverter);

    private static string KeyboardName(object keyboard) =>
        typeof(Keyboard).GetProperties(BindingFlags.Public | BindingFlags.Static).FirstOrDefault(p => p.PropertyType == typeof(Keyboard) && ReferenceEquals(p.GetValue(null), keyboard))?.Name
        ?? "Default";

    /// <summary>The values the property grid offers for a type (enumerations, booleans, layout options, keyboards), or null.</summary>
    /// <param name="type">The property's type.</param>
    /// <returns>The values, or null.</returns>
    public static string[]? StandardValues(Type type)
    {
        ArgumentNullException.ThrowIfNull(type);
        Type t = Nullable.GetUnderlyingType(type) ?? type;
        if (t == typeof(bool))
        {
            return ["True", "False"];
        }

        if (t == typeof(LayoutOptions))
        {
            return LayoutOptionNames;
        }

        if (t == typeof(Keyboard))
        {
            return [.. typeof(Keyboard).GetProperties(BindingFlags.Public | BindingFlags.Static).Where(p => p.PropertyType == typeof(Keyboard)).Select(p => p.Name).Order(StringComparer.Ordinal)];
        }

        return t.IsEnum ? Enum.GetNames(t) : null;
    }
}
