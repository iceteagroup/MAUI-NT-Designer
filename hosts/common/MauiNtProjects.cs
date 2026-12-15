// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace MauiNT.Designer.Hosts;

/// <summary>
/// Which projects and XAML files are MAUI NT's, and which of the bundled servers designs a project (M7). The IDE hosts
/// offer the designer on a <c>.xaml</c> file only when it is MAUI XAML (the root element in MAUI's namespace) of a
/// MAUI NT project, or outside any project, so WPF and WinUI files stay with their designers and the XAML of a stock
/// MAUI project with Microsoft's MAUI tooling. Shared by the Visual Studio extension and the Rider backend (compiled
/// into each); VS Code's <c>src/projects.ts</c> has the same rules. No SDK types, so it is tested alone.
/// </summary>
public static class MauiNtProjects
{
    /// <summary>MAUI's XAML namespace.</summary>
    public const string MauiNamespace = "http://schemas.microsoft.com/dotnet/2021/maui";

    /// <summary>MAUI's global XAML namespace (a root element in it, or with no default namespace at all: MAUI's implicit xmlns).</summary>
    public const string MauiGlobalNamespace = "http://schemas.microsoft.com/dotnet/maui/global";

    /// <summary>The frameworks the designer is built for, newest first: each has its own server in a package.</summary>
    public static readonly IReadOnlyList<string> ServerFrameworks = ["net11.0", "net10.0"];

