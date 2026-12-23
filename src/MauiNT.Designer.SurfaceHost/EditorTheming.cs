// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Globalization;
using MauiNT.Designer.Design;
using MauiNT.Designer.Protocol.Messages;

namespace MauiNT.Designer.SurfaceHost;

/// <summary>
/// Draws an editor surface in the designer's theme (property, category, extended and dialog editors): its background
/// and text, and the boxes, buttons and lists an editor is made of. Applying again replaces the colours, so an open
/// editor changes colours and keeps its state. Third-party editors stay on the light surface they were written for.
/// </summary>
internal static class EditorTheming
{
    /// <summary>The colours of one theme, <c>#rrggbb</c>.</summary>
    internal sealed record Palette(
        string Background,
        string Foreground,
        string ControlBackground,
        string Border,
        string SelectionBackground,
        string SelectionForeground,
        string Muted,
        string Primary,
        string PrimaryForeground,
        string PrimaryBorder);

    // The client's own tokens of each theme (shared/web-client/styles.css): the editor's background is the panel's.
    private static readonly Palette Light = new("#f5f5f5", "#1e1e1e", "#ffffff", "#cccedb", "#cce4f7", "#1e1e1e", "#6d6d6d", "#005fb8", "#ffffff", "#005fb8");
    private static readonly Palette Dark = new("#2b2b2b", "#f1f1f1", "#333337", "#3f3f46", "#094771", "#ffffff", "#a8a8a8", "#0078d4", "#ffffff", "#0078d4");
    private static readonly Palette HighContrast = new("#000000", "#ffffff", "#000000", "#ffffff", "#1aebff", "#000000", "#3ff23f", "#000000", "#ffffff", "#ffffff");

    // The designer's own editors (MauiNT.Designer.Design) follow the theme.
    private static readonly System.Reflection.Assembly BuiltIn = typeof(TextCategoryEditor).Assembly;

    /// <summary>Gets whether an editor from this provider (its editor type) follows the designer's theme: the designer's own.</summary>
    public static bool Themes(Type? provider) => provider?.Assembly == BuiltIn;

    /// <summary>Gets the colours of a theme: its own, each missing or invalid one from the kind's defaults (no theme: light).</summary>
    public static Palette Resolve(EditorTheme? theme)
    {
        Palette defaults = theme?.Kind switch
        {
            ThemeKind.Dark => Dark,
            ThemeKind.HighContrast => HighContrast,
            _ => Light,
        };
        if (theme is null)
        {
            return defaults;
        }

        static string Pick(string? value, string fallback) => Parse(value) is not null ? value!.ToLowerInvariant() : fallback;
        return new Palette(
            Pick(theme.Background, defaults.Background),
            Pick(theme.Foreground, defaults.Foreground),
            Pick(theme.ControlBackground, defaults.ControlBackground),
            Pick(theme.Border, defaults.Border),
            Pick(theme.SelectionBackground, defaults.SelectionBackground),
            Pick(theme.SelectionForeground, defaults.SelectionForeground),
            Pick(theme.Muted, defaults.Muted),
            defaults.Primary,
            defaults.PrimaryForeground,
            defaults.PrimaryBorder);
    }

    /// <summary>Draws an editor's page in a theme's colours (a third-party editor, <paramref name="themed"/> false, in light ones).</summary>
    public static void Apply(ContentPage page, EditorTheme? theme, bool themed = true)
    {
        Palette p = themed ? Resolve(theme) : Light;
        Color background = Color.FromArgb(p.Background);
        page.BackgroundColor = background;
        if (!themed)
        {
            return;
        }

        Color text = Color.FromArgb(p.Foreground);
        Color control = Color.FromArgb(p.ControlBackground);
        Color border = Color.FromArgb(p.Border);
        Color selection = Color.FromArgb(p.SelectionBackground);
        Color selectionText = Color.FromArgb(p.SelectionForeground);
        Color muted = Color.FromArgb(p.Muted);
        foreach (Element element in Walk(page.Content))
        {
            switch (element)
            {
                case EditorListView list:
                    list.SetColors(control, text, border, selection, selectionText);
                    break;
                case Button button:
                    bool marked = button.ClassId == "designer-marked";
                    bool primary = button.ClassId == "designer-primary";
                    button.BackgroundColor = marked ? selection : primary ? Color.FromArgb(p.Primary) : control;
                    button.TextColor = marked ? selectionText : primary ? Color.FromArgb(p.PrimaryForeground) : text;
                    button.BorderColor = marked ? selectionText : primary ? Color.FromArgb(p.PrimaryBorder) : border;
                    break;
                case Microsoft.Maui.Controls.Shapes.Path icon:
                    icon.Stroke = text;
                    break;
                case Entry entry:
                    entry.BackgroundColor = control;
                    entry.TextColor = entry.IsEnabled ? text : muted;
                    entry.PlaceholderColor = muted;
                    break;
                case Editor editor:
                    editor.BackgroundColor = control;
                    editor.TextColor = text;
                    editor.PlaceholderColor = muted;
                    break;
                case Label label:
                    label.TextColor = text;
                    break;
                case Border frame:
                    frame.Stroke = border;
                    break;
            }
        }
    }

    // The elements of an editor, without the insides of a designer list (it draws its rows itself).
    private static IEnumerable<Element> Walk(View? root)
    {
        if (root is null)
        {
            yield break;
        }

        var pending = new Stack<Element>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            Element e = pending.Pop();
            yield return e;
            if (e is EditorListView)
            {
                continue;
            }

            foreach (Element child in ((IElementController)e).LogicalChildren)
            {
                pending.Push(child);
            }
        }
    }

    /// <summary>Reads a <c>#rrggbb</c> colour, or null.</summary>
    internal static Color? Parse(string? text) =>
        text is { Length: 7 } && text[0] == '#' && uint.TryParse(text.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out _)
            ? Color.FromArgb(text)
            : null;
}
