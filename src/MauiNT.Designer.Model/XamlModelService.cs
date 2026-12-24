// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Reflection;
using MauiNT.Designer.Extensibility;
using MauiNT.Designer.Extensibility.Model;
using MauiNT.Designer.Serialization.Xaml;

namespace MauiNT.Designer.Model;

/// <summary>A finished editing scope: the document text before and after, as one undo step.</summary>
/// <param name="Description">The scope's description.</param>
/// <param name="Before">The text before the scope.</param>
/// <param name="After">The text after the scope.</param>
public sealed record ModelCommit(string Description, string Before, string After);

/// <summary>
/// The model of one XAML document: model items over the lossless <see cref="XamlDocument"/>. Every change is a
/// minimal text edit (<see cref="XamlEditor"/>); changes outside an editing scope get a scope of their own.
/// </summary>
public sealed class XamlModelService : ModelService
{
    internal const string Marker = "__designer_model";

    /// <summary>The MAUI XAML namespace.</summary>
    internal const string MauiNamespace = MauiTypes.MauiNamespace;

    /// <summary>The XAML language namespace MAUI uses (x:, 2009).</summary>
    internal const string XamlNamespace = "http://schemas.microsoft.com/winfx/2009/xaml";

    private readonly List<XamlModelItem> tracked = [];
    private readonly Stack<ScopeState> scopes = new();
    private readonly Func<XamlModelItem, ViewItem?> views;
    private readonly Action<ModelItem>? initializeDefaults;

    // The project's assembly, which a clr-namespace without an assembly names in the project's own XAML.
    private readonly Assembly? localAssembly;

    /// <summary>Initializes a new instance of the <see cref="XamlModelService"/> class.</summary>
    /// <param name="document">The document.</param>
    /// <param name="context">The editing context; the service publishes itself there.</param>
    /// <param name="views">The live views of items (by their element at load time), or null for none.</param>
    /// <param name="initializeDefaults">Runs default initializers for <see cref="CreateOptions.InitializeDefaults"/>.</param>
    /// <param name="localAssembly">The project's assembly, for <c>clr-namespace</c> names without an assembly, or null.</param>
    public XamlModelService(
        XamlDocument document,
        EditingContext context,
        Func<XamlModelItem, ViewItem?>? views = null,
        Action<ModelItem>? initializeDefaults = null,
        Assembly? localAssembly = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(context);
        this.localAssembly = localAssembly;
        Document = document;
        Context = context;
        this.views = views ?? (_ => null);
        this.initializeDefaults = initializeDefaults;
        context.Services.Publish<ModelService>(this);
        context.Services.Publish(this);

        // Items for the loaded elements, so each keeps the index its live view was loaded with; elements
        // inserted later have no view until the next load.
        foreach (XamlElement element in document.Elements)
        {
            tracked.Add(new XamlModelItem(this, element, element.Index));
        }
    }

    /// <summary>
    /// Gets or sets a value indicating whether inserting a new element into a parent whose content is text (a
    /// <c>&lt;Label&gt;OK&lt;/Label&gt;</c>) replaces the text: set by the designer only while it adds an element the user
    /// confirmed. Otherwise such an insert is refused.
    /// </summary>
    public bool ReplaceTextContent { get; set; }

    /// <summary>
    /// Gets or sets what finds the parent of an inherited element (visual inheritance): the load index of the nearest
    /// element around it that the document knows, or -1. Set by the designer, which has the live tree.
    /// </summary>
    public Func<int, int>? InheritedParents { get; set; }

    internal XamlModelItem? InheritedParentOf(XamlModelItem item) =>
        item.LoadIndex >= 0 && InheritedParents?.Invoke(item.LoadIndex) is int index and >= 0 ? tracked.FirstOrDefault(i => i.IsAttached && i.LoadIndex == index) : null;

    /// <summary>Raised when an outermost editing scope completes with changes.</summary>
    public event Action<ModelCommit>? Committed;

    /// <summary>Gets the current document.</summary>
    public XamlDocument Document { get; private set; }

