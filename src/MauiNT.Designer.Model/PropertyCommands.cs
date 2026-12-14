// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;
using System.Reflection;
using MauiNT.Designer.Extensibility.Model;
using Microsoft.Maui;
using Microsoft.Maui.Controls;

namespace MauiNT.Designer.Model;

/// <summary>A type "New" offers: its id (assembly name and full name) and its name.</summary>
/// <param name="TypeId">The id.</param>
/// <param name="Name">The name.</param>
public sealed record NewType(string TypeId, string Name);

/// <summary>
/// The property grid's commands beyond setting text: Convert to Local Value (the live value written in place of a
/// style's or a binding's) and "New" (an object written as a property element: a Shadow, a gradient brush, a geometry).
/// </summary>
public static class PropertyCommands
{
    /// <summary>Writes the current (live) value of a property as its local value.</summary>
    /// <param name="items">The elements.</param>
    /// <param name="features">The features.</param>
    /// <param name="name">The property name as listed.</param>
    public static void ConvertToLocal(IReadOnlyList<XamlModelItem> items, FeatureHost features, string name)
    {
        ArgumentNullException.ThrowIfNull(items);
        foreach (XamlModelItem item in items)
        {
            (PropertyIdentifier id, Type type, TypeConverter? _) = PropertyWriter.Resolve(item, features, name)
                ?? throw new ArgumentException($"{item.ItemType.Name} has no settable property '{name}'.", nameof(name));
            object? live = PropertyGrid.LiveObject(item);
            if (live is null)
            {
                throw new ArgumentException($"The current value of {name} is not known: the element is not on the surface.", nameof(items));
            }

            object? value = live is BindableObject b && XamlModelItem.BindablePropertyOf(id.DeclaringType ?? live.GetType(), id.Name) is { } bp ? b.GetValue(bp)
                : id.DeclaringType is null ? live.GetType().GetProperty(id.Name)?.GetValue(live)
                : null;
            string? text = value switch
            {
                null => null,
                SolidColorBrush or LayoutOptions or string => PropertyGrid.Display(value, type),
                Brush => null,
                _ when value.GetType().IsClass && !(TypeDescriptor.GetConverter(value) is { } c && c.CanConvertFrom(typeof(string)) && c.GetType() != typeof(TypeConverter)) => null,
                _ => PropertyGrid.Display(value, type == typeof(object) ? value.GetType() : type),
            };
            if (text is null || text == value?.GetType().Name && value is not string)
            {
                throw new ArgumentException(value is null
                    ? $"{name} has no current value to keep."
                    : $"The current value of {name} ({value.GetType().Name}) has no text form; set it in the XAML.", nameof(name));
            }

            PropertyWriter.Set([item], features, name, text);
        }
    }

    /// <summary>The types "New" offers for a property: creatable MAUI types (and the project's) its value can be.</summary>
    /// <param name="item">The element.</param>
    /// <param name="features">The features.</param>
    /// <param name="name">The property name.</param>
    /// <param name="assemblies">The project's assemblies.</param>
    /// <returns>The types, the one named like the property and the property's own type first.</returns>
    public static NewType[] NewTypes(XamlModelItem item, FeatureHost features, string name, IEnumerable<Assembly> assemblies)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(assemblies);
        Type target = PropertyType(item, features, name);
        // An object property (CommandParameter, a ContentView's Content) takes any view; offer views rather than every class.
        Type wanted = target == typeof(object) ? typeof(View) : target;
        var types = new List<Type>();
        foreach (Assembly assembly in new[] { typeof(View).Assembly }.Concat(assemblies).Distinct())
        {
            Type[] exported;
            try
            {
                exported = assembly.GetExportedTypes();
            }
            catch (Exception e) when (e is ReflectionTypeLoadException or NotSupportedException or FileNotFoundException)
            {
                continue;
            }

            bool framework = assembly == typeof(View).Assembly;
            types.AddRange(exported.Where(t => IsCreatable(t, wanted) && (!framework || MauiTypes.IsMauiType(t))));
        }

