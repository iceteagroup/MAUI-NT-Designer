// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using MauiNT.Designer.Extensibility.Model;
using MauiNT.Designer.Extensibility.PropertyEditing;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Graphics;
using Path = Microsoft.Maui.Controls.Shapes.Path;

namespace MauiNT.Designer.Design;

/// <summary>
/// The collection editor (Phase 7), as MAUI has collections: a layout's <c>Children</c> by default. The items as a list,
/// a box and Add for a new item, and Remove, Up and Down for the selected one. "Add another item" (Phase 16e, as in Visual
/// Studio) is the type list on the right: the collection's item type first, then the project's types, then the toolbox's
/// controls (<see cref="ItemTypeCatalog"/>); Add creates an item of the selected type. Every button is one undo step in
/// the document. Layout (design units): text box 8,8 200x24; Add 216,8 96x24; list 8,40 200x152; Remove 216,40; Up
/// 216,72; Down 216,104 (96x24 each); type list 320,8 192x184.
/// </summary>
public class CollectionEditor : DialogPropertyValueEditor
{
    /// <inheritdoc/>
    public override string Title => "Children";

    /// <inheritdoc/>
    public override Size DialogSize => new(520, 200);

    /// <summary>Gets the name new entries are numbered with when no text is typed.</summary>
    protected virtual string DefaultName => "Item";

    /// <summary>Gets the collection the editor edits: the element's content (a layout's children).</summary>
    /// <param name="owner">The element.</param>
    /// <returns>The collection.</returns>
    protected virtual ModelItemCollection Collection(ModelItem owner)
    {
        ArgumentNullException.ThrowIfNull(owner);
        return owner.Content;
    }

    /// <summary>Gets the type a new item has unless another is chosen: a Label in a layout.</summary>
    /// <param name="owner">The element.</param>
    /// <returns>The type.</returns>
    protected virtual Type DefaultItemType(ModelItem owner) => typeof(Label);

