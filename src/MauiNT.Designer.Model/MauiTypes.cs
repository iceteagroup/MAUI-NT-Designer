// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Reflection;
using Microsoft.Maui.Controls;

namespace MauiNT.Designer.Model;

/// <summary>
/// MAUI's XAML type names: the type of an element by XML namespace and name (MAUI's own namespaces, a
/// <c>clr-namespace</c> or <c>using:</c> name, or a namespace an assembly maps with <c>[XmlnsDefinition]</c>), and the
/// namespaces a type can be written in.
/// </summary>
public static class MauiTypes
{
    /// <summary>The MAUI XAML namespace.</summary>
    public const string MauiNamespace = "http://schemas.microsoft.com/dotnet/2021/maui";

    /// <summary>MAUI's global XAML namespace (implicit xmlns).</summary>
    public const string MauiGlobalNamespace = "http://schemas.microsoft.com/dotnet/maui/global";

    private static readonly Assembly ControlsAssembly = typeof(Button).Assembly;

    /// <summary>Whether a type is one of MAUI's own, written in MAUI's XAML namespace.</summary>
    /// <param name="type">The type.</param>
    /// <returns>True for the types of Microsoft.Maui.Controls (and its Shapes).</returns>
    public static bool IsMauiType(Type type)
    {
        ArgumentNullException.ThrowIfNull(type);
        return type.Assembly == ControlsAssembly && type.Namespace is "Microsoft.Maui.Controls" or "Microsoft.Maui.Controls.Shapes";
    }

    /// <summary>
    /// The runtime name property of a type (MAUI's internal <c>[RuntimeNameProperty]</c>: a VisualState's
    /// <c>Name</c>), which <c>x:Name</c> also sets and which names the element, or null.
    /// </summary>
    /// <param name="type">The type.</param>
    /// <returns>The property name, or null.</returns>
    public static string? RuntimeNameProperty(Type type)
    {
        ArgumentNullException.ThrowIfNull(type);
        object? attribute = type.GetCustomAttributes(inherit: true).FirstOrDefault(a => a.GetType().Name == "RuntimeNamePropertyAttribute");
        return attribute?.GetType().GetProperty("Name")?.GetValue(attribute) as string;
    }

    /// <summary>Resolves a type by XML namespace and local name, or null.</summary>
    /// <param name="ns">The XML namespace (null for MAUI's).</param>
    /// <param name="name">The local name.</param>
    /// <param name="localAssembly">The project's assembly, for <c>clr-namespace</c> names without an assembly.</param>
    /// <returns>The type, or null.</returns>
    public static Type? Resolve(string? ns, string name, Assembly? localAssembly = null)
    {
        ArgumentNullException.ThrowIfNull(name);
        return Resolve(ns, name, localAssembly, depth: 0);
    }

    private static Type? Resolve(string? ns, string name, Assembly? localAssembly, int depth)
    {
        if (ns is null or MauiNamespace or MauiGlobalNamespace)
        {
            Type? builtIn = ControlsAssembly.GetType("Microsoft.Maui.Controls." + name)
                ?? ControlsAssembly.GetType("Microsoft.Maui.Controls.Shapes." + name);
            if (builtIn is not null || ns is null)
            {
                return builtIn;
            }
        }

        if (ns.StartsWith("clr-namespace:", StringComparison.Ordinal) || ns.StartsWith("using:", StringComparison.Ordinal))
        {
            string body = ns[(ns.IndexOf(':', StringComparison.Ordinal) + 1)..];
            string[] parts = body.Split(';');
            string? assemblyName = parts.Skip(1).FirstOrDefault(p => p.StartsWith("assembly=", StringComparison.Ordinal))?["assembly=".Length..];
            Assembly? assembly = assemblyName is null ? localAssembly : Find(assemblyName);
            return assembly?.GetType($"{parts[0]}.{name}");
        }

        // [XmlnsDefinition] mappings; the global namespace aggregates other XML namespaces (one level is enough).
        foreach ((Assembly assembly, XmlnsDefinitionAttribute definition) in Definitions(localAssembly).Where(d => d.Definition.XmlNamespace == ns))
        {
            Type? mapped = definition.Target.StartsWith("http", StringComparison.Ordinal)
                ? (depth == 0 && definition.Target != ns ? Resolve(definition.Target, name, localAssembly, depth + 1) : null)
                : (definition.AssemblyName is { Length: > 0 } assemblyName ? Find(assemblyName) : assembly)?.GetType($"{definition.Target}.{name}");
            if (mapped is not null)
            {
                return mapped;
            }
        }

        return null;
    }

