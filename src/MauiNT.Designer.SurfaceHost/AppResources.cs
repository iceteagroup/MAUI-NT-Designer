// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using MauiNT.Designer.Core.Hosting;
using MauiNT.Designer.Serialization.Xaml;
using Microsoft.Maui.Controls.Xaml.Design;

namespace MauiNT.Designer.SurfaceHost;

/// <summary>
/// The application resources documents are designed with: the project's App.xaml loaded into the designer's own
/// <see cref="Application.Current"/> (where <c>{StaticResource}</c> and implicit styles look last), without running
/// the project's App class. Merged dictionaries (<c>Source="Resources/Styles/Colors.xaml"</c>) come from the
/// project's assembly when it has them compiled, else from the files on disk. Call on the UI thread.
/// </summary>
internal static class AppResources
{
    private static string? appliedPath;
    private static DateTime appliedWrite;
    private static string? documentDirectory;
    private static HostDiagnostic[] diagnostics = [];

    // App.xaml's unsaved text from the IDE, used in place of the file until the host restarts.
    private static string? replacedText;

    /// <summary>The project's App.xaml from the project manifest, or null to look for it next to the project file.</summary>
    public static string? ApplicationDefinition { get; set; }

    /// <summary>Whether a dictionary merged into the application's resources is the designer's own NT theme, not App.xaml's.</summary>
    /// <param name="dictionary">The merged dictionary.</param>
    /// <returns>True for the theme.</returns>
    public static bool IsTheme(ResourceDictionary dictionary) => themeDictionaries?.Contains(dictionary) == true;

    /// <summary>The App.xaml whose resources are applied, or null.</summary>
    public static string? AppliedPath => appliedPath;

    /// <summary>Makes MAUI ask the designer for resource XAML (merged dictionaries, style sheets) it has on disk.</summary>
    public static void Install() => DesignXamlLoader.ResourceProvider = ResourceText;

    /// <summary>
    /// Applies the App.xaml of a document's project (once per file and version) and returns the problems it has.
    /// </summary>
    /// <param name="documentPath">The document's file, or null (samples: no application resources).</param>
    /// <returns>The App.xaml's diagnostics, for the document's list.</returns>
    public static HostDiagnostic[] For(string? documentPath)
    {
        documentDirectory = documentPath is null ? null : Path.GetDirectoryName(Path.GetFullPath(documentPath));
        string? app = documentPath is null ? null : ApplicationDefinition ?? Find(documentDirectory);
        DateTime write = app is not null && File.Exists(app) ? File.GetLastWriteTimeUtc(app) : default;
        if (app == appliedPath && write == appliedWrite)
        {
            return diagnostics;
        }

        appliedPath = app;
        appliedWrite = write;
        diagnostics = Apply(app);
        return diagnostics;
    }

