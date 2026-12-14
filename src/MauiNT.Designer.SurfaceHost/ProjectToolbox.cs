// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;
using System.Reflection;
using MauiNT.Designer.Core.Hosting;
using MauiNT.Designer.Serialization.Xaml;

namespace MauiNT.Designer.SurfaceHost;

/// <summary>The project's own controls for the toolbox, read from its main assembly. Call on the UI thread.</summary>
internal static class ProjectToolbox
{
    /// <summary>
    /// The public, concrete views of the project's assembly with a public parameterless constructor, except pages and
    /// the class of the document being designed (a view cannot contain itself).
    /// </summary>
    public static HostToolboxType[] Types(Assembly? main, string? exceptClass, IReadOnlyList<Assembly>? designAssemblies = null)
    {
        if (main is null)
        {
            return [];
        }

        Type[] types;
        try
        {
            types = main.GetExportedTypes();
        }
        catch (ReflectionTypeLoadException e)
        {
            types = [.. e.Types.OfType<Type>()];
        }

        AssemblyName name = main.GetName();
        string assembly = name.Name ?? string.Empty;
        string? file = string.IsNullOrEmpty(main.Location) ? null : Path.GetFileName(main.Location);
        return [.. types
            .Where(t => t is { IsAbstract: false, IsGenericTypeDefinition: false, IsNested: false }
                && typeof(View).IsAssignableFrom(t)
                && !typeof(Page).IsAssignableFrom(t)
                && !string.Equals(t.FullName, exceptClass, StringComparison.Ordinal)
                && t.GetConstructor(Type.EmptyTypes) is not null)
            .OrderBy(t => t.FullName, StringComparer.Ordinal)
            .Select(t => new HostToolboxType(assembly, t.FullName!, name.Version?.ToString(), file, t.GetCustomAttribute<DescriptionAttribute>()?.Description, ToolboxIcons.For(t, designAssemblies ?? [])))];
    }

    /// <summary>
    /// The project's public, creatable types for the editors' "Add another item" (Phase 16e): its concrete, non-generic
    /// classes with a public parameterless constructor (its views and its data types), except pages, the class of the
    /// document being designed and the application.
    /// </summary>
    public static Type[] CreatableTypes(Assembly? main, string? exceptClass)
    {
        if (main is null)
        {
            return [];
        }

        Type[] types;
        try
        {
            types = main.GetExportedTypes();
        }
        catch (ReflectionTypeLoadException e)
        {
            types = [.. e.Types.OfType<Type>()];
        }

        return [.. types
            .Where(t => t is { IsClass: true, IsAbstract: false, IsGenericTypeDefinition: false, IsNested: false }
                && !typeof(Page).IsAssignableFrom(t)
                && !typeof(Application).IsAssignableFrom(t)
                && !typeof(Attribute).IsAssignableFrom(t)
                && !string.Equals(t.FullName, exceptClass, StringComparison.Ordinal)
                && t.GetConstructor(Type.EmptyTypes) is not null)
            .OrderBy(t => t.FullName, StringComparer.Ordinal)];
    }

    /// <summary>
    /// MAUI's controls Choose Items offers (Phase 16o): the public, concrete views of Microsoft.Maui.Controls (and its
    /// Shapes) with a public parameterless constructor that are not obsolete or hidden from the editor, by name.
    /// </summary>
    public static HostToolboxType[] MauiTypes()
    {
        // MAUI's controls, and MAUI NT's modern controls (M5), which are in MAUI's default XAML namespace too.
        return [.. Of(typeof(View).Assembly, "Microsoft.Maui.Controls", "Microsoft.Maui.Controls.Shapes")
            .Concat(Of(typeof(MauiNt.Modern.ChipLabel).Assembly, "MauiNt.Modern"))
            .OrderBy(t => t.FullName[(t.FullName.LastIndexOf('.') + 1)..], StringComparer.Ordinal)];

        static IEnumerable<HostToolboxType> Of(Assembly assembly, params string[] namespaces)
        {
            AssemblyName name = assembly.GetName();
            string? file = string.IsNullOrEmpty(assembly.Location) ? null : Path.GetFileName(assembly.Location);
            return Views(assembly)
                .Where(t => namespaces.Contains(t.Namespace)
                    && t.GetCustomAttribute<ObsoleteAttribute>() is null
                    && t.GetCustomAttribute<EditorBrowsableAttribute>() is not { State: EditorBrowsableState.Never })
                .Select(t => new HostToolboxType(name.Name ?? string.Empty, t.FullName!, name.Version?.ToString(), file, t.GetCustomAttribute<DescriptionAttribute>()?.Description));
        }
    }

