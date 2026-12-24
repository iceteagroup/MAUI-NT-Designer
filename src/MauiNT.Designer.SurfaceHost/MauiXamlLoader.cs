// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Reflection;
using System.Text;
using MauiNT.Designer.Core.Hosting;
using MauiNT.Designer.Protocol.Messages;
using MauiNT.Designer.Serialization.Xaml;
using Microsoft.Maui.Controls.Xaml.Design;

namespace MauiNT.Designer.SurfaceHost;

/// <summary>
/// A XAML document loaded for the surface: the parsed text (the server's element indexes), the objects MAUI created
/// for its elements, and what went wrong.
/// </summary>
internal sealed record LoadedDocument
{
    public required XamlDocument? Document { get; init; }

    /// <summary>
    /// Gets the document as it is saved, when its root inherits elements (visual inheritance): <see cref="Document"/>
    /// then has an element for each of them that the saved one does not mention.
    /// </summary>
    public XamlDocument? Saved { get; init; }

    /// <summary>Gets the object of the root element (a page, a view, or something that is not shown).</summary>
    public required object? Root { get; init; }

    /// <summary>Gets the page the document's window shows: the root page, or a page around the root view.</summary>
    public required Page Page { get; init; }

    /// <summary>Gets the objects by element index (elements that failed have none).</summary>
    public required IReadOnlyDictionary<int, object> Objects { get; init; }

    public required HostDiagnostic[] Diagnostics { get; init; }

    /// <summary>Gets the size of the document's window, in design units.</summary>
    public required (double Width, double Height) Size { get; init; }

    /// <summary>
    /// Gets which sides of a view root's window take the view's own size (design size Auto: no d:DesignWidth or
    /// d:DesignHeight and no WidthRequest or HeightRequest): its window is sized to the measured view once it is shown.
    /// </summary>
    public (bool Width, bool Height) SizeToContent { get; init; }

    /// <summary>
    /// Gets the problems of templates inflated after the load (a DataTemplate's items are realized at layout), or null.
    /// </summary>
    public LateLoadProblems? Late { get; init; }
}

/// <summary>
/// The problems MAUI reports for a load after it returned: a DataTemplate or ControlTemplate is inflated when its items
/// are realized (at layout), with the load's error handler. Call on the UI thread.
/// </summary>
internal sealed class LateLoadProblems(IReadOnlyList<Exception> errors, Func<Exception, HostDiagnostic> diagnostic)
{
    private readonly int loaded = errors.Count;
    private readonly List<HostDiagnostic> reported = [];

    /// <summary>Gets every problem reported after the load, so far (new ones are written to stderr once).</summary>
    public HostDiagnostic[] All
    {
        get
        {
            for (int n = loaded + reported.Count; n < errors.Count; n++)
            {
                HostDiagnostic problem = diagnostic(errors[n]);
                HostStderr.Write($"a template failed after the load ({errors[n].GetType().Name})", problem.Message);
                reported.Add(problem);
            }

            return [.. reported];
        }
    }
}

/// <summary>
/// Loads a XAML document with MAUI's runtime loader through MAUI NT's designer entry point (<see cref="DesignXamlLoader"/>):
/// the root element's type is created (the base type of an <c>x:Class</c>, as Visual Studio's designer does), the text
/// is loaded into it with the design-time (<c>d:</c>) properties applied, and every object is matched to its element
/// by position. Call on the UI thread.
/// </summary>
internal static partial class MauiXamlLoader
{
    /// <summary>The MAUI XAML namespace.</summary>
    public const string MauiNamespace = "http://schemas.microsoft.com/dotnet/2021/maui";

    /// <summary>MAUI's global XAML namespace (implicit xmlns).</summary>
    public const string MauiGlobalNamespace = "http://schemas.microsoft.com/dotnet/maui/global";

    /// <summary>The window size of a document that sets none (a desktop window).</summary>
    public static readonly (double Width, double Height) DefaultSize = (1024, 768);

    /// <summary>
    /// Gets or sets the screen of the previewed device (M5; the server's <c>MAUINT_DESIGNER_DEVICE_SIZE</c>, <c>WxH</c>),
    /// or null for none: a page fills it, a view without a design size of its own gets it.
    /// </summary>
    public static (double Width, double Height)? DeviceSize { get; set; } = ParseSize(Environment.GetEnvironmentVariable("MAUINT_DESIGNER_DEVICE_SIZE"));

    internal static (double Width, double Height)? ParseSize(string? text) =>
        text?.Split('x') is [{ } w, { } h]
        && double.TryParse(w, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double width)
        && double.TryParse(h, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double height)
        && width > 0 && height > 0
            ? (width, height)
            : null;

    private static readonly Assembly ControlsAssembly = typeof(Button).Assembly;

    /// <summary>Gets or sets the project's assembly: a <c>clr-namespace</c> without an assembly names it.</summary>
    public static Assembly? LocalAssembly { get; set; }

    /// <summary>Loads XAML text.</summary>
    /// <param name="text">The XAML.</param>
    /// <param name="path">The file it comes from, for messages; null for samples.</param>
    public static LoadedDocument Load(string text, string? path)
    {
        XamlDocument document;
        try
        {
            document = XamlDocument.Parse(text);
        }
        catch (XamlSyntaxException e)
        {
            return Failed(null, new HostDiagnostic { Message = e.Message, Line = e.Line, Column = e.Column, IsError = true, Code = "xaml-syntax" });
        }

        return Load(document, path);
    }

