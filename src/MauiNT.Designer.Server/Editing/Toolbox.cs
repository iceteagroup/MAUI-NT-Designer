// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using MauiNT.Designer.Core.Hosting;
using MauiNT.Designer.Protocol.Messages;

namespace MauiNT.Designer.Server.Editing;

/// <summary>
/// The toolbox. Nothing in it is listed here: it is what the opened project uses, as the surface host reads it from the
/// assemblies it loads (the server does not load MAUI): the controls of MAUI's XAML namespace (MAUI's and MAUI NT's,
/// from the MAUI NT the project restores), the elements of page roots (a Shell's items, a page's bar items; M6), the
/// project's own controls (Phase 9c) and those of its references (its packages and the projects it references). As in
/// Visual Studio, a type's [ToolboxItem] says whether it is an item, and its [ToolboxItemFilter]s which documents offer
/// it (the host matches them against the root's). Their categories and descriptions come from the types; the size a
/// drop without one gives them, from what they are (<see cref="HostToolboxKinds"/>). What a new control looks like
/// comes from its default initializers (MauiNT.Designer.Design).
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

        /// <summary>Gets a value indicating whether the item is an element of a page root (M6), which goes where an element takes it.</summary>
        public bool IsPageRoot { get; init; }
    }

    /// <summary>Where a toolbox control comes from: its full type name, its assembly and version, and the source (MAUI NT, a reference or the project).</summary>
    public sealed record Provenance(string FullName, string Assembly, string? Version, string Source);

    /// <summary>
    /// The controls of a document's toolbox before the project's own and its Choose Items changes: those of MAUI's XAML
    /// namespace, of the project's references and the elements of its root, as the surface host listed them.
    /// </summary>
    public sealed class Catalog
    {
        /// <summary>A catalog with nothing in it (before the surface host has been asked).</summary>
        public static readonly Catalog Empty = new([]);

        /// <summary>Initializes a new instance of the <see cref="Catalog"/> class.</summary>
        /// <param name="items">The items, in toolbox order.</param>
        public Catalog(IEnumerable<Item> items)
        {
            Items = [.. items];
        }

        /// <summary>Gets the items: the controls first, then the page-root elements.</summary>
        public IReadOnlyList<Item> Items { get; }

        /// <summary>Gets the controls (not the page-root elements): what Choose Items offers.</summary>
        public IEnumerable<Item> Controls => Items.Where(i => !i.IsPageRoot);

        /// <summary>Whether an id is one of the catalog's items.</summary>
        public bool Contains(string id) => Items.Any(i => i.Id == id);

        /// <summary>An item by id, or null.</summary>
        public Item? Find(string id) => Items.FirstOrDefault(i => i.Id == id);
    }

    /// <summary>The source of the controls of MAUI's XAML namespace.</summary>
    public const string BuiltInSource = "MAUI NT";

    /// <summary>The MAUI XAML namespace the controls of MAUI's XAML namespace are written in.</summary>
    public const string MauiNamespace = "http://schemas.microsoft.com/dotnet/2021/maui";

    /// <summary>The prefix of the ids of the controls of MAUI's XAML namespace: <c>maui:Type</c>.</summary>
    public const string MauiPrefix = "maui:";

    /// <summary>The prefix of the ids of the project's and its references' controls: <c>project:Assembly:Namespace.Type</c>.</summary>
    public const string ProjectPrefix = "project:";

    /// <summary>The category of the project's own controls.</summary>
    public const string ProjectCategory = "Project";

    /// <summary>
    /// The catalog of the toolbox items of MAUI's XAML namespace and of the project's references that the document's
    /// designer supports, as the surface host lists them: controls, and elements of page roots (a Shell's items, a
    /// page's bar items; M6), which go where an element takes them.
    /// </summary>
    /// <param name="maui">The toolbox items of MAUI's XAML namespace.</param>
    /// <param name="referenced">The toolbox items of the project's references.</param>
    public static Catalog CatalogOf(IEnumerable<HostToolboxType> maui, IEnumerable<HostToolboxType> referenced)
    {
        IEnumerable<Item> builtIn = maui.Select(t => Boxed(t.FullName, Sized(
            new Item(MauiPrefix + NameOf(t.FullName), NameOf(t.FullName), t.Category ?? t.Assembly, NameOf(t.FullName), 0, 0)
            {
                Description = t.Description,
                IconUri = t.Icon,
                Origin = new Provenance(t.FullName, t.Assembly, t.Version, BuiltInSource),
            },
            t.Kind)));
        IEnumerable<Item> references = referenced.Select(t => Sized(
            new Item(IdOf(t), NameOf(t.FullName), t.Category ?? t.Assembly, NameOf(t.FullName), 0, 0, "custom", ClrNamespace(t))
            {
                Description = t.Description,
                IconUri = t.Icon,
                Origin = new Provenance(t.FullName, t.Assembly, t.Version, $"Reference ({t.FileName ?? t.Assembly + ".dll"})"),
            },
            t.Kind));
        Item[] items = [.. builtIn.Concat(references).DistinctBy(i => i.Id)];
        return new Catalog(items.Where(i => !i.IsPageRoot).Concat(items.Where(i => i.IsPageRoot)));
    }

    // MAUI NT's modern controls that have no natural size of their own until they are given items (a timeline, a chip
    // group, an org chart are empty, so 0 wide or 0 high): a drop without a size gives them a box, as the toolbox's earlier
    // list did, so they can be seen and selected.
    private static readonly Dictionary<string, (double Width, double Height)> DropSizes = new(StringComparer.Ordinal)
    {
        ["MauiNt.Modern.ActivityTimeline"] = (280, 200),
        ["MauiNt.Modern.ApprovalTrail"] = (480, 120),
        ["MauiNt.Modern.AvatarGroup"] = (160, 40),
        ["MauiNt.Modern.ChipGroup"] = (240, 40),
        ["MauiNt.Modern.OrgChart"] = (320, 200),
        ["MauiNt.Modern.SegmentedButton"] = (240, 36),
    };

    private static Item Boxed(string fullName, Item item) =>
        DropSizes.TryGetValue(fullName, out (double Width, double Height) box) ? item with { Width = box.Width, Height = box.Height, Sizing = null } : item;

    // The size a drop without one gives a control, from what it is: a container, a view of items and a shape have no
    // size of their own; a control keeps its natural size (as a project control does, as in Visual Studio).
    private static Item Sized(Item item, string? kind) => kind switch
    {
        HostToolboxKinds.PageRoot => item with { IsPageRoot = true, Sizing = null },
        HostToolboxKinds.Container => item with { Width = 200, Height = 200 },
        HostToolboxKinds.Items => item with { Width = 240, Height = 200 },
        HostToolboxKinds.Shape => item with { Width = 100, Height = 100 },
        _ => item with { Width = 120, Height = 40, Sizing = "auto" },
    };

    private static string NameOf(string fullName) => fullName[(fullName.LastIndexOf('.') + 1)..];

    private static string IdOf(HostToolboxType type) => $"{ProjectPrefix}{type.Assembly}:{type.FullName}";

    private static string ClrNamespace(HostToolboxType type) =>
        $"clr-namespace:{(type.FullName.LastIndexOf('.') is int dot and > 0 ? type.FullName[..dot] : string.Empty)};assembly={type.Assembly}";

    /// <summary>A catalog item, or one of the project's own controls by its id.</summary>
    public static Item? Find(Catalog catalog, string id)
    {
        if (catalog.Find(id) is { } item)
        {
            return item;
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
        return new Item(id, name, ProjectCategory, name, 120, 40, "custom", $"clr-namespace:{parts[1][..dot]};assembly={parts[0]}") { Sizing = "auto" };
    }

    /// <summary>The XAML namespace and name of an item's control (Phase 16e: what editors offer for new items).</summary>
    public static HostTypeRef TypeRef(Item item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.Id.StartsWith(ProjectPrefix, StringComparison.Ordinal) && Find(Catalog.Empty, item.Id) is { TypeNamespace: { } ns } parsed)
        {
            return new HostTypeRef(ns, parsed.TypeName);
        }

        return new HostTypeRef(item.TypeNamespace ?? MauiNamespace, item.TypeName);
    }

    /// <summary>The project's controls as toolbox items (from the surface host).</summary>
    public static IEnumerable<Item> ProjectItems(IEnumerable<HostToolboxType> types) =>
        types.Select(t => new Item(IdOf(t), NameOf(t.FullName), ProjectCategory, t.FullName, 120, 40, "custom")
        {
            // A project control keeps its own size (its constructor's or its content's), as in Visual Studio.
            Sizing = "auto",
            Description = t.Description,
            IconUri = t.Icon,
            Origin = new Provenance(t.FullName, t.Assembly, t.Version, $"Project ({t.FileName ?? t.Assembly + ".dll"})"),
        });

    /// <summary>
    /// The toolbox of a document: its catalog's controls the project did not remove with Choose Items, the elements of
    /// its root (M6), then the project's own controls.
    /// </summary>
    public static ToolboxListResult List(Catalog catalog, IEnumerable<Item> project, ToolboxSelection selection) =>
        List(Listed(catalog, project, selection), null);

    /// <summary>The items of <see cref="List(Catalog, IEnumerable{Item}, ToolboxSelection)"/>, in its order.</summary>
    public static Item[] Listed(Catalog catalog, IEnumerable<Item> project, ToolboxSelection selection)
    {
        Item[] own = [.. project];
        return [.. Controls(catalog, own, selection).Concat(catalog.Items.Where(i => i.IsPageRoot)).Concat(own)];
    }

    /// <summary>
    /// The toolbox of <paramref name="items"/>, those the context does not take (<paramref name="supported"/>, one per
    /// item: their <c>[ToolboxItemFilter]</c>s, as in Visual Studio) disabled: listed, but not added or dragged.
    /// </summary>
    public static ToolboxListResult List(IReadOnlyList<Item> items, IReadOnlyList<bool>? supported) =>
        new() { Items = [.. items.Select((item, i) => supported is not null && i < supported.Count && !supported[i] ? Describe(item) with { Disabled = true } : Describe(item))] };

    /// <summary>The controls of <see cref="List"/>, without the elements of the root (XAML completion and editors use their types; Phase 16e, 16f).</summary>
    public static IEnumerable<Item> Entries(Catalog catalog, IEnumerable<Item> project, ToolboxSelection selection)
    {
        Item[] own = [.. project];
        return Controls(catalog, own, selection).Concat(own);
    }

    private static IEnumerable<Item> Controls(Catalog catalog, Item[] own, ToolboxSelection selection) =>
        catalog.Controls.Where(i => !selection.Removed.Contains(i.Id) && !own.Any(o => o.Id == i.Id));

    /// <summary>
    /// What Choose Items offers (Phase 16o): the catalog's controls, each with whether the project keeps it in its
    /// toolbox (all are, until it removes them).
    /// </summary>
    public static ToolboxChooseResult Choices(Catalog catalog, ToolboxSelection selection)
    {
        Protocol.Messages.ToolboxChoice[] offered = [.. catalog.Controls.Select(i => new Protocol.Messages.ToolboxChoice
        {
            Id = i.Id,
            DisplayName = i.DisplayName,
            TypeName = i.Origin?.FullName ?? i.TypeName,
            AssemblyName = i.Origin?.Assembly ?? string.Empty,
            AssemblyVersion = i.Origin?.Version,
            Chosen = !selection.Removed.Contains(i.Id),
        })];

        // A stored removal of a control that is no longer offered (its assembly is not referenced any more, or not built
        // yet) is still listed, as not chosen, so the dialog can put it back; it is never pruned without the user.
        IEnumerable<Protocol.Messages.ToolboxChoice> stale = selection.Removed.Distinct(StringComparer.Ordinal)
            .Where(id => !offered.Any(c => c.Id == id))
            .Select(id =>
            {
                (string assembly, string typeName) = id.StartsWith(ProjectPrefix, StringComparison.Ordinal) && id[ProjectPrefix.Length..].Split(':', 2) is [string a, string t]
                    ? (a, t)
                    : (string.Empty, id.StartsWith(MauiPrefix, StringComparison.Ordinal) ? id[MauiPrefix.Length..] : id);
                return new Protocol.Messages.ToolboxChoice
                {
                    Id = id,
                    DisplayName = NameOf(typeName),
                    TypeName = typeName,
                    AssemblyName = assembly,
                    Chosen = false,
                };
            });
        return new ToolboxChooseResult
        {
            Controls = [.. offered.Concat(stale).OrderBy(c => c.AssemblyName, StringComparer.Ordinal).ThenBy(c => c.DisplayName, StringComparer.Ordinal)],
        };
    }

    private static ToolboxItem Describe(Item i) => new()
    {
        Id = i.Id,
        DisplayName = i.DisplayName,
        Category = i.Category,
        IconId = i.IconId ?? i.TypeName.ToLowerInvariant(),
        IconUri = i.IconUri,
        Description = i.Description,
        TypeName = i.Origin?.FullName,
        AssemblyName = i.Origin?.Assembly,
        AssemblyVersion = i.Origin?.Version,
        Source = i.Origin?.Source,
    };
}