    /// <summary>
    /// Remembers the indentation unit the designer's document uses (<see cref="XamlDocument.WithIndentUnit"/>), for
    /// elements inserted when the text no longer shows it.
    /// </summary>
    /// <param name="unit">The unit, or null for none.</param>
    public void RememberIndentUnit(string? unit) => Document = Document.WithIndentUnit(unit);

    /// <summary>Gets the editing context.</summary>
    public EditingContext Context { get; }

    /// <inheritdoc/>
    public override ModelItem Root => ItemFor(Document.Root);

    /// <summary>Gets a value indicating whether an editing scope is open.</summary>
    public bool InScope => scopes.Count > 0;

    /// <inheritdoc/>
    public override ModelItem? FromName(string name) =>
        Document.Elements.Where(e => !e.IsPropertyElement).Select(ItemFor).FirstOrDefault(i => i.Name == name);

    /// <inheritdoc/>
    public override ModelItem CreateItem(Type itemType, CreateOptions options)
    {
        ArgumentNullException.ThrowIfNull(itemType);
        return new XamlModelItem(this, itemType, (options & CreateOptions.InitializeDefaults) != 0);
    }

    /// <summary>
    /// Publishes the designer's selection as the <see cref="Selection"/> context item, when it differs from the current
    /// one. Indexes outside the document are skipped.
    /// </summary>
    /// <param name="indexes">The selected elements, the primary first.</param>
    /// <returns>Whether the item changed (subscribers were called).</returns>
    public bool SetSelection(IEnumerable<int> indexes)
    {
        ArgumentNullException.ThrowIfNull(indexes);
        XamlModelItem[] items = [.. indexes.Where(i => i >= 0 && i < Document.Elements.Count).Select(ItemAt)];
        if (Context.Items.GetValue<Selection>().SelectedObjects.SequenceEqual(items))
        {
            return false;
        }

        Context.Items.SetValue(new Selection(items));
        return true;
    }

    /// <summary>Publishes the active tool as the <see cref="Tool"/> context item, when it changed.</summary>
    /// <param name="toolboxItemId">The toolbox item being created, or null for the selection tool (the pointer).</param>
    /// <returns>Whether the item changed.</returns>
    public bool SetTool(string? toolboxItemId)
    {
        if (Context.Items.GetValue<Tool>().CreationToolboxItemId == toolboxItemId)
        {
            return false;
        }

        Context.Items.SetValue(new Tool { CreationToolboxItemId = toolboxItemId });
        return true;
    }

    /// <summary>
    /// Publishes the zoom, the visible area (design units) and the template scope as the <see cref="DesignView"/> context
    /// item, when one of them changed.
    /// </summary>
    /// <param name="zoom">The zoom.</param>
    /// <param name="visibleArea">The visible part of the surface, in design units.</param>
    /// <param name="templateScope">The element whose template is edited, or null.</param>
    /// <param name="templateProperty">The template property of the scope (null for Template).</param>
    /// <returns>Whether the item changed.</returns>
    public bool SetView(double zoom, Microsoft.Maui.Graphics.Rect visibleArea, int? templateScope, string? templateProperty)
    {
        XamlModelItem? scope = templateScope is int i && i >= 0 && i < Document.Elements.Count ? ItemAt(i) : null;
        DesignView current = Context.Items.GetValue<DesignView>();
        if (current.Zoom == zoom && current.VisibleArea == visibleArea && current.TemplateScope == scope && current.TemplateProperty == (scope is null ? null : templateProperty))
        {
            return false;
        }

        Context.Items.SetValue(new DesignView { Zoom = zoom, VisibleArea = visibleArea, TemplateScope = scope, TemplateProperty = scope is null ? null : templateProperty });
        return true;
    }

    /// <summary>Gets the item of an element of the current document (the same instance while it stays valid).</summary>
    /// <param name="element">The element.</param>
    /// <returns>The item.</returns>
    public XamlModelItem ItemFor(XamlElement element)
    {
        ArgumentNullException.ThrowIfNull(element);
        XamlModelItem? item = tracked.FirstOrDefault(i => i.Start == element.Span.Start);
        if (item is null)
        {
            item = new XamlModelItem(this, element, loadIndex: -1);
            tracked.Add(item);
        }

        return item;
    }

