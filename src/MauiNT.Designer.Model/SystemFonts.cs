// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Buffers.Binary;
using System.Text;

namespace MauiNT.Designer.Model;

/// <summary>
/// The font families installed on this machine, which the property grid offers for FontFamily (the font editor lists
/// them). MAUI has no API that lists fonts, so the system's font folders are read: each TrueType or OpenType file (and
/// each font of a collection) gives the family its name table names (the typographic family, else the family).
/// </summary>
public static class SystemFonts
{
    private static readonly Lazy<string[]> FamiliesValue = new(Read);

    /// <summary>The families, sorted, without duplicates; empty when no font folder could be read.</summary>
    public static string[] Families => FamiliesValue.Value;

    /// <summary>The folders fonts are installed in on this operating system (those that exist).</summary>
    public static IEnumerable<string> Folders()
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string[] candidates;
        if (OperatingSystem.IsWindows())
        {
            candidates =
            [
                Environment.GetFolderPath(Environment.SpecialFolder.Fonts),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "Windows", "Fonts"),
            ];
        }
        else if (OperatingSystem.IsMacOS())
        {
            candidates = ["/System/Library/Fonts", "/Library/Fonts", Path.Combine(home, "Library", "Fonts")];
        }
        else
        {
            candidates = ["/usr/share/fonts", "/usr/local/share/fonts", Path.Combine(home, ".local", "share", "fonts"), Path.Combine(home, ".fonts")];
        }

        return candidates.Where(f => !string.IsNullOrEmpty(f) && Directory.Exists(f)).Distinct(StringComparer.OrdinalIgnoreCase);
    }

    private static string[] Read()
    {
        var families = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = 0 };
        foreach (string folder in Folders())
        {
            IEnumerable<string> files;
            try
            {
                files = Directory.EnumerateFiles(folder, "*", options).ToArray();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            foreach (string file in files)
            {
                string extension = Path.GetExtension(file).ToLowerInvariant();
                if (extension is not (".ttf" or ".otf" or ".ttc" or ".otc"))
                {
                    continue;
                }

                try
                {
                    using FileStream stream = File.OpenRead(file);
                    foreach (string family in FamilyNames(stream))
                    {
                        families.Add(family);
                    }
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or EndOfStreamException)
                {
                    // An unreadable or broken font file: not listed.
                }
            }
        }

        // Fonts whose names begin with a dot are the system's private ones (".SF NS" on macOS).
        return [.. families.Where(f => !f.StartsWith('.'))];
    }

    /// <summary>The family names of a font file: one per font, several for a collection (.ttc).</summary>
    /// <param name="stream">The file, readable and seekable.</param>
    /// <returns>The names (none when it is not a font file).</returns>
    public static IEnumerable<string> FamilyNames(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        uint tag = ReadUInt32(stream, 0);
        if (tag == 0x74746366)
        {
            // 'ttcf': a collection, with the offset of each font's table directory.
            uint count = Math.Min(ReadUInt32(stream, 8), 256);
            var names = new List<string>();
            for (uint i = 0; i < count; i++)
            {
                if (FamilyName(stream, ReadUInt32(stream, 12 + (4 * i))) is { } name)
                {
                    names.Add(name);
                }
            }

            return names;
        }

        return FamilyName(stream, 0) is { } single ? [single] : [];
    }

    // The family of the font whose table directory is at offset: the name table's typographic family (16), else its
    // family (1); Windows English names first, then any Windows name, then Macintosh Roman.
    private static string? FamilyName(Stream stream, long offset)
    {
        uint version = ReadUInt32(stream, offset);
        if (version is not (0x00010000 or 0x4F54544F or 0x74727565))
        {
            return null;
        }

        int tables = ReadUInt16(stream, offset + 4);
        for (int i = 0; i < tables; i++)
        {
            long record = offset + 12 + (16 * i);
            if (ReadUInt32(stream, record) != 0x6E616D65)
            {
                continue;
            }

            long name = ReadUInt32(stream, record + 8);
            int count = ReadUInt16(stream, name + 2);
            long strings = name + ReadUInt16(stream, name + 4);
            string? best = null;
            int bestScore = -1;
            for (int n = 0; n < count; n++)
            {
                long entry = name + 6 + (12 * n);
                int platform = ReadUInt16(stream, entry);
                int encoding = ReadUInt16(stream, entry + 2);
                int language = ReadUInt16(stream, entry + 4);
                int id = ReadUInt16(stream, entry + 6);
                if (id is not (1 or 16))
                {
                    continue;
                }

                int score = (id == 16 ? 8 : 0) + platform switch
                {
                    3 when encoding is 1 or 10 => language == 0x409 ? 4 : 3,
                    0 => 2,
                    1 when encoding == 0 => 1,
                    _ => -100,
                };
                if (score <= bestScore)
                {
                    continue;
                }

                int length = ReadUInt16(stream, entry + 8);
                byte[] bytes = Read(stream, strings + ReadUInt16(stream, entry + 10), length);
                string text = (platform == 1 ? Encoding.Latin1.GetString(bytes) : Encoding.BigEndianUnicode.GetString(bytes)).Trim('\0', ' ');
                if (text.Length > 0)
                {
                    best = text;
                    bestScore = score;
                }
            }

            return best;
        }

        return null;
    }

    private static byte[] Read(Stream stream, long offset, int length)
    {
        if (offset < 0 || offset + length > stream.Length)
        {
            throw new EndOfStreamException();
        }

        byte[] buffer = new byte[length];
        stream.Position = offset;
        stream.ReadExactly(buffer);
        return buffer;
    }

    private static uint ReadUInt32(Stream stream, long offset) => BinaryPrimitives.ReadUInt32BigEndian(Read(stream, offset, 4));

    private static ushort ReadUInt16(Stream stream, long offset) => BinaryPrimitives.ReadUInt16BigEndian(Read(stream, offset, 2));
}
