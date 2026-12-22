// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using MauiNT.Designer.Core.Hosting;

namespace MauiNT.Designer.SurfaceHost.Tests;

/// <summary>The project's code in the surface host: what is shadow-copied, and what a failure to load it leaves.</summary>
public sealed class ProjectAssembliesTests : IDisposable
{
    // A project's native library (here HarfBuzz's, which the host ships for its RID) loads by path; a missing one does not.
    [Fact]
    public void NativeLibrariesOfTheProjectLoadByPath()
    {
        string rid = System.Runtime.InteropServices.RuntimeInformation.RuntimeIdentifier;
        string native = Path.Combine(AppContext.BaseDirectory, "runtimes", rid, "native");
        string? library = Directory.Exists(native) ? Directory.GetFiles(native).FirstOrDefault(f => Path.GetFileName(f).Contains("HarfBuzz", StringComparison.OrdinalIgnoreCase)) : null;
        if (library is not null)
        {
            Assert.NotEqual(IntPtr.Zero, NativeLoader.Instance.Load(library));
        }

        Assert.Equal(IntPtr.Zero, NativeLoader.Instance.Load(Path.Combine(AppContext.BaseDirectory, "missing-native.so")));
    }

    // "Disable project code": the host takes MAUI NT and what it references from the project's files, and nothing that
    // is only the project's (here this test assembly and xunit stand for the project's code and its control libraries).
    [Fact]
    public void WithProjectCodeDisabledOnlyMauiNtAndItsReferencesResolve()
    {
        Dictionary<string, string> all = Directory.GetFiles(AppContext.BaseDirectory, "*.dll")
            .ToDictionary(f => Path.GetFileNameWithoutExtension(f), StringComparer.OrdinalIgnoreCase);
        Dictionary<string, string> framework = ProjectFramework.FrameworkFiles(all);

        Assert.Contains("MauiNt", framework.Keys);
        Assert.Contains(framework.Keys, n => n.StartsWith("Microsoft.Maui", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(typeof(ProjectAssembliesTests).Assembly.GetName().Name!, framework.Keys);
        Assert.DoesNotContain("xunit.core", framework.Keys);
        Assert.DoesNotContain("MauiNT.Designer.SurfaceHost", framework.Keys);
    }

    private readonly string folder = Directory.CreateTempSubdirectory("designer-project-assemblies-").FullName;

    public void Dispose() => Directory.Delete(folder, recursive: true);

    // Satellite assemblies share a file name: each keeps its culture folder. Native libraries are copied too.
    [Fact]
    public void SatelliteAssembliesKeepTheirCultureFolder()
    {
        string main = Copy(typeof(ProjectAssembliesTests).Assembly.Location, "out", "Project.dll");
        string library = Copy(typeof(Xunit.FactAttribute).Assembly.Location, "pkg", "Library.dll");
        string french = Write("pkg/fr/Library.resources.dll", "fr");
        string german = Write("pkg/de/Library.resources.dll", "de");
        string nativeName = OperatingSystem.IsWindows() ? "thing.dll" : OperatingSystem.IsMacOS() ? "libthing.dylib" : "libthing.so";
        string native = Write("pkg/native/" + nativeName, "native");
        string own = Write("out/fr/Project.resources.dll", "own fr");
        var manifest = new HostProjectManifest
        {
            TargetPath = main,
            CopyLocalPaths = [library],
            CopyLocalFiles = [new(library, ""), new(french, "fr/"), new(german, "de/"), new(native, ""), new(Write("pkg/evil.dll", "x"), "../../")],
        };

        string shadow = Directory.CreateDirectory(Path.Combine(folder, "shadow")).FullName;
        ProjectAssemblies.Shadowed copied = ProjectAssemblies.Shadow(manifest, shadow, new Dictionary<string, Version?>());

        Assert.Equal("fr", File.ReadAllText(Path.Combine(shadow, "fr", "Library.resources.dll")));
        Assert.Equal("de", File.ReadAllText(Path.Combine(shadow, "de", "Library.resources.dll")));
        Assert.Equal("own fr", File.ReadAllText(Path.Combine(shadow, "fr", "Project.resources.dll")));
        Assert.Equal(Path.Combine(shadow, nativeName), ProjectAssemblies.NativeLibraryIn(shadow, "thing"));
        Assert.True(File.Exists(Path.Combine(shadow, "evil.dll"))); // a folder outside the shadow folder is not followed
        Assert.Equal(Path.Combine(shadow, "Library.dll"), copied.Assemblies["Library"]);
        Assert.Equal(Path.Combine(shadow, "Project.dll"), copied.Assemblies["Project"]);
        Assert.DoesNotContain("Library.resources", copied.Assemblies.Keys);
        _ = own;
    }

    // An assembly the host has (xunit.assert, on this process's trusted platform assemblies) cannot be loaded from the
    // project in a newer version: the default load context refuses another file of the name. So it is not copied, and
    // the project gets one problem that names it and both versions (each element that needs it failed on its own).
    [Fact]
    public void ANewerVersionOfAnAssemblyTheHostHasIsTheHostsAndOneProblem()
    {
        System.Reflection.AssemblyName host = typeof(Xunit.Assert).Assembly.GetName();
        var version = new Version(host.Version!.Major + 1, 0, 0, 0);
        string newerFile = Path.Combine(Directory.CreateDirectory(Path.Combine(folder, "pkg")).FullName, host.Name + ".dll");
        var builder = new System.Reflection.Emit.PersistedAssemblyBuilder(new System.Reflection.AssemblyName(host.Name!) { Version = version }, typeof(object).Assembly);
        builder.DefineDynamicModule(host.Name!).DefineType("Newer.Marker", System.Reflection.TypeAttributes.Public).CreateType();
        builder.Save(newerFile);

        // What the default load context does with it (a resolver loading it from its path did this, and failed).
        Assert.Throws<FileLoadException>(() => System.Runtime.Loader.AssemblyLoadContext.Default.LoadFromAssemblyPath(newerFile));

        string main = Copy(typeof(ProjectAssembliesTests).Assembly.Location, "out", "Project.dll");
        string maui = Copy(typeof(Microsoft.Maui.Controls.Button).Assembly.Location, "pkg", "Microsoft.Maui.Controls.dll");
        var manifest = new HostProjectManifest { TargetPath = main, CopyLocalPaths = [newerFile, maui] };
        string shadow = Directory.CreateDirectory(Path.Combine(folder, "shadow")).FullName;
        ProjectAssemblies.Shadowed copied = ProjectAssemblies.Shadow(manifest, shadow, new Dictionary<string, Version?>
        {
            [host.Name!] = host.Version,
            ["Microsoft.Maui.Controls"] = new Version(1, 0),
        });
        Assert.DoesNotContain(host.Name!, copied.Assemblies.Keys);
        Assert.DoesNotContain("Microsoft.Maui.Controls", copied.Assemblies.Keys); // MAUI: always the host's, whatever version
        Assert.Equal((version, host.Version!), copied.Newer[host.Name!]);
        Assert.DoesNotContain("Microsoft.Maui.Controls", copied.Newer.Keys);

        HostDiagnostic problem = ProjectAssemblies.NewerThanHostProblem(copied.Newer)!;
        Assert.Equal("project-load", problem.Code);
        Assert.Contains($"{host.Name} {version} (the designer has {host.Version})", problem.Message, StringComparison.Ordinal);
        Assert.Null(ProjectAssemblies.NewerThanHostProblem(new Dictionary<string, (Version, Version)>()));

        // An older or equal version is the host's too, without a problem.
        string older = Directory.CreateDirectory(Path.Combine(folder, "older")).FullName;
        ProjectAssemblies.Shadowed withOlder = ProjectAssemblies.Shadow(manifest, older, new Dictionary<string, Version?> { [host.Name!] = new Version(version.Major + 1, 0) });
        Assert.DoesNotContain(host.Name!, withOlder.Assemblies.Keys);
        Assert.Empty(withOlder.Newer);
    }

    // The project's assembly is missing (deleted after the design-time build): one problem, no exception (the host
    // ended with a KeyNotFoundException), and no shadow folder is made for it.
    [Fact]
    public async Task AMissingProjectAssemblyIsAProjectProblem()
    {
        string manifestPath = Path.Combine(folder, "manifest.json");
        string missing = Path.Combine(folder, "bin", "Gone.dll");
        await File.WriteAllTextAsync(manifestPath, HostChannel.Serialize(new HostProjectManifest { TargetPath = missing, CopyLocalPaths = [] }));
        string? application = AppResources.ApplicationDefinition;
        try
        {
            HostDiagnostic problem = Assert.Single(await SurfaceHostMain.LoadProjectAsync(manifestPath));
            Assert.Equal("project-load", problem.Code);
            Assert.Contains("Gone.dll", problem.Message, StringComparison.Ordinal);
        }
        finally
        {
            AppResources.ApplicationDefinition = application;
        }

        Assert.Throws<FileNotFoundException>(() => ProjectAssemblies.Load(new HostProjectManifest { TargetPath = missing, CopyLocalPaths = [] }));
    }

    // A project for a newer .NET than the host's: one problem, its code is not loaded.
    [Fact]
    public async Task AProjectForANewerDotNetIsOneProblem()
    {
        string manifestPath = Path.Combine(folder, "manifest.json");
        string framework = $"net{Environment.Version.Major + 1}.0";
        await File.WriteAllTextAsync(manifestPath, HostChannel.Serialize(new HostProjectManifest { TargetPath = typeof(ProjectAssembliesTests).Assembly.Location, CopyLocalPaths = [], TargetFramework = framework }));
        string? application = AppResources.ApplicationDefinition;
        try
        {
            HostDiagnostic problem = Assert.Single(await SurfaceHostMain.LoadProjectAsync(manifestPath));
            Assert.Equal("project-load", problem.Code);
            Assert.Contains(framework, problem.Message, StringComparison.Ordinal);
        }
        finally
        {
            AppResources.ApplicationDefinition = application;
        }

        Assert.Null(HostFrameworks.Mismatch($"net{Environment.Version.Major}.0", Environment.Version));
        Assert.Null(HostFrameworks.Mismatch("netstandard2.0", Environment.Version));
        Assert.Null(HostFrameworks.Mismatch("net48", Environment.Version));
    }

    // The shadow folders of hosts that ended without cleaning up are deleted; a running host's are kept.
    [Fact]
    public void StaleShadowFoldersAreDeleted()
    {
        string dead = Directory.CreateDirectory(Path.Combine(folder, ProjectAssemblies.ShadowPrefix + "dead")).FullName;
        File.WriteAllText(Path.Combine(dead, ".owner"), "2147483646");
        string alive = Directory.CreateDirectory(Path.Combine(folder, ProjectAssemblies.ShadowPrefix + "alive")).FullName;
        File.WriteAllText(Path.Combine(alive, ".owner"), Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
        string young = Directory.CreateDirectory(Path.Combine(folder, ProjectAssemblies.ShadowPrefix + "young")).FullName;

        ProjectAssemblies.DeleteStaleShadows(folder);

        Assert.False(Directory.Exists(dead));
        Assert.True(Directory.Exists(alive));
        Assert.True(Directory.Exists(young));
    }

    private string Copy(string source, string subFolder, string name)
    {
        string target = Path.Combine(folder, subFolder, name);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.Copy(source, target, overwrite: true);
        return target;
    }

    private string Write(string relative, string text)
    {
        string target = Path.Combine(folder, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.WriteAllText(target, text);
        return target;
    }
}

/// <summary>The project's images on the surface, found by file name as MAUI finds them.</summary>
public sealed class ProjectImageFilesTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("designer-project-images-").FullName;

    public void Dispose() => Directory.Delete(folder, recursive: true);

    [Fact]
    public void AnImageSourceIsFoundByFileNameResourcesImagesFirst()
    {
        string images = Directory.CreateDirectory(Path.Combine(folder, "Resources", "Images")).FullName;
        string other = Directory.CreateDirectory(Path.Combine(folder, "Assets")).FullName;
        Directory.CreateDirectory(Path.Combine(folder, "bin"));
        File.WriteAllText(Path.Combine(images, "logo.png"), "images");
        File.WriteAllText(Path.Combine(other, "logo.png"), "assets");
        File.WriteAllText(Path.Combine(other, "photo.jpg"), "photo");
        File.WriteAllText(Path.Combine(folder, "bin", "only.png"), "bin");

        Assert.Equal(Path.Combine(images, "logo.png"), ProjectImageFiles.Find(folder, "logo.png"));
        Assert.Equal(Path.Combine(images, "logo.png"), ProjectImageFiles.Find(folder, "LOGO.png"));
        Assert.Equal(Path.Combine(other, "photo.jpg"), ProjectImageFiles.Find(folder, "photo.jpg"));
        Assert.Equal(Path.Combine(other, "logo.png"), Path.GetFullPath(ProjectImageFiles.Find(folder, "Assets/logo.png")!));
        Assert.Null(ProjectImageFiles.Find(folder, "only.png"));
        Assert.Null(ProjectImageFiles.Find(folder, "../outside.png"));
    }

    // A name the project does not have is not looked for in the whole tree again at once (a frame asks for every missing
    // image); a file added later is found once the names are older than the refresh time, and a file removed is not.
    [Fact]
    public void AMissingImageIsRememberedForAWhile()
    {
        string images = Directory.CreateDirectory(Path.Combine(folder, "Resources", "Images")).FullName;
        Assert.Null(ProjectImageFiles.Find(folder, "late.png"));
        File.WriteAllText(Path.Combine(images, "late.png"), "late");
        Assert.Null(ProjectImageFiles.Find(folder, "late.png", TimeSpan.FromHours(1)));
        Assert.Equal(Path.Combine(images, "late.png"), ProjectImageFiles.Find(folder, "late.png", TimeSpan.Zero));

        File.Delete(Path.Combine(images, "late.png"));
        Assert.Null(ProjectImageFiles.Find(folder, "late.png", TimeSpan.FromHours(1)));
    }
}