    /// <summary>Gets the item of the element with an index in the current document.</summary>
    /// <param name="index">The element index.</param>
    /// <returns>The item.</returns>
    public XamlModelItem ItemAt(int index) => ItemFor(Document.Elements[index]);

    /// <summary>Opens an editing scope.</summary>
    /// <param name="description">The undo description.</param>
    /// <returns>The scope.</returns>
    public ModelEditingScope BeginEdit(string description)
    {
        scopes.Push(new ScopeState(Document, tracked.Where(i => i.IsAttached).ToDictionary(i => i, i => i.Start)));
        return new Scope(this) { Description = description };
    }

    internal ViewItem? ViewOf(XamlModelItem item) => views(item);

    /// <summary>Resolves an element's type (<see cref="object"/> when it is not known).</summary>
    internal Type ResolveType(XamlElement element) =>
        MauiTypes.Resolve(element.NamespaceUri ?? DefaultNamespace, element.LocalName, localAssembly) ?? typeof(object);

    // The namespace of unprefixed names: the root's xmlns, else MAUI's global namespace (implicit xmlns).
    private string DefaultNamespace => XamlNamespaces.Resolve(Document.Root, string.Empty)!;

    /// <summary>Whether a type has a property or an event that XAML can set by a simple name.</summary>
    internal static bool HasMember(Type type, string name) =>
        type.GetMember(name, MemberTypes.Property | MemberTypes.Event, BindingFlags.Public | BindingFlags.Instance).Length > 0;

    /// <summary>Resolves a type by XAML namespace and name, or null.</summary>
    internal Type? ResolveTypeName(string ns, string name) => MauiTypes.Resolve(ns, name, localAssembly);

    /// <summary>Resolves the owner type of an attached property attribute (<c>prefix:Owner.Name</c>) where it is written.</summary>
    internal Type? ResolveOwner(XamlElement element, string prefix, string owner)
    {
        string? ns = XamlNamespaces.Resolve(element, prefix);
        return ns is null ? null : MauiTypes.Resolve(ns, owner, localAssembly);
    }

    /// <summary>
    /// Whether a child element is the property element of a property of its parent: named after the property's
    /// declaring type for an attached property, else after the parent's type or one of its base types
    /// (<c>&lt;ContentPage.Resources&gt;</c> inside <c>&lt;local:BasePage&gt;</c>).
    /// </summary>
    internal bool IsPropertyElementOf(XamlElement child, XamlElement parent, Type? parentType, PropertyIdentifier id)
    {
        if (!child.IsPropertyElement)
        {
            return false;
        }

        string local = child.LocalName;
        int dot = local.IndexOf('.', StringComparison.Ordinal);
        if (dot < 0 || local[(dot + 1)..] != id.Name)
        {
            return false;
        }

        string owner = local[..dot];
        if (owner == (id.DeclaringType?.Name ?? parent.LocalName))
        {
            return true;
        }

        Type? named = ResolveOwner(child, child.Prefix, owner);
        return named is not null && (id.DeclaringType is { } declaring ? named == declaring : parentType is not null && named.IsAssignableFrom(parentType));
    }

    internal void RunInitializer(ModelItem item) => initializeDefaults?.Invoke(item);

    /// <summary>Applies edits in an implicit scope when no scope is open.</summary>
    internal void Change(string description, Action change)
    {
        if (InScope)
        {
            change();
            return;
        }

        using ModelEditingScope scope = BeginEdit(description);
        change();
        scope.Complete();
    }

    /// <summary>Applies edits to the document and moves every tracked item's offset.</summary>
    internal void Apply(IReadOnlyList<SourceEdit> edits)
    {
        if (edits.Count == 0)
        {
            return;
        }

        SourceEdit[] ordered = [.. edits.OrderBy(e => e.Start)];
        foreach (XamlModelItem item in tracked.Where(i => i.IsAttached).ToArray())
        {
            int start = item.Start;
            int delta = 0;
            bool removed = false;
            foreach (SourceEdit edit in ordered)
            {
                if (edit.End <= start && !(edit.Length > 0 && edit.Start == start))
                {
                    delta += edit.NewText.Length - edit.Length;
                }
                else if (edit.Start <= start && edit.End > start)
                {
                    removed = true;
                    break;
                }
            }

            if (removed)
            {
                item.Detach();
                tracked.Remove(item);
            }
            else
            {
                item.Start = start + delta;
            }
        }

        Document = Document.Apply(ordered);
    }

