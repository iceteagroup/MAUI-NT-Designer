// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using MauiNT.Designer.Model;
using MauiNT.Designer.Serialization.Xaml;

#pragma warning disable CS0618 // ListView and its cells are obsolete in MAUI, but pages still use them

namespace MauiNT.Designer.SurfaceHost;

/// <summary>
/// Visual Studio's template editing scope (Phase 15g, 16q) as MAUI has it: a templated view's ControlTemplate (a
/// ContentView's), or a DataTemplate of an items view (a CollectionView's ItemTemplate, EmptyViewTemplate,
/// HeaderTemplate, FooterTemplate; a ListView's ItemTemplate, whose ViewCells' views are edited, HeaderTemplate and
/// FooterTemplate), edited in place. The template's elements are paired with the views it built, so the
/// layout, the property grid and the commands see them like the document's own elements; a ControlTemplate of a
/// document with nothing to show (App.xaml, a resource dictionary; Phase 15h) is shown on a preview ContentView.
/// </summary>
internal sealed partial class HostDesign
{
    private Dictionary<int, VisualElement> parts = [];

    // Takes the sample item out again, when entering an ItemTemplate added one.
    private Action? sampleUndo;

    // The placeholder page's content a template preview replaced.
    private View? previewReplaced;

    /// <summary>Gets the document's load: the live objects by element index.</summary>
    public LoadedDocument Load => load;

    /// <summary>Gets the element whose template the designer edits (Phase 15g), or null.</summary>
    public int? TemplateScope { get; private set; }

    /// <summary>Gets the template property being edited (Phase 16q: ItemTemplate, ...), or null for the ControlTemplate.</summary>
    public string? TemplateProperty { get; private set; }

    /// <summary>Gets the parts of the template being edited: template element index to the live view.</summary>
    public IReadOnlyDictionary<int, VisualElement> TemplateParts => parts;

    /// <summary>
    /// Gets the view that shows the template being edited in a document with nothing of its own to show (App.xaml, a
    /// resource dictionary; Phase 15h), or null. It stands for the ControlTemplate element in the layout.
    /// </summary>
    public VisualElement? TemplatePreview { get; private set; }

    /// <summary>The scope's element path, which survives edits inside the template (<see cref="XamlTextQueries.PathOf"/>).</summary>
    public int[]? TemplateScopePath => TemplateScope is int index && index < Model.Document.Elements.Count ? XamlTextQueries.PathOf(Model.Document.Elements[index]) : null;

    // The live object of an element: a part of the template being edited, the preview, or the load's.
    private object? LiveObject(int index) =>
        parts.TryGetValue(index, out VisualElement? part) ? part
        : TemplatePreview is not null && TemplateScope == index ? TemplatePreview
        : load.Objects.GetValueOrDefault(index);

    /// <summary>
    /// Enters an element's ControlTemplate or, with <paramref name="property"/>, one of its additional templates
    /// (Phase 16q). Returns an error for people, or null.
    /// </summary>
    /// <param name="index">The element (or, in App.xaml or a resource dictionary, the ControlTemplate element).</param>
    /// <param name="property">The template property, or null (or <c>ControlTemplate</c>) for the ControlTemplate.</param>
    /// <param name="layout">Lays the document out again (the items view realizes its items there).</param>
    public string? EnterTemplate(int index, string? property, Action layout)
    {
        ArgumentNullException.ThrowIfNull(layout);
        LeaveTemplate();
        CloseMenus();
        XamlDocument document = Model.Document;
        if (index < 0 || index >= document.Elements.Count)
        {
            return "There is no such element.";
        }

        if (property is not null and not "ControlTemplate" and not "Template")
        {
            return EnterAdditionalTemplate(index, property, layout);
        }

        if (document.Elements[index].LocalName == "ControlTemplate" && load.Objects.GetValueOrDefault(index) is ControlTemplate)
        {
            return EnterPreview(index, layout);
        }

        if (load.Objects.GetValueOrDefault(index) is not TemplatedView control)
        {
            return "Only a templated view (a ContentView, a TemplatedView) on the surface has a ControlTemplate to edit: MAUI draws its other controls with their handlers.";
        }

        XamlElement? template = XamlTextQueries.FindTemplate(document, document.Elements[index]);
        if (template is null)
        {
            return $"The template of this {control.GetType().Name} is not in this document. Use Edit Template > Edit a Copy first.";
        }

        layout();
        Dictionary<int, VisualElement> mapped = ((IContentView)control).PresentedContent is VisualElement root && !ReferenceEquals(root, ((IContentView)control).Content)
            ? MapParts(template, root)
            : [];
        if (mapped.Count == 0)
        {
            return "The template has no parts on the surface.";
        }

        parts = mapped;
        TemplateScope = index;
        return null;
    }