    // The App.xaml of the project a folder belongs to: in the nearest folder up that has a project file.
    internal static string? Find(string? directory)
    {
        for (string? d = directory; d is not null; d = Path.GetDirectoryName(d))
        {
            try
            {
                if (Directory.EnumerateFiles(d, "*.csproj").Any())
                {
                    string app = Path.Combine(d, "App.xaml");
                    return File.Exists(app) ? app : null;
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }

        return null;
    }

    /// <summary>
    /// Applies App.xaml's resources from its unsaved text (an IDE's buffer) in place of the file's, until the host
    /// restarts. Nothing happens without a project App.xaml.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <returns>The problems the text has.</returns>
    public static HostDiagnostic[] ReplaceText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (ApplicationDefinition is not { } app)
        {
            return [];
        }

        replacedText = text;
        appliedPath = app;
        appliedWrite = File.Exists(app) ? File.GetLastWriteTimeUtc(app) : default;
        diagnostics = Apply(app);
        return diagnostics;
    }

    /// <summary>
    /// The text of a style in the application's resources for Edit a Copy: the keyed one (<paramref name="key"/>), else
    /// the implicit one for the type, looked up as MAUI does (App.xaml's own resources, then its merged dictionaries, the
    /// last merged first); or a problem when its copy would not read the same in the document.
    /// </summary>
    /// <param name="key">The style's key, or null for the implicit style.</param>
    /// <param name="targetType">The type as the style's TargetType writes it.</param>
    /// <param name="target">The document the copy goes to.</param>
    /// <returns>The markup (null when the application has none) or a problem.</returns>
    public static (string? Markup, string? Problem) StyleMarkup(string? key, string targetType, XamlDocument target)
    {
        foreach (XamlDocument source in ApplicationDocuments())
        {
            (string? markup, string? problem) = key is null
                ? MarkupText.ExternalImplicitStyleMarkup(source, targetType, target)
                : MarkupText.ExternalTemplateMarkup(source, key, target);
            if (markup is not null || problem is not null)
            {
                return (markup, problem);
            }
        }

        return (null, null);
    }

    // App.xaml and the dictionaries merged into it (recursively; the last merged first), as they are read now.
    private static IEnumerable<XamlDocument> ApplicationDocuments()
    {
        if (appliedPath is not { } app)
        {
            yield break;
        }

        var seen = new HashSet<string>(PathRules.Comparer);
        var pending = new Stack<(string Path, string? Text)>();
        pending.Push((app, replacedText));
        while (pending.Count > 0)
        {
            (string path, string? text) = pending.Pop();
            if (!seen.Add(Path.GetFullPath(path)))
            {
                continue;
            }

            XamlDocument document;
            try
            {
                document = XamlDocument.Parse(text ?? File.ReadAllText(path));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or XamlSyntaxException)
            {
                continue;
            }

            yield return document;
            foreach (XamlElement merged in document.Elements.Where(e => e.LocalName == "ResourceDictionary" && e.Attribute("Source") is not null))
            {
                string source = merged.Attribute("Source")!.Value.Split(';')[0].TrimStart('/');
                foreach (string? root in new[] { Path.GetDirectoryName(path), Path.GetDirectoryName(app) })
                {
                    if (root is not null && Path.Combine(root, source.Replace('/', Path.DirectorySeparatorChar)) is var file && File.Exists(file))
                    {
                        pending.Push((file, null));
                        break;
                    }
                }
            }
        }
    }

    // The application's merged dictionaries before App.xaml was first applied (the NT theme).
    private static ResourceDictionary[]? themeDictionaries;

    private static HostDiagnostic[] Apply(string? path)
    {
        Application application = Application.Current ?? throw new InvalidOperationException("The designer's application is not running.");
        // The NT theme is a merged dictionary of the designer's own application: kept, with App.xaml's resources over it.
        themeDictionaries ??= [.. application.Resources.MergedDictionaries];
        var resources = new ResourceDictionary();
        foreach (ResourceDictionary theme in themeDictionaries)
        {
            resources.MergedDictionaries.Add(theme);
        }

        application.Resources = resources;
        if (path is null)
        {
            return [];
        }

        try
        {
            XamlDocument document = XamlDocument.Parse(replacedText is not null && path == ApplicationDefinition ? replacedText : File.ReadAllText(path));
            if (document.Root is not { LocalName: "Application" })
            {
                return [new HostDiagnostic { Message = $"{Path.GetFileName(path)} is not an Application; its resources are not used.", Path = path, Code = "app-resources" }];
            }

            if (MarkupPolicy.Refused(document).FirstOrDefault() is { Key: { } refusedElement, Value: { } refusal })
            {
                return [new HostDiagnostic { Message = $"The application resources in {Path.GetFileName(path)} were not loaded: {refusedElement.Name}: {refusal}", Path = path, Code = "app-resources" }];
            }

            DesignXamlLoadResult result = DesignXamlLoader.Load(application, MauiXamlLoader.WithoutUnloadableAttributes(document), MauiXamlLoader.LocalAssembly ?? typeof(Application).Assembly);
            return [.. result.Errors.Select(e => MauiXamlLoader.ToDiagnostic(e, path) with { Path = path, IsError = false })];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or XamlSyntaxException)
        {
            return [new HostDiagnostic { Message = $"The application resources in {Path.GetFileName(path)} could not be read: {e.Message}", Path = path, Code = "app-resources" }];
        }
    }

    // The files ResourceText gave MAUI while a load is watched (TakeProvided), by full path.
    [ThreadStatic]
    private static Dictionary<string, string>? provided;

    /// <summary>Starts recording the resource files MAUI reads on this thread (merged dictionaries, style sheets).</summary>
    public static void WatchProvided() => provided = new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>Stops recording and returns the files read since <see cref="WatchProvided"/>, with their text.</summary>
    public static IReadOnlyDictionary<string, string> TakeProvided()
    {
        Dictionary<string, string> files = provided ?? [];
        provided = null;
        return files;
    }

    // A resource path as MAUI resolved it (relative to the project, "../" for a root it has no path for): the file
    // under the App.xaml's folder, else under the document's.
    private static string? ResourceText(string resourcePath)
    {
        string[] segments = [.. resourcePath.Replace('\\', '/').Split('/').Where(s => s is not ("" or "." or ".."))];
        if (segments.Length == 0)
        {
            return null;
        }

        string relative = Path.Combine(segments);
        foreach (string? root in new[] { Path.GetDirectoryName(appliedPath), documentDirectory })
        {
            if (root is not null && Path.Combine(root, relative) is var file && File.Exists(file))
            {
                try
                {
                    string text = File.ReadAllText(file);
                    if (MarkupPolicy.RefusedFile(text, file) is { } refused)
                    {
                        // Markup that would run code the designer does not run: the file does not load (MarkupPolicy).
                        throw new Microsoft.Maui.Controls.Xaml.XamlParseException(refused);
                    }

                    provided?.TryAdd(Path.GetFullPath(file), text);
                    return text;
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    return null;
                }
            }
        }

        return null;
    }
}