    /// <summary>Finds the element of an attached item in the current document.</summary>
    internal XamlElement ElementOf(XamlModelItem item) =>
        Document.Elements.FirstOrDefault(e => e.Span.Start == item.Start)
        ?? throw new InvalidOperationException($"The model item at offset {item.Start} is no longer in the document.");

    /// <summary>Re-attaches an item to the element that carries a marker value, and removes the marker.</summary>
    internal void Reattach(XamlModelItem item, string mark)
    {
        XamlElement element = Document.Elements.Single(e => e.Attribute(Marker)?.Value == mark);
        tracked.RemoveAll(i => i != item && i.Start == element.Span.Start);
        item.Start = element.Span.Start;
        if (!tracked.Contains(item))
        {
            tracked.Add(item);
        }

        Apply(XamlEditor.RemoveAttribute(Document, element, Marker));
    }

    /// <summary>The tracked items inside an element, each with its place among the element's descendants.</summary>
    internal (XamlModelItem Item, int Ordinal)[] TrackedWithin(XamlElement element)
    {
        XamlElement[] inside = Descendants(element);
        return [.. tracked.Where(i => i.IsAttached)
            .Select(i => (Item: i, Ordinal: Array.FindIndex(inside, e => e.Span.Start == i.Start)))
            .Where(p => p.Ordinal >= 0)];
    }

    /// <summary>
    /// Re-attaches the items <see cref="TrackedWithin"/> found inside an element to its descendants at the same places
    /// (the element was moved: removed and written again elsewhere).
    /// </summary>
    internal void ReattachWithin(XamlElement element, IEnumerable<(XamlModelItem Item, int Ordinal)> items)
    {
        XamlElement[] inside = Descendants(element);
        foreach ((XamlModelItem item, int ordinal) in items)
        {
            if (ordinal >= inside.Length)
            {
                continue;
            }

            int start = inside[ordinal].Span.Start;
            tracked.RemoveAll(i => i != item && i.Start == start);
            item.Start = start;
            if (!tracked.Contains(item))
            {
                tracked.Add(item);
            }
        }
    }

    private XamlElement[] Descendants(XamlElement element) =>
        [.. Document.Elements.Where(e => e.Span.Start > element.Span.Start && e.Span.End <= element.Span.End).OrderBy(e => e.Span.Start)];

    /// <summary>Inserts raw markup (a pasted element) as a content child and returns its item.</summary>
    internal XamlModelItem InsertMarkup(XamlModelItem parent, int index, string markup)
    {
        string mark = $"p{Guid.NewGuid():N}";
        string marked = markup.Insert(StartTagEnd(markup), $" {Marker}=\"{mark}\"");
        Apply(XamlEditor.InsertElement(Document, parent.Element, index, marked));
        var item = new XamlModelItem(this, Document.Elements.Single(e => e.Attribute(Marker)?.Value == mark), loadIndex: -1);
        tracked.Add(item);
        Reattach(item, mark);
        return item;
    }

    // Where the root's start tag of markup ends: its '>' (or the "/>" of an empty element) outside attribute values. A
    // comment or processing instruction before the root is skipped.
    private static int StartTagEnd(string markup)
    {
        int start = markup.IndexOf('<', StringComparison.Ordinal);
        while (start >= 0 && start + 1 < markup.Length && markup[start + 1] is '!' or '?')
        {
            string close = markup[start + 1] == '?' ? "?>" : markup.AsSpan(start).StartsWith("<!--") ? "-->" : ">";
            int end = markup.IndexOf(close, start + 2, StringComparison.Ordinal);
            start = end < 0 ? -1 : markup.IndexOf('<', end + close.Length);
        }

        char quote = '\0';
        for (int i = start + 1; i > 0 && i < markup.Length; i++)
        {
            char c = markup[i];
            if (quote != '\0')
            {
                quote = c == quote ? '\0' : quote;
            }
            else if (c is '"' or '\'')
            {
                quote = c;
            }
            else if (c == '>')
            {
                return markup[i - 1] == '/' ? i - 1 : i;
            }
        }

        throw new ArgumentException("The markup has no element.", nameof(markup));
    }

