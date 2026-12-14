// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Reflection;
using MauiNT.Designer.Core.Hosting;
using MauiNT.Designer.Protocol.Messages;

namespace MauiNT.Designer.Server.Editing;

/// <summary>
/// The toolbox: the MAUI controls by category, then the project's own controls (Phase 9c), with the size a drop
/// without a size gets and an icon id the client draws. What a new control looks like comes from its default
/// initializers (MauiNT.Designer.Design).
/// </summary>
internal static class Toolbox
{
    /// <summary>A toolbox item: the element it creates (XAML namespace and name), its size when dropped without one, and its icon.</summary>
    public sealed record Item(string Id, string DisplayName, string Category, string TypeName, double Width, double Height, string? IconId = null, string? TypeNamespace = null)
    {
        /// <summary>Gets a one-line description, shown in the item's tooltip.</summary>
        public string? Description { get; init; }

        /// <summary>Gets where the control comes from (the tooltip's provenance): its type and assembly.</summary>
        public Provenance? Origin { get; init; }

        /// <summary>Gets the control's own icon as a data URI, if it has one.</summary>
        public string? IconUri { get; init; }

        /// <summary>Gets a value indicating whether the item is an inline (a Hyperlink; Phase 16r): it is dropped into text, a TextBlock.</summary>
        public bool IsInline { get; init; }

        /// <summary>Gets how a drop without a size sizes it: null (<see cref="Width"/> and <see cref="Height"/>), "auto" or "cell" (Phase 16o).</summary>
        public string? Sizing { get; init; }
    }

    /// <summary>Where a toolbox control comes from: its full type name, its assembly and version, and the source (MAUI NT or the project).</summary>
    public sealed record Provenance(string FullName, string Assembly, string? Version, string Source);

    /// <summary>The source of the built-in controls.</summary>
    public const string BuiltInSource = "MAUI NT";

    // One line per built-in control, for the tooltip.
    private static readonly Dictionary<string, string> Descriptions = new(StringComparer.Ordinal)
    {
        ["Button"] = "A button that raises Clicked when tapped.",
        ["ImageButton"] = "A button that shows an image.",
        ["RadioButton"] = "One choice out of a group of options.",
        ["CheckBox"] = "A box the user checks or clears.",
        ["Switch"] = "An on/off switch.",
        ["Label"] = "Read-only text, with spans and formatting.",
        ["Entry"] = "A single line of editable text.",
        ["Editor"] = "Several lines of editable text.",
        ["SearchBar"] = "Text entry for a search, with a search button.",
        ["Picker"] = "A drop-down list to pick one item from.",
        ["DatePicker"] = "Picks a date.",
        ["TimePicker"] = "Picks a time of day.",
        ["Slider"] = "Picks a value by moving a thumb along a track.",
        ["Stepper"] = "Increments or decrements a value.",
        ["ProgressBar"] = "Shows how far an operation has got.",
        ["ActivityIndicator"] = "Shows that something is happening.",
        ["Image"] = "Shows an image.",
        ["WebView"] = "Shows a web page.",
        ["BoxView"] = "A rectangle of a colour.",
        ["CollectionView"] = "A list or grid of items, with templates and selection.",
        ["CarouselView"] = "Items shown one at a time, swiped through.",
        ["ListView"] = "A list of items in cells.",
        ["TableView"] = "Rows of cells in sections.",
        ["IndicatorView"] = "The dots of a CarouselView's position.",
        ["SwipeView"] = "Content with actions revealed by a swipe.",
        ["RefreshView"] = "Pull-to-refresh around scrolling content.",
        ["Grid"] = "Arranges children in rows and columns.",
        ["VerticalStackLayout"] = "Stacks children vertically.",
        ["HorizontalStackLayout"] = "Stacks children horizontally.",
        ["StackLayout"] = "Stacks children vertically or horizontally.",
        ["FlexLayout"] = "Lays children out in lines that wrap, like CSS flexbox.",
        ["AbsoluteLayout"] = "Places children at explicit or proportional bounds.",
        ["ScrollView"] = "Scrolls content that is larger than the view.",
        ["Border"] = "Draws a border and a background around one child.",
        ["Frame"] = "A framed container with a shadow (prefer Border).",
        ["ContentView"] = "Hosts one piece of content.",
        ["Rectangle"] = "A rectangle shape.",
        ["RoundRectangle"] = "A rectangle with rounded corners.",
        ["Ellipse"] = "An ellipse shape.",
        ["Line"] = "A straight line between two points.",
        ["Polygon"] = "A closed shape of connected straight lines.",
        ["Polyline"] = "A series of connected straight lines.",
        ["Path"] = "A shape drawn from geometry data.",
        ["GraphicsView"] = "Draws with Microsoft.Maui.Graphics.",
    };

