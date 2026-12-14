// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

namespace MauiNT.Designer.SurfaceHost;

/// <summary>
/// The project's images on the surface: MAUI finds an image source by file name among the app's images (MauiImage items,
/// flattened into the app), so <c>Source="logo.png"</c> is looked up in the project folder, <c>Resources/Images</c>
/// first; MAUI NT itself tries <c>logo.svg</c> for a PNG that is not there. bin, obj and hidden folders are skipped.
/// </summary>
internal static class ProjectImageFiles
{
    private static readonly HashSet<string> Skipped = new(StringComparer.OrdinalIgnoreCase) { "bin", "obj", "node_modules", "artifacts" };

    /// <summary>Makes MAUI NT read the images it does not find among the host's files from the project folder.</summary>
    public static void Install(string? projectDirectory)
    {
        if (projectDirectory is null || !Directory.Exists(projectDirectory))
        {
            return;
        }

        Microsoft.Maui.Platform.MauiGraphics.Controls.MgImages.SyncAssetLoader = name =>
        {
            try
            {
                return Find(projectDirectory, name) is { } path ? File.OpenRead(path) : null;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        };
    }

    // The project folder's files by name, Resources/Images first, walked once and then again only when a file it names is
    // gone or, for a name it does not have, when it is older than RefreshAfter: a page of missing images (a frame asks
    // for each of them, and for an SVG of each missing PNG) walks the tree once, not once per image.
    private static readonly Dictionary<string, (Dictionary<string, string> Files, DateTime Built)> Indexes = new(StringComparer.Ordinal);

    /// <summary>How long a project folder's file names are trusted for a name they do not have.</summary>
    internal static readonly TimeSpan RefreshAfter = TimeSpan.FromSeconds(2);

    /// <summary>The file of an image source in the project folder, or null.</summary>
    internal static string? Find(string root, string name, TimeSpan? refreshAfter = null)
    {
        if (string.IsNullOrWhiteSpace(name) || Path.IsPathRooted(name) || name.Contains("..", StringComparison.Ordinal))
        {
            return null;
        }

        // A path from the project folder, as written.
        string direct = Path.Combine(root, name);
        if (File.Exists(direct))
        {
            return direct;
        }

        string fileName = Path.GetFileName(name);
        lock (Indexes)
        {
            if (Indexes.TryGetValue(root, out var index))
            {
                if (index.Files.TryGetValue(fileName, out string? known) && File.Exists(known))
                {
                    return known;
                }

                if (!index.Files.ContainsKey(fileName) && DateTime.UtcNow - index.Built < (refreshAfter ?? RefreshAfter))
                {
                    return null;
                }
            }

            var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            string images = Path.Combine(root, "Resources", "Images");
            foreach (string file in (Directory.Exists(images) ? Files(images) : []).Concat(Files(root)))
            {
                files.TryAdd(Path.GetFileName(file), file);
            }

            Indexes[root] = (files, DateTime.UtcNow);
            return files.GetValueOrDefault(fileName);
        }
    }

    private static IEnumerable<string> Files(string dir)
    {
        string[] files;
        string[] dirs;
        try
        {
            files = Directory.GetFiles(dir);
            dirs = [.. Directory.GetDirectories(dir).Where(d => !Skipped.Contains(Path.GetFileName(d)) && !Path.GetFileName(d).StartsWith('.')
                && !new DirectoryInfo(d).Attributes.HasFlag(FileAttributes.ReparsePoint))];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            yield break;
        }

        foreach (string file in files)
        {
            yield return file;
        }

        foreach (string sub in dirs)
        {
            foreach (string file in Files(sub))
            {
                yield return file;
            }
        }
    }
}
