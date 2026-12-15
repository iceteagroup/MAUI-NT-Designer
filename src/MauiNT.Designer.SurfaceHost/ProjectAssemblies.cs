// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using MauiNT.Designer.Core.Hosting;
using MauiNT.Designer.Model;

namespace MauiNT.Designer.SurfaceHost;

/// <summary>
/// The project's code inside a surface host process (from the WPF-NT Designer's SurfaceHost/ProjectAssemblies): files are
/// shadow-copied first, so the IDE can rebuild the project while the designer shows it. There is one MAUI in the process:
/// the project's in a published host, which ships none (loaded first, ProjectFramework); the one in the host's folder in
/// the designer's own build and tests. The design
/// assemblies of the project's assemblies (<see cref="DesignAssemblyLocator"/>: <c>Name.Design.dll</c> next to
/// <c>Name.dll</c>, or in a package's <c>design/</c> folder) are copied with them. The server restarts the process on
/// every rebuild, which is what frees the old code.
/// </summary>
internal sealed class ProjectAssemblies : IDisposable
{
    private readonly string shadowDirectory;

    private ProjectAssemblies(string shadowDirectory, Assembly main, IReadOnlyDictionary<string, string> files, IReadOnlyList<string> design, IReadOnlyDictionary<string, (Version Project, Version Host)> newer)
    {
        this.shadowDirectory = shadowDirectory;
        Main = main;
        Files = files;
        DesignAssemblyPaths = design;
        NewerThanHost = newer;
    }

    /// <summary>
    /// Gets the assemblies the project needs in a newer version than the host's: the host's is used (the default load
    /// context binds a name the host has to the host's file, and refuses another file of it), so the project's code that
    /// needs the newer version fails where it runs.
    /// </summary>
    public IReadOnlyDictionary<string, (Version Project, Version Host)> NewerThanHost { get; }

    /// <summary>The problem every document lists for <see cref="NewerThanHost"/>, or null when there are none.</summary>
    public static HostDiagnostic? NewerThanHostProblem(IReadOnlyDictionary<string, (Version Project, Version Host)> newer) =>
        newer.Count == 0
            ? null
            : new HostDiagnostic
            {
                Code = "project-load",
                Message = "The project uses newer versions of assemblies the designer has: "
                    + string.Join(", ", newer.OrderBy(n => n.Key, StringComparer.OrdinalIgnoreCase).Select(n => $"{n.Key} {n.Value.Project} (the designer has {n.Value.Host})"))
                    + ". The designer's versions are used, so the project's code that needs the newer ones can fail on the surface.",
            };

    /// <summary>Gets the project's main assembly.</summary>
    public Assembly Main { get; }

    /// <summary>Gets the shadow copies of the project's files by assembly name (its own, its references', the design assemblies').</summary>
    public IReadOnlyDictionary<string, string> Files { get; }

    /// <summary>Gets the shadow copies of the design assemblies found for the project's assemblies.</summary>
    public IReadOnlyList<string> DesignAssemblyPaths { get; }

    /// <summary>Gets the shadow copies of the project's references (not its own assembly, not the design assemblies).</summary>
    public IEnumerable<string> ReferencePaths => Files.Values.Where(p => !DesignAssemblyPaths.Contains(p) && p != Main.Location);

    /// <summary>The prefix of the shadow folders in the temp folder.</summary>
    internal const string ShadowPrefix = "mauint-designer-shadow-";

    // The file in a shadow folder that names the process using it.
    private const string OwnerFile = ".owner";

