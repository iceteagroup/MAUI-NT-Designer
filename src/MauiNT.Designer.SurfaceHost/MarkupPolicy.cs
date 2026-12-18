// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Text;
using MauiNT.Designer.Serialization.Xaml;

namespace MauiNT.Designer.SurfaceHost;

/// <summary>
/// What markup alone may run in the designer. Opening a XAML file must not start a process or touch files: the
/// designer does not create objects of system types that reach the machine (processes, files, reflection, the network)
/// nor call their methods through <c>x:FactoryMethod</c>, whatever the project. With the project's code disabled no
/// factory method runs at all. Refused elements show as placeholders that say why; a resource file (a merged
/// dictionary's Source) with such markup does not load.
/// </summary>
internal static class MarkupPolicy
{
    // Namespaces whose types reach the machine or load code.
    private static readonly string[] RiskyNamespaces =
    [
        "System.Diagnostics", "System.IO", "System.Reflection", "System.Runtime", "System.Net", "System.Security",
        "System.Threading", "System.CodeDom", "System.Resources", "System.Data", "System.Management", "System.ServiceProcess",
        "System.Web", "Microsoft.Win32", "Microsoft.CSharp", "Microsoft.VisualBasic",
    ];

    private static readonly HashSet<Type> RiskyTypes =
    [
        typeof(Activator), typeof(AppDomain), typeof(Environment), typeof(Console), typeof(GC), typeof(Type), typeof(AppContext),
    ];

    /// <summary>
    /// Gets or sets whether the project's code is disabled ("Disable project code"): markup then calls no
    /// <c>x:FactoryMethod</c> at all. Set by the surface host when it starts.
    /// </summary>
    public static bool ProjectCodeDisabled { get; set; }

    /// <summary>Whether markup may create objects of a type or call its methods in the designer.</summary>
    public static bool IsRiskyType(Type type)
    {
        if (typeof(Microsoft.Maui.Controls.Xaml.IMarkupExtension).IsAssignableFrom(type))
        {
            return false; // x:Type, x:Static, x:Reference and the like: markup itself
        }

        for (Type? t = type; t is not null; t = t.DeclaringType)
        {
            if (RiskyTypes.Contains(t))
            {
                return true;
            }
        }

        string ns = type.Namespace ?? string.Empty;
        return RiskyNamespaces.Any(r => ns == r || ns.StartsWith(r + ".", StringComparison.Ordinal));
    }

    /// <summary>The elements of a document whose markup would run code the designer does not run, and why.</summary>
    public static Dictionary<XamlElement, string> Refused(XamlDocument document)
    {
        var refused = new Dictionary<XamlElement, string>();
        foreach (XamlElement element in document.Elements)
        {
            if (element.IsPropertyElement)
            {
                continue;
            }

            Type? type = SafeResolve(element);
            if (type is not null && IsRiskyType(type))
            {
                refused[element] = $"The designer does not create a {type.FullName} from markup: it could run code on this machine.";
                continue;
            }

            if (element.Attributes.FirstOrDefault(a => a.Name.EndsWith(":FactoryMethod", StringComparison.Ordinal)) is not { } factory)
            {
                continue;
            }

            if (ProjectCodeDisabled)
            {
                refused[element] = $"x:FactoryMethod=\"{factory.Value}\" is not called while project code is disabled.";
                continue;
            }

            int dot = factory.Value.LastIndexOf('.');
            Type? declaring = dot > 0 ? Named(element, factory.Value[..dot]) : type;
            if (declaring is not null && IsRiskyType(declaring))
            {
                refused[element] = $"The designer does not call {declaring.FullName}.{factory.Value[(dot + 1)..]} from markup (x:FactoryMethod): it could run code on this machine.";
            }
        }

        return refused;
    }

    /// <summary>The message of a resource file that is not loaded because of its markup, or null.</summary>
    public static string? RefusedFile(string text, string path)
    {
        XamlDocument document;
        try
        {
            document = XamlDocument.Parse(text);
        }
        catch (XamlSyntaxException)
        {
            return null; // MAUI reports it
        }

        return Refused(document).FirstOrDefault() is { Key: { } element, Value: { } message }
            ? $"{Path.GetFileName(path)} is not loaded: {element.Name}: {message}"
            : null;
    }

    /// <summary>
    /// The text MAUI reads with every refused element renamed to a type that does not exist (same length, so every
    /// position stays): it fails to be created, and becomes a placeholder, instead of running.
    /// </summary>
    public static string Neutralized(string text, IEnumerable<XamlElement> refused)
    {
        var builder = new StringBuilder(text);
        foreach (XamlElement element in refused)
        {
            string blank = new('_', element.NameSpan.Length);
            builder.Remove(element.NameSpan.Start, element.NameSpan.Length).Insert(element.NameSpan.Start, blank);
            if (element.EndTag is { } end && end.Start + 2 + element.NameSpan.Length <= text.Length && text.AsSpan(end.Start + 2, element.NameSpan.Length).SequenceEqual(element.Name))
            {
                builder.Remove(end.Start + 2, element.NameSpan.Length).Insert(end.Start + 2, blank);
            }
        }

        return builder.ToString();
    }

    private static Type? SafeResolve(XamlElement element)
    {
        try
        {
            return MauiXamlLoader.ResolveType(element);
        }
        catch (Exception e) when (e is IOException or BadImageFormatException or ArgumentException or TypeLoadException)
        {
            return null;
        }
    }

    // A type named in markup ("prefix:Name" or "Name"), by the namespace its prefix has at the element.
    private static Type? Named(XamlElement element, string qualified)
    {
        int colon = qualified.IndexOf(':', StringComparison.Ordinal);
        string prefix = colon < 0 ? string.Empty : qualified[..colon].Trim();
        string name = (colon < 0 ? qualified : qualified[(colon + 1)..]).Trim();
        string declaration = prefix.Length == 0 ? "xmlns" : "xmlns:" + prefix;
        for (XamlElement? e = element; e is not null; e = e.Parent)
        {
            if (e.Attribute(declaration) is { } ns)
            {
                try
                {
                    return MauiXamlLoader.ResolveType(ns.Value, name);
                }
                catch (Exception x) when (x is IOException or BadImageFormatException or ArgumentException or TypeLoadException)
                {
                    return null;
                }
            }
        }

        return null;
    }
}