    /// <summary>
    /// Gets the types "Add another item" offers, the default first: the item type, then the project's types, then the
    /// toolbox's controls.
    /// </summary>
    /// <param name="owner">The element.</param>
    /// <returns>The types.</returns>
    protected virtual IReadOnlyList<Type> ItemTypes(ModelItem owner)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ItemTypeCatalog? catalog = owner.Context.Services.GetService<ItemTypeCatalog>();
        Type itemType = DefaultItemType(owner);
        Type baseType = typeof(View).IsAssignableFrom(itemType) ? typeof(View) : itemType;
        return [.. new[] { itemType }
            .Concat((catalog?.ProjectTypes ?? []).Where(baseType.IsAssignableFrom))
            .Concat((catalog?.ToolboxTypes ?? []).Where(baseType.IsAssignableFrom))
            .Distinct()];
    }

    /// <summary>Gets how the type list shows a type: the project's types with their namespace.</summary>
    /// <param name="owner">The element.</param>
    /// <param name="type">The type.</param>
    /// <returns>The text.</returns>
    protected virtual string TypeLabel(ModelItem owner, Type type)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(type);
        return owner.Context.Services.GetService<ItemTypeCatalog>()?.ProjectTypes.Contains(type) == true ? $"{type.Name} ({type.Namespace})" : type.Name;
    }

    /// <summary>Gets the property a new item of a type gets the typed text in, or null.</summary>
    /// <param name="type">The item's type.</param>
    /// <returns>The property's name.</returns>
    protected virtual string? TextProperty(Type type) => DefaultTextProperty(type);

    /// <summary>Gets the text a new item gets when none is typed.</summary>
    /// <param name="count">The number of items before it.</param>
    /// <returns>The text.</returns>
    protected virtual string DefaultText(int count) => $"{DefaultName} {count + 1}";

    /// <summary>Creates a new entry.</summary>
    /// <param name="owner">The element.</param>
    /// <param name="type">The type selected in the type list.</param>
    /// <param name="text">The text typed for it, or a default.</param>
    /// <returns>The new item.</returns>
    protected virtual ModelItem NewItem(ModelItem owner, Type type, string text)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(type);
        ModelItem item = ModelFactory.CreateItem(owner.Context, type);
        if (TextProperty(type) is { } property)
        {
            item.Properties[property].SetValue(text);
        }

        return item;
    }

    /// <summary>Adds a new entry of a type to the collection (inside the Add button's undo step).</summary>
    /// <param name="owner">The element.</param>
    /// <param name="items">The collection.</param>
    /// <param name="type">The type selected in the type list.</param>
    /// <param name="text">The text typed for it, or a default.</param>
    protected virtual void AddItem(ModelItem owner, ModelItemCollection items, Type type, string text)
    {
        ArgumentNullException.ThrowIfNull(items);
        items.Add(NewItem(owner, type, text));
    }

    /// <summary>Gets how the list shows an item: its type and its text.</summary>
    /// <param name="item">The item.</param>
    /// <returns>The text.</returns>
    protected virtual string Describe(ModelItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        string? text = TextProperty(item.ItemType) is { } property ? item.Properties[property].SourceText : null;
        return text is null ? item.ItemType.Name : $"{item.ItemType.Name}: {text}";
    }

    /// <inheritdoc/>
    public override View CreateDialogContent(PropertyValue value)
    {
        ArgumentNullException.ThrowIfNull(value);
        ModelItem owner = value.Property.Parent;
        AbsoluteLayout surface = EditorParts.Surface(DialogSize.Width, DialogSize.Height);
        Entry text = EditorParts.Box(200);
        var list = new EditorListView { WidthRequest = 200, HeightRequest = 152 };
        var typeList = new EditorListView { WidthRequest = 192, HeightRequest = 184 };
        ModelItemCollection items = Collection(owner);
        foreach (ModelItem item in items)
        {
            list.Add(Describe(item));
        }

        IReadOnlyList<Type> types = ItemTypes(owner);
        foreach (Type type in types)
        {
            typeList.Add(TypeLabel(owner, type));
        }

        typeList.SelectedIndex = types.Count > 0 ? 0 : -1;
        Type? SelectedType() => typeList.SelectedIndex >= 0 && typeList.SelectedIndex < types.Count ? types[typeList.SelectedIndex] : null;

        Button Add(string label, double top, Action click)
        {
            Button button = EditorParts.Button(label, 96);
            button.CornerRadius = 4;
            button.Clicked += (_, _) => click();
            EditorParts.Place(surface, button, 216, top);
            return button;
        }

        // A button that shows a line arrow; its name is in its tooltip and for a screen reader.
        void AddArrow(string name, string data, double top, Action click)
        {
            Button button = Add(string.Empty, top, click);
            ToolTipProperties.SetText(button, name);
            SemanticProperties.SetDescription(button, name);
            var arrow = new Path
            {
                Data = (Geometry?)new PathGeometryConverter().ConvertFromInvariantString(data),
                WidthRequest = 16,
                HeightRequest = 16,
                StrokeThickness = 1.3,
                StrokeLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round,
                InputTransparent = true,
            };
            EditorParts.Place(surface, arrow, 256, top + 4);
        }

        EditorParts.Place(surface, text, 8, 8);
        EditorParts.Place(surface, list, 8, 40);
        EditorParts.Place(surface, typeList, 320, 8);
        Button add = Add("Add", 8, () =>
        {
            if (SelectedType() is { } type)
            {
                string typed = text.Text?.Trim() ?? string.Empty;
                Edit(owner, "Add item", () => AddItem(owner, items, type, typed.Length > 0 ? typed : DefaultText(items.Count)));
            }
        });
        add.ClassId = EditorParts.Primary;
        Add("Remove", 40, () => Selected(items, list, item => Edit(owner, "Remove item", () => items.Remove(item))));
        AddArrow("Move up", "M8,13 L8,3 M4,7 L8,3 L12,7", 72, () => Selected(items, list, item => Move(owner, items, item, -1)));
        AddArrow("Move down", "M8,3 L8,13 M4,9 L8,13 L12,9", 104, () => Selected(items, list, item => Move(owner, items, item, +1)));
        return surface;
    }

    /// <summary>Runs a change as one undo step of the document.</summary>
    /// <param name="owner">The element.</param>
    /// <param name="description">The undo description.</param>
    /// <param name="change">The change.</param>
    protected static void Edit(ModelItem owner, string description, Action change)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(change);
        using ModelEditingScope scope = owner.BeginEdit(description);
        change();
        scope.Complete();
    }

    /// <summary>
    /// The property MAUI shows a new item's text in: <c>Text</c> (labels, buttons, menu items), else <c>Title</c>, else
    /// <c>Content</c> for a RadioButton; none for other types (a project's data type is written without properties).
    /// </summary>
    /// <param name="type">The type.</param>
    /// <returns>The property, or null.</returns>
    internal static string? DefaultTextProperty(Type type) =>
        type.GetProperty("Text", typeof(string)) is { SetMethod.IsPublic: true } ? "Text"
        : type.GetProperty("Title", typeof(string)) is { SetMethod.IsPublic: true } ? "Title"
        : type.IsAssignableTo(typeof(RadioButton)) ? "Content"
        : null;

    private static void Selected(ModelItemCollection items, EditorListView list, Action<ModelItem> action)
    {
        if (list.SelectedIndex >= 0 && list.SelectedIndex < items.Count)
        {
            action(items[list.SelectedIndex]);
        }
    }

    private static void Move(ModelItem owner, ModelItemCollection items, ModelItem item, int delta)
    {
        int index = items.IndexOf(item) + delta;
        if (index >= 0 && index < items.Count)
        {
            Edit(owner, "Move item", () => items.Insert(index, item));
        }
    }
}

