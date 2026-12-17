// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Text;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace MauiNT.Designer.Server.Editing;

/// <summary>The result of adding a handler: the edit to the code-behind (null when the handler exists) and its place.</summary>
/// <param name="Edit">The text edit, or null.</param>
/// <param name="NewText">The code-behind text after the edit.</param>
/// <param name="Line">The 1-based line of the handler.</param>
/// <param name="Column">The 1-based column of the handler's name.</param>
internal sealed record HandlerResult(Serialization.Xaml.SourceEdit? Edit, string NewText, int Line, int Column = 1);

/// <summary>
/// Event handler stubs in a XAML document's code-behind (the <c>x:Class</c> partial class): one minimal insertion before
/// the class's end, in the file's indentation and line endings; parameter types are shortened by the file's
/// <c>using</c> directives. An existing method of the same name is reused. C# only (<c>.xaml.cs</c>): MAUI has no
/// Visual Basic.
/// </summary>
internal static class CodeBehind
{
    /// <summary>The code-behind of a XAML file (<c>.xaml.cs</c>); null when there is none. MAUI has no Visual Basic.</summary>
    public static string? PathOf(string xamlPath) => File.Exists(xamlPath + ".cs") ? xamlPath + ".cs" : null;

    /// <summary>Adds (or finds) a handler in a C# code-behind.</summary>
    /// <param name="text">The code-behind's text.</param>
    /// <param name="xClass">The x:Class.</param>
    /// <param name="handler">The handler's name.</param>
    /// <param name="parameters">The delegate's parameters as "FullTypeName name".</param>
    /// <remarks>
    /// The sender is plain <c>object</c>, nullable context or not; a handler that is already there is reused whatever
    /// its parameters are written as (<c>object? sender</c> included).
    /// </remarks>
    public static HandlerResult AddHandler(string text, string xClass, string handler, IReadOnlyList<string> parameters)
    {
        CompilationUnitSyntax root = CSharpSyntaxTree.ParseText(text).GetCompilationUnitRoot();
        (string ns, string name) = Split(xClass);
        ClassDeclarationSyntax type = FindClass(root, ns, name) ?? throw new EditException($"The code-behind has no class {xClass}.");

        if (type.Members.OfType<MethodDeclarationSyntax>().FirstOrDefault(m => m.Identifier.Text == handler) is { } existing)
        {
            (int line, int column) = Position(existing.Identifier.GetLocation());
            return new HandlerResult(null, text, line, column);
        }

        string nl = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        HashSet<string> usings = [.. root.Usings.Concat(root.DescendantNodes().OfType<BaseNamespaceDeclarationSyntax>().SelectMany(n => n.Usings))
            .Where(u => u.Alias is null && u.StaticKeyword.IsKind(SyntaxKind.None) && u.Name is not null)
            .Select(u => u.Name!.ToString())];
        IEnumerable<string> shortened = parameters.Select(p =>
        {
            (string typeName, string parameter) = SplitParameter(p, usings, ns);
            return $"{typeName} {parameter}";
        });

        int closeLine = type.CloseBraceToken.GetLocation().GetLineSpan().StartLinePosition.Line;
        int insertAt = root.SyntaxTree.GetText().Lines[closeLine].Start;
        string classIndent = Indent(text, type.SpanStart);
        string memberIndent = type.Members.Count > 0 ? Indent(text, type.Members[0].SpanStart) : classIndent + "    ";
        var stub = new StringBuilder();
        if (type.Members.Count > 0)
        {
            stub.Append(nl);
        }

        const string Prefix = "private void ";
        stub.Append(memberIndent).Append(Prefix).Append(handler).Append('(').Append(string.Join(", ", shortened)).Append(')').Append(nl)
            .Append(memberIndent).Append('{').Append(nl)
            .Append(memberIndent).Append('}').Append(nl);
        var edit = new Serialization.Xaml.SourceEdit(insertAt, 0, stub.ToString());
        int lineNumber = closeLine + 1 + (type.Members.Count > 0 ? 1 : 0);
        return new HandlerResult(edit, text.Insert(insertAt, edit.NewText), lineNumber, memberIndent.Length + Prefix.Length + 1);
    }

