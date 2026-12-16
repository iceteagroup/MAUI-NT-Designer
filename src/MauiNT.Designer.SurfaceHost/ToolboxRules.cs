// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;
using System.Reflection;
using MauiNT.Designer.Core.Hosting;

namespace MauiNT.Designer.SurfaceHost;

/// <summary>A toolbox item the host found, with its type (for the filters of the document it is offered in).</summary>
/// <param name="Type">The element's type.</param>
/// <param name="Item">The item as the server gets it.</param>
internal sealed record ToolboxEntry(Type Type, HostToolboxType Item);

/// <summary>
/// What decides whether a type is a toolbox item and where, as in Visual Studio: <see cref="ToolboxItemAttribute"/> and
/// <see cref="ToolboxItemFilterAttribute"/>, both read with inheritance.
/// </summary>
internal static class ToolboxRules
{
    /// <summary>
    /// Whether a creatable element is a toolbox item by its <see cref="ToolboxItemAttribute"/>: <c>[ToolboxItem(false)]</c>
    /// hides it. A view without the attribute is one (a third-party or project control, as in WinForms); any other
    /// element (a Shell item, a toolbar item, a page) only with <c>[ToolboxItem(true)]</c>, since spans, gradient stops
    /// or gesture recognizers are no toolbox items.
    /// </summary>
    public static bool InToolbox(Type type)
    {
        ToolboxItemAttribute? item;
        try
        {
            item = type.GetCustomAttribute<ToolboxItemAttribute>(inherit: true);
        }
        catch (Exception e) when (e is FileNotFoundException or FileLoadException or TypeLoadException or CustomAttributeFormatException)
        {
            item = null;
        }

        return item is null ? typeof(View).IsAssignableFrom(type) : item.ToolboxItemTypeName.Length > 0;
    }

    /// <summary>
    /// Whether an item is supported by the designer of a document whose root is a <paramref name="root"/>, by their
    /// <see cref="ToolboxItemFilterAttribute"/>s matched by filter string, as Visual Studio's toolbox does: a
    /// <c>Require</c> filter on either side needs the same string on the other, a <c>Prevent</c> filter on either side
    /// excludes it, <c>Allow</c> only names a string; a <c>Custom</c> filter of the designer, or one of the item's that the
    /// designer has too, leaves it to the designer (<paramref name="custom"/>). Without a root everything is.
    /// </summary>
    /// <param name="item">The item's type.</param>
    /// <param name="root">The type of the document's root element, whose filters are the designer's.</param>
    /// <param name="custom">The designer's answer for a custom filter: whether the root takes the type.</param>
    public static bool Supported(Type item, Type? root, Func<Type, bool>? custom = null)
    {
        if (root is null)
        {
            return true;
        }

        ToolboxItemFilterAttribute[] own = FiltersOf(item);
        ToolboxItemFilterAttribute[] designer = FiltersOf(root);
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
            return [.. type.GetCustomAttributes<ToolboxItemFilterAttribute>(inherit: true)];
        }
        catch (Exception e) when (e is FileNotFoundException or FileLoadException or TypeLoadException or CustomAttributeFormatException)
        {
            return [];
        }
    }
}