/// <summary>
/// The editor of a collection written as a property element (<c>&lt;View.GestureRecognizers&gt;</c>): its items are of
/// fixed types, the first the default. Layout as <see cref="CollectionEditor"/>.
/// </summary>
public abstract class PropertyCollectionEditor : CollectionEditor
{
    /// <summary>Gets the collection's property.</summary>
    protected abstract string PropertyName { get; }

    /// <summary>Gets the types the collection takes, the default first.</summary>
    protected abstract IReadOnlyList<Type> Types { get; }

    /// <inheritdoc/>
    public override string Title => PropertyName;

    /// <inheritdoc/>
    protected override ModelItemCollection Collection(ModelItem owner)
    {
        ArgumentNullException.ThrowIfNull(owner);
        return owner.Properties[PropertyName].Collection;
    }

    /// <inheritdoc/>
    protected override Type DefaultItemType(ModelItem owner) => Types[0];

    /// <inheritdoc/>
    protected override IReadOnlyList<Type> ItemTypes(ModelItem owner) => Types;
}

/// <summary>
/// A Grid's <c>RowDefinitions</c> or <c>ColumnDefinitions</c>: the typed text is the row's Height (the column's Width),
/// <c>*</c> when none is typed. Definitions written in MAUI's compact form (<c>RowDefinitions="Auto,*"</c>) are listed
/// too, and become elements, in the same undo step, before the first change.
/// </summary>
public abstract class GridDefinitionsEditor : PropertyCollectionEditor
{
    private readonly bool rows;

    /// <summary>Initializes a new instance of the <see cref="GridDefinitionsEditor"/> class.</summary>
    /// <param name="rows">Whether it edits the rows (else the columns).</param>
    protected GridDefinitionsEditor(bool rows) => this.rows = rows;

    /// <inheritdoc/>
    protected override string PropertyName => rows ? "RowDefinitions" : "ColumnDefinitions";

    /// <inheritdoc/>
    protected override IReadOnlyList<Type> Types => rows ? [typeof(RowDefinition)] : [typeof(ColumnDefinition)];

    /// <inheritdoc/>
    protected override string? TextProperty(Type type) => rows ? "Height" : "Width";

    /// <inheritdoc/>
    protected override string DefaultText(int count) => "*";

    /// <inheritdoc/>
    protected override ModelItemCollection Collection(ModelItem owner) => new Expanding(this, owner, base.Collection(owner));

    /// <inheritdoc/>
    protected override string Describe(ModelItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return $"{item.ItemType.Name}: {item.Properties[TextProperty(item.ItemType)!].SourceText ?? "*"}";
    }

    // The tracks of the compact form, as definitions not in the document yet.
    private string[] CompactTracks(ModelItem owner) =>
        owner.Properties[PropertyName].SourceText is { } compact && !compact.TrimStart().StartsWith('{') && compact.Trim().Length > 0
            ? [.. compact.Split(',').Select(t => t.Trim())]
            : [];