        return [.. types.Distinct()
            .OrderBy(t => t.Name == name ? 0 : t == target ? 1 : 2)
            .ThenBy(t => t.Name, StringComparer.Ordinal)
            .ThenBy(t => t.FullName, StringComparer.Ordinal)
            .Select(t => new NewType(TypeId(t), t.Name))];
    }

    /// <summary>A type's id: its assembly's name and its full name.</summary>
    /// <param name="type">The type.</param>
    /// <returns>The id.</returns>
    public static string TypeId(Type type)
    {
        ArgumentNullException.ThrowIfNull(type);
        return $"{type.Assembly.GetName().Name}:{type.FullName}";
    }

    /// <summary>Resolves a type id among MAUI's, the given and the loaded assemblies.</summary>
    /// <param name="typeId">The id.</param>
    /// <param name="assemblies">The project's assemblies.</param>
    /// <returns>The type, or null.</returns>
    public static Type? ResolveTypeId(string typeId, IEnumerable<Assembly> assemblies)
    {
        ArgumentNullException.ThrowIfNull(typeId);
        int colon = typeId.IndexOf(':', StringComparison.Ordinal);
        if (colon <= 0)
        {
            return null;
        }

        string assemblyName = typeId[..colon];
        string fullName = typeId[(colon + 1)..];
        return new[] { typeof(View).Assembly }.Concat(assemblies).Concat(AppDomain.CurrentDomain.GetAssemblies())
            .Where(a => a.GetName().Name == assemblyName)
            .Select(a => a.GetType(fullName, throwOnError: false))
            .FirstOrDefault(t => t is not null);
    }

    /// <summary>Writes a new object of a type as a property's value: a property element with the empty object.</summary>
    /// <param name="items">The elements.</param>
    /// <param name="features">The features.</param>
    /// <param name="name">The property name.</param>
    /// <param name="type">The object's type.</param>
    public static void New(IReadOnlyList<XamlModelItem> items, FeatureHost features, string name, Type type)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(type);
        foreach (XamlModelItem item in items)
        {
            (PropertyIdentifier id, Type target, TypeConverter? _) = PropertyWriter.Resolve(item, features, name)
                ?? throw new ArgumentException($"{item.ItemType.Name} has no settable property '{name}'.", nameof(name));
            // An attached property is written with its owner's name (<FlyoutBase.ContextFlyout>), which MAUI's own
            // types share the element's namespace for.
            if (id.DeclaringType is { } owner && (!MauiTypes.IsMauiType(owner) || item.Service.PrefixFor(owner) != item.Element.Prefix))
            {
                throw new ArgumentException($"{name} cannot be written as a property element here.", nameof(name));
            }

            if (!IsCreatable(type, target))
            {
                throw new ArgumentException($"A {type.Name} cannot be the value of {name}.", nameof(type));
            }

            string prefix = item.Service.PrefixFor(type);
            item.SetPropertyElement(id, prefix.Length == 0 ? $"<{type.Name}/>" : $"<{prefix}:{type.Name}/>");
        }
    }

    private static Type PropertyType(XamlModelItem item, FeatureHost features, string name) =>
        PropertyWriter.Resolve(item, features, name)?.Type
        ?? throw new ArgumentException($"{item.ItemType.Name} has no settable property '{name}'.", nameof(name));

    private static bool IsCreatable(Type t, Type target) =>
        t.IsPublic && t.IsClass && !t.IsAbstract && !t.IsGenericTypeDefinition && target.IsAssignableFrom(t)
        && t.GetConstructor(Type.EmptyTypes) is not null
        && t.GetCustomAttribute<ObsoleteAttribute>() is null
        && t.GetCustomAttribute<EditorBrowsableAttribute>() is not { State: EditorBrowsableState.Never }
        && t.GetCustomAttribute<BrowsableAttribute>() is not { Browsable: false }
        && !typeof(Page).IsAssignableFrom(t) && !typeof(Window).IsAssignableFrom(t);
}
