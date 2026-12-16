// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections.Concurrent;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace MauiNT.Designer.SurfaceHost;

/// <summary>
/// The summaries of types from the XML documentation their assembly ships (<c>Assembly.xml</c> beside it, in the package
/// or the project's copy-local folder): the toolbox's descriptions of controls without a <c>[Description]</c>.
/// </summary>
internal static partial class XmlDocumentation
{
    private static readonly ConcurrentDictionary<string, IReadOnlyDictionary<string, string>> Files = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>A type's documented summary as one line of plain text, or null.</summary>
    public static string? Summary(Type type)
    {
        string? file = FileOf(type.Assembly);
        return file is null || type.FullName is null ? null : Files.GetOrAdd(file, Read).GetValueOrDefault("T:" + type.FullName);
    }

    // The documentation file: beside the assembly, else beside the project's copy-local file of it (the host loads
    // shadow copies).
    private static string? FileOf(System.Reflection.Assembly assembly)
    {
        foreach (string? dll in (string?[])[assembly.Location, assembly.GetName().Name is { } name ? ProjectFramework.FileOf(name) : null])
        {
            if (!string.IsNullOrEmpty(dll) && Path.ChangeExtension(dll, ".xml") is { } xml && File.Exists(xml))
            {
                return xml;
            }
        }

        return null;
    }

    private static IReadOnlyDictionary<string, string> Read(string file)
    {
        var summaries = new Dictionary<string, string>(StringComparer.Ordinal);
        try
        {
            foreach (XElement member in XDocument.Load(file).Root?.Element("members")?.Elements("member") ?? [])
            {
                if (member.Attribute("name")?.Value is { } name && name.StartsWith("T:", StringComparison.Ordinal) && member.Element("summary") is { } summary
                    && Text(summary) is { Length: > 0 } text)
                {
                    summaries.TryAdd(name, text);
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or XmlException)
        {
            // No descriptions from a file that cannot be read.
        }

        return summaries;
    }

    // The text of a doc comment: references by their names, whitespace collapsed.
    internal static string Text(XElement element)
    {
        var text = new StringBuilder();
        Append(element);
        return Whitespace().Replace(text.ToString(), " ").Trim();

        void Append(XElement e)
        {
            foreach (XNode node in e.Nodes())
            {
                switch (node)
                {
                    case XText t:
                        text.Append(t.Value);
                        break;
                    case XElement { Name.LocalName: "see" or "seealso" } reference when !reference.Nodes().Any():
                        text.Append(reference.Attribute("langword")?.Value ?? Name(reference.Attribute("cref")?.Value ?? reference.Attribute("href")?.Value));
                        break;
                    case XElement { Name.LocalName: "paramref" or "typeparamref" } parameter:
                        text.Append(parameter.Attribute("name")?.Value);
                        break;
                    case XElement child:
                        Append(child);
                        break;
                }
            }
        }
    }

    // A cref's simple name: T:Microsoft.Maui.Controls.View → View, M:Ns.Type.Method(System.Int32) → Type.Method.
    private static string Name(string? cref)
    {
        if (string.IsNullOrEmpty(cref))
        {
            return string.Empty;
        }

        string name = cref.Length > 2 && cref[1] == ':' ? cref[2..] : cref;
        int parameters = name.IndexOf('(', StringComparison.Ordinal);
        name = parameters >= 0 ? name[..parameters] : name;
        name = GenericArity().Replace(name, string.Empty);
        string[] parts = name.Split('.');
        return cref.StartsWith("T:", StringComparison.Ordinal) || parts.Length < 2 ? parts[^1] : $"{parts[^2]}.{parts[^1]}";
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();

    [GeneratedRegex(@"`+\d+")]
    private static partial Regex GenericArity();
}