    /// <summary>Returns to the document: the template's parts are no longer elements of the design.</summary>
    public void LeaveTemplate()
    {
        if (previewReplaced is not null && load.Page is ContentPage page)
        {
            page.Content = previewReplaced;
        }

        parts = [];
        TemplateScope = null;
        TemplateProperty = null;
        TemplatePreview = null;
        previewReplaced = null;
        sampleUndo?.Invoke();
        sampleUndo = null;
    }

    /// <summary>Enters the template of the element at a path again (after a reload); returns whether it could.</summary>
    public bool EnterTemplate(int[] path, string? property, Action layout) =>
        XamlTextQueries.AtPath(Model.Document, path) is { } element && EnterTemplate(element.Index, property, layout) is null;

    /// <summary>The template properties Edit Additional Templates offers for an element (Phase 16q), or null.</summary>
    public string[]? AdditionalTemplates(int index)
    {
        if (index < 0 || index >= Model.Document.Elements.Count || !load.Objects.ContainsKey(index))
        {
            return null;
        }

        try
        {
            string[] properties = DesignCommands.AdditionalTemplates(Model.ItemAt(index).ItemType);
            return properties.Length == 0 ? null : properties;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            return null;
        }
    }

    /// <summary>
    /// What a reloaded document takes over from the design before it (Phase 15g, 16q): its template scope, on the same
    /// element and template property, or else its open menus. Use on the UI thread.
    /// </summary>
    /// <param name="previous">The design before the reload, or null.</param>
    /// <param name="next">The design of the reloaded document, or null.</param>
    /// <param name="layout">Lays the reloaded document out.</param>
    public static void CarryOver(HostDesign? previous, HostDesign? next, Action layout)
    {
        ArgumentNullException.ThrowIfNull(layout);
        (int[]? path, string? property, int[]? menuPath) = (previous?.TemplateScopePath, previous?.TemplateProperty, previous?.MenuPath);
        previous?.LeaveTemplate();
        previous?.CloseMenus();
        if (path is not null)
        {
            next?.EnterTemplate(path, property, layout);
        }
        else if (menuPath is not null)
        {
            next?.ShowMenusAt(menuPath, layout);
        }

        CarryContext(previous, next);
    }

    // A DataTemplate of an items view: its live root is the view the items view made for the first item (a sample item
    // while there is none, as Visual Studio shows one), the header, the footer or the empty view.
    private string? EnterAdditionalTemplate(int index, string property, Action layout)
    {
        if (load.Objects.GetValueOrDefault(index) is ListView list)
        {
            return EnterListViewTemplate(index, list, property, layout);
        }

        if (load.Objects.GetValueOrDefault(index) is not ItemsView items)
        {
            return "Only an items view (a CollectionView, a CarouselView, a ListView) on the surface has templates to edit.";
        }

        if (!DesignCommands.AdditionalTemplates(items.GetType()).Contains(property))
        {
            return $"A {items.GetType().Name} has no {property} to edit.";
        }

        XamlElement? template = XamlTextQueries.FindPropertyTemplate(Model.Document, Model.Document.Elements[index], property);
        if (template is null)
        {
            return $"The {property} of this {items.GetType().Name} is not in this document. Use Edit Additional Templates > Edit a Copy or Create Empty first.";
        }

        if (property == "ItemTemplate" && !HasItems(items.ItemsSource))
        {
            AddSampleItem(items, ItemsView.ItemsSourceProperty, template);
        }

        layout();
        object? context = property switch
        {
            "HeaderTemplate" => (items as StructuredItemsView)?.Header,
            "FooterTemplate" => (items as StructuredItemsView)?.Footer,
            "EmptyViewTemplate" => items.EmptyView,
            _ => items.ItemsSource?.Cast<object?>().FirstOrDefault(),
        };
        VisualElement? root = context is null ? null : ((IElementController)items).LogicalChildren
            .OfType<View>()
            .Where(v => Equals(v.BindingContext, context) && LayoutCapture.ViewOf(v) is { Root: not null })
            .FirstOrDefault();
        Dictionary<int, VisualElement> mapped = root is null ? [] : MapParts(template, root);
        if (mapped.Count == 0)
        {
            LeaveTemplate();
            return property switch
            {
                "ItemTemplate" => "The ItemTemplate has no item to show: give the view items (ItemsSource) first.",
                "HeaderTemplate" or "FooterTemplate" => $"The {property} is shown for a {property[..^8]}: set the view's {property[..^8]} first.",
                "EmptyViewTemplate" => "The EmptyViewTemplate is shown for an EmptyView while the view has no items: set both first.",
                _ => $"The {property} has no parts on the surface.",
            };
        }

        parts = mapped;
        TemplateScope = index;
        TemplateProperty = property;
        return null;
    }