    /// <summary>
    /// Shadow-copies and loads the project. A failure (the project's assembly missing, a file that cannot be copied or
    /// loaded) throws, and leaves no shadow folder.
    /// </summary>
    public static ProjectAssemblies Load(HostProjectManifest manifest)
    {
        if (!File.Exists(manifest.TargetPath))
        {
            throw new FileNotFoundException($"The project's assembly {Path.GetFileName(manifest.TargetPath)} does not exist; build the project.", manifest.TargetPath);
        }

        DeleteStaleShadows(Path.GetTempPath());
        string shadow = Directory.CreateTempSubdirectory(ShadowPrefix).FullName;
        try
        {
            File.WriteAllText(Path.Combine(shadow, OwnerFile), Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
            return LoadInto(manifest, shadow);
        }
        catch
        {
            TryDelete(shadow);
            throw;
        }
    }

    private static ProjectAssemblies LoadInto(HostProjectManifest manifest, string shadow)
    {
        Shadowed copied = Shadow(manifest, shadow, HostAssemblyVersions());
        Dictionary<string, string> map = copied.Assemblies;
        ProjectFramework.HandOver();

        AssemblyLoadContext.Default.Resolving += (context, name) =>
            name.Name is { } n && map.TryGetValue(n, out string? path) ? context.LoadFromAssemblyPath(path) : null;

        // Native libraries of the project's packages (SQLite, Skia...): from the shadow folder, as from the output folder.
        AssemblyLoadContext.Default.ResolvingUnmanagedDll += (assembly, library) =>
            NativeLibraryIn(shadow, library) is { } native ? NativeLoader.Instance.Load(native) : IntPtr.Zero;

        Assembly main = AssemblyLoadContext.Default.LoadFromAssemblyPath(map[Path.GetFileNameWithoutExtension(manifest.TargetPath)]);

        // XAML namespaces ([XmlnsDefinition]) are looked up among the loaded assemblies, so load the project's references
        // up front (a reference used only from XAML, like a control library, is otherwise never loaded).
        foreach ((string name, string path) in map)
        {
            if (!copied.Design.Contains(path) && name != main.GetName().Name)
            {
                try
                {
                    AssemblyLoadContext.Default.LoadFromAssemblyPath(path);
                }
                catch (Exception e) when (e is BadImageFormatException or FileLoadException)
                {
                    // Native or reference-only files: not loadable, and not needed by XAML.
                }
            }
        }

        return new ProjectAssemblies(shadow, main, map, copied.Design, copied.Newer);
    }

    /// <summary>What <see cref="Shadow"/> copied.</summary>
    /// <param name="Assemblies">The shadow copies of the assemblies by name.</param>
    /// <param name="Design">The shadow copies of the design assemblies.</param>
    /// <param name="Newer">The assemblies the host has too, in a newer version the project needs (not copied).</param>
    internal sealed record Shadowed(Dictionary<string, string> Assemblies, List<string> Design, Dictionary<string, (Version Project, Version Host)> Newer);

    /// <summary>
    /// Copies the project's files into <paramref name="shadow"/>, keeping the folder of each (a satellite assembly's
    /// culture). An assembly the host has (MAUI, MAUI NT, the designer, the runtime's) is always the host's: the default
    /// load context binds its name to the host's file and refuses another file of it, even a newer version (a package
    /// the project updated), which is only reported (<see cref="Shadowed.Newer"/>).
    /// </summary>
    internal static Shadowed Shadow(HostProjectManifest manifest, string shadow, IReadOnlyDictionary<string, Version?> hostAssemblies)
    {
        bool IsHosts(string source)
        {
            string name = Path.GetFileNameWithoutExtension(source);
            if (source == manifest.TargetPath || !hostAssemblies.TryGetValue(name, out Version? hostVersion))
            {
                return false;
            }

            return IsDesignersOwn(name) || hostVersion is null || VersionOf(source) is not { } version || version <= hostVersion;
        }

        IEnumerable<(string Path, string SubDirectory)> files = manifest.CopyLocalFiles is { } all
            ? all.Select(f => (f.Path, f.SubDirectory))
            : manifest.CopyLocalPaths.Select(p => (p, string.Empty));
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var newer = new Dictionary<string, (Version Project, Version Host)>(StringComparer.OrdinalIgnoreCase);
        foreach ((string source, string subDirectory) in files.Append((manifest.TargetPath, string.Empty)))
        {
            string name = Path.GetFileNameWithoutExtension(source);
            bool assembly = Path.GetExtension(source).Equals(".dll", StringComparison.OrdinalIgnoreCase);
            if (!File.Exists(source) || (assembly && subDirectory.Length == 0 && IsHosts(source)))
            {
                continue; // MAUI, MAUI NT (already loaded) and the designer's own assemblies: the host's.
            }

            if (assembly && subDirectory.Length == 0 && source != manifest.TargetPath && hostAssemblies.TryGetValue(name, out Version? hosts) && hosts is not null)
            {
                newer[name] = (VersionOf(source)!, hosts); // newer than the host's (IsHosts): it cannot be loaded beside it
                continue;
            }

            string folder = SafeFolder(shadow, subDirectory);
            Directory.CreateDirectory(folder);
            string target = Path.Combine(folder, Path.GetFileName(source));
            File.Copy(source, target, overwrite: true);
            string pdb = Path.ChangeExtension(source, ".pdb");
            if (assembly && File.Exists(pdb))
            {
                File.Copy(pdb, Path.ChangeExtension(target, ".pdb"), overwrite: true);
            }

            if (assembly && subDirectory.Length == 0)
            {
                map[name] = target;
            }
        }

        // The project's own satellite assemblies (<culture>/Name.resources.dll next to its assembly).
        string resources = Path.GetFileNameWithoutExtension(manifest.TargetPath) + ".resources.dll";
        if (Path.GetDirectoryName(manifest.TargetPath) is { } output)
        {
            foreach (string satellite in Directory.EnumerateDirectories(output).Select(d => Path.Combine(d, resources)).Where(File.Exists))
            {
                string folder = Path.Combine(shadow, Path.GetFileName(Path.GetDirectoryName(satellite)!));
                Directory.CreateDirectory(folder);
                File.Copy(satellite, Path.Combine(folder, resources), overwrite: true);
            }
        }

        // Design assemblies next to the project's assemblies or in their packages' design/ folders.
        var design = new List<string>();
        foreach (string source in DesignAssemblyLocator.Find(manifest.CopyLocalPaths.Append(manifest.TargetPath).Where(p => !IsHosts(p))))
        {
            string name = Path.GetFileNameWithoutExtension(source);
            if (map.TryGetValue(name, out string? existing))
            {
                design.Add(existing);
                continue;
            }

            string target = Path.Combine(shadow, Path.GetFileName(source));
            File.Copy(source, target, overwrite: true);
            map[name] = target;
            design.Add(target);
        }

        return new Shadowed(map, design, newer);
    }

    // MAUI, MAUI NT and the designer: one copy in the process, the host's, whatever version the project references.
    private static bool IsDesignersOwn(string name) =>
        name.StartsWith("Microsoft.Maui", StringComparison.OrdinalIgnoreCase)
        || name.StartsWith("MauiNt", StringComparison.OrdinalIgnoreCase)
        || name.StartsWith("MauiNT.Designer", StringComparison.OrdinalIgnoreCase)
        || name.StartsWith("System.", StringComparison.OrdinalIgnoreCase)
        || name.Equals("netstandard", StringComparison.OrdinalIgnoreCase)
        || name.Equals("mscorlib", StringComparison.OrdinalIgnoreCase);

    // A subfolder of the shadow folder (a culture: fr/); never outside it.
    private static string SafeFolder(string shadow, string subDirectory)
    {
        if (subDirectory.Length == 0)
        {
            return shadow;
        }

        string folder = Path.GetFullPath(Path.Combine(shadow, subDirectory));
        string root = Path.GetFullPath(shadow) + Path.DirectorySeparatorChar;
        return folder.StartsWith(root, StringComparison.Ordinal) ? folder : shadow;
    }

    // The assemblies the host has (the runtime's, its own folder's and those already loaded), with their versions.
    private static Dictionary<string, Version?> HostAssemblyVersions()
    {
        var versions = new Dictionary<string, Version?>(StringComparer.OrdinalIgnoreCase);
        IEnumerable<string> paths = AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") is string tpa
            ? tpa.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            : [];
        foreach (string path in paths.Concat(Directory.EnumerateFiles(AppContext.BaseDirectory, "*.dll")))
        {
            versions.TryAdd(Path.GetFileNameWithoutExtension(path), VersionOf(path));
        }

        // And what is already loaded: the project's MAUI NT in a published host (ProjectFramework).
        foreach (AssemblyName loaded in ProjectFramework.Loaded.Where(n => n.Name is not null))
        {
            versions.TryAdd(loaded.Name!, loaded.Version);
        }

        return versions;
    }

    private static Version? VersionOf(string path)
    {
        try
        {
            return AssemblyName.GetAssemblyName(path).Version;
        }
        catch (Exception e) when (e is IOException or BadImageFormatException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>The file of a native library in the shadow folder, by the names the runtime would try, or null.</summary>
    internal static string? NativeLibraryIn(string folder, string library)
    {
        if (Path.IsPathRooted(library) || library.Contains('/', StringComparison.Ordinal) || library.Contains('\\', StringComparison.Ordinal))
        {
            return null;
        }

        string[] extensions = OperatingSystem.IsWindows() ? [".dll"] : OperatingSystem.IsMacOS() ? [".dylib", ".so"] : [".so"];
        IEnumerable<string> names = extensions.SelectMany(e => new[] { library + e, "lib" + library + e }).Prepend(library);
        return names.Select(n => Path.Combine(folder, n)).FirstOrDefault(File.Exists);
    }

    /// <summary>
    /// Deletes the shadow folders of surface hosts that are no longer running (ended without cleaning up: killed, or on
    /// Windows, where a loaded file cannot be deleted). A folder of a running host, or one without an owner that is
    /// younger than a day, is kept.
    /// </summary>
    internal static void DeleteStaleShadows(string temp)
    {
        IEnumerable<string> folders;
        try
        {
            folders = Directory.EnumerateDirectories(temp, ShadowPrefix + "*").ToArray();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return;
        }

        foreach (string folder in folders)
        {
            if (!IsStale(folder))
            {
                continue;
            }

            TryDelete(folder);
        }
    }

    private static bool IsStale(string folder)
    {
        try
        {
            string owner = Path.Combine(folder, OwnerFile);
            if (!File.Exists(owner))
            {
                return Directory.GetLastWriteTimeUtc(folder) < DateTime.UtcNow.AddDays(-1);
            }

            if (!int.TryParse(File.ReadAllText(owner).Trim(), System.Globalization.CultureInfo.InvariantCulture, out int pid))
            {
                return true;
            }

            try
            {
                using var process = System.Diagnostics.Process.GetProcessById(pid);
                return process.HasExited;
            }
            catch (ArgumentException)
            {
                return true; // not running
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return false;
        }
    }

    private static void TryDelete(string folder)
    {
        try
        {
            Directory.Delete(folder, recursive: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Files can stay locked until their process exits (Windows); the next host deletes it.
        }
    }

    /// <summary>
    /// Builds the designers of the process: the built-in ones, then those of the project's design assemblies (later
    /// tables win at the same type). A design assembly that cannot be loaded, or whose metadata throws, is a problem
    /// of every document (<c>designer-extension</c>); the documents still open.
    /// </summary>
    public (FeatureHost Features, HostDiagnostic[] Problems, Assembly[] Loaded) LoadDesignAssemblies()
    {
        FeatureHost features = HostDesign.BuiltInFeatures();
        var failures = new List<FeatureFailure>();
        var problems = new List<HostDiagnostic>();
        var loaded = new List<Assembly>();
        features.Failed += failures.Add;
        try
        {
            foreach (string path in DesignAssemblyPaths)
            {
                try
                {
                    Assembly assembly = AssemblyLoadContext.Default.LoadFromAssemblyPath(path);
                    features.AddAssembly(assembly);
                    loaded.Add(assembly);
                }
                catch (Exception e) when (e is IOException or BadImageFormatException or TypeLoadException or ReflectionTypeLoadException or CustomAttributeFormatException)
                {
                    HostStderr.Write($"design assembly {Path.GetFileName(path)} could not be loaded ({e.GetType().Name})", e.Message);
                    problems.Add(new HostDiagnostic
                    {
                        Message = $"The design assembly {Path.GetFileName(path)} could not be loaded: {e.Message}",
                        Code = "designer-extension",
                    });
                }
            }
        }
        finally
        {
            features.Failed -= failures.Add;
        }

        return (features, [.. problems, .. HostDesign.Failures(failures) ?? []], [.. loaded]);
    }

    public void Dispose() => TryDelete(shadowDirectory);
}

/// <summary>
/// Loads a project's native library by path through the load context API (what the runtime does for an app's own
/// native assets); the designer itself declares no native calls.
/// </summary>
internal sealed class NativeLoader : AssemblyLoadContext
{
    public static readonly NativeLoader Instance = new();

    private NativeLoader()
        : base("MAUI NT designer native libraries", isCollectible: false)
    {
    }

    /// <summary>The library's handle, or zero when it cannot be loaded.</summary>
    public IntPtr Load(string path)
    {
        try
        {
            return LoadUnmanagedDllFromPath(path);
        }
        catch (Exception e) when (e is DllNotFoundException or BadImageFormatException or IOException)
        {
            return IntPtr.Zero;
        }
    }

    protected override Assembly? Load(AssemblyName assemblyName) => null;
}