    /// <summary>
    /// Inserts a resource at the end of the root's resources: its <c>Resources</c> property element (created as the
    /// root's first child when missing; into the ResourceDictionary it holds when there is one), or a
    /// <c>ResourceDictionary</c> root itself.
    /// </summary>
    /// <param name="markup">The resource's markup, with its <c>x:Key</c>.</param>
    /// <returns>The resource's item.</returns>
    internal XamlModelItem InsertResource(string markup)
    {
        XamlElement root = Document.Root;
        if (root.LocalName == "ResourceDictionary")
        {
            return InsertMarkup(ItemFor(root), root.Elements.Count(e => !e.IsPropertyElement), markup);
        }

        string local = root.LocalName + ".Resources";
        XamlElement? holder = Holder();
        if (holder is null)
        {
            string name = (root.Prefix.Length == 0 ? string.Empty : root.Prefix + ":") + local;
            Apply(XamlEditor.InsertElement(Document, root, 0, $"<{name}>\n</{name}>"));
            holder = Holder()!;
        }

        XamlElement[] content = [.. holder.Elements.Where(e => !e.IsPropertyElement)];
        XamlElement target = content is [{ LocalName: "ResourceDictionary" } dictionary] ? dictionary : holder;
        return InsertMarkup(ItemFor(target), target.Elements.Count(e => !e.IsPropertyElement), markup);

        XamlElement? Holder()
        {
            XamlElement r = Document.Root;
            Type rootType = ItemFor(r).ItemType;
            return r.Elements.FirstOrDefault(e => IsPropertyElementOf(e, r, rootType, PropertyIdentifier.Of("Resources")));
        }
    }

    /// <summary>The keys (x:Key) used anywhere in the document.</summary>
    internal HashSet<string> Keys() =>
        [.. Document.Elements.Select(e => XamlNamespaces.Directive(e, "Key")).OfType<string>()];

    /// <summary>
    /// The prefix of the 2009 XAML language namespace, whose language primitives (<c>x:Double</c>, <c>x:String</c>) MAUI
    /// knows; declared on the root as <c>x</c> (numbered when taken) when the document has none.
    /// </summary>
    internal string PrimitivePrefix() => EnsureNamespace(XamlNamespace, "x");

    /// <summary>
    /// The prefix of the XAML language namespace (usually x; MAUI's implicit x when the document does not declare it), or
    /// null when the document hides it.
    /// </summary>
    internal string? XamlPrefix => XamlNamespaces.PrefixFor(Document.Root, XamlNamespaces.IsXamlLanguage);

    /// <summary>
    /// The prefix of the MAUI namespace on the root ("" when it is the default, or when the document declares no default
    /// namespace: MAUI's implicit xmlns; MAUI's implicit maui when another default namespace hides it), or null when the
    /// document hides both; reads only.
    /// </summary>
    internal string? MauiPrefix => XamlNamespaces.PrefixFor(Document.Root, XamlNamespaces.IsMaui);

    /// <inheritdoc/>
    public override string MauiQualifier => MauiPrefix is { Length: > 0 } prefix ? prefix + ":" : string.Empty;