    /// <summary>The XML namespaces an assembly maps a type's CLR namespace to (<c>[XmlnsDefinition]</c>), global ones last.</summary>
    /// <param name="type">The type.</param>
    /// <returns>The namespaces.</returns>
    public static string[] XmlnsUris(Type type)
    {
        ArgumentNullException.ThrowIfNull(type);
        try
        {
            return [.. type.Assembly.GetCustomAttributes<XmlnsDefinitionAttribute>()
                .Where(d => d.Target == type.Namespace && (string.IsNullOrEmpty(d.AssemblyName) || d.AssemblyName == type.Assembly.GetName().Name))
                .Select(d => d.XmlNamespace)
                .Distinct(StringComparer.Ordinal)
                .OrderBy(u => u == MauiGlobalNamespace)];
        }
        catch (Exception e) when (e is TypeLoadException or FileNotFoundException or FileLoadException or CustomAttributeFormatException)
        {
            return [];
        }
    }

    /// <summary>The prefix an assembly suggests for one of its XML namespaces (<c>[XmlnsPrefix]</c>), when it is a valid name.</summary>
    /// <param name="assembly">The assembly.</param>
    /// <param name="uri">The XML namespace.</param>
    /// <returns>The prefix, or null.</returns>
    public static string? SuggestedPrefix(Assembly assembly, string uri)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        string? prefix;
        try
        {
            prefix = assembly.GetCustomAttributes<XmlnsPrefixAttribute>().FirstOrDefault(p => p.XmlNamespace == uri)?.Prefix;
        }
        catch (Exception e) when (e is TypeLoadException or FileNotFoundException or FileLoadException or CustomAttributeFormatException)
        {
            return null;
        }

        if (prefix is not { Length: > 0 } || prefix is "x" or "d" or "mc" or "xml" or "xmlns")
        {
            return null;
        }

        try
        {
            return System.Xml.XmlConvert.VerifyNCName(prefix);
        }
        catch (System.Xml.XmlException)
        {
            return null;
        }
    }

    // The [XmlnsDefinition] attributes of the project's and the loaded assemblies.
    private static IEnumerable<(Assembly Assembly, XmlnsDefinitionAttribute Definition)> Definitions(Assembly? localAssembly)
    {
        IEnumerable<Assembly> assemblies = AppDomain.CurrentDomain.GetAssemblies();
        if (localAssembly is not null)
        {
            assemblies = assemblies.Prepend(localAssembly).Distinct();
        }

        foreach (Assembly assembly in assemblies)
        {
            XmlnsDefinitionAttribute[] definitions;
            try
            {
                definitions = [.. assembly.GetCustomAttributes<XmlnsDefinitionAttribute>()];
            }
            catch (Exception e) when (e is TypeLoadException or FileNotFoundException or FileLoadException or BadImageFormatException)
            {
                continue;
            }

            foreach (XmlnsDefinitionAttribute definition in definitions)
            {
                yield return (assembly, definition);
            }
        }
    }

    private static Assembly? Find(string name)
    {
        if (AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == name) is { } loaded)
        {
            return loaded;
        }

        try
        {
            return Assembly.Load(name);
        }
        catch (Exception e) when (e is FileNotFoundException or FileLoadException or BadImageFormatException)
        {
            return null;
        }
    }
}