    // RowDefinitions="Auto,*" becomes <Grid.RowDefinitions> with a definition per track.
    private void Expand(ModelItem owner, ModelItemCollection items)
    {
        string[] tracks = CompactTracks(owner);
        if (tracks.Length == 0)
        {
            return;
        }

        owner.Properties[PropertyName].ClearValue();
        foreach (string size in tracks)
        {
            ModelItem definition = ModelFactory.CreateItem(owner.Context, Types[0]);
            if (size.Length > 0 && size != "*")
            {
                definition.Properties[TextProperty(Types[0])!].SetValue(size);
            }

            items.Add(definition);
        }
    }

    // The definitions as elements; a change first writes the compact form's tracks as elements.
    private sealed class Expanding(GridDefinitionsEditor editor, ModelItem owner, ModelItemCollection inner) : ModelItemCollection
    {
        // The compact form's tracks as items not in the document yet, made once so the editor's list keeps them.
        private List<ModelItem>? listed;

        public override int Count => Items.Count;

        public override ModelItem this[int index] => Items[index];

        private IReadOnlyList<ModelItem> Items
        {
            get
            {
                if (editor.CompactTracks(owner) is not { Length: > 0 } tracks)
                {
                    return [.. inner];
                }

                return listed ??= [.. tracks.Select(size =>
                {
                    ModelItem definition = ModelFactory.CreateItem(owner.Context, editor.Types[0]);
                    if (size.Length > 0 && size != "*")
                    {
                        definition.Properties[editor.TextProperty(editor.Types[0])!].SetValue(size);
                    }

                    return definition;
                })];
            }
        }

        public override void Insert(int index, ModelItem item) => inner.Insert(index, Expanded(item));

        public override bool Remove(ModelItem item) => inner.Remove(Expanded(item));

        public override int IndexOf(ModelItem item) => Items is List<ModelItem> list && list.IndexOf(item) is int i and >= 0 ? i : inner.IndexOf(item);

        public override IEnumerator<ModelItem> GetEnumerator() => Items.GetEnumerator();

        // Writes the compact tracks as elements: a listed item becomes the element at its position.
        private ModelItem Expanded(ModelItem item)
        {
            if (editor.CompactTracks(owner).Length == 0)
            {
                return item;
            }

            int position = listed?.IndexOf(item) ?? -1;
            editor.Expand(owner, inner);
            listed = null;
            return position >= 0 && position < inner.Count ? inner[position] : item;
        }
    }
}

/// <summary>A Grid's <c>RowDefinitions</c> (<see cref="GridDefinitionsEditor"/>).</summary>
public sealed class GridRowsEditor : GridDefinitionsEditor
{
    /// <summary>Initializes a new instance of the <see cref="GridRowsEditor"/> class.</summary>
    public GridRowsEditor()
        : base(rows: true)
    {
    }
}

/// <summary>A Grid's <c>ColumnDefinitions</c> (<see cref="GridDefinitionsEditor"/>).</summary>
public sealed class GridColumnsEditor : GridDefinitionsEditor
{
    /// <summary>Initializes a new instance of the <see cref="GridColumnsEditor"/> class.</summary>
    public GridColumnsEditor()
        : base(rows: false)
    {
    }
}

/// <summary>A view's <c>GestureRecognizers</c>: tap, pan, swipe, pinch, pointer, drag and drop recognizers.</summary>
public sealed class GestureRecognizersEditor : PropertyCollectionEditor
{
    /// <inheritdoc/>
    protected override string PropertyName => "GestureRecognizers";

    /// <inheritdoc/>
    protected override IReadOnlyList<Type> Types { get; } =
        [typeof(TapGestureRecognizer), typeof(PanGestureRecognizer), typeof(SwipeGestureRecognizer), typeof(PinchGestureRecognizer),
            typeof(PointerGestureRecognizer), typeof(DragGestureRecognizer), typeof(DropGestureRecognizer)];

    /// <inheritdoc/>
    protected override string? TextProperty(Type type) => null;
}