    // A ListView's templates: the ItemTemplate's first cell (a sample item's while there is none), whose ViewCell's view
    // is the live root of the cell's view element, or the view the ListView made of its header or footer.
    private string? EnterListViewTemplate(int index, ListView list, string property, Action layout)
    {
        if (!DesignCommands.AdditionalTemplates(list.GetType()).Contains(property))
        {
            return $"A {list.GetType().Name} has no {property} to edit.";
        }

        XamlElement? template = XamlTextQueries.FindPropertyTemplate(Model.Document, Model.Document.Elements[index], property);
        if (template is null)
        {
            return $"The {property} of this {list.GetType().Name} is not in this document. Use Edit Additional Templates > Edit a Copy or Create Empty first.";
        }

        if (property == "ItemTemplate" && !HasItems(list.ItemsSource))
        {
            AddSampleItem(list, ListView.ItemsSourceProperty, template);
        }

        layout();
        Dictionary<int, VisualElement> mapped = [];
        Cell? cell = null;
        if (property == "ItemTemplate")
        {
            ITemplatedItemsList<Cell> cells = ((ITemplatedItemsView<Cell>)list).TemplatedItems;
            cell = list.IsGroupingEnabled ? (cells.Count > 0 && cells.GetGroup(0) is { Count: > 0 } group ? group[0] : null) : cells.Count > 0 ? cells[0] : null;
            XamlElement? cellElement = template.Elements.FirstOrDefault(e => !e.IsPropertyElement);
            XamlElement? viewElement = cellElement?.Elements
                .SelectMany(e => e.IsPropertyElement && e.LocalName.EndsWith(".View", StringComparison.Ordinal) ? e.Elements : [e])
                .FirstOrDefault(e => !e.IsPropertyElement && IsView(e));
            if (cell is ViewCell { View: { } view } && viewElement is not null && LayoutCapture.ViewOf(view) is { Root: not null })
            {
                mapped = MapPartsFrom(viewElement, view);
            }
        }
        else if ((property == "HeaderTemplate" ? list.HeaderElement : list.FooterElement) is VisualElement shown && LayoutCapture.ViewOf(shown) is { Root: not null })
        {
            mapped = MapParts(template, shown);
        }

        if (mapped.Count == 0)
        {
            LeaveTemplate();
            return property switch
            {
                "ItemTemplate" when cell is not null and not ViewCell => $"The ItemTemplate makes {cell.GetType().Name}s, which have no views of their own to edit: use a ViewCell.",
                "ItemTemplate" => "The ItemTemplate has no item to show: give the view items (ItemsSource) first.",
                _ => $"The {property} is shown for a {property[..^8]}: set the view's {property[..^8]} first.",
            };
        }

        parts = mapped;
        TemplateScope = index;
        TemplateProperty = property;
        return null;
    }

    private static bool HasItems(System.Collections.IEnumerable? source) => source?.Cast<object?>().Any() == true;