    /// <summary>Loads a XAML file's bytes (any encoding with a byte order mark, else UTF-8).</summary>
    public static LoadedDocument Load(byte[] bytes, string? path)
    {
        using var reader = new StreamReader(new MemoryStream(bytes), Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return Load(reader.ReadToEnd(), path);
    }

    private static LoadedDocument Load(XamlDocument document, string? path)
    {
        XamlElement rootElement = document.Root;
        Type? rootType = ResolveType(rootElement);
        if (rootType is null)
        {
            return Failed(document, Problem(document, rootElement, $"The root element's type '{rootElement.Name}' was not found.", "document-load"));
        }

        // Markup that would run code the designer does not run (MarkupPolicy): such elements are never created; they
        // fail under a name no type has and become placeholders that say why.
        Dictionary<XamlElement, string> refused = MarkupPolicy.Refused(document);
        if (refused.TryGetValue(rootElement, out string? rootRefused))
        {
            return Failed(document, Problem(document, rootElement, rootRefused, "document-load"));
        }

        object root;
        try
        {
            root = Create(rootType);
        }
        catch (Exception e) when (e is TargetInvocationException or MissingMethodException or MemberAccessException or InvalidOperationException)
        {
            string message = (e as TargetInvocationException)?.InnerException?.Message ?? e.Message;
            return Failed(document, Problem(document, rootElement, $"{rootType.Name} could not be created: {message}", "document-load") with { Exception = ExceptionOf(e) });
        }

        // The elements the root has from the XAML of its class (visual inheritance) are elements of the document too.
        XamlDocument? saved = null;
        if (WithInheritedElements(document, root) is var extended && extended != document)
        {
            saved = document.WithInherited(extended.Inherited);
            document = extended;
            rootElement = document.Root;
            refused = MarkupPolicy.Refused(document);
        }

        // Event handlers name methods of the x:Class, which the base type the designer creates does not have, and MAUI
        // would try to set the designer's own d: attributes (d:DesignWidth) as properties: those attributes are blanked
        // in the text MAUI reads (same length, so every position stays).
        string loaded = MarkupPolicy.Neutralized(WithoutUnloadableAttributes(document), refused.Keys);
        Assembly rootAssembly = LocalAssembly ?? rootType.Assembly;
        (DesignXamlLoadResult result, IReadOnlyDictionary<string, string> resourceFiles) = LoadInto(root, loaded, rootAssembly);
        Dictionary<int, object> objects = Objects(document, document, result, null);

        // What MAUI says about an inherited element that the document does not mention is not the user's to solve.
        XamlElement[] unmentioned = saved is null ? [] : [.. InheritedElements.Added(saved, document)];
        bool IsReported(Exception e) => !unmentioned.Any(element => At(document, element, e));
        HostDiagnostic[] problems = [.. result.Errors.Where(IsReported).Select(e => ToDiagnostic(e, path))];

        // Elements that could not be created (an unknown type, a constructor that threw, the project's code disabled)
        // are shown as placeholders with their name, selectable on the surface: the document is loaded again with a
        // placeholder in place of each, and the problem is reported on the element.
        Dictionary<XamlElement, string> failed = FailedElements(document, objects, result.Errors);
        foreach ((XamlElement element, string message) in refused)
        {
            failed[element] = message;
        }

        var late = new LateLoadProblems(result.Errors, e => ToDiagnostic(e, path));
        for (int attempt = 0; failed.Count > 0 && attempt < 3; attempt++)
        {
            (string text, List<SourceEdit> edits) = WithPlaceholders(document, loaded, failed.Keys);
            object again;
            try
            {
                again = Create(rootType);
            }
            catch (Exception e) when (e is TargetInvocationException or MissingMethodException or MemberAccessException or InvalidOperationException)
            {
                break;
            }

            XamlDocument placed = XamlDocument.Parse(text);
            (DesignXamlLoadResult second, IReadOnlyDictionary<string, string> secondFiles) = LoadInto(again, text, rootAssembly);
            Dictionary<int, object> secondObjects = Objects(document, placed, second, failed.Keys);
            XamlElement[] misfits = [.. failed.Keys.Where(e => !secondObjects.ContainsKey(e.Index))];
            if (misfits.Length > 0)
            {
                // A placeholder that does not fit where the element was: that element stays out, reported as MAUI said.
                foreach (XamlElement misfit in misfits)
                {
                    failed.Remove(misfit);
                }

                continue;
            }

            root = again;
            objects = secondObjects;
            late = new LateLoadProblems(second.Errors, e => MapBack(document, ToDiagnostic(e, path), text, edits));
            resourceFiles = secondFiles;
            foreach (XamlElement element in failed.Keys)
            {
                if (objects[element.Index] is ContentView placeholder)
                {
                    placeholder.Content = PlaceholderContent(element.LocalName);
                }
                else if (objects[element.Index] is ContentPage pagePlaceholder)
                {
                    pagePlaceholder.Content = PlaceholderContent(element.LocalName);
                    pagePlaceholder.Title ??= element.LocalName;
                }
            }

            problems =
            [
                .. failed.Select(f => Problem(document, f.Key, $"{f.Key.LocalName} could not be loaded: {f.Value}", "element-load") with
                {
                    IsError = false,
                    ComponentId = MauiNT.Designer.Core.Editing.ComponentIds.Of(f.Key.Index),
                    Exception = result.Errors.Where(e => At(document, f.Key, e)).Select(ExceptionOf).FirstOrDefault(x => x is not null),
                }),
                .. second.Errors.Where(IsReported).Select(e => MapBack(document, ToDiagnostic(e, path), text, edits)),
            ];
            break;
        }

        objects[rootElement.Index] = root;
        ShowNavigationRoot(rootElement, root, objects);

        // Page roots (M6): what a page root needs to be shown that the XAML left out (a ShellContent without a page, a
        // FlyoutPage without its flyout or detail) gets a placeholder page, and a page that fails to be created shows why.
        PageRoots.Prepare(document, root, objects);

        // The outline's eye (d:IsHidden="True"): hidden on the surface only, as if collapsed, so the rest of the layout
        // closes up; its children go with it. The root stays shown.
        foreach ((int index, object instance) in objects)
        {
            if (index != rootElement.Index && instance is VisualElement hidden && XamlDesignTime.IsDesignFlagSet(document.Elements[index], "IsHidden"))
            {
                hidden.IsVisible = false;
            }
        }

        HostDiagnostic[] diagnostics = WithResourceFileProblems(problems, resourceFiles, rootAssembly);
        (Page page, (double Width, double Height) size, HostDiagnostic? notVisual) = PageFor(document, root);
        return new LoadedDocument
        {
            Document = document,
            Saved = saved,
            Root = root,
            Page = page,
            Objects = objects,
            Diagnostics = notVisual is null ? diagnostics : [.. diagnostics, notVisual],
            Size = size,
            SizeToContent = SizeToContentOf(document, root),
            Late = late,
        };
    }

    // A NavigationPage root's page (x:Arguments): MAUI loads the root into the instance the designer created, so the
    // constructor argument is made but never given to it, and the root showed an empty navigation bar only. The page the
    // arguments made becomes its root page, as the constructor would have made it.
    private static void ShowNavigationRoot(XamlElement rootElement, object root, IReadOnlyDictionary<int, object> objects)
    {
        if (root is not NavigationPage navigation || navigation.RootPage is not null)
        {
            return;
        }

        XamlElement? arguments = rootElement.Elements.FirstOrDefault(e => e.LocalName == "Arguments" && e.NamespaceUri is MarkupText.XamlLanguage or "http://schemas.microsoft.com/winfx/2006/xaml");
        if (arguments?.Elements.FirstOrDefault() is { } first && objects.TryGetValue(first.Index, out object? page) && page is Page { Parent: null } rootPage)
        {
            navigation.PushAsync(rootPage, animated: false).GetAwaiter().GetResult();
        }
    }

    // An Application root (App.xaml) makes itself MAUI's current application when it is created: the designer's own
    // application stays current, or the next documents would lose the project's resources and the theme.
    private static object Create(Type type)
    {
        Application? current = Application.Current;
        object created = Activator.CreateInstance(type) ?? throw new InvalidOperationException($"'{type.Name}' could not be created.");
        if (created is Application && current is not null && !ReferenceEquals(Application.Current, current))
        {
            Application.SetCurrentApplication(current);
        }

        return created;
    }

    // One load of the text into a root, with the resource files MAUI read for it.
    private static (DesignXamlLoadResult Result, IReadOnlyDictionary<string, string> ResourceFiles) LoadInto(object root, string text, Assembly assembly)
    {
        AppResources.WatchProvided();
        try
        {
            return (DesignXamlLoader.Load(root, text, assembly), AppResources.TakeProvided());
        }
        catch
        {
            AppResources.TakeProvided();
            throw;
        }
    }

    /// <summary>
    /// The objects of a load by element index of <paramref name="document"/>. <paramref name="loaded"/> is the text MAUI
    /// read: the document itself, or the document with placeholders in place of <paramref name="replaced"/>, whose
    /// elements are matched to the document's by order (a placeholder stands for its element, without its content).
    /// </summary>
    private static Dictionary<int, object> Objects(XamlDocument document, XamlDocument loaded, DesignXamlLoadResult result, IEnumerable<XamlElement>? replaced)
    {
        XamlElement[] originals = replaced is null ? [.. loaded.Elements] : OriginalsFor(document, loaded, [.. replaced]);
        var byPosition = new Dictionary<(int Line, int Column), XamlElement>();
        for (int i = 0; i < loaded.Elements.Count && i < originals.Length; i++)
        {
            XamlElement element = loaded.Elements[i];
            if (!element.IsPropertyElement && !originals[i].IsPropertyElement)
            {
                byPosition[loaded.Position(element.NameSpan.Start)] = originals[i];
            }
        }

        var objects = new Dictionary<int, object>();
        foreach (DesignXamlNode node in result.Nodes)
        {
            if (byPosition.TryGetValue((node.LineNumber, node.LinePosition), out XamlElement? element))
            {
                objects.TryAdd(element.Index, node.Value);
            }
        }

        return objects;
    }

    // Each element of the text with placeholders, as the document's element it stands for.
    private static XamlElement[] OriginalsFor(XamlDocument document, XamlDocument loaded, HashSet<XamlElement> replaced)
    {
        var result = new List<XamlElement>(loaded.Elements.Count);
        foreach (XamlElement original in document.Elements)
        {
            if (!Inside(original, replaced))
            {
                result.Add(original);
            }
        }

        return [.. result];
    }

    private static bool IsInside(XamlElement element, XamlElement ancestor)
    {
        for (XamlElement? p = element.Parent; p is not null; p = p.Parent)
        {
            if (p == ancestor)
            {
                return true;
            }
        }

        return false;
    }

    private static bool Inside(XamlElement element, ICollection<XamlElement> replaced)
    {
        for (XamlElement? p = element.Parent; p is not null; p = p.Parent)
        {
            if (replaced.Contains(p))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// The elements a load could not create and that a placeholder can stand for, with what went wrong: views (or
    /// types that do not resolve) in a layout's children or a view's content whose parent was created and that a
    /// problem of the load is reported at. Elements inside a failed one, resources and template content are left out.
    /// </summary>
    internal static Dictionary<XamlElement, string> FailedElements(XamlDocument document, IReadOnlyDictionary<int, object> objects, IReadOnlyList<Exception> errors)
    {
        var failed = new Dictionary<XamlElement, string>();
        foreach (XamlElement element in document.Elements)
        {
            // An inherited element is never missing: the base class made it, and nothing can take its place.
            if (element.Parent is null || element.IsPropertyElement || objects.ContainsKey(element.Index) || document.InheritedBy(element) is not null)
            {
                continue;
            }

            // A view in a layout or content, or (M6) a page where a page goes: a tab of a TabbedPage, a NavigationPage's
            // root, a FlyoutPage's flyout or detail, a ShellContent's page.
            bool page = CanHoldPage(element.Parent, objects);
            if (!page && !CanHoldView(element.Parent, objects))
            {
                continue;
            }

            if (ResolveType(element) is { } type && !(page ? typeof(Page) : typeof(View)).IsAssignableFrom(type))
            {
                continue;
            }

            if (errors.FirstOrDefault(e => At(document, element, e)) is { } error)
            {
                failed[element] = MessageOf(error);
            }
        }

        // A page that failed for a page inside it (a NavigationPage whose root page is unknown) stays: the inner page
        // gets the placeholder.
        foreach (XamlElement outer in failed.Keys.Where(e => e.Parent is { } p && CanHoldPage(p, objects) && failed.Keys.Any(inner => inner != e && IsInside(inner, e))).ToArray())
        {
            failed.Remove(outer);
        }

        return failed;
    }

    // A layout's children or a view's content (written directly or as Content/Children), when the owner was created.
    private static bool CanHoldView(XamlElement parent, IReadOnlyDictionary<int, object> objects)
    {
        if (parent.IsPropertyElement)
        {
            string property = parent.LocalName[(parent.LocalName.LastIndexOf('.') + 1)..];
            return property is "Content" or "Children" && parent.Parent is { } owner && objects.TryGetValue(owner.Index, out object? o) && o is Layout or IContentView;
        }

        return objects.TryGetValue(parent.Index, out object? value) && value is Layout or IContentView;
    }

    // Where a page goes (M6): a TabbedPage's children, a NavigationPage's root (x:Arguments), a FlyoutPage's Flyout and
    // Detail, a ShellContent's content, and Shell, its items and sections (a page there is converted to a ShellContent).
    internal static bool CanHoldPage(XamlElement parent, IReadOnlyDictionary<int, object> objects)
    {
        if (parent.IsPropertyElement)
        {
            string property = parent.LocalName[(parent.LocalName.LastIndexOf('.') + 1)..];
            Type? owner = parent.Parent is { } o ? ResolveType(o) : null;
            return owner is not null && ((property is "Flyout" or "Detail" && typeof(FlyoutPage).IsAssignableFrom(owner))
                || (property is "Content" && typeof(ShellContent).IsAssignableFrom(owner))
                || (property is "Children" && typeof(MultiPage<Page>).IsAssignableFrom(owner))
                || (property is "Items" && (typeof(Shell).IsAssignableFrom(owner) || typeof(ShellGroupItem).IsAssignableFrom(owner))));
        }

        if (parent.LocalName == "Arguments" && parent.NamespaceUri is MarkupText.XamlLanguage or "http://schemas.microsoft.com/winfx/2006/xaml")
        {
            return parent.Parent is { } navigation && ResolveType(navigation) is { } navigationType && typeof(NavigationPage).IsAssignableFrom(navigationType);
        }

        Type? type = objects.TryGetValue(parent.Index, out object? value) ? value.GetType() : ResolveType(parent);
        return type is not null && (typeof(MultiPage<Page>).IsAssignableFrom(type) || typeof(ShellContent).IsAssignableFrom(type)
            || typeof(Shell).IsAssignableFrom(type) || typeof(ShellGroupItem).IsAssignableFrom(type));
    }

    // Whether a problem is reported inside an element (from its start tag to its end).
    private static bool At(XamlDocument document, XamlElement element, Exception error)
    {
        if (ToDiagnostic(error, null) is not { Line: int line, Column: int column })
        {
            return false;
        }

        (int startLine, int startColumn) = document.Position(element.Span.Start);
        (int endLine, int endColumn) = document.Position(element.Span.Start + element.Span.Length);
        return (line, column).CompareTo((startLine, startColumn)) >= 0 && (line, column).CompareTo((endLine, endColumn)) <= 0;
    }

    // What went wrong, as code threw it or MAUI said it, without MAUI's "Position 3:4." in front.
    private static string MessageOf(Exception error)
    {
        string message = ExceptionOf(error)?.Message ?? error.Message;
        return System.Text.RegularExpressions.Regex.Replace(message, @"^Position \d+:\d+\.\s*", string.Empty);
    }

    /// <summary>
    /// The text MAUI reads with a placeholder in place of each element: an empty ContentView (MAUI's namespace declared
    /// on it) that keeps the element's attached properties, x:Name and layout properties, so it sits where the element
    /// would. The edits made, for mapping positions back.
    /// </summary>
    private static (string Text, List<SourceEdit> Edits) WithPlaceholders(XamlDocument document, string text, IEnumerable<XamlElement> elements)
    {
        XamlElement[] all = [.. elements];
        var edits = new List<SourceEdit>();
        foreach (XamlElement element in all.Where(e => !Inside(e, all)))
        {
            // A page stands in for a page (M6), with its title and icon (a tab's header).
            bool page = element.Parent is { } holder && CanHoldPage(holder, new Dictionary<int, object>());
            var placeholder = new StringBuilder($"<{(page ? "ContentPage" : "ContentView")} xmlns=\"{MauiNamespace}\"");
            foreach (XamlAttribute attribute in element.Attributes)
            {
                string local = attribute.Name[(attribute.Name.IndexOf(':', StringComparison.Ordinal) + 1)..];
                bool keep = attribute.Name.StartsWith("xmlns", StringComparison.Ordinal)
                    || local.Contains('.', StringComparison.Ordinal)
                    || (attribute.Name.Contains(':', StringComparison.Ordinal) && local == "Name")
                    || (!attribute.Name.Contains(':', StringComparison.Ordinal) && (page ? PagePlaceholderProperties : PlaceholderProperties).Contains(local));
                if (keep && !attribute.Name.Equals("xmlns", StringComparison.Ordinal))
                {
                    placeholder.Append(' ').Append(text, attribute.Span.Start, attribute.Span.Length);
                }
            }

            placeholder.Append("/>");
            edits.Add(new SourceEdit(element.Span.Start, element.Span.Length, placeholder.ToString()));
        }

        var builder = new StringBuilder(text.Length);
        int position = 0;
        foreach (SourceEdit edit in edits.OrderBy(e => e.Start))
        {
            builder.Append(text, position, edit.Start - position).Append(edit.NewText);
            position = edit.Start + edit.Length;
        }

        builder.Append(text, position, text.Length - position);
        return (builder.ToString(), [.. edits.OrderBy(e => e.Start)]);
    }

    // The properties of a view a placeholder keeps: where it is and how big.
    private static readonly HashSet<string> PlaceholderProperties = new(StringComparer.Ordinal)
    {
        "WidthRequest", "HeightRequest", "MinimumWidthRequest", "MinimumHeightRequest", "MaximumWidthRequest", "MaximumHeightRequest",
        "Margin", "HorizontalOptions", "VerticalOptions", "IsVisible", "ZIndex",
    };

    // The properties of a page a placeholder keeps: its tab's header.
    private static readonly HashSet<string> PagePlaceholderProperties = new(StringComparer.Ordinal) { "Title", "IconImageSource" };

    // A problem's position in the text with placeholders, as a position of the document (a problem inside a placeholder
    // is at its element).
    private static HostDiagnostic MapBack(XamlDocument document, HostDiagnostic diagnostic, string text, List<SourceEdit> edits)
    {
        if (diagnostic is not { Line: int line, Column: int column })
        {
            return diagnostic;
        }

        int offset = OffsetOf(text, line, column);
        int original = -1;
        int delta = 0;
        foreach (SourceEdit edit in edits)
        {
            int newStart = edit.Start + delta;
            if (offset < newStart)
            {
                break;
            }

            if (offset < newStart + edit.NewText.Length)
            {
                original = edit.Start;
                break;
            }

            delta += edit.NewText.Length - edit.Length;
        }

        (int l, int c) = document.Position(Math.Clamp(original >= 0 ? original : offset - delta, 0, document.Text.Length));
        return diagnostic with { Line = l, Column = c };
    }

    // The offset of a 1-based line and column (lines end at \n, \r\n or a lone \r, as XmlReader counts them).
    private static int OffsetOf(string text, int line, int column)
    {
        int at = 1;
        int i = 0;
        while (at < line && i < text.Length)
        {
            if (text[i] == '\n' || (text[i] == '\r' && (i + 1 >= text.Length || text[i + 1] != '\n')))
            {
                at++;
            }

            i++;
        }

        return Math.Min(text.Length, i + Math.Max(0, column - 1));
    }

    /// <summary>What a placeholder shows: the element's name, marked as not loaded (the problems strip says why).</summary>
    private static View PlaceholderContent(string name) => new Border
    {
        BackgroundColor = Color.FromArgb("#33FF0000"),
        Stroke = Colors.Red,
        StrokeThickness = 1,
        MinimumHeightRequest = 24,
        MinimumWidthRequest = 24,
        Content = new Label
        {
            Text = $"{name} (not loaded)",
            TextColor = Color.FromArgb("#B3261E"),
            Margin = new Thickness(6, 2),
            LineBreakMode = LineBreakMode.TailTruncation,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
        },
    };

    /// <summary>
    /// A problem in a merged dictionary reaches the document's load as its own, without the file: each dictionary file
    /// MAUI read is loaded alone, and its problems are reported with its path (and line) in place of the document's copy
    /// of the same message.
    /// </summary>
    private static HostDiagnostic[] WithResourceFileProblems(HostDiagnostic[] diagnostics, IReadOnlyDictionary<string, string> files, Assembly assembly)
    {
        if (files.Count == 0 || diagnostics.Length == 0)
        {
            return diagnostics;
        }

        var own = new List<HostDiagnostic>();
        foreach ((string file, string text) in files)
        {
            if (!text.Contains("ResourceDictionary", StringComparison.Ordinal))
            {
                continue;
            }

            DesignXamlLoadResult alone;
            try
            {
                alone = DesignXamlLoader.Load(new ResourceDictionary(), WithoutUnloadableAttributes(XamlDocument.Parse(text)), assembly);
            }
            catch (System.Xml.XmlException e)
            {
                own.Add(ToDiagnostic(e, null) with { Path = file });
                continue;
            }

            own.AddRange(alone.Errors.Select(e => ToDiagnostic(e, null) with { Path = file }));
        }

        var messages = own.Select(d => d.Message).ToHashSet(StringComparer.Ordinal);
        return [.. diagnostics.Where(d => !messages.Contains(d.Message)), .. own.DistinctBy(d => (d.Path, d.Message))];
    }

    /// <summary>
    /// The type of an element: MAUI's for its namespaces, a <c>clr-namespace</c> type, or a type of a namespace an
    /// assembly maps with <c>[XmlnsDefinition]</c> (MAUI's global namespace, a library's own URI).
    /// </summary>
    public static Type? ResolveType(XamlElement element) => ResolveType(element.NamespaceUri, element.LocalName, depth: 0);

    /// <summary>The type a XAML namespace and name map to, or null.</summary>
    public static Type? ResolveType(string ns, string name) => ResolveType(ns, name, depth: 0);

    private static Type? ResolveType(string? ns, string name, int depth)
    {
        if (ns is null or MauiNamespace or MauiGlobalNamespace)
        {
            Type? builtIn = ControlsAssembly.GetType("Microsoft.Maui.Controls." + name)
                ?? ControlsAssembly.GetType("Microsoft.Maui.Controls.Shapes." + name);
            if (builtIn is not null || ns is null)
            {
                return builtIn;
            }
        }

        if (ns.StartsWith("clr-namespace:", StringComparison.Ordinal) || ns.StartsWith("using:", StringComparison.Ordinal))
        {
            string body = ns[(ns.IndexOf(':', StringComparison.Ordinal) + 1)..];
            string[] parts = body.Split(';');
            string clrNamespace = parts[0];
            string? assemblyName = parts.Skip(1).FirstOrDefault(p => p.StartsWith("assembly=", StringComparison.Ordinal))?["assembly=".Length..];
            Assembly? assembly = assemblyName is null
                ? LocalAssembly
                : AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == assemblyName) ?? TryLoad(assemblyName);
            return assembly?.GetType($"{clrNamespace}.{name}");
        }

        // [XmlnsDefinition] mappings; the global namespace aggregates other XML namespaces (one level is enough).
        foreach ((Assembly assembly, XmlnsDefinitionAttribute definition) in XmlnsDefinitions(ns))
        {
            Type? mapped = definition.Target.StartsWith("http", StringComparison.Ordinal)
                ? (depth == 0 && definition.Target != ns ? ResolveType(definition.Target, name, depth + 1) : null)
                : (definition.AssemblyName is { Length: > 0 } assemblyName
                    ? AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == assemblyName) ?? TryLoad(assemblyName)
                    : assembly)?.GetType($"{definition.Target}.{name}");
            if (mapped is not null)
            {
                return mapped;
            }
        }

        return null;
    }

    // The [XmlnsDefinition] attributes of the project's and the loaded assemblies that map an XML namespace.
    private static IEnumerable<(Assembly Assembly, XmlnsDefinitionAttribute Definition)> XmlnsDefinitions(string ns)
    {
        IEnumerable<Assembly> assemblies = AppDomain.CurrentDomain.GetAssemblies();
        if (LocalAssembly is not null)
        {
            assemblies = assemblies.Prepend(LocalAssembly).Distinct();
        }

        foreach (Assembly assembly in assemblies)
        {
            XmlnsDefinitionAttribute[] definitions;
            try
            {
                definitions = [.. assembly.GetCustomAttributes<XmlnsDefinitionAttribute>()];
            }
            catch (Exception e) when (e is TypeLoadException or FileNotFoundException or FileLoadException or BadImageFormatException)
            {
                continue;
            }

            foreach (XmlnsDefinitionAttribute definition in definitions)
            {
                if (definition.XmlNamespace == ns)
                {
                    yield return (assembly, definition);
                }
            }
        }
    }

    private static Assembly? TryLoad(string name)
    {
        try
        {
            return Assembly.Load(name);
        }
        catch (Exception e) when (e is FileNotFoundException or FileLoadException or BadImageFormatException)
        {
            return null;
        }
    }

    // The text with the event handler attributes (Clicked="OnClick") and the d: attributes that are not properties of
    // their element (d:DesignWidth, d:IsHidden; d:Text stays, MAUI applies it) replaced by spaces.
    internal static string WithoutUnloadableAttributes(XamlDocument document)
    {
        char[]? text = null;
        foreach (XamlElement element in document.Elements.Where(e => !e.IsPropertyElement))
        {
            if (ResolveType(element) is not { } type)
            {
                continue;
            }

            foreach (XamlAttribute attribute in element.Attributes)
            {
                if (IsEventHandler(attribute, type) || IsDesignerOnly(element, attribute, type))
                {
                    text ??= document.Text.ToCharArray();
                    for (int i = attribute.Span.Start; i < attribute.Span.End; i++)
                    {
                        if (text[i] is not '\n' and not '\r')
                        {
                            text[i] = ' ';
                        }
                    }
                }
            }
        }

        return text is null ? document.Text : new string(text);
    }

    private static bool IsEventHandler(XamlAttribute attribute, Type type)
        => !attribute.Name.Contains(':', StringComparison.Ordinal) && type.GetEvent(attribute.Name) is not null;

    // A d: attribute naming no property of the element's type (attached ones, d:Grid.Row, are left to MAUI).
    private static bool IsDesignerOnly(XamlElement element, XamlAttribute attribute, Type type)
    {
        int colon = attribute.Name.IndexOf(':', StringComparison.Ordinal);
        if (colon <= 0 || attribute.Name.StartsWith("xmlns", StringComparison.Ordinal))
        {
            return false;
        }

        string name = attribute.Name[(colon + 1)..];
        return !name.Contains('.', StringComparison.Ordinal)
            && XamlDesignTime.DesignFlagAttribute(element, name) == attribute
            && type.GetProperty(name, BindingFlags.Public | BindingFlags.Instance) is null;
    }

    /// <summary>
    /// Creates a control of the project (a <c>type:</c> document: a control written in code, shown alone at its own
    /// size). Call on the UI thread.
    /// </summary>
    public static LoadedDocument LoadType(Type type)
    {
        object root;
        try
        {
            root = Activator.CreateInstance(type) ?? throw new InvalidOperationException($"'{type.Name}' could not be created.");
        }
        catch (Exception e) when (e is TargetInvocationException or MissingMethodException or MemberAccessException or InvalidOperationException)
        {
            string message = (e as TargetInvocationException)?.InnerException?.Message ?? e.Message;
            return Failed(null, new HostDiagnostic { Message = $"{type.Name} could not be created: {message}", IsError = true, Code = "document-load" });
        }

        (Page page, (double Width, double Height) size, HostDiagnostic? notVisual) = PageFor(null, root);
        return new LoadedDocument
        {
            Document = null,
            Root = root,
            Page = page,
            Objects = new Dictionary<int, object>(),
            Diagnostics = notVisual is null ? [] : [notVisual],
            Size = size,
            SizeToContent = SizeToContentOf(null, root),
        };
    }

    // Which sides of a view root take its own size: those neither the design size nor the root's own request fixes.
    private static (bool Width, bool Height) SizeToContentOf(XamlDocument? document, object root)
    {
        if (root is not View view)
        {
            return default;
        }

        (double? designWidth, double? designHeight, _) = document is null ? default : DesignSize.Get(document);
        return (designWidth is null && view.WidthRequest <= 0, designHeight is null && view.HeightRequest <= 0);
    }

    /// <summary>
    /// Sizes a shown view root's window to the view where its design size is Auto (<see cref="LoadedDocument.SizeToContent"/>),
    /// no larger than the default window, and returns the load with that size. Call on the UI thread once the window
    /// shows the load's page.
    /// </summary>
    public static LoadedDocument FitToContent(LoadedDocument load, Window window)
    {
        ArgumentNullException.ThrowIfNull(load);
        ArgumentNullException.ThrowIfNull(window);
        if (load.SizeToContent is (false, false) || load.Root is not IView view)
        {
            return load;
        }

        (double width, double height) = load.Size;
        Microsoft.Maui.Graphics.Size measured = view.Measure(load.SizeToContent.Width ? double.PositiveInfinity : width, load.SizeToContent.Height ? double.PositiveInfinity : height);
        static double Fit(double value, double limit) => double.IsFinite(value) && value > 0 ? Math.Min(Math.Ceiling(value), limit) : limit;
        width = load.SizeToContent.Width ? Fit(measured.Width, DefaultSize.Width) : width;
        height = load.SizeToContent.Height ? Fit(measured.Height, DefaultSize.Height) : height;
        if (window.Width != width || window.Height != height)
        {
            window.Width = width;
            window.Height = height;
        }

        return load with { Size = (width, height) };
    }

    // The page of the document's window and its size: a previewed device's screen for a page, else
    // d:DesignWidth/d:DesignHeight, else the root's own WidthRequest/HeightRequest, else the device's screen or the
    // default window.
    private static (Page Page, (double Width, double Height) Size, HostDiagnostic? NotVisual) PageFor(XamlDocument? document, object root)
    {
        (double? designWidth, double? designHeight, _) = document is null ? default : DesignSize.Get(document);
        (double Width, double Height) fallback = DeviceSize ?? DefaultSize;
        if (root is Page && DeviceSize is { } screen)
        {
            (designWidth, designHeight) = screen;
        }

        double width = designWidth ?? (root is VisualElement { WidthRequest: > 0 } w ? w.WidthRequest : fallback.Width);
        double height = designHeight ?? (root is VisualElement { HeightRequest: > 0 } h ? h.HeightRequest : fallback.Height);
        switch (root)
        {
            case Page page:
                return (page, (width, height), null);
            case View view:
                return (new ContentPage { Content = view, Padding = 0 }, (width, height), null);
            default:
                var placeholder = new ContentPage
                {
                    Content = new Label
                    {
                        Text = $"{root.GetType().Name} has nothing to show on the surface; edit it in the XAML or the Resources panel.",
                        Margin = 24,
                    },
                };
                return (placeholder, DefaultSize, null);
        }
    }

    private static LoadedDocument Failed(XamlDocument? document, HostDiagnostic problem) => new()
    {
        Document = document,
        Root = null,
        Page = ErrorPage(problem.Message),
        Objects = new Dictionary<int, object>(),
        Diagnostics = [problem],
        Size = DefaultSize,
    };

    /// <summary>
    /// A load that could not be shown (its page threw when its window showed it): the error page instead, with the
    /// problem after the load's own. Its elements have no objects, so it has no design session.
    /// </summary>
    public static LoadedDocument NotShown(LoadedDocument load, Exception e)
    {
        string message = $"The document could not be shown: {(e as TargetInvocationException)?.InnerException?.Message ?? e.Message}";
        HostStderr.Write($"the document could not be shown ({e.GetType().Name})", e.ToString());
        return load with
        {
            Root = null,
            Page = ErrorPage(message),
            Objects = new Dictionary<int, object>(),
            Diagnostics = [.. load.Diagnostics, new HostDiagnostic { Message = message, IsError = true, Code = "document-load", Exception = ExceptionOf(e) }],
            Late = null,
        };
    }

    /// <summary>A page that shows a load problem instead of the document.</summary>
    public static ContentPage ErrorPage(string message) => new()
    {
        BackgroundColor = Colors.White,
        Content = new Border
        {
            Margin = 24,
            Padding = 16,
            Stroke = Color.FromArgb("#C42B1C"),
            StrokeThickness = 1,
            Content = new Label { Text = message, TextColor = Color.FromArgb("#C42B1C") },
        },
    };

    private static HostDiagnostic Problem(XamlDocument document, XamlElement element, string message, string code)
    {
        (int line, int column) = document.Position(element.NameSpan.Start);
        return new HostDiagnostic { Message = message, Line = line, Column = column, IsError = true, Code = code };
    }

    internal static HostDiagnostic ToDiagnostic(Exception e, string? path)
    {
        (int? line, int? column) = e switch
        {
            XamlParseException { XmlInfo: { } info } => (info.LineNumber, (int?)info.LinePosition),
            System.Xml.XmlException xml => (xml.LineNumber, xml.LinePosition),
            _ => ((int?)null, (int?)null),
        };
        // What code threw (a control's constructor, a converter) behind MAUI's wrappers, with its stack.
        DiagnosticException? exception = ExceptionOf(e);
        string message = exception is not null && e is TargetInvocationException ? exception.Message : e.Message;
        return new HostDiagnostic
        {
            Exception = exception,
            Message = message,
            Line = line is > 0 ? line : null,
            Column = column is > 0 ? column : null,
            // Malformed XML stops the whole load; MAUI's own problems leave the rest of the document loaded.
            IsError = e is System.Xml.XmlException,
            Code = e is System.Xml.XmlException ? "xaml-syntax" : "xaml-load",
        };
    }

    // Assemblies that are not the user's code: the runtime, MAUI, MAUI NT and the designer.
    private static readonly string[] FrameworkPrefixes = ["System", "Microsoft.", "mscorlib", "netstandard", "MauiNt", "MauiNT.Designer"];

    /// <summary>
    /// The exception code threw behind a load failure, innermost frame first (at most 40), or null when the failure is
    /// the XAML's own (a syntax error, an unknown type): reflection and XAML wrappers are unwrapped to what was thrown.
    /// </summary>
    internal static DiagnosticException? ExceptionOf(Exception e)
    {
        Exception thrown = e;
        while (thrown.InnerException is { } inner && thrown is TargetInvocationException or XamlParseException or TypeInitializationException)
        {
            thrown = inner;
        }

        if (thrown is XamlParseException or System.Xml.XmlException)
        {
            return null;
        }

        var frames = new List<DiagnosticFrame>();
        foreach (System.Diagnostics.StackFrame frame in new System.Diagnostics.StackTrace(thrown, fNeedFileInfo: true).GetFrames())
        {
            if (frames.Count == 40)
            {
                break;
            }

            if (frame.GetMethod() is not { } method)
            {
                continue;
            }

            string? assembly = method.DeclaringType?.Assembly.GetName().Name ?? method.Module.Assembly.GetName().Name;
            string? file = frame.GetFileName();
            int line = frame.GetFileLineNumber();
            int column = frame.GetFileColumnNumber();
            frames.Add(new DiagnosticFrame
            {
                Method = $"{method.DeclaringType?.FullName ?? "?"}.{method.Name}",
                User = assembly is not null && !FrameworkPrefixes.Any(p => assembly.StartsWith(p, StringComparison.Ordinal)),
                Path = string.IsNullOrEmpty(file) ? null : file,
                Line = line > 0 ? line : null,
                Column = column > 0 ? column : null,
            });
        }

        return new DiagnosticException { Type = thrown.GetType().FullName ?? thrown.GetType().Name, Message = thrown.Message, Frames = [.. frames] };
    }
}
