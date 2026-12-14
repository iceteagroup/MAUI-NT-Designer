// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using MauiNT.Designer.Serialization.Xaml;

namespace MauiNT.Designer.SurfaceHost;

/// <summary>
/// Page roots on the surface (M6): what a Shell, a FlyoutPage, a TabbedPage or a NavigationPage needs to be shown that
/// the designer has to make up. The pages behind a ShellContent's <c>ContentTemplate</c> are created from the
/// project's types when the Shell shows them; one that cannot be created (an unknown type, a constructor that needs
/// services) shows a placeholder page saying why, as a view that fails to load shows a placeholder. Call on the UI
/// thread.
/// </summary>
internal static class PageRoots
{
    /// <summary>
    /// Prepares a load's page roots to be shown: every ShellContent shows a page (its own, its template's, or a
    /// placeholder), and a FlyoutPage has a flyout and a detail.
    /// </summary>
    /// <param name="document">The document.</param>
    /// <param name="root">The root's object.</param>
    /// <param name="objects">The objects by element index.</param>
    public static void Prepare(XamlDocument document, object root, IReadOnlyDictionary<int, object> objects)
    {
        var elements = objects.Where(o => o.Key < document.Elements.Count).ToDictionary(o => o.Value, o => document.Elements[o.Key], ReferenceEqualityComparer.Instance);
        IEnumerable<ShellContent> contents = objects.Values.OfType<ShellContent>();
        if (root is Shell shell)
        {
            // The ShellContents a Shell made for pages written without them (implicit conversions) too.
            contents = contents.Concat(shell.Items.SelectMany(i => i.Items).SelectMany(s => s.Items));
        }

        foreach (ShellContent content in contents.Distinct())
        {
            Guard(content, elements.GetValueOrDefault(content));
        }

        foreach (FlyoutPage flyout in objects.Values.OfType<FlyoutPage>())
        {
            try
            {
                flyout.Flyout ??= Placeholder("Flyout", "This FlyoutPage has no Flyout page.");
                flyout.Detail ??= Placeholder("Detail", "This FlyoutPage has no Detail page.");
            }
            catch (InvalidOperationException)
            {
                // A FlyoutPage that refuses its parts stays as it is: the window reports why it cannot be shown.
            }
        }
    }

    // A ShellContent shows a page: its template's (a page that throws shows why), or a placeholder when it has none.
    private static void Guard(ShellContent content, XamlElement? element)
    {
        if (content.Content is not null)
        {
            return;
        }

        string title = content.Title ?? element?.LocalName ?? "ShellContent";
        if (content.ContentTemplate is not { } template)
        {
            // A template whose type the load could not find: the type's name, as the XAML wrote it.
            string? written = element?.Attribute("ContentTemplate")?.Value;
            string message = written is not null && TemplateType(written) is { } type
                ? $"{type} (not loaded)"
                : "This ShellContent has no page: set its ContentTemplate or Content.";
            content.ContentTemplate = new DataTemplate(() => Placeholder(title, message));
            return;
        }

        content.ContentTemplate = new DataTemplate(() =>
        {
            try
            {
                // A selector is the project's code too.
                DataTemplate chosen = template is DataTemplateSelector selector ? selector.SelectTemplate(content, content) : template;
                return chosen?.CreateContent() as Page ?? Placeholder(title, "The ContentTemplate does not make a page.");
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                Exception thrown = e is System.Reflection.TargetInvocationException { InnerException: { } inner } ? inner : e;
                return Placeholder(title, $"The page could not be created: {thrown.Message}");
            }
        });
    }

    /// <summary>The type of a <c>{DataTemplate prefix:Type}</c> markup extension, as written, or null.</summary>
    internal static string? TemplateType(string markup)
    {
        System.Text.RegularExpressions.Match m = System.Text.RegularExpressions.Regex.Match(markup, @"^\s*\{\s*(?:x:)?DataTemplate\s+([\w.:]+)\s*\}\s*$");
        return m.Success ? m.Groups[1].Value : null;
    }

    /// <summary>A page that says what could not be shown.</summary>
    internal static ContentPage Placeholder(string title, string message) => new()
    {
        Title = title,
        Content = new Border
        {
            Margin = 24,
            Padding = 16,
            BackgroundColor = Color.FromArgb("#33FF0000"),
            Stroke = Colors.Red,
            StrokeThickness = 1,
            VerticalOptions = LayoutOptions.Start,
            Content = new Label { Text = message, TextColor = Color.FromArgb("#B3261E") },
        },
    };
}
