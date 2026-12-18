// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;
using MauiNT.Designer.Core.Hosting;

namespace MauiNT.Designer.SurfaceHost;

/// <summary>
/// The MAUI NT of the project being designed. The designer ships no MAUI NT, nor anything it brings
/// (Directory.Build.targets): the published host loads them from the project's copy-local files, which the manifest
/// lists. This is installed first thing (Program), since the host's own code uses MAUI NT before the project is loaded;
/// once <see cref="ProjectAssemblies"/> has loaded the project, it resolves the rest (from its shadow copies), and what
/// was loaded from here counts as the host's. A host started from its build folder (the designer's own build and tests)
/// has a MAUI NT there and never asks.
/// </summary>
internal static class ProjectFramework
{
    private static Dictionary<string, string> files = new(StringComparer.OrdinalIgnoreCase);
    private static bool handedOver;

    /// <summary>Resolves the assemblies the host lacks from the project of <paramref name="manifestPath"/>, if it can be read.</summary>
    public static void Install(string? manifestPath)
    {
        HostProjectManifest? manifest = null;
        try
        {
            manifest = manifestPath is null ? null : HostChannel.DeserializeManifest(File.ReadAllText(manifestPath));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            // The project's loading reports it (SurfaceHostMain.LoadProjectAsync).
        }

        if (manifest is not null)
        {
            files = AssemblyFiles(manifest);
            if (manifest.CodeDisabled)
            {
                // Project code disabled: MAUI NT and what it references, nothing of the project's own (its assembly, its
                // control libraries), which XAML could otherwise load by name. Their native libraries too, since the
                // project is never loaded to bring them.
                files = FrameworkFiles(files);
                Dictionary<string, string> natives = NativeFiles(manifest);
                AssemblyLoadContext.Default.ResolvingUnmanagedDll += (_, library) =>
                    NativeNames(library).Select(natives.GetValueOrDefault).FirstOrDefault(p => p is not null) is { } native ? NativeLoader.Instance.Load(native) : IntPtr.Zero;
            }
        }

        AssemblyLoadContext.Default.Resolving += (context, name) =>
            !handedOver && name.Name is { } n && files.TryGetValue(n, out string? path) ? context.LoadFromAssemblyPath(path) : null;
    }

    /// <summary>Whether MAUI NT can be loaded: the host has it (its build folder), or the project does.</summary>
    public static bool HasMauiNt =>
        File.Exists(Path.Combine(AppContext.BaseDirectory, "MauiNt.dll")) || files.ContainsKey("MauiNt");

    /// <summary>The project's copy-local file of an assembly (where the package or reference has it, its XML documentation beside it), or null.</summary>
    public static string? FileOf(string assemblyName) => files.GetValueOrDefault(assemblyName);

    /// <summary>The project is loaded: its shadow copies resolve the assemblies not loaded yet (ProjectAssemblies).</summary>
    public static void HandOver() => handedOver = true;

    /// <summary>The project's copy-local assemblies by name (those of its output folder itself, not of a culture's).</summary>
    internal static Dictionary<string, string> AssemblyFiles(HostProjectManifest manifest)
    {
        IEnumerable<string> paths = manifest.CopyLocalFiles is { } all
            ? all.Where(f => f.SubDirectory.Length == 0).Select(f => f.Path)
            : manifest.CopyLocalPaths;
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string path in paths.Where(p => p.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) && File.Exists(p)))
        {
            map.TryAdd(Path.GetFileNameWithoutExtension(path), path);
        }

        return map;
    }

    /// <summary>MAUI NT's assemblies (MauiNt*) among <paramref name="all"/>, and every one of them they reference, by name.</summary>
    internal static Dictionary<string, string> FrameworkFiles(Dictionary<string, string> all)
    {
        var framework = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var pending = new Queue<string>(all.Keys.Where(n => n.StartsWith("MauiNt", StringComparison.Ordinal)));
        while (pending.TryDequeue(out string? name))
        {
            if (framework.ContainsKey(name) || !all.TryGetValue(name, out string? path))
            {
                continue;
            }

            framework[name] = path;
            foreach (string reference in References(path))
            {
                pending.Enqueue(reference);
            }
        }

        return framework;
    }

    private static IEnumerable<string> References(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            using var pe = new System.Reflection.PortableExecutable.PEReader(stream);
            if (!pe.HasMetadata)
            {
                return [];
            }

            System.Reflection.Metadata.MetadataReader reader = System.Reflection.Metadata.PEReaderExtensions.GetMetadataReader(pe);
            return [.. reader.AssemblyReferences.Select(h => reader.GetString(reader.GetAssemblyReference(h).Name))];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or BadImageFormatException or InvalidOperationException)
        {
            return [];
        }
    }

    // The project's native files by file name: those of its output folder first, then those for this machine's runtime.
    private static Dictionary<string, string> NativeFiles(HostProjectManifest manifest)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        string rid = System.Runtime.InteropServices.RuntimeInformation.RuntimeIdentifier;
        IEnumerable<HostCopyLocalFile> all = manifest.CopyLocalFiles ?? [];
        foreach (HostCopyLocalFile file in all.Where(f => f.SubDirectory.Length == 0)
            .Concat(all.Where(f => f.SubDirectory.Replace('\\', '/').Contains($"runtimes/{rid}/native", StringComparison.OrdinalIgnoreCase))))
        {
            if (!file.Path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) || OperatingSystem.IsWindows())
            {
                map.TryAdd(Path.GetFileName(file.Path), file.Path);
            }
        }

        return map;
    }

    // The file names the runtime tries for a native library.
    private static IEnumerable<string> NativeNames(string library)
    {
        string[] extensions = OperatingSystem.IsWindows() ? [".dll"] : OperatingSystem.IsMacOS() ? [".dylib", ".so"] : [".so"];
        return extensions.SelectMany(e => new[] { library + e, "lib" + library + e }).Prepend(library);
    }

    /// <summary>The assemblies already in the process: the host's from now on, whatever folder they came from.</summary>
    internal static IEnumerable<AssemblyName> Loaded => AssemblyLoadContext.Default.Assemblies.Select(a => a.GetName());
}
