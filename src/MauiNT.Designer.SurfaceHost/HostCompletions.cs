// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Reflection;
using MauiNT.Designer.Core.Hosting;
using MauiNT.Designer.Model;

namespace MauiNT.Designer.SurfaceHost;

/// <summary>
/// The type side of XAML completion (Phase 16f), answered in the surface host, which has MAUI and the project's code:
/// the attributes an element type takes (settable properties and events), the attached properties its parent's type
/// owns and those any element takes (MAUI's semantic, automation and tooltip properties, MAUI NT's
/// <c>MgSemanticProperties</c>), and the standard values of a property. Types come by XAML namespace and name, as the
/// text writes them. Call on the UI thread.
/// </summary>
internal static class HostCompletions
{
    // The owners of attached properties every element takes, whatever its parent.
    private static readonly Type[] EveryElement =
    [
        typeof(SemanticProperties),
        typeof(AutomationProperties),
        typeof(ToolTipProperties),
        typeof(FlyoutBase),
        typeof(Microsoft.Maui.Platform.MauiGraphics.MgSemanticProperties),
    ];

    /// <summary>Answers a completion question; an unknown type answers nothing.</summary>
    public static HostCompletion[] Answer(HostCompletionQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);
        try
        {
            return Members(query);
        }
        catch (Exception e) when (e is FileNotFoundException or FileLoadException or BadImageFormatException or TypeLoadException or MissingMemberException or NotSupportedException)
        {
            // A project type whose members cannot be read (a missing dependency): nothing to offer.
            return [];
        }
    }

    private static HostCompletion[] Members(HostCompletionQuery query)
    {
        Type? element = Resolve(query.ElementNamespace, query.ElementName);
        if (query.Values)
        {
            Type? owner = query.OwnerName is null ? null : Resolve(query.OwnerNamespace ?? MauiTypes.MauiNamespace, query.OwnerName);
            Type? type = query.Property is null ? null
                : query.OwnerName is not null ? (owner is null ? null : AttachedType(owner, query.Property))
                : element?.GetProperties(BindingFlags.Public | BindingFlags.Instance).FirstOrDefault(p => p.Name == query.Property)?.PropertyType;
            return type is null ? [] : [.. Values(type).Select(v => new HostCompletion("value", v))];
        }

        var items = new List<HostCompletion>();
        if (element is not null)
        {
            items.AddRange(element.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Where(p => p.GetIndexParameters().Length == 0 && p.SetMethod is { IsPublic: true })
                .Select(p => p.Name)
                .Distinct(StringComparer.Ordinal)
                .Select(name => new HostCompletion("property", name)));
            items.AddRange(element.GetEvents(BindingFlags.Public | BindingFlags.Instance)
                .Select(e => e.Name)
                .Distinct(StringComparer.Ordinal)
                .Select(name => new HostCompletion("event", name)));
        }

        // The parent's attached properties (Grid.Row, AbsoluteLayout.LayoutBounds, FlexLayout.Grow), its base types' too.
        Type? parent = query.ParentName is null ? null : Resolve(query.ParentNamespace ?? MauiTypes.MauiNamespace, query.ParentName);
        var owners = new List<Type>();
        for (Type? t = parent; t is not null && typeof(Element).IsAssignableFrom(t) && t != typeof(View) && t != typeof(Element); t = t.BaseType)
        {
            owners.Add(t);
        }

        if (element is null || typeof(VisualElement).IsAssignableFrom(element))
        {
            owners.AddRange(EveryElement);
        }

        foreach (Type owner in owners.Distinct())
        {
            string ns = NamespaceOf(owner);
            items.AddRange(AttachedOf(owner).Select(name => new HostCompletion("attached", name, ns, owner.Name)));
        }

        return [.. items];
    }

    private static Type? Resolve(string ns, string name) => MauiTypes.Resolve(ns, name, MauiXamlLoader.LocalAssembly);

    /// <summary>
    /// The XAML namespace a type is written in: MAUI's for the types it maps (<c>[XmlnsDefinition]</c>), else another
    /// mapped URI, else its <c>clr-namespace</c> (MAUI NT's <c>MgSemanticProperties</c>).
    /// </summary>
    internal static string NamespaceOf(Type type)
    {
        string[] uris = MauiTypes.XmlnsUris(type);
        if (uris.Contains(MauiTypes.MauiNamespace, StringComparer.Ordinal))
        {
            return MauiTypes.MauiNamespace;
        }

        return uris.FirstOrDefault(u => u != MauiTypes.MauiGlobalNamespace) ?? $"clr-namespace:{type.Namespace};assembly={type.Assembly.GetName().Name}";
    }

    /// <summary>
    /// The attached properties a type declares itself: a public static <c>{Name}Property</c> field holding a
    /// <see cref="BindableProperty"/>, with a public static <c>Set{Name}</c> (or a <c>Get{Name}</c>, for collections).
    /// </summary>
    internal static IEnumerable<string> AttachedOf(Type type) =>
        type.GetFields(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .Where(f => f.FieldType == typeof(BindableProperty) && f.Name.Length > "Property".Length && f.Name.EndsWith("Property", StringComparison.Ordinal))
            .Select(f => f.Name[..^"Property".Length])
            .Where(name => Accessor(type, "Set" + name, 2) is not null)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal);

    private static MethodInfo? Accessor(Type type, string name, int parameters) =>
        type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .FirstOrDefault(m => m.Name == name && m.GetParameters().Length == parameters && typeof(BindableObject).IsAssignableFrom(m.GetParameters()[0].ParameterType));

    private static Type? AttachedType(Type owner, string name)
    {
        for (Type? t = owner; t is not null; t = t.BaseType)
        {
            if (Accessor(t, "Get" + name, 1) is { } getter)
            {
                return getter.ReturnType;
            }
        }

        return null;
    }

    // The property grid's standard values (enumerations, booleans, layout options, keyboards), and the named colours.
    private static IEnumerable<string> Values(Type type)
    {
        Type t = Nullable.GetUnderlyingType(type) ?? type;
        if (PropertyGrid.StandardValues(type) is { } values)
        {
            // Not the obsolete ones (LayoutOptions.StartAndExpand), which the property grid still reads back.
            return values.Where(v => t.GetMember(v, BindingFlags.Public | BindingFlags.Static).FirstOrDefault()?.GetCustomAttribute<ObsoleteAttribute>() is null);
        }

        if (t == typeof(Color) || typeof(Brush).IsAssignableFrom(t))
        {
            return typeof(Colors).GetFields(BindingFlags.Public | BindingFlags.Static).Where(f => f.FieldType == typeof(Color)).Select(f => f.Name).Order(StringComparer.Ordinal);
        }

        return [];
    }
}
