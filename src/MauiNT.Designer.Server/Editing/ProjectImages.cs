// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using MauiNT.Designer.Protocol.Messages;

namespace MauiNT.Designer.Server.Editing;

/// <summary>
/// The image files an image source property can point at (Phase 9e): under the project folder when the document is
/// in it, else under the document's folder; bin, obj and hidden folders are skipped. The value is the file name, as
/// MAUI resolves an image source among the app's images (MauiImage items, flattened), with an SVG named as the PNG
/// MAUI's build makes of it (<c>logo.svg</c> → <c>logo.png</c>).
/// </summary>
internal static class ProjectImages
{
    public const int Limit = 500;
    public const long ThumbnailLimit = 128 * 1024;

    private static readonly Dictionary<string, string> Types = new(StringComparer.OrdinalIgnoreCase)
    {
        [".png"] = "image/png",
        [".jpg"] = "image/jpeg",
        [".jpeg"] = "image/jpeg",
        [".gif"] = "image/gif",
        [".bmp"] = "image/bmp",
        [".ico"] = "image/x-icon",
        [".tif"] = "image/tiff",
        [".tiff"] = "image/tiff",
        [".svg"] = "image/svg+xml",
    };

    private static readonly HashSet<string> Skipped = new(StringComparer.OrdinalIgnoreCase) { "bin", "obj", "node_modules", "artifacts" };

    public static ProjectImagesResult List(string documentPath, string? projectPath)
    {
        string documentDir = Path.GetDirectoryName(Path.GetFullPath(documentPath))!;
        string? projectDir = projectPath is null ? null : Path.GetDirectoryName(Path.GetFullPath(projectPath));
        string root = projectDir is not null && IsUnder(documentDir, projectDir) ? projectDir : documentDir;
        var images = new List<AssetInfo>();
        // One entry per source value: logo.svg and logo.png both give Source="logo.png" (the first, by name, is listed).
        var sources = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool truncated = false;
        foreach (string file in Files(root))
        {
            if (!sources.Add(SourceOf(Path.GetFileName(file))))
            {
                continue;
            }

            if (images.Count == Limit)
            {
                truncated = true;
                break;
            }

            FileInfo info;
            string? thumbnail;
            try
            {
                info = new FileInfo(file);
                thumbnail = info.Length <= ThumbnailLimit ? $"data:{Types[info.Extension]};base64,{Convert.ToBase64String(File.ReadAllBytes(file))}" : null;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                continue; // gone or unreadable since it was listed
            }

            string? folder = Path.GetDirectoryName(Path.GetRelativePath(root, file));
            images.Add(new AssetInfo
            {
                Path = SourceOf(info.Name),
                Name = info.Name,
                Folder = (folder ?? string.Empty).Replace('\\', '/'),
                Size = info.Length,
                Thumbnail = thumbnail,
            });
        }

        return new ProjectImagesResult
        {
            Images = [.. images.OrderBy(i => i.Folder, StringComparer.OrdinalIgnoreCase).ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase)],
            Truncated = truncated,
        };
    }

    /// <summary>The image source value of an image file: its name, an SVG's as the PNG MAUI's build makes of it.</summary>
    internal static string SourceOf(string fileName) =>
        Path.GetExtension(fileName).Equals(".svg", StringComparison.OrdinalIgnoreCase) ? Path.ChangeExtension(fileName, ".png") : fileName;

    private static IEnumerable<string> Files(string dir)
    {
        IEnumerable<string> files;
        IEnumerable<string> dirs;
        try
        {
            files = Directory.EnumerateFiles(dir).Where(f => Types.ContainsKey(Path.GetExtension(f))).Order(StringComparer.OrdinalIgnoreCase).ToArray();
            dirs = Directory.EnumerateDirectories(dir)
                .Where(d => !Skipped.Contains(Path.GetFileName(d)) && !Path.GetFileName(d).StartsWith('.')
                    && !new DirectoryInfo(d).Attributes.HasFlag(FileAttributes.ReparsePoint))
                .Order(StringComparer.OrdinalIgnoreCase).ToArray();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            yield break;
        }

        foreach (string f in files)
        {
            yield return f;
        }

        foreach (string d in dirs)
        {
            foreach (string f in Files(d))
            {
                yield return f;
            }
        }
    }

    private static bool IsUnder(string path, string dir)
    {
        string relative = Path.GetRelativePath(dir, path);
        return relative == "." || (!relative.StartsWith("..", StringComparison.Ordinal) && !Path.IsPathRooted(relative));
    }
}