    // MAUI NT's modern controls (M5; MauiNt.Modern, in MAUI's default XAML namespace), one line each.
    private static readonly Dictionary<string, string> ModernDescriptions = new(StringComparer.Ordinal)
    {
        ["ChipLabel"] = "A compact label with a tone, a dot and a close button.",
        ["ChipGroup"] = "A row of chips to pick one or several from.",
        ["Avatar"] = "A person's picture or initials, with presence.",
        ["AvatarGroup"] = "Overlapping avatars with a count of the rest.",
        ["SegmentedButton"] = "A row of segments, one selected.",
        ["MeterBar"] = "A bar that shows a value out of a maximum.",
        ["RadialGauge"] = "A ring that shows a value out of a range.",
        ["Sparkline"] = "A small line or column chart without axes.",
        ["KpiPanel"] = "A key figure with its trend and a sparkline.",
        ["ChartView"] = "Line, area, column, bar, pie and donut charts.",
        ["HeatmapCalendar"] = "Values per day as a calendar of coloured cells.",
        ["EmptyState"] = "What to show where there is nothing yet.",
        ["ProgressStepper"] = "The steps of a process and the current one.",
        ["ActivityTimeline"] = "Events in time order.",
        ["InfoBar"] = "A message with a severity, closable.",
        ["RatingControl"] = "A rating in stars.",
        ["NumericUpDown"] = "A number with up and down buttons.",
        ["ColorPicker"] = "Picks a colour.",
        ["AutoSuggestBox"] = "Text entry with suggestions.",
    };

    /// <summary>The toolbox category of MAUI NT's modern controls.</summary>
    public const string ModernCategory = "Modern";

    /// <summary>The CLR namespace of the built-in controls.</summary>
    private const string ControlsNamespace = "Microsoft.Maui.Controls.";

    /// <summary>The MAUI XAML namespace the built-in controls are written in.</summary>
    public const string MauiNamespace = "http://schemas.microsoft.com/dotnet/2021/maui";

    /// <summary>
    /// The type and assembly a built-in control comes from, or null when it is not one. The server does not load MAUI
    /// (only the surface host does), so this is the name it is known by, without a version.
    /// </summary>
    public static Provenance? BuiltInOrigin(string typeName) =>
        ModernDescriptions.ContainsKey(typeName) ? new Provenance("MauiNt.Modern." + typeName, "MauiNt.Modern", null, BuiltInSource)
        : MauiOrigins.TryGetValue(typeName, out Provenance? listed) ? listed
        : Descriptions.ContainsKey(typeName)
            ? new Provenance(ControlsNamespace + (typeName is "Rectangle" or "RoundRectangle" or "Ellipse" or "Line" or "Polygon" or "Polyline" or "Path" ? "Shapes." : string.Empty) + typeName, "Microsoft.Maui.Controls", null, BuiltInSource)
            : null;

    /// <summary>The prefix of the ids of the project's own controls: <c>project:Assembly:Namespace.Type</c>.</summary>
    public const string ProjectPrefix = "project:";

