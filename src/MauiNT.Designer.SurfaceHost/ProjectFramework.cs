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

    /// <summary>The assemblies already in the process: the host's from now on, whatever folder they came from.</summary>
    internal static IEnumerable<AssemblyName> Loaded => AssemblyLoadContext.Default.Assemblies.Select(a => a.GetName());
}