    // An items view without items gets one while its ItemTemplate is edited: an instance of the template's x:DataType
    // or of the design-time data's item type when it can be made, else a text; the source is not touched.
    private void AddSampleItem(BindableObject items, BindableProperty itemsSource, XamlElement template)
    {
        object sample = "Item";
        try
        {
            Type? itemType = DataBindings.ContextOf(Model.ItemAt(template.Index)).Type;
            if (itemType is null && load.Objects.FirstOrDefault(p => p.Value == items).Value is not null)
            {
                int owner = load.Objects.First(p => p.Value == items).Key;
                itemType = DataBindings.ItemsSourceItemType(Model.ItemAt(owner));
            }

            if (itemType is { IsAbstract: false } && itemType != typeof(object) && itemType.GetConstructor(Type.EmptyTypes) is not null)
            {
                sample = Activator.CreateInstance(itemType)!;
            }
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            // The text sample is shown instead.
        }

        bool wasSet = items.IsSet(itemsSource);
        object? local = wasSet ? items.GetValue(itemsSource) : null;
        items.SetValue(itemsSource, new[] { sample });
        sampleUndo = () =>
        {
            if (wasSet)
            {
                items.SetValue(itemsSource, local);
            }
            else
            {
                items.ClearValue(itemsSource);
            }
        };
    }

    // A ControlTemplate of a document with nothing to show (App.xaml, a resource dictionary): a ContentView uses it, in
    // place of the placeholder's text, as Visual Studio previews a template in its resource dictionary.
    private string? EnterPreview(int index, Action layout)
    {
        if (load.Root is VisualElement || load.Page is not ContentPage page)
        {
            return "Edit the template through a view that uses it (Edit Template > Edit Current).";
        }

        var template = (ControlTemplate)load.Objects[index];
        var preview = new ContentView
        {
            ControlTemplate = template,
            Content = new Label { Text = "ContentView" },
            MinimumWidthRequest = 80,
            MinimumHeightRequest = 24,
            HorizontalOptions = LayoutOptions.Start,
            VerticalOptions = LayoutOptions.Start,
            Margin = 24,
        };
        previewReplaced = page.Content;
        page.Content = preview;
        layout();
        Dictionary<int, VisualElement> mapped = ((IContentView)preview).PresentedContent is VisualElement root && root != preview.Content
            ? MapParts(Model.Document.Elements[index], root)
            : [];
        if (mapped.Count == 0)
        {
            page.Content = previewReplaced;
            previewReplaced = null;
            layout();
            return "The template has no parts to show.";
        }

        parts = mapped;
        TemplateScope = index;
        TemplatePreview = preview;
        return null;
    }

    // Pairs the template's elements with the views it built: its root element with the live root, then each element's
    // view children with the live view's logical children in order; where the counts differ (a ContentPresenter shows
    // the view's content), named elements are found by name in the template's name scope.
    private Dictionary<int, VisualElement> MapParts(XamlElement template, VisualElement root) =>
        template.Elements.FirstOrDefault(e => !e.IsPropertyElement) is { } rootElement ? MapPartsFrom(rootElement, root) : [];

    // Pairs an element (a template's root, or a ViewCell's view) and its descendants with a live view and its children.
    private Dictionary<int, VisualElement> MapPartsFrom(XamlElement rootElement, VisualElement root)
    {
        var mapped = new Dictionary<int, VisualElement>();

        void Map(XamlElement element, VisualElement live)
        {
            mapped[element.Index] = live;
            List<XamlElement> children = [.. element.Elements.Where(e => !e.IsPropertyElement && IsView(e))];
            List<VisualElement> liveChildren = [.. ((IElementController)live).LogicalChildren.OfType<View>()];
            if (children.Count == liveChildren.Count)
            {
                for (int i = 0; i < children.Count; i++)
                {
                    Map(children[i], liveChildren[i]);
                }

                return;
            }

            foreach (XamlElement child in children)
            {
                if (XamlTextQueries.NameOfElement(child) is { } name && root.FindByName(name) is VisualElement named)
                {
                    Map(child, named);
                }
            }
        }

        Map(rootElement, root);
        return mapped;
    }

    private bool IsView(XamlElement element)
    {
        try
        {
            return typeof(View).IsAssignableFrom(Model.ItemAt(element.Index).ItemType);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            return false;
        }
    }
}