    public static readonly IReadOnlyList<Item> Items =
    [
        new("maui:Button", "Button", "Common", "Button", 96, 40),
        new("maui:ImageButton", "ImageButton", "Common", "ImageButton", 48, 48),
        new("maui:RadioButton", "RadioButton", "Common", "RadioButton", 120, 40),
        new("maui:CheckBox", "CheckBox", "Common", "CheckBox", 40, 40),
        new("maui:Switch", "Switch", "Common", "Switch", 60, 40),
        new("maui:Label", "Label", "Common", "Label", 120, 24),
        new("maui:Entry", "Entry", "Common", "Entry", 200, 40),
        new("maui:Editor", "Editor", "Common", "Editor", 200, 100),
        new("maui:SearchBar", "SearchBar", "Common", "SearchBar", 240, 44),
        new("maui:Picker", "Picker", "Common", "Picker", 200, 40),
        new("maui:DatePicker", "DatePicker", "Common", "DatePicker", 160, 40),
        new("maui:TimePicker", "TimePicker", "Common", "TimePicker", 120, 40),
        new("maui:Slider", "Slider", "Common", "Slider", 200, 40),
        new("maui:Stepper", "Stepper", "Common", "Stepper", 120, 40),
        new("maui:ProgressBar", "ProgressBar", "Common", "ProgressBar", 200, 8),
        new("maui:ActivityIndicator", "ActivityIndicator", "Common", "ActivityIndicator", 40, 40),
        new("maui:Image", "Image", "Common", "Image", 100, 100),
        new("maui:WebView", "WebView", "Common", "WebView", 300, 200),
        new("maui:BoxView", "BoxView", "Common", "BoxView", 80, 80),
        new("maui:CollectionView", "CollectionView", "Items", "CollectionView", 240, 200),
        new("maui:CarouselView", "CarouselView", "Items", "CarouselView", 240, 200),
        new("maui:ListView", "ListView", "Items", "ListView", 240, 200),
        new("maui:TableView", "TableView", "Items", "TableView", 240, 200),
        new("maui:IndicatorView", "IndicatorView", "Items", "IndicatorView", 120, 20),
        new("maui:SwipeView", "SwipeView", "Items", "SwipeView", 240, 60),
        new("maui:RefreshView", "RefreshView", "Items", "RefreshView", 240, 200),
        new("maui:Grid", "Grid", "Layouts", "Grid", 200, 200),
        new("maui:VerticalStackLayout", "VerticalStackLayout", "Layouts", "VerticalStackLayout", 200, 200),
        new("maui:HorizontalStackLayout", "HorizontalStackLayout", "Layouts", "HorizontalStackLayout", 200, 60),
        new("maui:StackLayout", "StackLayout", "Layouts", "StackLayout", 200, 200),
        new("maui:FlexLayout", "FlexLayout", "Layouts", "FlexLayout", 200, 200),
        new("maui:AbsoluteLayout", "AbsoluteLayout", "Layouts", "AbsoluteLayout", 200, 200),
        new("maui:ScrollView", "ScrollView", "Layouts", "ScrollView", 200, 200),
        new("maui:Border", "Border", "Layouts", "Border", 120, 120),
        new("maui:Frame", "Frame", "Layouts", "Frame", 120, 120),
        new("maui:ContentView", "ContentView", "Layouts", "ContentView", 120, 120),
        new("maui:Rectangle", "Rectangle", "Shapes", "Rectangle", 100, 60),
        new("maui:RoundRectangle", "RoundRectangle", "Shapes", "RoundRectangle", 100, 60),
        new("maui:Ellipse", "Ellipse", "Shapes", "Ellipse", 60, 60),
        new("maui:Line", "Line", "Shapes", "Line", 100, 2),
        new("maui:Polygon", "Polygon", "Shapes", "Polygon", 100, 50),
        new("maui:Polyline", "Polyline", "Shapes", "Polyline", 100, 50),
        new("maui:Path", "Path", "Shapes", "Path", 50, 50),
        new("maui:GraphicsView", "GraphicsView", "Graphics", "GraphicsView", 200, 200),
        new("maui:ChipLabel", "ChipLabel", ModernCategory, "ChipLabel", 80, 28) { Sizing = "auto" },
        new("maui:ChipGroup", "ChipGroup", ModernCategory, "ChipGroup", 240, 40),
        new("maui:Avatar", "Avatar", ModernCategory, "Avatar", 40, 40) { Sizing = "auto" },
        new("maui:AvatarGroup", "AvatarGroup", ModernCategory, "AvatarGroup", 160, 40),
        new("maui:SegmentedButton", "SegmentedButton", ModernCategory, "SegmentedButton", 240, 36),
        new("maui:MeterBar", "MeterBar", ModernCategory, "MeterBar", 200, 24),
        new("maui:RadialGauge", "RadialGauge", ModernCategory, "RadialGauge", 120, 120),
        new("maui:Sparkline", "Sparkline", ModernCategory, "Sparkline", 160, 40),
        new("maui:KpiPanel", "KpiPanel", ModernCategory, "KpiPanel", 220, 120),
        new("maui:ChartView", "ChartView", ModernCategory, "ChartView", 320, 200),
        new("maui:HeatmapCalendar", "HeatmapCalendar", ModernCategory, "HeatmapCalendar", 320, 140),
        new("maui:EmptyState", "EmptyState", ModernCategory, "EmptyState", 280, 200),
        new("maui:ProgressStepper", "ProgressStepper", ModernCategory, "ProgressStepper", 320, 60),
        new("maui:ActivityTimeline", "ActivityTimeline", ModernCategory, "ActivityTimeline", 280, 200),
        new("maui:InfoBar", "InfoBar", ModernCategory, "InfoBar", 320, 60),
        new("maui:RatingControl", "RatingControl", ModernCategory, "RatingControl", 140, 28),
        new("maui:NumericUpDown", "NumericUpDown", ModernCategory, "NumericUpDown", 140, 36),
        new("maui:ColorPicker", "ColorPicker", ModernCategory, "ColorPicker", 260, 260),
        new("maui:AutoSuggestBox", "AutoSuggestBox", ModernCategory, "AutoSuggestBox", 220, 40),
    ];

