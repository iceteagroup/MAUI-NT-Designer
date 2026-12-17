// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;
using System.Reflection;
using MauiNT.Designer.Core.Hosting;

namespace MauiNT.Designer.SurfaceHost;

/// <summary>A toolbox item the host found, with its type (for the filters of the context it is offered in).</summary>
/// <param name="Type">The element's type.</param>
/// <param name="Item">The item as the server gets it.</param>
internal sealed record ToolboxEntry(Type Type, HostToolboxType Item);

/// <summary>
/// What decides whether a type is a toolbox item and where it is available, the same in the WinForms, WPF and MAUI
/// designers (as Visual Studio does): <see cref="ToolboxItemAttribute"/>, the attributes that hide a type from
/// designers, and <see cref="ToolboxItemFilterAttribute"/>.
/// </summary>
internal static class ToolboxRules
{
    /// <summary>
    /// The elements the designer offers although MAUI marks them <c>[ToolboxItem(false)]</c>, with their category and the
    /// root they require: MenuItem, a command in a Shell's flyout. MAUI hides MenuItem because ToolbarItem, MenuFlyoutItem
    /// and SwipeItem derive from it, and a filter on it would be inherited by them, so the designer gives it its own
    /// here, for that type only.
    /// </summary>
    internal static readonly IReadOnlyDictionary<Type, (string Category, string RequiredFilter)> DesignerItems = new Dictionary<Type, (string, string)>
    {
        [typeof(Microsoft.Maui.Controls.MenuItem)] = ("Shell", "Microsoft.Maui.Controls.Shell"),
    };

    /// <summary>
    /// Whether a creatable element is a toolbox item by its <see cref="ToolboxItemAttribute"/>: the nearest declaration
    /// on the type or a base type decides; <c>[ToolboxItem(false)]</c> hides it, <c>[ToolboxItem(true)]</c> shows it. A
    /// <c>[ToolboxItem(false)]</c> inherited from another assembly does not hide: MAUI marks its base classes (such as
    /// TemplatedView) false, yet the controls others derive from them are items. Without a deciding declaration a view
    /// is an item (a third-party or project control); any other element (a Shell item, a toolbar item) only with
    /// <c>[ToolboxItem(true)]</c>, since spans, gradient stops or gesture recognizers are no toolbox items.
    /// </summary>
    public static bool InToolbox(Type type)
    {
        if (DesignerItems.ContainsKey(type))
        {
            return true;
        }

        for (Type? t = type; t is not null; t = t.BaseType)
        {
            CustomAttributeData? attribute;
            try
            {
                attribute = t.GetCustomAttributesData().FirstOrDefault(a => a.AttributeType.FullName == typeof(ToolboxItemAttribute).FullName);
            }
            catch (Exception e) when (e is FileNotFoundException or FileLoadException or TypeLoadException or CustomAttributeFormatException)
            {
                break;
            }

            if (attribute is null)
            {
                continue;
            }

            // [ToolboxItem(false)]; [ToolboxItem(true)] and [ToolboxItem(typeof(...))] or a type name show the type.
            bool hidden = attribute.ConstructorArguments is [{ Value: false }];
            if (!hidden)
            {
                return true;
            }

            if (t == type || t.Assembly == type.Assembly)
            {
                return false;
            }

            break;
        }

        return typeof(View).IsAssignableFrom(type);
    }

    /// <summary>
    /// Whether a type is hidden from designers by its own declarations (read by name, so any assembly's attributes
    /// count): <c>[Obsolete]</c>, <c>[Browsable(false)]</c>, <c>[EditorBrowsable(Never)]</c> or
    /// <c>[DesignTimeVisible(false)]</c>.
    /// </summary>
    public static bool Hidden(Type type)
    {
        IList<CustomAttributeData> attributes;
        try
        {
            attributes = type.GetCustomAttributesData();
        }
        catch (Exception e) when (e is FileNotFoundException or FileLoadException or TypeLoadException or CustomAttributeFormatException)
        {
            return false;
        }

        foreach (CustomAttributeData a in attributes)
        {
            object? value = a.ConstructorArguments.Count == 1 ? a.ConstructorArguments[0].Value : null;
            bool hidden = a.AttributeType.Name switch
            {
                "ObsoleteAttribute" => true,
                "BrowsableAttribute" or "DesignTimeVisibleAttribute" => value is false,
                "EditorBrowsableAttribute" => value is int state && state == (int)EditorBrowsableState.Never,
                _ => false,
            };
            if (hidden)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Whether an item is available in a context (the element items would be added to), by their
    /// <see cref="ToolboxItemFilterAttribute"/>s matched by filter string, as Visual Studio's toolbox does: a
    /// <c>Require</c> filter on either side needs the same string on the other, a <c>Prevent</c> filter on either side
    /// refuses it when the other has the string, <c>Allow</c> only names a string; a <c>Custom</c> filter of the
    /// context, or one of the item's whose string the context has too, leaves it to the designer
    /// (<paramref name="custom"/>). Without a context everything is.
    /// </summary>
    /// <param name="item">The item's type.</param>
    /// <param name="context">The type of the element items would be added to, whose filters are the designer's.</param>
    /// <param name="custom">The designer's answer for a custom filter: whether the context takes the type.</param>
    public static bool Supported(Type item, Type? context, Func<Type, bool>? custom = null)
    {
        if (context is null)
        {
            return true;
        }

        ToolboxItemFilterAttribute[] own = FiltersOf(item);
        ToolboxItemFilterAttribute[] designer = FiltersOf(context);
        if (Violates(designer, own) || Violates(own, designer))
        {
            return false;
        }

        bool ask = designer.Any(d => d.FilterType == ToolboxItemFilterType.Custom)
            || own.Any(f => f.FilterType == ToolboxItemFilterType.Custom && Has(designer, f.FilterString));
        return !ask || (custom?.Invoke(item) ?? true);

        // A Require filter of one side the other lacks, or a Prevent filter of one side the other has.
        static bool Violates(ToolboxItemFilterAttribute[] filters, ToolboxItemFilterAttribute[] other) =>
            filters.Any(f => (f.FilterType == ToolboxItemFilterType.Require && !Has(other, f.FilterString))
                || (f.FilterType == ToolboxItemFilterType.Prevent && Has(other, f.FilterString)));

        static bool Has(ToolboxItemFilterAttribute[] filters, string filter) =>
            filters.Any(f => string.Equals(f.FilterString, filter, StringComparison.Ordinal));
    }

    /// <summary>A type's toolbox item filters, its base types' included.</summary>
    public static ToolboxItemFilterAttribute[] FiltersOf(Type type)
    {
        try
        {
            ToolboxItemFilterAttribute[] filters = [.. type.GetCustomAttributes<ToolboxItemFilterAttribute>(inherit: true)];
            return DesignerItems.TryGetValue(type, out var own) ? [.. filters, new ToolboxItemFilterAttribute(own.RequiredFilter, ToolboxItemFilterType.Require)] : filters;
        }
        catch (Exception e) when (e is FileNotFoundException or FileLoadException or TypeLoadException or CustomAttributeFormatException)
        {
            return [];
        }
    }
}
