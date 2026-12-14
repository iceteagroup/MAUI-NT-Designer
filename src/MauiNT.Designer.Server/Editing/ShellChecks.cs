// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using MauiNT.Designer.Core.Editing;
using MauiNT.Designer.Protocol.Messages;
using MauiNT.Designer.Serialization.Xaml;

namespace MauiNT.Designer.Server.Editing;

/// <summary>
/// The problems of a Shell's structure the designer reports from the text (M6), at the element: a route used by more
/// than one element (Shell's navigation finds only one of them), a route that is not one segment of a path (it has a
/// separator or is blank), and a ShellContent without a page (no ContentTemplate, no Content), which MAUI cannot show.
/// </summary>
internal static class ShellChecks
{
    /// <summary>The Shell elements that have a route.</summary>
    private static readonly HashSet<string> Routed = new(StringComparer.Ordinal) { "FlyoutItem", "TabBar", "Tab", "ShellContent", "ShellItem", "ShellSection" };

    /// <summary>The problems of a document's Shell elements; none for a document without any.</summary>
    /// <param name="document">The document.</param>
    /// <param name="path">The document's path, or null.</param>
    /// <returns>The problems, in document order.</returns>
    public static IEnumerable<Diagnostic> Check(XamlDocument document, string? path)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (!document.Elements.Any(e => Routed.Contains(e.LocalName)))
        {
            return [];
        }

        var problems = new List<(int Index, Diagnostic Problem)>();
        Diagnostic At(XamlElement element, string code, string message)
        {
            (int line, int column) = document.Position(element.NameSpan.Start);
            return new Diagnostic { Severity = DiagnosticSeverity.Warning, Code = code, Message = message, Path = path, Line = line, Column = column, ComponentId = ComponentIds.Of(element.Index) };
        }

        var routes = new Dictionary<string, List<XamlElement>>(StringComparer.Ordinal);
        foreach (XamlElement element in document.Elements.Where(e => Routed.Contains(e.LocalName)))
        {
            string? route = element.Attribute("Route")?.Value ?? element.Attribute("Routing.Route")?.Value;
            if (route is not null && !route.StartsWith('{'))
            {
                if (string.IsNullOrWhiteSpace(route) || route.IndexOfAny(['/', '\\']) >= 0 || route.Contains(' ', StringComparison.Ordinal))
                {
                    problems.Add((element.Index, At(element, "shell-route-invalid", $"The route '{route}' of this {element.LocalName} is not a single path segment: Shell joins its elements' routes with '/', so a route has no separators or spaces and is not blank.")));
                }
                else
                {
                    if (!routes.TryGetValue(route, out List<XamlElement>? same))
                    {
                        routes[route] = same = [];
                    }

                    same.Add(element);
                }
            }

            if (element.LocalName == "ShellContent" && !HasPage(element))
            {
                problems.Add((element.Index, At(element, "shell-content-empty", "This ShellContent has no page: set its ContentTemplate (\"{DataTemplate local:MainPage}\") or put a page inside it.")));
            }
        }

        foreach ((string route, List<XamlElement> same) in routes.Where(r => r.Value.Count > 1))
        {
            foreach (XamlElement element in same)
            {
                problems.Add((element.Index, At(element, "shell-route-duplicate", $"The route '{route}' is used by {same.Count} elements of the Shell: navigation to '{route}' finds only one of them. Give each its own route.")));
            }
        }

        return problems.OrderBy(p => p.Index).Select(p => p.Problem);
    }

    // A ShellContent shows a page when it has a template or a content: an attribute, a property element or a child.
    private static bool HasPage(XamlElement content) =>
        content.Attribute("ContentTemplate") is not null || content.Attribute("Content") is not null
        || content.Elements.Any(e => !e.IsPropertyElement || e.LocalName is "ShellContent.ContentTemplate" or "ShellContent.Content");
}