/// <summary>An element's <c>Behaviors</c>: the project's behaviors (MAUI has none of its own to create).</summary>
public sealed class BehaviorsEditor : CollectionEditor
{
    /// <inheritdoc/>
    public override string Title => "Behaviors";

    /// <inheritdoc/>
    protected override ModelItemCollection Collection(ModelItem owner)
    {
        ArgumentNullException.ThrowIfNull(owner);
        return owner.Properties["Behaviors"].Collection;
    }

    /// <inheritdoc/>
    protected override Type DefaultItemType(ModelItem owner) => typeof(Behavior);

    /// <inheritdoc/>
    protected override IReadOnlyList<Type> ItemTypes(ModelItem owner)
    {
        ArgumentNullException.ThrowIfNull(owner);
        return [.. (owner.Context.Services.GetService<ItemTypeCatalog>()?.ProjectTypes ?? []).Where(t => typeof(Behavior).IsAssignableFrom(t) && !t.IsAbstract)];
    }

    /// <inheritdoc/>
    protected override string? TextProperty(Type type) => null;
}

/// <summary>
/// An element's <c>Triggers</c>: a property trigger, a data trigger, a multi trigger or an event trigger, each written
/// with the element's type as its <c>TargetType</c> (MAUI needs it).
/// </summary>
public sealed class TriggersEditor : PropertyCollectionEditor
{
    /// <inheritdoc/>
    protected override string PropertyName => "Triggers";

    /// <inheritdoc/>
    protected override IReadOnlyList<Type> Types { get; } = [typeof(Trigger), typeof(DataTrigger), typeof(MultiTrigger), typeof(EventTrigger)];

    /// <inheritdoc/>
    protected override string? TextProperty(Type type) => type == typeof(EventTrigger) ? "Event" : null;

    /// <inheritdoc/>
    protected override string DefaultText(int count) => "Focused";

    /// <inheritdoc/>
    protected override ModelItem NewItem(ModelItem owner, Type type, string text)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ModelItem trigger = base.NewItem(owner, type, text);
        if (type != typeof(EventTrigger))
        {
            // The type, which the model writes with its prefix (local:Badge), not a bare name MAUI would look up in its own namespace.
            trigger.Properties["TargetType"].SetValue(owner.ItemType);
        }

        return trigger;
    }
}

/// <summary>
/// A gradient brush's <c>GradientStops</c>: the typed text is the stop's Color (black when none is typed); each new stop
/// is at the end (Offset 1), the first at 0.
/// </summary>
public sealed class GradientStopsEditor : CollectionEditor
{
    /// <inheritdoc/>
    public override string Title => "GradientStops";

    /// <inheritdoc/>
    protected override Type DefaultItemType(ModelItem owner) => typeof(GradientStop);

    /// <inheritdoc/>
    protected override IReadOnlyList<Type> ItemTypes(ModelItem owner) => [typeof(GradientStop)];

    /// <inheritdoc/>
    protected override string? TextProperty(Type type) => "Color";

    /// <inheritdoc/>
    protected override string DefaultText(int count) => "Black";

    /// <inheritdoc/>
    protected override ModelItem NewItem(ModelItem owner, Type type, string text)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ModelItem stop = base.NewItem(owner, type, text);
        stop.Properties["Offset"].SetValue(Collection(owner).Count == 0 ? "0" : "1");
        return stop;
    }

    /// <inheritdoc/>
    protected override string Describe(ModelItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return $"{item.Properties["Color"].SourceText ?? "?"} at {item.Properties["Offset"].SourceText ?? "0"}";
    }
}

/// <summary>
/// The items of a <c>MenuFlyout</c> (a context flyout) or a <c>MenuFlyoutSubItem</c>: menu items (the typed text is the
/// item's Text), submenus and separators.
/// </summary>
public sealed class MenuItemsEditor : CollectionEditor
{
    /// <inheritdoc/>
    public override string Title => "Items";

    /// <inheritdoc/>
    protected override Type DefaultItemType(ModelItem owner) => typeof(MenuFlyoutItem);

    /// <inheritdoc/>
    protected override IReadOnlyList<Type> ItemTypes(ModelItem owner) => [typeof(MenuFlyoutItem), typeof(MenuFlyoutSubItem), typeof(MenuFlyoutSeparator)];
}