    /// <summary>The category of Shell's elements in the toolbox of a Shell document (M6).</summary>
    public const string ShellCategory = "Shell";

    /// <summary>The category of pages and their bar items in the toolbox of a page document (M6).</summary>
    public const string PagesCategory = "Pages";

    /// <summary>
    /// The elements of page roots (M6), offered only where they go: Shell's items, sections, contents and menu items
    /// in a Shell; pages in a Shell or a TabbedPage; toolbar and menu bar items on every page. They are dropped on an
    /// element that takes them (a FlyoutItem on the Shell, a Tab on a FlyoutItem or TabBar, a ShellContent on a Tab), or
    /// go to the nearest one around the drop point.
    /// </summary>
    public static readonly IReadOnlyList<Item> PageRootItems =
    [
        new("maui:FlyoutItem", "FlyoutItem", ShellCategory, "FlyoutItem", 0, 0) { Description = "An item of the Shell's flyout: its tabs or page." },
        new("maui:TabBar", "TabBar", ShellCategory, "TabBar", 0, 0) { Description = "Bottom tabs without a flyout row." },
        new("maui:Tab", "Tab", ShellCategory, "Tab", 0, 0) { Description = "A bottom tab: its pages are top tabs." },
        new("maui:ShellContent", "ShellContent", ShellCategory, "ShellContent", 0, 0) { Description = "A page of the Shell, with its route." },
        new("maui:MenuItem", "MenuItem", ShellCategory, "MenuItem", 0, 0) { Description = "A command in the Shell's flyout." },
        new("maui:ContentPage", "ContentPage", PagesCategory, "ContentPage", 0, 0) { Description = "A page: a tab of a TabbedPage, or the page of a ShellContent." },
        new("maui:ToolbarItem", "ToolbarItem", PagesCategory, "ToolbarItem", 0, 0) { Description = "A command in the page's navigation bar." },
        new("maui:MenuBarItem", "MenuBarItem", PagesCategory, "MenuBarItem", 0, 0) { Description = "A menu of the window's menu bar." },
        new("maui:MenuFlyoutItem", "MenuFlyoutItem", PagesCategory, "MenuFlyoutItem", 0, 0) { Description = "A command of a menu bar menu." },
    ];

    /// <summary>Whether an item is one of <see cref="PageRootItems"/>.</summary>
    /// <param name="item">The item.</param>
    /// <returns>True for a page-root element.</returns>
    public static bool IsPageRootItem(Item item) => PageRootItems.Any(i => i.Id == item.Id);

    /// <summary>The page-root elements offered for a document whose root is <paramref name="root"/> (M6).</summary>
    /// <param name="root">The root element's local name.</param>
    /// <returns>The items.</returns>
    public static IEnumerable<Item> PageRootItemsFor(string? root) => root switch
    {
        "Shell" => PageRootItems,
        "TabbedPage" => PageRootItems.Where(i => i.Category == PagesCategory),
        "ContentPage" or "NavigationPage" or "FlyoutPage" => PageRootItems.Where(i => i.Category == PagesCategory && i.TypeName != "ContentPage"),
        _ => [],
    };

    /// <summary>The category of the controls added with Choose Items (Phase 16o).</summary>
    public const string ChosenCategory = "Chosen items";

    /// <summary>Gets a value indicating whether an id is one of the built-in items.</summary>
    public static bool IsBuiltIn(string id) => Items.Any(i => i.Id == id);

