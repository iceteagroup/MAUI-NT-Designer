// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Buffers.Binary;
using System.Text;

namespace MauiNT.Designer.Model.Tests;

/// <summary>The machine's font families for FontFamily (the font editor): the names read from font files.</summary>
public sealed class SystemFontsTests
{
    [Fact]
    public void A_font_file_gives_its_typographic_family_else_its_family()
    {
        using var plain = new MemoryStream(Font(0, (1, "Open Sans")));
        Assert.Equal(["Open Sans"], SystemFonts.FamilyNames(plain));

        // "Open Sans SemiBold" is the legacy family of the SemiBold face; its typographic family is Open Sans.
        using var typographic = new MemoryStream(Font(0, (1, "Open Sans SemiBold"), (16, "Open Sans")));
        Assert.Equal(["Open Sans"], SystemFonts.FamilyNames(typographic));
    }

    [Fact]
    public void A_collection_gives_each_font_family()
    {
        byte[] first = Font(0, (1, "Cambria"));
        byte[] second = Font(0, (1, "Cambria Math"));
        // 'ttcf', version 1.0, two fonts; each font's offsets are from the start of the file.
        int header = 12 + 8;
        byte[] file = new byte[header + first.Length + second.Length];
        BinaryPrimitives.WriteUInt32BigEndian(file, 0x74746366);
        BinaryPrimitives.WriteUInt32BigEndian(file.AsSpan(4), 0x00010000);
        BinaryPrimitives.WriteUInt32BigEndian(file.AsSpan(8), 2);
        BinaryPrimitives.WriteUInt32BigEndian(file.AsSpan(12), (uint)header);
        BinaryPrimitives.WriteUInt32BigEndian(file.AsSpan(16), (uint)(header + first.Length));
        Font(header, (1, "Cambria")).CopyTo(file, header);
        Font(header + first.Length, (1, "Cambria Math")).CopyTo(file, header + first.Length);
        using var stream = new MemoryStream(file);
        Assert.Equal(["Cambria", "Cambria Math"], SystemFonts.FamilyNames(stream));
    }

    [Fact]
    public void Other_files_give_no_family()
    {
        using var text = new MemoryStream(Encoding.ASCII.GetBytes("not a font at all"));
        Assert.Empty(SystemFonts.FamilyNames(text));
    }

    [Fact]
    public void The_machine_families_are_sorted_and_distinct()
    {
        string[] families = SystemFonts.Families;
        Assert.Equal(families.Order(StringComparer.OrdinalIgnoreCase), families);
        Assert.Equal(families.Length, families.Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    // A TrueType font of one table, 'name', with Windows Unicode English names; its offsets count from base (where the
    // font starts in its file).
    private static byte[] Font(int @base, params (int Id, string Text)[] names)
    {
        byte[][] strings = [.. names.Select(n => Encoding.BigEndianUnicode.GetBytes(n.Text))];
        int nameTable = 12 + 16;
        int storage = 6 + (12 * names.Length);
        byte[] font = new byte[nameTable + storage + strings.Sum(s => s.Length)];
        Span<byte> f = font;
        BinaryPrimitives.WriteUInt32BigEndian(f, 0x00010000);
        BinaryPrimitives.WriteUInt16BigEndian(f[4..], 1);
        BinaryPrimitives.WriteUInt32BigEndian(f[12..], 0x6E616D65);
        BinaryPrimitives.WriteUInt32BigEndian(f[20..], (uint)(@base + nameTable));
        BinaryPrimitives.WriteUInt32BigEndian(f[24..], (uint)(storage + strings.Sum(s => s.Length)));
        Span<byte> name = f[nameTable..];
        BinaryPrimitives.WriteUInt16BigEndian(name[2..], (ushort)names.Length);
        BinaryPrimitives.WriteUInt16BigEndian(name[4..], (ushort)storage);
        int offset = 0;
        for (int i = 0; i < names.Length; i++)
        {
            Span<byte> record = name[(6 + (12 * i))..];
            BinaryPrimitives.WriteUInt16BigEndian(record, 3);
            BinaryPrimitives.WriteUInt16BigEndian(record[2..], 1);
            BinaryPrimitives.WriteUInt16BigEndian(record[4..], 0x409);
            BinaryPrimitives.WriteUInt16BigEndian(record[6..], (ushort)names[i].Id);
            BinaryPrimitives.WriteUInt16BigEndian(record[8..], (ushort)strings[i].Length);
            BinaryPrimitives.WriteUInt16BigEndian(record[10..], (ushort)offset);
            strings[i].CopyTo(name[(storage + offset)..]);
            offset += strings[i].Length;
        }

        return font;
    }
}