    /// <summary>
    /// The controls of the project's referenced assemblies (Choose Items, Phase 16o): the public, concrete views with a
    /// public parameterless constructor of each runtime file the project copies locally, except the runtime's, MAUI's,
    /// MAUI NT's and the project's own assembly. A reference that cannot be loaded offers nothing.
    /// </summary>
    /// <param name="main">The project's assembly.</param>
    /// <param name="copyLocal">The project's runtime files.</param>
    /// <param name="designAssemblies">The project's design assemblies, whose embedded <c>Namespace.Type.Icon.*</c> are toolbox icons too.</param>
    public static HostToolboxType[] ReferencedTypes(Assembly? main, IEnumerable<string> copyLocal, IReadOnlyList<Assembly>? designAssemblies = null)
    {
        var result = new List<HostToolboxType>();
        foreach (string path in copyLocal.Distinct(StringComparer.Ordinal))
        {
            string assemblyName = Path.GetFileNameWithoutExtension(path);
            if (IsFramework(assemblyName) || string.Equals(assemblyName, main?.GetName().Name, StringComparison.Ordinal) || !File.Exists(path))
            {
                continue;
            }

            Assembly assembly;
            try
            {
                assembly = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == assemblyName)
                    ?? System.Runtime.Loader.AssemblyLoadContext.Default.LoadFromAssemblyPath(path);
            }
            catch (Exception e) when (e is FileNotFoundException or FileLoadException or BadImageFormatException)
            {
                continue;
            }

            AssemblyName name = assembly.GetName();
            Type[] views;
            try
            {
                views = [.. Views(assembly)];
            }
            catch (Exception e) when (e is FileNotFoundException or FileLoadException or TypeLoadException)
            {
                continue; // A reference whose own references are missing offers nothing.
            }

            result.AddRange(views.Select(t => new HostToolboxType(name.Name ?? string.Empty, t.FullName!, name.Version?.ToString(), Path.GetFileName(path), t.GetCustomAttribute<DescriptionAttribute>()?.Description, ToolboxIcons.For(t, designAssemblies ?? []))));
        }

        return [.. result.OrderBy(t => t.Assembly, StringComparer.Ordinal).ThenBy(t => t.FullName, StringComparer.Ordinal)];
    }

    // Assemblies that are not the user's: the runtime's, MAUI's and MAUI NT's.
    internal static bool IsFramework(string assemblyName) =>
        assemblyName.StartsWith("System", StringComparison.Ordinal) || assemblyName.StartsWith("Microsoft.", StringComparison.Ordinal)
        || assemblyName.StartsWith("MauiNt", StringComparison.Ordinal) || assemblyName is "mscorlib" or "netstandard" or "WindowsBase";

    // The public, concrete, non-generic, top-level views of an assembly with a public parameterless constructor (not pages).
    private static IEnumerable<Type> Views(Assembly assembly)
    {
        Type[] types;
        try
        {
            types = assembly.GetExportedTypes();
        }
        catch (ReflectionTypeLoadException e)
        {
            types = [.. e.Types.OfType<Type>()];
        }

        return types.Where(t => t is { IsAbstract: false, IsGenericTypeDefinition: false, IsNested: false }
            && typeof(View).IsAssignableFrom(t)
            && !typeof(Page).IsAssignableFrom(t)
            && t.GetConstructor(Type.EmptyTypes) is not null);
    }

    /// <summary>
    /// The project's data types, for a design-time BindingContext: the public, non-static, non-generic classes of its
    /// assembly that are not MAUI elements (views, pages, the application), resource dictionaries, attributes, exceptions
    /// or delegates; by full name.
    /// </summary>
    public static HostToolboxType[] DataTypes(Assembly? main)
    {
        if (main is null)
        {
            return [];
        }

        Type[] types;
        try
        {
            types = main.GetExportedTypes();
        }
        catch (ReflectionTypeLoadException e)
        {
            types = [.. e.Types.OfType<Type>()];
        }

        AssemblyName name = main.GetName();
        string assembly = name.Name ?? string.Empty;
        return [.. types
            .Where(t => t is { IsClass: true, IsGenericTypeDefinition: false, IsNested: false }
                && !(t.IsAbstract && t.IsSealed)
                && !typeof(Element).IsAssignableFrom(t)
                && !typeof(ResourceDictionary).IsAssignableFrom(t)
                && !typeof(Attribute).IsAssignableFrom(t)
                && !typeof(Exception).IsAssignableFrom(t)
                && !typeof(Delegate).IsAssignableFrom(t))
            .OrderBy(t => t.FullName, StringComparer.Ordinal)
            .Select(t => new HostToolboxType(assembly, t.FullName!, name.Version?.ToString(), null, t.GetCustomAttribute<DescriptionAttribute>()?.Description))];
    }

    /// <summary>The <c>x:Class</c> of a document's root (MAUI's or WPF's x: namespace), or null.</summary>
    public static string? XClass(XamlDocument? document) => document is null ? null : XamlNamespaces.Directive(document.Root, "Class");
}