    /// <summary>
    /// The MAUI controls Choose Items offers, by name: the surface host lists them (it loads MAUI), and the server keeps
    /// the list it first gets. Empty until then.
    /// </summary>
    public static IReadOnlyList<string> MauiChoices { get; set; } = [];

    /// <summary>Where the controls of <see cref="MauiChoices"/> come from (MAUI's or MAUI NT's assemblies), by name, as the surface host lists them.</summary>
    public static IReadOnlyDictionary<string, Provenance> MauiOrigins { get; set; } = new Dictionary<string, Provenance>();

    /// <summary>A built-in item, a MAUI NT control added with Choose Items, or a project control by its id.</summary>
    public static Item? Find(string id)
    {
        if (Items.FirstOrDefault(i => i.Id == id) is { } builtIn)
        {
            return builtIn;
        }

        if (PageRootItems.FirstOrDefault(i => i.Id == id) is { } pageRoot)
        {
            return pageRoot;
        }

        if (id.StartsWith("maui:", StringComparison.Ordinal))
        {
            string mauiName = id[5..];
            return MauiChoices.Contains(mauiName) ? new Item(id, mauiName, ChosenCategory, mauiName, 120, 40) : null;
        }

        // project:Assembly:Namespace.Type
        if (!id.StartsWith(ProjectPrefix, StringComparison.Ordinal))
        {
            return null;
        }

        string[] parts = id[ProjectPrefix.Length..].Split(':', 2);
        int dot = parts.Length == 2 ? parts[1].LastIndexOf('.') : -1;
        if (dot <= 0)
        {
            return null;
        }

        string name = parts[1][(dot + 1)..];
        return new Item(id, name, "Project", name, 120, 40, "custom", $"clr-namespace:{parts[1][..dot]};assembly={parts[0]}") { Sizing = "auto" };
    }

    /// <summary>The XAML namespace and name of an item's control (Phase 16e: what editors offer for new items).</summary>
    public static HostTypeRef TypeRef(Item item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.Id.StartsWith(ProjectPrefix, StringComparison.Ordinal) && Find(item.Id) is { TypeNamespace: { } ns } parsed)
        {
            return new HostTypeRef(ns, parsed.TypeName);
        }

