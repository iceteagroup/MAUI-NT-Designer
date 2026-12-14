// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Concurrent;
using System.ComponentModel.Composition;
using System.IO;
using System.Text.RegularExpressions;
using MauiNT.Designer.Hosts;
using Microsoft.VisualStudio.ProjectSystem;

namespace MauiNT.Designer.VisualStudio;

/// <summary>
/// The images of MAUI NT views in Solution Explorer: a project-tree properties provider of the project system (a MEF
/// part) gives a view's .xaml (a page, a Window or a ContentView root) Visual Studio's own image of its kind with the
/// MAUI NT diamond, and its .xaml.cs the C# file image with the diamond. It applies to C# projects that are not WPF
/// projects (no WPF capability, which UseWPF adds) and use MAUI NT (<see cref="XamlFiles.IsMauiNTProject"/>), so other
/// projects keep Visual Studio's images.
/// </summary>
[Export(typeof(IProjectTreePropertiesProvider))]
[AppliesTo("CSharp & !WPF")]
[Order(10000)]
internal sealed class XamlIcons : IProjectTreePropertiesProvider
{
    private readonly UnconfiguredProject project;

    [ImportingConstructor]
    public XamlIcons(UnconfiguredProject project) => this.project = project;

    public void CalculatePropertyValues(IProjectTreeCustomizablePropertyContext propertyContext, IProjectTreeCustomizablePropertyValues propertyValues)
    {
        try
        {
            string? name = propertyContext.ItemName;
            if (propertyContext.IsFolder || name == null || Path.GetDirectoryName(project.FullPath) is not string folder || !XamlFiles.IsMauiNTProject(project.FullPath))
            {
                return;
            }

            string path = propertyContext.Metadata != null && propertyContext.Metadata.TryGetValue("FullPath", out string? full) && !string.IsNullOrEmpty(full)
                ? full
                : Path.GetFullPath(Path.Combine(folder, name));
            if (XamlFiles.Kind(path) is XamlKind kind)
            {
                var image = MauiNTImages.File(kind).ToProjectSystemType();
                propertyValues.Icon = image;
                propertyValues.ExpandedIcon = image;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // An item whose path cannot be read keeps its image.
        }
    }
}

/// <summary>Which XAML files are MAUI NT views, read from the files (testable without Visual Studio).</summary>
internal static class XamlFiles
{
    private static readonly ConcurrentDictionary<string, (DateTime Stamp, bool Result)> Projects = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Regex Root = new(@"<(?![?!])([\w.:-]+)", RegexOptions.CultureInvariant);

    /// <summary>
    /// Whether "Open in MAUI NT Designer" is offered for a selection: with no hierarchy selection (the Command
    /// Window) always; in Solution Explorer only when exactly one item is selected and it is a .xaml file the designer
    /// takes (<see cref="IsDesignable"/>), the selection the command opens.
    /// </summary>
    public static bool OffersOpenIn(System.Collections.Generic.IEnumerable<string>? selected) => OffersOpenIn(selected, IsDesignable);

    /// <summary><see cref="OffersOpenIn(System.Collections.Generic.IEnumerable{string}?)"/> with the test of a .xaml file.</summary>
    public static bool OffersOpenIn(System.Collections.Generic.IEnumerable<string>? selected, Func<string, bool> designable)
    {
        if (selected is null)
        {
            return true;
        }

        string? only = null;
        foreach (string path in selected)
        {
            if (only is not null)
            {
                return false;
            }

            only = path;
        }

        return only is not null && only.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase) && designable(only);
    }

    /// <summary>
    /// Whether the designer is offered on a .xaml file (M7): MAUI XAML of a MAUI NT project or of no project
    /// (<see cref="MauiNtProjects.IsDesignable"/>), so WPF, WinUI and stock MAUI files keep their own editors' commands.
    /// </summary>
    public static bool IsDesignable(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                return false;
            }

            char[] buffer = new char[8192];
            int read;
            using (var reader = new StreamReader(path))
            {
                read = reader.ReadBlock(buffer, 0, buffer.Length);
            }

            string? project = MauiNtProjects.NearestProject(path);
            return MauiNtProjects.IsMauiXaml(new string(buffer, 0, read)) && (project is null || IsMauiNTProject(project));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return false;
        }
    }

    /// <summary>A view's .xaml (by its root element) or its .xaml.cs (beside a view); null for any other file.</summary>
    public static XamlKind? Kind(string path)
    {
        if (path.EndsWith(".xaml.cs", StringComparison.OrdinalIgnoreCase))
        {
            string xaml = path.Substring(0, path.Length - 3);
            return File.Exists(xaml) && ViewKind(xaml) != null ? XamlKind.CodeBehind : null;
        }

        return path.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase) && File.Exists(path) ? ViewKind(path) : null;
    }

    /// <summary>
    /// The kind of a view's root element: a page (ContentPage, TabbedPage, FlyoutPage, NavigationPage, Shell), a Window,
    /// or a view (ContentView); null for an Application, a ResourceDictionary, ...
    /// </summary>
    public static XamlKind? RootKind(string text)
    {
        Match match = Root.Match(Regex.Replace(text, "<!--.*?-->", string.Empty, RegexOptions.Singleline));
        if (!match.Success)
        {
            return null;
        }

        string root = match.Groups[1].Value;
        return root.Substring(root.LastIndexOf(':') + 1) switch
        {
            "Window" => XamlKind.Window,
            "ContentPage" or "TabbedPage" or "FlyoutPage" or "NavigationPage" or "Shell" => XamlKind.Page,
            "ContentView" => XamlKind.View,
            _ => null,
        };
    }

    private static XamlKind? ViewKind(string path)
    {
        // The root element is in the first lines; a large file is not read whole.
        char[] buffer = new char[4096];
        using var reader = new StreamReader(path);
        int read = reader.ReadBlock(buffer, 0, buffer.Length);
        return RootKind(new string(buffer, 0, read));
    }

    /// <summary>
    /// Whether a project uses MAUI NT (<see cref="MauiNtProjects.IsMauiNtProjectText"/>, hosts/common). The answer is
    /// kept until the project, its Directory.Build.props or its restore changes.
    /// </summary>
    public static bool IsMauiNTProject(string project)
    {
        DateTime stamp = MauiNtProjects.ProjectStamp(project);

        if (Projects.TryGetValue(project, out var cached) && cached.Stamp == stamp)
        {
            return cached.Result;
        }

        bool result = MauiNtProjects.IsMauiNtProject(project);
        Projects[project] = (stamp, result);
        return result;
    }
}
