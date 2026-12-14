// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using Microsoft.Build.Evaluation;
using Microsoft.Build.Execution;
using Microsoft.Build.Framework;

namespace MauiNT.Designer.ProjectSystem;

/// <summary>The part of <see cref="DesignTimeBuild"/> that uses MSBuild types.</summary>
internal static class MSBuildDesignTimeBuild
{
    // ResolveReferences fills ReferenceCopyLocalPaths (package, reference and project-reference runtime files)
    // without compiling; these are the properties the SDK and IDEs use for design-time builds.
    private static readonly string[] Targets = ["ResolveReferences"];

    public static DesignTimeBuildResult Build(string projectPath, string configuration)
    {
        var globalProperties = new Dictionary<string, string>
        {
            ["Configuration"] = configuration,
            ["DesignTimeBuild"] = "true",
            ["BuildingProject"] = "false",
            ["SkipCompilerExecution"] = "true",
            ["ProvideCommandLineArgs"] = "true",

            // Class libraries do not copy NuGet package assemblies to their output by default, so without this
            // ReferenceCopyLocalPaths would lack the package dependencies the surface host must load.
            ["CopyLocalLockFileAssemblies"] = "true",
        };

        var errors = new ErrorLogger();
        using var collection = new ProjectCollection(globalProperties);
        ProjectInstance instance;
        try
        {
            Project loaded = collection.LoadProject(projectPath);
            if (string.IsNullOrEmpty(loaded.GetPropertyValue("TargetFramework"))
                && ChooseTargetFramework(loaded.GetPropertyValue("TargetFrameworks")) is { } targetFramework)
            {
                // A multi-targeted project: the outer build has no references; design with one framework.
                loaded = collection.LoadProject(projectPath, new Dictionary<string, string>(globalProperties) { ["TargetFramework"] = targetFramework }, toolsVersion: null);
            }

            instance = loaded.CreateProjectInstance();
        }
        catch (Microsoft.Build.Exceptions.InvalidProjectFileException e)
        {
            return new DesignTimeBuildResult(null, [e.Message]);
        }

        BuildResult result = BuildManager.DefaultBuildManager.Build(
            new BuildParameters(collection) { Loggers = [errors], DisableInProcNode = false, EnableNodeReuse = false },
            new BuildRequestData(instance, Targets));
        if (result.OverallResult != BuildResultCode.Success)
        {
            return new DesignTimeBuildResult(null, errors.Errors.Count > 0 ? errors.Errors : ["The design-time build failed."]);
        }

        string targetPath = instance.GetPropertyValue("TargetPath");
        if (string.IsNullOrEmpty(targetPath))
        {
            return new DesignTimeBuildResult(null, ["The project has no TargetPath; only SDK-style .NET projects are supported."]);
        }

        CopyLocalFile[] files = SelectForThisPlatform(instance.GetItems("ReferenceCopyLocalPaths")
            .Select(i => (Path: i.GetMetadataValue("FullPath"), SubDirectory: i.GetMetadataValue("DestinationSubDirectory"))));
        var project = new ProjectInfo
        {
            ProjectPath = projectPath,
            TargetPath = targetPath,
            AssemblyName = instance.GetPropertyValue("AssemblyName"),
            TargetFramework = instance.GetPropertyValue("TargetFramework"),
            CopyLocalPaths = [.. files.Where(f => f.SubDirectory.Length == 0 && f.Path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)).Select(f => f.Path)],
            CopyLocalFiles = files,
            ApplicationDefinition = instance.GetItems("ApplicationDefinition").Select(i => i.GetMetadataValue("FullPath")).FirstOrDefault()
                ?? ApplicationXaml(instance.GetItems("MauiXaml").Select(i => i.GetMetadataValue("FullPath"))),
        };
        return new DesignTimeBuildResult(project, []);
    }

    /// <summary>
    /// The framework to design a multi-targeted project with: the one of the running .NET (the surface host runs on
    /// it), else the first listed. Plain <c>netX.Y</c> frameworks are preferred to platform ones (<c>-android</c>).
    /// </summary>
    /// <param name="targetFrameworks">The project's TargetFrameworks, separated by semicolons.</param>
    /// <returns>The framework, or null when none is listed.</returns>
    internal static string? ChooseTargetFramework(string targetFrameworks)
    {
        string[] all = [.. targetFrameworks.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];
        string running = $"net{Environment.Version.Major}.{Environment.Version.Minor}";
        return all.FirstOrDefault(f => f == running)
            ?? all.FirstOrDefault(f => !f.Contains('-', StringComparison.Ordinal))
            ?? all.FirstOrDefault();
    }

    /// <summary>
    /// The application's XAML among a MAUI project's XAML files (MauiXaml items; MAUI has no ApplicationDefinition):
    /// App.xaml by convention, else the first whose root element is an Application.
    /// </summary>
    /// <param name="files">The full paths of the XAML files.</param>
    /// <returns>The application XAML, or null.</returns>
    internal static string? ApplicationXaml(IEnumerable<string> files)
    {
        string[] all = [.. files];
        return all.FirstOrDefault(f => string.Equals(Path.GetFileName(f), "App.xaml", StringComparison.OrdinalIgnoreCase) && RootIsApplication(f))
            ?? all.FirstOrDefault(RootIsApplication);
    }

    private static bool RootIsApplication(string file)
    {
        try
        {
            using var reader = System.Xml.XmlReader.Create(file, new System.Xml.XmlReaderSettings { DtdProcessing = System.Xml.DtdProcessing.Ignore });
            return reader.MoveToContent() == System.Xml.XmlNodeType.Element && reader.LocalName == "Application";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Xml.XmlException)
        {
            return false;
        }
    }

    /// <summary>
    /// Keeps the files a portable app would load on this machine: the plain ones (with their folder: a satellite
    /// assembly's culture), plus the runtime-specific ones (<c>runtimes/&lt;rid&gt;/lib/...</c>,
    /// <c>runtimes/&lt;rid&gt;/native/</c>) for the best-matching runtime identifier, listed last so they win, in the output
    /// folder itself. Files for other platforms are dropped, so a wrong-architecture copy can never be loaded.
    /// </summary>
    internal static CopyLocalFile[] SelectForThisPlatform(IEnumerable<(string Path, string SubDirectory)> items) =>
        SelectForPlatform(items, System.Runtime.InteropServices.RuntimeInformation.RuntimeIdentifier);

    internal static CopyLocalFile[] SelectForPlatform(IEnumerable<(string Path, string SubDirectory)> items, string runtimeIdentifier)
    {
        string[] fallbacks = RuntimeFallbacks(runtimeIdentifier);
        var plain = new List<CopyLocalFile>();
        var specific = new Dictionary<string, (int Rank, string Path)>(StringComparer.OrdinalIgnoreCase);
        foreach ((string path, string subDirectory) in items)
        {
            string sub = subDirectory.Replace('\\', '/');
            if (!sub.StartsWith("runtimes/", StringComparison.OrdinalIgnoreCase))
            {
                plain.Add(new CopyLocalFile(path, sub.Trim('/') is { Length: > 0 } folder ? folder + "/" : string.Empty));
                continue;
            }

            string rid = sub["runtimes/".Length..].Split('/')[0];
            int rank = Array.IndexOf(fallbacks, rid.ToLowerInvariant());
            if (rank < 0)
            {
                continue;
            }

            string name = System.IO.Path.GetFileName(path);
            if (!specific.TryGetValue(name, out var best) || rank < best.Rank)
            {
                specific[name] = (rank, path);
            }
        }

        return
        [
            .. plain.DistinctBy(f => f.Path, StringComparer.Ordinal).OrderBy(f => f.Path, StringComparer.Ordinal),
            .. specific.Values.Select(v => new CopyLocalFile(v.Path, string.Empty)).OrderBy(f => f.Path, StringComparer.Ordinal),
        ];
    }

    /// <summary>
    /// The runtime identifiers whose files run on <paramref name="rid"/>, the best first: linux-x64 → linux-x64, linux,
    /// unix; linux-musl-x64 → linux-musl-x64, linux-musl, linux-x64, linux, unix; win-arm64 → win-arm64, win;
    /// osx-arm64 → osx-arm64, osx, unix.
    /// </summary>
    internal static string[] RuntimeFallbacks(string rid)
    {
        rid = rid.ToLowerInvariant();
        int dash = rid.LastIndexOf('-');
        string os = dash < 0 ? rid : rid[..dash];
        string architecture = dash < 0 ? string.Empty : rid[(dash + 1)..];
        if (os.StartsWith("win", StringComparison.Ordinal))
        {
            return dash < 0 ? [rid] : [rid, "win"];
        }

        var chain = new List<string> { rid };
        if (dash >= 0)
        {
            chain.Add(os);
        }

        // linux-musl and linux-bionic run linux's portable files too (the .NET runtime graph).
        if (os is "linux-musl" or "linux-bionic")
        {
            if (architecture.Length > 0)
            {
                chain.Add("linux-" + architecture);
            }

            chain.Add("linux");
        }

        chain.Add("unix");
        return [.. chain.Distinct(StringComparer.Ordinal)];
    }

    private sealed class ErrorLogger : ILogger
    {
        public List<string> Errors { get; } = [];

        public LoggerVerbosity Verbosity { get; set; } = LoggerVerbosity.Quiet;

        public string? Parameters { get; set; }

        public void Initialize(IEventSource eventSource) =>
            eventSource.ErrorRaised += (_, e) => Errors.Add($"{e.File}({e.LineNumber},{e.ColumnNumber}): {e.Code}: {e.Message}");

        public void Shutdown()
        {
        }
    }
}
