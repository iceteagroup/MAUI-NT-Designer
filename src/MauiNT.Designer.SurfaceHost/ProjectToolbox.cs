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
    /// The controls of MAUI's XAML namespace, the toolbox's own: the public, concrete views with a public parameterless
    /// constructor that are not obsolete or hidden from the editor, of every assembly that maps a CLR namespace into
    /// MAUI's XAML namespace (<c>[XmlnsDefinition]</c>: MAUI's, and MAUI NT's modern controls). The assemblies are the
    /// ones the host has loaded and the project's copy-local files that use MAUI (MAUI NT itself comes from the
    /// project). One control per name, MAUI's first.
    /// </summary>
    /// <param name="files">The assembly files to look in besides the loaded ones: the project's copy-local files.</param>
    /// <param name="designAssemblies">The project's design assemblies, whose embedded <c>Namespace.Type.Icon.*</c> are toolbox icons too.</param>
    public static HostToolboxType[] MauiTypes(IEnumerable<string> files, IReadOnlyList<Assembly>? designAssemblies = null) =>
        MauiTypes(MauiElementTypes(files), designAssemblies);

    /// <summary>The views of <paramref name="elements"/> (<see cref="MauiElementTypes"/>) as toolbox controls, except pages.</summary>
    public static HostToolboxType[] MauiTypes(IEnumerable<Type> elements, IReadOnlyList<Assembly>? designAssemblies = null) =>
        [.. elements
            .Where(t => typeof(View).IsAssignableFrom(t) && !typeof(Page).IsAssignableFrom(t))
            .Select(t => Describe(t, t.Assembly.Location, designAssemblies))
            .OrderBy(t => t.FullName[(t.FullName.LastIndexOf('.') + 1)..], StringComparer.Ordinal)];

    /// <summary>
    /// The elements XAML can create in MAUI's XAML namespace: the public, concrete, non-generic, top-level elements with
    /// a public parameterless constructor that are not obsolete or hidden from the editor, of every assembly that maps a
    /// CLR namespace into it (<c>[XmlnsDefinition]</c>), among the loaded ones and <paramref name="files"/>. One per
    /// name, MAUI's first (as XAML resolves them).
    /// </summary>
    /// <param name="files">The assembly files to look in besides the loaded ones: the project's copy-local files.</param>
    public static Type[] MauiElementTypes(IEnumerable<string> files)
    {
        Assembly controls = typeof(View).Assembly;
        var names = new HashSet<string>(StringComparer.Ordinal);
        var result = new List<Type>();
        foreach (Assembly assembly in UsingMaui(files).OrderBy(a => a == controls ? 0 : 1).ThenBy(a => a.GetName().Name, StringComparer.Ordinal))
        {
            HashSet<string?> namespaces = MauiNamespaces(assembly);
            if (namespaces.Count == 0)
            {
                continue;
            }

            Type[] elements;
            try
            {
                elements = [.. Creatable(assembly).Where(t => typeof(Element).IsAssignableFrom(t) && namespaces.Contains(t.Namespace) && Browsable(t))];
            }
            catch (Exception e) when (e is FileNotFoundException or FileLoadException or TypeLoadException)
            {
                continue;
            }

            result.AddRange(elements.OrderBy(t => t.Name, StringComparer.Ordinal).Where(t => names.Add(t.Name)));
        }

        return [.. result];
    }

    /// <summary>
    /// The elements a document whose root is a page <paramref name="root"/> takes besides views (M6: a Shell's items, sections
    /// and contents, a TabbedPage's pages, a page's toolbar and menu bar items): those of <paramref name="elements"/>
    /// that its collection properties take (<c>IList&lt;T&gt;</c> of a type a view is not, or the type being such a
    /// list itself), and the children those take in turn (their content property's or their own list's), nearest first.
    /// Each is under the name of the type that declares the root's collection it is reached from.
    /// </summary>
    public static HostToolboxType[] PageRootTypes(Type root, IEnumerable<Type> elements)
    {
        if (!typeof(Page).IsAssignableFrom(root))
        {
            // A view's collections (its gesture recognizers) are its properties, not toolbox items.
            return [];
        }

        Type[] candidates = [.. elements.Where(t => !typeof(View).IsAssignableFrom(t))];
        var found = new Dictionary<Type, string>();
        var order = new List<Type>();
        var level = new List<(Type Type, string? Category)> { (root, null) };
        var seen = new HashSet<Type> { root };
        while (level.Count > 0)
        {
            var next = new List<(Type, string?)>();
            foreach ((Type type, string? category) in level)
            {
                foreach ((Type item, string declaring) in Collections(type))
                {
                    foreach (Type candidate in candidates.Where(c => item.IsAssignableFrom(c)))
                    {
                        string reached = category ?? declaring;
                        if (seen.Add(candidate))
                        {
                            found[candidate] = reached;
                            order.Add(candidate);
                            next.Add((candidate, reached));
                        }
                    }
                }
            }

            level = next;
        }

        return [.. order.Select(t => Describe(t, t.Assembly.Location, null) with { Category = found[t], Kind = HostToolboxKinds.PageRoot })];

        // The item types of a type's collections, with the type that declares each: the root's collection properties,
        // and below it the children XAML writes in an element (its content property's, or its own when it is a list).
        IEnumerable<(Type Item, string Declaring)> Collections(Type type)
        {
            if (ListItem(type) is { } own)
            {
                yield return (own, PlainName(type));
            }

            string? content = null;
            for (Type? b = type; b is not null && content is null; b = b.BaseType)
            {
                content = b.GetCustomAttribute<ContentPropertyAttribute>(inherit: false)?.Name;
            }

            foreach (PropertyInfo property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Where(p => p.GetMethod is { IsPublic: true } && p.GetIndexParameters().Length == 0 && (type == root || p.Name == content)))
            {
                if (ListItem(property.PropertyType) is { } item)
                {
                    yield return (item, PlainName(property.DeclaringType!));
                }
            }
        }

        // The T of IList<T>, unless a view is one (a layout's children are the toolbox's views).
        static Type? ListItem(Type type)
        {
            Type? list = type.IsGenericType && type.GetGenericTypeDefinition() == typeof(IList<>) ? type
                : type.GetInterfaces().FirstOrDefault(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IList<>));
            Type? item = list?.GetGenericArguments()[0];
            return item is null || item == typeof(object) || item.IsAssignableFrom(typeof(View)) ? null : item;
        }

        static string PlainName(Type type) => type.Name.Split('`')[0];
    }

    // The CLR namespaces an assembly maps into MAUI's XAML namespace.
    private static HashSet<string?> MauiNamespaces(Assembly assembly)
    {
        try
        {
            return [.. assembly.GetCustomAttributes<XmlnsDefinitionAttribute>()
                .Where(d => XamlNamespaces.IsMaui(d.XmlNamespace) && (d.AssemblyName is null || d.AssemblyName == assembly.GetName().Name))
                .Select(d => d.Target)];
        }
        catch (Exception e) when (e is FileNotFoundException or FileLoadException or TypeLoadException or CustomAttributeFormatException)
        {
            return [];
        }
    }

    // Neither obsolete nor hidden from the editor.
    private static bool Browsable(Type type) =>
        type.GetCustomAttribute<ObsoleteAttribute>() is null
        && type.GetCustomAttribute<EditorBrowsableAttribute>() is not { State: EditorBrowsableState.Never };

    // The loaded assemblies, and those of the files that reference MAUI (read without loading them), loaded.
    private static IEnumerable<Assembly> UsingMaui(IEnumerable<string> files)
    {
        var byName = new Dictionary<string, Assembly>(StringComparer.Ordinal);
        foreach (Assembly loaded in System.Runtime.Loader.AssemblyLoadContext.Default.Assemblies.Where(a => !a.IsDynamic))
        {
            byName.TryAdd(loaded.GetName().Name ?? string.Empty, loaded);
        }

        string controls = typeof(View).Assembly.GetName().Name!;
        foreach (string path in files.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            string name = Path.GetFileNameWithoutExtension(path);
            if (byName.ContainsKey(name) || !File.Exists(path) || !References(path, controls))
            {
                continue;
            }

            try
            {
                byName[name] = System.Runtime.Loader.AssemblyLoadContext.Default.LoadFromAssemblyPath(path);
            }
            catch (Exception e) when (e is FileNotFoundException or FileLoadException or BadImageFormatException)
            {
                // An assembly that cannot be loaded offers nothing.
            }
        }

        return byName.Values;
    }

    // Whether an assembly file references an assembly, read from its metadata.
    private static bool References(string path, string assemblyName)
    {
        try
        {
            using FileStream stream = File.OpenRead(path);
            using var pe = new System.Reflection.PortableExecutable.PEReader(stream);
            if (!pe.HasMetadata)
            {
                return false;
            }

            System.Reflection.Metadata.MetadataReader metadata = System.Reflection.Metadata.PEReaderExtensions.GetMetadataReader(pe);
            return metadata.AssemblyReferences.Any(h => metadata.GetString(metadata.GetAssemblyReference(h).Name) == assemblyName);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or BadImageFormatException)
        {
            return false;
        }
    }

    // A toolbox control from its type: its description, icon, category and kind.
    private static HostToolboxType Describe(Type type, string? path, IReadOnlyList<Assembly>? designAssemblies)
    {
        AssemblyName name = type.Assembly.GetName();
        string kind = KindOf(type);
        return new HostToolboxType(
            name.Name ?? string.Empty,
            type.FullName!,
            name.Version?.ToString(),
            string.IsNullOrEmpty(path) ? null : Path.GetFileName(path),
            type.GetCustomAttribute<DescriptionAttribute>()?.Description ?? XmlDocumentation.Summary(type),
            ToolboxIcons.For(type, designAssemblies ?? []))
        {
            Category = type.GetCustomAttribute<CategoryAttribute>()?.Category ?? (type.Assembly == typeof(View).Assembly ? KindCategory(kind) : name.Name),
            Kind = kind,
        };
    }

    // MAUI's own controls by what they are.
    private static string KindCategory(string kind) => kind switch
    {
        HostToolboxKinds.Container => "Layouts",
        HostToolboxKinds.Items => "Items",
        HostToolboxKinds.Shape => "Shapes",
        _ => "Common",
    };

    /// <summary>
    /// What a control is (<see cref="HostToolboxKinds"/>): a shape, a view of items, a container (a layout, or a view
    /// whose content property takes a view and is empty when it is created), or a control with a size of its own.
    /// </summary>
    internal static string KindOf(Type type)
    {
        if (typeof(Microsoft.Maui.Controls.Shapes.Shape).IsAssignableFrom(type))
        {
            return HostToolboxKinds.Shape;
        }

        for (Type? b = type; b is not null; b = b.BaseType)
        {
            if (b == typeof(ItemsView) || (b.IsGenericType && b.GetGenericTypeDefinition() == typeof(ItemsView<>)))
            {
                return HostToolboxKinds.Items;
            }
        }

        return typeof(Layout).IsAssignableFrom(type) || HasEmptyViewContent(type) ? HostToolboxKinds.Container : HostToolboxKinds.Control;
    }

    // Whether the type's content property ([ContentProperty], on it or a base) takes a view and a new one has none.
    private static bool HasEmptyViewContent(Type type)
    {
        string? content = null;
        for (Type? b = type; b is not null && content is null; b = b.BaseType)
        {
            content = b.GetCustomAttribute<ContentPropertyAttribute>(inherit: false)?.Name;
        }

        if (content is null || type.GetProperty(content, BindingFlags.Public | BindingFlags.Instance) is not { } property
            || !typeof(Microsoft.Maui.IView).IsAssignableFrom(property.PropertyType))
        {
            return false;
        }

        try
        {
            return property.GetValue(Activator.CreateInstance(type)) is null;
        }
        catch (Exception)
        {
            // A control that cannot be created here is taken to have a size of its own.
            return false;
        }
    }

    /// <summary>
    /// The controls of the project's referenced assemblies (its packages, references and the projects it references):
    /// the public, concrete views with a public parameterless constructor that are not obsolete or hidden from the
    /// editor, of each runtime file the project copies locally that uses MAUI, except the runtime's, MAUI's, MAUI NT's
    /// and the project's own assembly. Each is under its assembly's name. A reference that cannot be loaded offers nothing.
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
            if (IsFramework(assemblyName) || string.Equals(assemblyName, main?.GetName().Name, StringComparison.Ordinal) || !File.Exists(path)
                || !References(path, typeof(View).Assembly.GetName().Name!))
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

            // The controls it puts in MAUI's XAML namespace are MAUI's own (MauiTypes).
            HashSet<string?> mauiNamespaces = MauiNamespaces(assembly);
            Type[] views;
            try
            {
                views = [.. Views(assembly).Where(t => !mauiNamespaces.Contains(t.Namespace) && Browsable(t))];
            }
            catch (Exception e) when (e is FileNotFoundException or FileLoadException or TypeLoadException)
            {
                continue; // A reference whose own references are missing offers nothing.
            }

            result.AddRange(views.Select(t => Describe(t, path, designAssemblies)));
        }

        return [.. result.OrderBy(t => t.Assembly, StringComparer.Ordinal).ThenBy(t => t.FullName, StringComparer.Ordinal)];
    }

    // Assemblies that are not the user's: the runtime's, MAUI's and MAUI NT's.
    internal static bool IsFramework(string assemblyName) =>
        assemblyName.StartsWith("System", StringComparison.Ordinal) || assemblyName.StartsWith("Microsoft.", StringComparison.Ordinal)
        || assemblyName.StartsWith("MauiNt", StringComparison.Ordinal) || assemblyName is "mscorlib" or "netstandard" or "WindowsBase";

    // The public, concrete, non-generic, top-level views of an assembly with a public parameterless constructor (not pages).
    private static IEnumerable<Type> Views(Assembly assembly) =>
        Creatable(assembly).Where(t => typeof(View).IsAssignableFrom(t) && !typeof(Page).IsAssignableFrom(t));

    // The public, concrete, non-generic, top-level classes of an assembly with a public parameterless constructor.
    private static IEnumerable<Type> Creatable(Assembly assembly)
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

        return types.Where(t => t is { IsClass: true, IsAbstract: false, IsGenericTypeDefinition: false, IsNested: false }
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