    /// <summary>
    /// The prefix declared for a namespace on the root, declaring it with <paramref name="preferred"/> (numbered when
    /// that prefix is taken) when there is none.
    /// </summary>
    internal string EnsureNamespace(string uri, string preferred)
    {
        XamlElement root = Document.Root;
        if (root.Attributes.FirstOrDefault(a => a.Name.StartsWith("xmlns:", StringComparison.Ordinal) && a.Value == uri) is { } declared)
        {
            return declared.Name["xmlns:".Length..];
        }

        // A document that relies on MAUI's implicit namespaces uses the implicit prefix as it is.
        if (XamlNamespaces.UsesImplicit(Document) && XamlNamespaces.Implicit.TryGetValue(preferred, out string? implicitUri) && implicitUri == uri
            && root.Attribute("xmlns:" + preferred) is null)
        {
            return preferred;
        }

        string prefix = preferred;
        for (int n = 2; root.Attribute("xmlns:" + prefix) is not null; n++)
        {
            prefix = preferred + n.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        Apply(XamlEditor.SetAttribute(Document, root, "xmlns:" + prefix, uri));
        return prefix;
    }

    /// <summary>
    /// Declares the design-time namespace (<c>d</c>) and the markup compatibility namespace (<c>mc</c>) on the root when
    /// missing, and makes <c>d</c> ignorable; returns the design-time prefix.
    /// </summary>
    internal string EnsureDesignNamespace()
    {
        XamlElement root = Document.Root;
        string? d = root.Attributes.FirstOrDefault(a => a.Name.StartsWith("xmlns:", StringComparison.Ordinal) && XamlDesignTime.IsDesignNamespace(a.Value))?.Name["xmlns:".Length..];
        d ??= EnsureNamespace(XamlDesignTime.DesignNamespace, "d");
        string mc = EnsureNamespace(XamlDesignTime.CompatibilityNamespace, "mc");
        string ignorable = Document.Root.Attribute($"{mc}:Ignorable")?.Value ?? string.Empty;
        if (!ignorable.Split(' ', StringSplitOptions.RemoveEmptyEntries).Contains(d, StringComparer.Ordinal))
        {
            Apply(XamlEditor.SetAttribute(Document, Document.Root, $"{mc}:Ignorable", ignorable.Length == 0 ? d : $"{ignorable} {d}"));
        }

        return d;
    }

    internal void Track(XamlModelItem item)
    {
        tracked.RemoveAll(i => i != item && i.Start == item.Start);
        if (!tracked.Contains(item))
        {
            tracked.Add(item);
        }
    }

    /// <summary>
    /// The prefix for a type (the empty string for the MAUI namespace when it is the default). A namespace the document
    /// neither declares nor has implicitly (the global namespace of a document without <c>xmlns</c>) is declared on the
    /// root: a type of MAUI's namespace takes the document's prefix for it (or
    /// <c>maui</c>); another type a namespace already declared for it (its assembly's <c>XmlnsDefinition</c> URI or its
    /// <c>clr-namespace</c>), else its assembly's <c>XmlnsDefinition</c> URI with the <c>XmlnsPrefix</c> it suggests, else
    /// its <c>clr-namespace</c> as <c>local</c>.
    /// </summary>
    internal string PrefixFor(Type type)
    {
        XamlElement root = Document.Root;
        if (MauiTypes.IsMauiType(type))
        {
            if (MauiPrefix is { } maui)
            {
                return maui;
            }

            return EnsureNamespace(MauiNamespace, "maui");
        }

        string clr = $"clr-namespace:{type.Namespace}";
        string assembly = type.Assembly.GetName().Name ?? string.Empty;
        string[] uris = MauiTypes.XmlnsUris(type);
        // Declared on the root, or one of MAUI's implicit namespaces (a project type mapped to the global namespace is
        // the implicit default's).
        if (XamlNamespaces.PrefixFor(root, ns =>
            {
                string[] parts = ns.Split(';');
                return (parts[0] == clr && (parts.Length == 1 || parts[1] == $"assembly={assembly}")) || uris.Contains(ns, StringComparer.Ordinal);
            }) is { } declared)
        {
            return declared;
        }

        // Not declared yet (a project or vendor control dropped from the toolbox): declare it on the root.
        string uri = uris.Length > 0 ? uris[0] : $"{clr};assembly={assembly}";
        // A clr-namespace is the project's own ("local"), except MAUI NT's (MgSemanticProperties): "mg".
        string fallback = assembly.StartsWith("MauiNt.", StringComparison.Ordinal) ? "mg" : "local";
        string wanted = uris.Length > 0 ? MauiTypes.SuggestedPrefix(type.Assembly, uri) ?? fallback : fallback;
        string prefix = wanted;
        for (int n = 2; root.Attributes.Any(a => a.Name == "xmlns:" + prefix); n++)
        {
            prefix = wanted + n.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        Apply(XamlEditor.SetAttribute(Document, root, "xmlns:" + prefix, uri));
        return prefix;
    }

    /// <summary>
    /// The <c>x:DataType</c> attribute naming a type (<c>x:DataType="local:Item"</c>), declaring the namespaces it
    /// needs on the root; a write: called inside an edit. A generic, nested or compiler-generated type has no XAML name:
    /// <c>x:DataType="{x:Null}"</c> then, so that the bindings it scopes are not checked against an outer x:DataType.
    /// </summary>
    /// <param name="type">The type.</param>
    /// <returns>The attribute's markup.</returns>
    public string DataTypeAttribute(Type type)
    {
        ArgumentNullException.ThrowIfNull(type);
        string x = PrimitivePrefix();
        return HasTypeName(type) ? $"{x}:DataType=\"{TypeName(type)}\"" : $"{x}:DataType=\"{{{x}:Null}}\"";
    }

    // Whether XAML can name a type: not generic, nested or compiler-generated.
    private static bool HasTypeName(Type type) =>
        !type.IsGenericType && !type.IsNested && type.Namespace is not null && !type.Name.Contains('<', StringComparison.Ordinal);

    /// <summary>
    /// A type's name as XAML writes it (<c>local:Badge</c>, <c>Button</c> when MAUI's namespace is the default), declaring
    /// its namespace on the root when missing; a write.
    /// </summary>
    internal string TypeName(Type type)
    {
        if (!HasTypeName(type))
        {
            throw new ArgumentException($"{type} has no plain XAML type name.", nameof(type));
        }

        string prefix = PrefixFor(type);
        return prefix.Length == 0 ? type.Name : $"{prefix}:{type.Name}";
    }

    /// <summary>
    /// Markup the designer generates in MAUI's namespace, written with the document's prefix for it when MAUI's is not
    /// the default: element names, attached properties and MAUI's markup extensions get the prefix; names that have one
    /// stay as they are.
    /// </summary>
    internal string WithMauiPrefix(string markup)
    {
        if (MauiPrefix is not { Length: > 0 } prefix)
        {
            return markup;
        }

        markup = System.Text.RegularExpressions.Regex.Replace(markup, @"<(/?)([A-Z][\w]*(?:\.[\w]+)?)(?=[\s/>])", $"<$1{prefix}:$2");
        markup = System.Text.RegularExpressions.Regex.Replace(markup, @"(\s)([A-Z][\w]*\.[\w]+)=", $"$1{prefix}:$2=");
        // Not after an escape: "{}{Binding}" is literal text, not a markup extension.
        return System.Text.RegularExpressions.Regex.Replace(markup, @"(?<!\{\})\{(Binding|StaticResource|DynamicResource|RelativeSource|TemplateBinding|AppThemeBinding|OnPlatform|OnIdiom)\b", $"{{{prefix}:$1");
    }

    internal bool IsXamlPrefix(string prefix) => XamlNamespaces.IsXamlLanguage(XamlNamespaces.Resolve(Document.Root, prefix));

    private void Close(Scope scope, bool commit)
    {
        ScopeState state = scopes.Pop();
        if (!commit)
        {
            Document = state.Document;
            tracked.RemoveAll(i => !state.Starts.ContainsKey(i));
            foreach ((XamlModelItem item, int start) in state.Starts)
            {
                item.Start = start;
                if (!tracked.Contains(item))
                {
                    tracked.Add(item);
                }
            }

            return;
        }

        if (scopes.Count == 0 && state.Document.Text != Document.Text)
        {
            Committed?.Invoke(new ModelCommit(scope.Description, state.Document.Text, Document.Text));
            Notify(scope.Description, state);
        }
    }

    /// <summary>
    /// Gets or sets what happens when a handler of <see cref="ModelService.ModelChanged"/> or of an item's
    /// <see cref="System.ComponentModel.INotifyPropertyChanged.PropertyChanged"/> throws, as
    /// <see cref="ContextItemManager.CallbackFailed"/>; with none, the exception goes to the code that completed the scope.
    /// </summary>
    public Func<Type, Exception, bool>? CallbackFailed { get; set; }

    /// <summary>
    /// Tells what an outermost scope changed (<see cref="ModelService.ModelChanged"/>, then each changed item's
    /// PropertyChanged): the items whose elements it inserted, those whose elements it removed, and the attributes
    /// and property elements it changed on the elements that stay, found by comparing the text before and after.
    /// </summary>
    private void Notify(string description, ScopeState state)
    {
        Dictionary<int, XamlElement> before = state.Document.Elements.ToDictionary(e => e.Span.Start);
        Dictionary<int, XamlElement> after = Document.Elements.ToDictionary(e => e.Span.Start);
        List<ModelItem> added = [.. tracked.Where(i => i.IsAttached && !state.Starts.ContainsKey(i) && after.TryGetValue(i.Start, out XamlElement? e) && !e.IsPropertyElement)];
        List<ModelItem> removed = [.. state.Starts.Where(s => !s.Key.IsAttached && before.TryGetValue(s.Value, out XamlElement? e) && !e.IsPropertyElement).Select(s => s.Key)];
        List<(XamlModelItem Item, ModelProperty Property)> changed = [];
        foreach ((XamlModelItem item, int start) in state.Starts)
        {
            if (!item.IsAttached || !before.TryGetValue(start, out XamlElement? old) || !after.TryGetValue(item.Start, out XamlElement? now) || now.IsPropertyElement)
            {
                continue;
            }

            foreach (string name in ChangedMembers(state.Document, old, Document, now))
            {
                changed.Add((item, item.Properties.Find(XamlModelItem.IdentifierOf(item, name))));
            }
        }

        // Told whenever the text changed, also when no item was added or removed and no property changed (an element
        // moved to another parent, text content edited).
        OnModelChanged(new ModelChangedEventArgs(description, added, removed, changed.Select(c => c.Property)), CallbackFailed);
        foreach ((XamlModelItem item, ModelProperty property) in changed)
        {
            item.NotifyPropertyChanged(property.Name, CallbackFailed);
        }
    }

    // The attributes (without namespace declarations and the designer's marker) and the property elements whose text
    // differs between two versions of an element.
    private static IEnumerable<string> ChangedMembers(XamlDocument oldDocument, XamlElement old, XamlDocument newDocument, XamlElement now)
    {
        static bool Member(string name) => !name.StartsWith("xmlns", StringComparison.Ordinal) && name != Marker;
        Dictionary<string, string> oldAttributes = old.Attributes.Where(a => Member(a.Name)).GroupBy(a => a.Name).ToDictionary(g => g.Key, g => g.First().Value);
        Dictionary<string, string> newAttributes = now.Attributes.Where(a => Member(a.Name)).GroupBy(a => a.Name).ToDictionary(g => g.Key, g => g.First().Value);
        Dictionary<string, string> oldElements = old.Elements.Where(e => e.IsPropertyElement).GroupBy(e => e.Name).ToDictionary(g => g.Key, g => oldDocument.Text.Substring(g.First().Span.Start, g.First().Span.Length));
        Dictionary<string, string> newElements = now.Elements.Where(e => e.IsPropertyElement).GroupBy(e => e.Name).ToDictionary(g => g.Key, g => newDocument.Text.Substring(g.First().Span.Start, g.First().Span.Length));
        IEnumerable<string> Differ(Dictionary<string, string> a, Dictionary<string, string> b) =>
            a.Keys.Union(b.Keys).Where(k => !a.TryGetValue(k, out string? x) || !b.TryGetValue(k, out string? y) || x != y);
        return Differ(oldAttributes, newAttributes).Concat(Differ(oldElements, newElements).Select(n => PropertyElementMember(now, n))).Distinct();
    }

    // A property element's member as an attribute would name it: Grid.RowDefinitions on a Grid is RowDefinitions.
    private static string PropertyElementMember(XamlElement owner, string name)
    {
        int colon = name.IndexOf(':', StringComparison.Ordinal);
        string local = colon < 0 ? name : name[(colon + 1)..];
        int dot = local.IndexOf('.', StringComparison.Ordinal);
        return dot > 0 && local[..dot] == owner.LocalName ? local[(dot + 1)..] : name;
    }

    private sealed record ScopeState(XamlDocument Document, Dictionary<XamlModelItem, int> Starts);

    private sealed class Scope(XamlModelService service) : ModelEditingScope
    {
        protected override void OnComplete() => service.Close(this, commit: true);

        protected override void OnRevert() => service.Close(this, commit: false);
    }
}