    private static readonly Regex Comments = new("<!--.*?-->", RegexOptions.Singleline | RegexOptions.CultureInvariant);
    private static readonly Regex RootTag = new(@"<(?![?!])([\w.:-]+)((?:[^>""']|""[^""]*""|'[^']*')*)>?", RegexOptions.CultureInvariant);
    private static readonly Regex Xmlns = new(@"xmlns(?::([\w.-]+))?\s*=\s*(?:""([^""]*)""|'([^']*)')", RegexOptions.CultureInvariant);
    private static readonly Regex Frameworks = new(@"<TargetFrameworks?(?:\s[^>]*)?>([^<]*)</TargetFrameworks?>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex NetFramework = new(@"^net(\d+)\.(\d+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex ObjFolder = new(@"<(MSBuildProjectExtensionsPath|BaseIntermediateOutputPath)(?:\s[^>]*)?>([^<]*)</\1>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex AssetsFramework = new(@"""(net\d+\.\d+)(?:-[\w.]+)?(?:/[\w.-]+)?""\s*:\s*\{", RegexOptions.CultureInvariant);
    private static readonly Regex PropsUseMauiNt = new(@"<UseMauiNt(?:\s[^>]*)?>\s*true\s*</UseMauiNt>|<Import\s[^>]*MauiNt[^>]*>|Include\s*=\s*[""'](MauiNt|(IceTeaGroup\.)?MAUI-NT)|Sdk\s*=\s*[""'](IceTeaGroup\.)?MAUI-NT", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly ConcurrentDictionary<(string Dotnet, int Major), bool> Runtimes = new();

    /// <summary>
    /// Whether a project uses MAUI NT, from its project file's text and its restore's assets (<c>obj/project.assets.json</c>,
    /// or null): it does not set UseWPF, and it names MAUI NT outside comments (the <c>IceTeaGroup.MAUI-NT</c> SDK or package, or <c>MAUI-NT</c>, its id before, the
    /// <c>MauiNt</c> packages, MAUI NT's projects or props by path, <c>UseMauiNt</c>), or its restore does.
    /// </summary>
    public static bool IsMauiNtProjectText(string project, string? assets)
    {
        string text = Comments.Replace(project, string.Empty);
        return !Regex.IsMatch(text, @"<UseWPF>\s*true\s*</UseWPF>", RegexOptions.IgnoreCase)
            && (Regex.IsMatch(text, @"MauiNt|MAUI-NT", RegexOptions.IgnoreCase)
                || (assets?.IndexOf("\"MauiNt", StringComparison.OrdinalIgnoreCase) ?? -1) >= 0
                || (assets?.IndexOf("\"MAUI-NT", StringComparison.OrdinalIgnoreCase) ?? -1) >= 0
                || (assets?.IndexOf("\"IceTeaGroup.MAUI-NT", StringComparison.OrdinalIgnoreCase) ?? -1) >= 0);
    }

    /// <summary>
    /// Whether a project file uses MAUI NT (<see cref="IsMauiNtProjectText"/>, with its restore's assets wherever the build
    /// writes them, <see cref="AssetsFile"/>); a Directory.Build.props above it counts when it brings MAUI NT to its projects
    /// (UseMauiNt, a MauiNt import or package, the SDK). False when the project cannot be read.
    /// </summary>
    public static bool IsMauiNtProject(string project)
    {
        try
        {
            string text = File.ReadAllText(project);
            if (BuildProps(project) is { } props && PropsUseMauiNt.IsMatch(Comments.Replace(ReadOrEmpty(props), string.Empty)))
            {
                text += "\n<!-- Directory.Build.props --><UseMauiNt>true</UseMauiNt>";
            }

            string? assets = AssetsFile(project);
            return IsMauiNtProjectText(text, assets is null ? null : File.ReadAllText(assets));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return false;
        }
    }

    /// <summary>The nearest Directory.Build.props at or above a project's folder (MSBuild imports that one), or null.</summary>
    public static string? BuildProps(string project)
    {
        try
        {
            for (DirectoryInfo? folder = new FileInfo(project).Directory; folder is not null; folder = folder.Parent)
            {
                string props = Path.Combine(folder.FullName, "Directory.Build.props");
                if (File.Exists(props))
                {
                    return props;
                }
            }
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException or IOException or UnauthorizedAccessException)
        {
            // Not a path.
        }

        return null;
    }

    /// <summary>
    /// The project's restore assets (<c>project.assets.json</c>): in an obj folder the project or its Directory.Build.props
    /// names (MSBuildProjectExtensionsPath, BaseIntermediateOutputPath), in <c>obj/</c> beside it, or in an artifacts
    /// folder above it (UseArtifactsOutput: <c>artifacts/obj/&lt;project&gt;/</c>); null when there is none.
    /// </summary>
    public static string? AssetsFile(string project)
    {
        try
        {
            string dir = Path.GetDirectoryName(Path.GetFullPath(project))!;
            string name = Path.GetFileNameWithoutExtension(project);
            var candidates = new List<string>();
            foreach (string? file in new[] { project, BuildProps(project) })
            {
                if (file is null)
                {
                    continue;
                }

                foreach (Match declared in ObjFolder.Matches(Comments.Replace(ReadOrEmpty(file), string.Empty)))
                {
                    // MSBuild accepts either separator in a path: a Windows-written value names the same folder on Linux and macOS.
                    string value = declared.Groups[2].Value.Trim()
                        .Replace('\\', Path.DirectorySeparatorChar)
                        .Replace("$(MSBuildProjectName)", name)
                        .Replace("$(MSBuildProjectDirectory)", dir)
                        .Replace("$(MSBuildThisFileDirectory)", Path.GetDirectoryName(Path.GetFullPath(file)) + Path.DirectorySeparatorChar);
                    if (value.Length > 0 && value.IndexOf("$(", StringComparison.Ordinal) < 0)
                    {
                        candidates.Add(Path.Combine(Path.GetFullPath(Path.Combine(dir, value)), "project.assets.json"));
                    }
                }
            }

            candidates.Add(Path.Combine(dir, "obj", "project.assets.json"));
            for (DirectoryInfo? folder = new DirectoryInfo(dir); folder is not null; folder = folder.Parent)
            {
                candidates.Add(Path.Combine(folder.FullName, "artifacts", "obj", name, "project.assets.json"));
            }

            return candidates.FirstOrDefault(File.Exists);
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>The last change of a project, its Directory.Build.props and its restore's assets: answers about it keep until it changes.</summary>
    public static DateTime ProjectStamp(string project)
    {
        DateTime stamp = DateTime.MinValue;
        foreach (string? file in new[] { project, BuildProps(project), AssetsFile(project) })
        {
            if (file is not null && File.Exists(file) && File.GetLastWriteTimeUtc(file) > stamp)
            {
                stamp = File.GetLastWriteTimeUtc(file);
            }
        }

        return stamp;
    }

    private static string ReadOrEmpty(string file)
    {
        try
        {
            return File.ReadAllText(file);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return string.Empty;
        }
    }

    /// <summary>
    /// Whether a XAML text is MAUI XAML: its root element is in MAUI's namespace or MAUI's global one (the default
    /// namespace, or the prefix the root element uses), or it has no prefix and no default namespace (MAUI's implicit
    /// xmlns). WPF, WinUI and Xamarin.Forms XAML is not.
    /// </summary>
    public static bool IsMauiXaml(string text)
    {
        Match root = RootTag.Match(Comments.Replace(text, string.Empty));
        if (!root.Success)
        {
            return false;
        }

        string name = root.Groups[1].Value;
        int colon = name.IndexOf(':');
        string prefix = colon < 0 ? string.Empty : name.Substring(0, colon);
        foreach (Match xmlns in Xmlns.Matches(root.Groups[2].Value))
        {
            string declared = xmlns.Groups[1].Success ? xmlns.Groups[1].Value : string.Empty;
            string uri = xmlns.Groups[2].Success ? xmlns.Groups[2].Value : xmlns.Groups[3].Value;
            if (declared == prefix)
            {
                return uri is MauiNamespace or MauiGlobalNamespace;
            }
        }

        // No declaration of the root's namespace: MAUI's implicit xmlns (the global namespace) for an unprefixed root.
        return prefix.Length == 0;
    }

    /// <summary>The nearest project file (<c>*.csproj</c>; MAUI has no Visual Basic) in the file's folder or above, the first by name; null outside any project.</summary>
    public static string? NearestProject(string file)
    {
        try
        {
            for (DirectoryInfo? folder = new FileInfo(file).Directory; folder is not null; folder = folder.Parent)
            {
                string? project = null;
                try
                {
                    project = folder.GetFiles("*.csproj").Select(f => f.FullName).OrderBy(f => f, StringComparer.Ordinal).FirstOrDefault();
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    // An unreadable folder: keep looking above.
                }

                if (project is not null)
                {
                    return project;
                }
            }
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
        {
            // Not a file path.
        }

        return null;
    }

    /// <summary>
    /// Whether the designer is offered on a XAML file (its text, and its project's file or null): MAUI XAML of a MAUI NT
    /// project, or of no project.
    /// </summary>
    public static bool IsDesignable(string xaml, string? project) =>
        IsMauiXaml(xaml) && (project is null || IsMauiNtProject(project));

    /// <summary>Whether the designer is offered on a XAML file (<see cref="IsDesignable(string, string?)"/>, with its nearest project).</summary>
    public static bool IsDesignableFile(string file)
    {
        try
        {
            char[] buffer = new char[8192];
            int read;
            using (var reader = new StreamReader(file))
            {
                read = reader.ReadBlock(buffer, 0, buffer.Length);
            }

            return IsDesignable(new string(buffer, 0, read), NearestProject(file));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return false;
        }
    }

    /// <summary>
    /// The project's target frameworks (TargetFramework or TargetFrameworks, outside comments); the MAUI-NT SDK's
    /// net11.0 when the project names neither and uses that SDK; else none.
    /// </summary>
    public static IReadOnlyList<string> TargetFrameworks(string project)
    {
        string text = Comments.Replace(project, string.Empty);
        var frameworks = Frameworks.Matches(text).Cast<Match>()
            .SelectMany(m => m.Groups[1].Value.Split(';'))
            .Select(f => f.Trim())
            .Where(f => f.Length > 0 && f.IndexOf('$') < 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (frameworks.Count == 0 && Regex.IsMatch(text, @"Sdk\s*=\s*[""'](IceTeaGroup\.)?MAUI-NT", RegexOptions.IgnoreCase))
        {
            frameworks.Add("net11.0");
        }

        return frameworks;
    }

    /// <summary>
    /// The framework of the server that designs a project (one of <see cref="ServerFrameworks"/>): the newest one the
    /// project targets whose runtime is installed (net10.0 for a net10.0 project, so it designs with the .NET 10 MAUI NT
    /// it builds with); else the newest installed, which can run and says what the project needs; else, with no runtime
    /// found, the newest one the project targets.
    /// </summary>
    /// <param name="project">The project file's text, or null.</param>
    /// <param name="hasRuntime">Whether the .NET runtime of a major version is installed.</param>
    public static string ServerFramework(string? project, Func<int, bool> hasRuntime)
    {
        var targeted = (project is null ? [] : TargetFrameworks(project))
            .Select(f => NetFramework.Match(f))
            .Where(m => m.Success)
            .Select(m => int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture))
            .ToList();
        foreach (Func<int, bool> fits in new Func<int, bool>[] { m => targeted.Contains(m) && hasRuntime(m), hasRuntime, targeted.Contains })
        {
            foreach (string framework in ServerFrameworks)
            {
                if (fits(Major(framework)))
                {
                    return framework;
                }
            }
        }

        // A project for an older or newer .NET only, or no runtime found: the newest server older than its newest
        // framework, else the oldest server.
        int newest = targeted.Count > 0 ? targeted.Max() : int.MaxValue;
        return ServerFrameworks.FirstOrDefault(f => Major(f) <= newest) ?? ServerFrameworks[ServerFrameworks.Count - 1];
    }

    /// <summary>
    /// The server a package bundles for a project: <c>&lt;folder&gt;/&lt;framework&gt;/MauiNT.Designer.Server.dll</c> for
    /// the project's <see cref="ServerFramework"/>, else another framework's, else the server directly in the folder; null
    /// when the folder has none.
    /// </summary>
    /// <param name="folder">The package's <c>server</c> folder.</param>
    /// <param name="project">The project file, or null.</param>
    /// <param name="hasRuntime">Whether a .NET runtime is installed; null asks <paramref name="dotnet"/> <c>--list-runtimes</c>.</param>
    /// <param name="dotnet">The dotnet that runs the server.</param>
    public static string? BundledServer(string folder, string? project, Func<int, bool>? hasRuntime = null, string dotnet = "dotnet")
    {
        string? text = project is null ? null : FrameworksText(project);
        string chosen = ServerFramework(text, hasRuntime ?? (major => HasRuntime(major, dotnet)));
        foreach (string framework in new[] { chosen }.Concat(ServerFrameworks.Where(f => f != chosen)))
        {
            string candidate = Path.Combine(folder, framework, ServerDll);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        string flat = Path.Combine(folder, ServerDll);
        return File.Exists(flat) ? flat : null;
    }

    /// <summary>
    /// A project's text for its frameworks: the project file, else (naming none) with its Directory.Build.props, else
    /// with the frameworks its restore's assets list; null when the project cannot be read.
    /// </summary>
    internal static string? FrameworksText(string project)
    {
        string text;
        try
        {
            text = File.ReadAllText(project);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }

        if (TargetFrameworks(text).Count == 0 || !Frameworks.IsMatch(Comments.Replace(text, string.Empty)))
        {
            string props = BuildProps(project) is { } file ? ReadOrEmpty(file) : string.Empty;
            if (TargetFrameworks(props).Count > 0)
            {
                return props + "\n" + text;
            }

            if (AssetsFile(project) is { } assets)
            {
                var listed = AssetsFramework.Matches(ReadOrEmpty(assets)).Cast<Match>().Select(m => m.Groups[1].Value).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                if (listed.Count > 0)
                {
                    return "<TargetFrameworks>" + string.Join(";", listed) + "</TargetFrameworks>\n" + text;
                }
            }
        }

        return text;
    }

    /// <summary>The server's assembly name.</summary>
    public const string ServerDll = "MauiNT.Designer.Server.dll";

    /// <summary>
    /// Whether <c>dotnet --list-runtimes</c> lists the runtimes the server needs of a major version (<see cref="ListsRuntime"/>);
    /// asked once per dotnet and version. A dotnet that could not be asked is asked again next time.
    /// </summary>
    public static bool HasRuntime(int major, string dotnet = "dotnet")
    {
        if (Runtimes.TryGetValue((dotnet, major), out bool known))
        {
            return known;
        }

        try
        {
            var info = new ProcessStartInfo(dotnet, "--list-runtimes")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                CreateNoWindow = true,
            };
            using Process? process = Process.Start(info);
            if (process is null)
            {
                return false;
            }

            string output = process.StandardOutput.ReadToEnd();
            if (!process.WaitForExit(10000) || process.ExitCode != 0)
            {
                return false;
            }

            return Runtimes[(dotnet, major)] = ListsRuntime(output, major);
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or IOException)
        {
            return false;
        }
    }

    /// <summary>
    /// Whether a <c>dotnet --list-runtimes</c> output lists the runtimes the server needs of a major version:
    /// Microsoft.NETCore.App and Microsoft.AspNetCore.App (the server is an ASP.NET Core app).
    /// </summary>
    public static bool ListsRuntime(string output, int major) =>
        Regex.IsMatch(output, $@"^Microsoft\.NETCore\.App {major}\.", RegexOptions.Multiline | RegexOptions.CultureInvariant)
        && Regex.IsMatch(output, $@"^Microsoft\.AspNetCore\.App {major}\.", RegexOptions.Multiline | RegexOptions.CultureInvariant);

    private static int Major(string framework) => int.Parse(NetFramework.Match(framework).Groups[1].Value, CultureInfo.InvariantCulture);
}