        return new HostTypeRef(item.TypeNamespace ?? MauiNamespace, item.TypeName);
    }

    /// <summary>The project's controls as toolbox items (from the surface host).</summary>
    public static IEnumerable<Item> ProjectItems(IEnumerable<HostToolboxType> types) =>
        types.Select(t => new Item($"{ProjectPrefix}{t.Assembly}:{t.FullName}", t.FullName[(t.FullName.LastIndexOf('.') + 1)..], "Project", t.FullName, 120, 40, "custom")
        {
            // A project control keeps its own size (its constructor's or its content's), as in Visual Studio.
            Sizing = "auto",
            Description = t.Description,
            IconUri = t.Icon,
            Origin = new Provenance(t.FullName, t.Assembly, t.Version, $"Project ({t.FileName ?? t.Assembly + ".dll"})"),
        });

    public static ToolboxListResult List(IEnumerable<Item> project) => List(project, new ToolboxSelection(), []);

    /// <summary>
    /// The toolbox of a project: the built-in items it did not remove, its own controls, then the controls it added
    /// with Choose Items (described from <paramref name="referenced"/> when they come from a referenced assembly).
    /// </summary>
    public static ToolboxListResult List(IEnumerable<Item> project, ToolboxSelection selection, IEnumerable<HostToolboxType> referenced) =>
        new() { Items = [.. Entries(project, selection, referenced).Select(Describe)] };

    /// <summary>The items of <see cref="List(IEnumerable{Item}, ToolboxSelection, IEnumerable{HostToolboxType})"/>, before they are described (XAML completion uses their types; Phase 16f).</summary>
    public static IEnumerable<Item> Entries(IEnumerable<Item> project, ToolboxSelection selection, IEnumerable<HostToolboxType> referenced)
    {
        Item[] own = [.. project];
        var chosen = new List<Item>();
        foreach (string id in selection.Added)
        {
            if (own.Any(i => i.Id == id) || Find(id) is not { } item || IsBuiltIn(id))
            {
                continue;
            }

            if (item.TypeNamespace is not null)
            {
                // A control of a referenced assembly: listed only while the project still references it.
                HostToolboxType? type = referenced.FirstOrDefault(t => $"{ProjectPrefix}{t.Assembly}:{t.FullName}" == id);
                if (type is null)
                {
                    continue;
                }

                item = item with
                {
                    Category = ChosenCategory,
                    Description = type.Description,
                    // Its icon: its [ToolboxBitmap], or an embedded Type.Icon.* in it or in its design assembly (M8).
                    IconUri = type.Icon,
                    Origin = new Provenance(type.FullName, type.Assembly, type.Version, $"Reference ({type.FileName ?? type.Assembly + ".dll"})"),
                };
            }

            chosen.Add(item);
        }

        return Items.Where(i => !selection.Removed.Contains(i.Id)).Concat(own).Concat(chosen);
    }

    /// <summary>What Choose Items offers: MAUI NT's controls and those of the referenced assemblies, each with whether it is in the toolbox.</summary>
    public static ToolboxChooseResult Choices(ToolboxSelection selection, IEnumerable<HostToolboxType> referenced)
    {
        IEnumerable<Protocol.Messages.ToolboxChoice> maui = Items.Select(i => i.TypeName).Concat(MauiChoices).Distinct(StringComparer.Ordinal).Select(typeName =>
        {
            string id = "maui:" + typeName;
            Provenance? origin = BuiltInOrigin(typeName);
            return new Protocol.Messages.ToolboxChoice
            {
                Id = id,
                DisplayName = typeName,
                TypeName = origin?.FullName ?? "Microsoft.Maui.Controls." + typeName,
                AssemblyName = origin?.Assembly ?? "Microsoft.Maui.Controls",
                AssemblyVersion = null,
                Chosen = IsBuiltIn(id) ? !selection.Removed.Contains(id) : selection.Added.Contains(id),
            };
        });
        IEnumerable<Protocol.Messages.ToolboxChoice> references = referenced.Select(t =>
        {
            string id = $"{ProjectPrefix}{t.Assembly}:{t.FullName}";
            return new Protocol.Messages.ToolboxChoice
            {
                Id = id,
                DisplayName = t.FullName[(t.FullName.LastIndexOf('.') + 1)..],
                TypeName = t.FullName,
                AssemblyName = t.Assembly,
                AssemblyVersion = t.Version,
                Chosen = selection.Added.Contains(id),
            };
        });
        // A stored choice that is no longer offered (its assembly is not referenced any more, or not built yet) is
        // still listed, as chosen, so the dialog can take it out; it is never pruned without the user.
        Protocol.Messages.ToolboxChoice[] offered = [.. maui.Concat(references)];
        IEnumerable<Protocol.Messages.ToolboxChoice> stale = selection.Added.Distinct(StringComparer.Ordinal)
            .Where(id => !offered.Any(c => c.Id == id))
            .Select(id =>
            {
                (string assembly, string typeName) = id.StartsWith(ProjectPrefix, StringComparison.Ordinal) && id[ProjectPrefix.Length..].Split(':', 2) is [string a, string t]
                    ? (a, t)
                    : (string.Empty, id.StartsWith("maui:", StringComparison.Ordinal) ? id[5..] : id);
                return new Protocol.Messages.ToolboxChoice
                {
                    Id = id,
                    DisplayName = typeName[(typeName.LastIndexOf('.') + 1)..],
                    TypeName = typeName,
                    AssemblyName = assembly,
                    Chosen = true,
                };
            });
        return new ToolboxChooseResult
        {
            Controls = [.. offered.Concat(stale).OrderBy(c => c.AssemblyName, StringComparer.Ordinal).ThenBy(c => c.DisplayName, StringComparer.Ordinal)],
        };
    }

    private static ToolboxItem Describe(Item i)
    {
        Provenance? origin = i.Origin ?? BuiltInOrigin(i.TypeName);
        return new ToolboxItem
        {
            Id = i.Id,
            DisplayName = i.DisplayName,
            Category = i.Category,
            IconId = i.IconId ?? i.TypeName.ToLowerInvariant(),
            IconUri = i.IconUri,
            Description = i.Description ?? Descriptions.GetValueOrDefault(i.TypeName) ?? ModernDescriptions.GetValueOrDefault(i.TypeName),
            TypeName = origin?.FullName,
            AssemblyName = origin?.Assembly,
            AssemblyVersion = origin?.Version,
            Source = origin?.Source,
        };
    }
}