    /// <summary>
    /// Where View Code opens (Phase 16q): the handler's name when the class has it, else the class's name; (1, 1) when
    /// the class is not found.
    /// </summary>
    public static (int Line, int Column) Locate(string text, string xClass, string? handler)
    {
        (string ns, string name) = Split(xClass);
        CompilationUnitSyntax cs = CSharpSyntaxTree.ParseText(text).GetCompilationUnitRoot();
        if (FindClass(cs, ns, name) is not { } csType)
        {
            return (1, 1);
        }

        return handler is not null && csType.Members.OfType<MethodDeclarationSyntax>().FirstOrDefault(m => m.Identifier.Text == handler) is { } csMethod
            ? Position(csMethod.Identifier.GetLocation())
            : Position(csType.Identifier.GetLocation());
    }

    /// <summary>The x:Name (or Name) values of a XAML text.</summary>
    /// <param name="xaml">The XAML.</param>
    public static IEnumerable<string> XamlNames(string xaml) =>
        System.Text.RegularExpressions.Regex.Matches(xaml, @"(?<![\w.:])(?:x:)?Name\s*=\s*""([^""]+)""").Select(m => m.Groups[1].Value);

    private static (string Namespace, string Name) Split(string xClass)
    {
        int dot = xClass.LastIndexOf('.');
        return (dot < 0 ? string.Empty : xClass[..dot], xClass[(dot + 1)..]);
    }

    // "System.Windows.RoutedEventArgs e" (generic arguments in angle brackets: "Ns.Args<System.Double> e") as the
    // language writes it: types shortened when their namespace is imported (or is the class's own), the language's
    // keywords for the built-in types, and VB's "(Of T)" for generics.
    private static (string TypeName, string Parameter) SplitParameter(string p, IReadOnlySet<string> imported, string ns)
    {
        int space = p.LastIndexOf(' ');
        return (TypeText(p[..space].Replace('+', '.'), imported, ns), p[(space + 1)..]);
    }

    private static string TypeText(string type, IReadOnlySet<string> imported, string ns)
    {
        type = type.Trim();
        int open = type.IndexOf('<', StringComparison.Ordinal);
        if (open > 0 && type.EndsWith('>'))
        {
            var arguments = new List<string>();
            int depth = 0;
            int start = open + 1;
            for (int i = start; i < type.Length - 1; i++)
            {
                depth += type[i] == '<' ? 1 : type[i] == '>' ? -1 : 0;
                if (type[i] == ',' && depth == 0)
                {
                    arguments.Add(type[start..i]);
                    start = i + 1;
                }
            }

            arguments.Add(type[start..^1]);
            string name = TypeText(type[..open], imported, ns);
            string list = string.Join(", ", arguments.Select(a => TypeText(a, imported, ns)));
            return $"{name}<{list}>";
        }

        if (CSharpKeywords.TryGetValue(type, out string? keyword))
        {
            return keyword;
        }

        int lastDot = type.LastIndexOf('.');
        bool shorten = lastDot > 0 && (imported.Contains(type[..lastDot]) || type[..lastDot] == ns);
        return shorten ? type[(lastDot + 1)..] : type;
    }

    private static readonly Dictionary<string, string> CSharpKeywords = new(StringComparer.Ordinal)
    {
        ["object"] = "object", ["System.Object"] = "object", ["System.String"] = "string", ["System.Boolean"] = "bool",
        ["System.Double"] = "double", ["System.Single"] = "float", ["System.Int32"] = "int", ["System.Int64"] = "long",
        ["System.Int16"] = "short", ["System.Byte"] = "byte", ["System.Char"] = "char", ["System.Decimal"] = "decimal",
    };

    private static ClassDeclarationSyntax? FindClass(CompilationUnitSyntax root, string ns, string name) =>
        root.DescendantNodes().OfType<ClassDeclarationSyntax>().FirstOrDefault(c => c.Identifier.Text == name && Namespace(c) == ns);
    private static (int Line, int Column) Position(Location location)
    {
        LinePosition start = location.GetLineSpan().StartLinePosition;
        return (start.Line + 1, start.Character + 1);
    }

    private static string Namespace(SyntaxNode node) =>
        string.Join('.', node.Ancestors().OfType<BaseNamespaceDeclarationSyntax>().Reverse().Select(n => n.Name.ToString()));

    private static string Indent(string text, int position)
    {
        int lineStart = text.LastIndexOf('\n', Math.Max(0, position - 1)) + 1;
        int end = lineStart;
        while (end < position && text[end] is ' ' or '\t')
        {
            end++;
        }

        return text[lineStart..end];
    }
}
