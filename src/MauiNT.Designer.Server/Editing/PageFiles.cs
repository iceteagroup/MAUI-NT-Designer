// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Text.RegularExpressions;
using MauiNT.Designer.Serialization.Xaml;

namespace MauiNT.Designer.Server.Editing;

/// <summary>
/// The XAML file of the page a Shell element or a page element names (M6, Open Page): a ShellContent's
/// <c>ContentTemplate="{DataTemplate local:MainPage}"</c> (or the page in its <c>ShellContent.ContentTemplate</c>
/// element, or the page inside it), or a page element of a project type (<c>&lt;local:SettingsPage/&gt;</c> in a
/// TabbedPage). The file is the one under the project's directory (else the document's) whose root has that
/// <c>x:Class</c>.
/// </summary>
internal static partial class PageFiles
{
    private const string ClrNamespace = "clr-namespace:";

    /// <summary>The XAML file of the page an element names, or null.</summary>
    /// <param name="document">The document.</param>
    /// <param name="index">The element's index.</param>
    /// <param name="documentPath">The document's path.</param>
    /// <param name="projectPath">The project's path, or null.</param>
    /// <returns>The file's full path, or null.</returns>
    public static string? Find(XamlDocument document, int index, string documentPath, string? projectPath)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (index < 0 || index >= document.Elements.Count || PageClass(document, document.Elements[index]) is not { } name)
        {
            return null;
        }

        string? directory = Path.GetDirectoryName(projectPath ?? documentPath);
        if (directory is null || !Directory.Exists(directory))
        {
            return null;
        }

        string? bySimpleName = null;
        string simple = name[(name.LastIndexOf('.') + 1)..];
        foreach (string file in XamlFiles(directory))
        {
            if (string.Equals(Path.GetFullPath(file), Path.GetFullPath(documentPath), PathRules.Comparison) || ClassOf(file) is not { } found)
            {
                continue;
            }

            if (found == name)
            {
                return Path.GetFullPath(file);
            }

            if (found == simple || found.EndsWith("." + simple, StringComparison.Ordinal))
            {
                bySimpleName ??= Path.GetFullPath(file);
            }
        }

        return bySimpleName;
    }

    /// <summary>The full (or, without a CLR namespace, simple) class name of the page an element names, or null.</summary>
    /// <param name="document">The document.</param>
    /// <param name="element">The element.</param>
    /// <returns>The class name, or null.</returns>
    public static string? PageClass(XamlDocument document, XamlElement element)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(element);
        if (element.LocalName == "ShellContent")
        {
            if (element.Attribute("ContentTemplate")?.Value is { } markup && TemplateType().Match(markup) is { Success: true } match)
            {
                return Qualify(document, match.Groups["prefix"].Value, match.Groups["name"].Value);
            }

            XamlElement? page = element.Elements.FirstOrDefault(e => e.LocalName == "ShellContent.ContentTemplate")?.Elements.FirstOrDefault()?.Elements.FirstOrDefault()
                ?? element.Elements.FirstOrDefault(e => !e.IsPropertyElement);
            return page is null ? null : PageClass(document, page);
        }

        return element.Prefix.Length > 0 && element.NamespaceUri?.StartsWith(ClrNamespace, StringComparison.Ordinal) == true
            ? Qualify(document, element.Prefix, element.LocalName)
            : null;
    }

    private static string Qualify(XamlDocument document, string prefix, string name)
    {
        string? uri = prefix.Length == 0 ? null : document.Root.Attribute($"xmlns:{prefix}")?.Value;
        if (uri is null || !uri.StartsWith(ClrNamespace, StringComparison.Ordinal))
        {
            return name;
        }

        string ns = uri[ClrNamespace.Length..].Split(';')[0].Trim();
        return ns.Length == 0 ? name : $"{ns}.{name}";
    }

    private static IEnumerable<string> XamlFiles(string directory)
    {
        var pending = new Stack<string>();
        pending.Push(directory);
        while (pending.Count > 0)
        {
            string at = pending.Pop();
            string[] files;
            string[] directories;
            try
            {
                files = Directory.GetFiles(at, "*.xaml");
                directories = Directory.GetDirectories(at);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            foreach (string file in files.Order(StringComparer.Ordinal))
            {
                yield return file;
            }

            foreach (string sub in directories)
            {
                string name = Path.GetFileName(sub);
                if (name is not ("bin" or "obj" or "node_modules") && !name.StartsWith('.'))
                {
                    pending.Push(sub);
                }
            }
        }
    }

    private static string? ClassOf(string file)
    {
        try
        {
            using var reader = new StreamReader(file);
            char[] buffer = new char[8192];
            int read = reader.ReadBlock(buffer, 0, buffer.Length);
            return XClass().Match(new string(buffer, 0, read)) is { Success: true } match ? match.Groups[1].Value : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    [GeneratedRegex(@"\{\s*DataTemplate\s+(?:Type\s*=\s*)?(?:\{x:Type\s+)?(?:(?<prefix>[\w.]+):)?(?<name>[\w.]+)")]
    private static partial Regex TemplateType();

    [GeneratedRegex(@"\bx:Class\s*=\s*[""']([^""']+)[""']")]
    private static partial Regex XClass();
}
