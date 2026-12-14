// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;
using System.Reflection;
using Microsoft.Maui.Controls;

namespace MauiNT.Designer.Model;

/// <summary>The event a double-click on an element creates a handler for (Phase 16l).</summary>
public sealed partial class DesignCommands
{
    /// <summary>
    /// The default event of a type, as Visual Studio's double-click on an element uses it: the nearest
    /// <c>[DefaultEvent]</c> on the type or its base types that names one of the type's public events. MAUI's controls
    /// name none, so the usual event of each is the designer's own: a Button's <c>Clicked</c>, an Entry's
    /// <c>TextChanged</c>, a Switch's <c>Toggled</c>, a CollectionView's <c>SelectionChanged</c>, and so on. Without one,
    /// the root gets <c>Loaded</c> (as in Visual Studio) and other elements none: a double-click on a Grid or a Label
    /// writes nothing.
    /// </summary>
    /// <param name="type">The element's type.</param>
    /// <param name="isRoot">Whether the element is the document's root.</param>
    /// <returns>The event's name, or null.</returns>
    public static string? DefaultEvent(Type type, bool isRoot = false)
    {
        ArgumentNullException.ThrowIfNull(type);
        // Asked for every element at every layout capture: the answer is kept per type.
        return DefaultEvents.GetOrAdd((type, isRoot), static key => FindDefaultEvent(key.Type, key.IsRoot));
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<(Type Type, bool IsRoot), string?> DefaultEvents = new();

    private static string? FindDefaultEvent(Type type, bool isRoot)
    {
        for (Type? t = type; t is not null && t != typeof(object); t = t.BaseType)
        {
            if (t.GetCustomAttribute<DefaultEventAttribute>(inherit: false)?.Name is { Length: > 0 } name && type.GetEvent(name) is not null)
            {
                return name;
            }
        }

        // The most derived owner first: an ImageButton is not a Button, a RadioButton's is CheckedChanged.
        foreach ((Type owner, string name) in DesignerDefaultEvents)
        {
            if (type.IsAssignableTo(owner) && type.GetEvent(name) is not null)
            {
                return name;
            }
        }

        return isRoot && type.GetEvent("Loaded") is not null ? "Loaded" : null;
    }

    private static readonly (Type Owner, string Name)[] DesignerDefaultEvents =
    [
        (typeof(Button), "Clicked"),
        (typeof(ImageButton), "Clicked"),
        (typeof(MenuItem), "Clicked"),
        (typeof(SearchBar), "SearchButtonPressed"),
        (typeof(InputView), "TextChanged"),
        (typeof(CheckBox), "CheckedChanged"),
        (typeof(RadioButton), "CheckedChanged"),
        (typeof(Switch), "Toggled"),
        (typeof(Slider), "ValueChanged"),
        (typeof(Stepper), "ValueChanged"),
        (typeof(DatePicker), "DateSelected"),
        (typeof(TimePicker), "TimeSelected"),
        (typeof(Picker), "SelectedIndexChanged"),
        (typeof(SelectableItemsView), "SelectionChanged"),
        (typeof(CarouselView), "CurrentItemChanged"),
#pragma warning disable CS0618 // ListView is obsolete, and still designable
        (typeof(ListView), "ItemSelected"),
#pragma warning restore CS0618
        (typeof(RefreshView), "Refreshing"),
        (typeof(ScrollView), "Scrolled"),
        (typeof(SwipeItem), "Invoked"),
        (typeof(TapGestureRecognizer), "Tapped"),
    ];
}
