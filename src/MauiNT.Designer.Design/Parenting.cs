// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using MauiNT.Designer.Extensibility.Interaction;
using MauiNT.Designer.Extensibility.Model;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;

namespace MauiNT.Designer.Design;

/// <summary>
/// Layouts take any number of views. In a stack or flex layout a dropped child goes before the first child whose centre
/// is past the drop point; in a free-form layout (AbsoluteLayout, Grid) it goes last (later children are drawn on top).
/// </summary>
public sealed class LayoutParentAdapter : ParentAdapter
{
    /// <inheritdoc/>
    public override bool CanParent(ModelItem parent, Type childType) => typeof(View).IsAssignableFrom(childType);

    /// <inheritdoc/>
    public override int GetInsertionIndex(ModelItem parent, ModelItem? child, Point position)
    {
        ArgumentNullException.ThrowIfNull(parent);
        ModelItem[] others = [.. parent.Content.Where(c => c != child)];
        if (parent.ItemType.IsAssignableTo(typeof(AbsoluteLayout)) || parent.ItemType.IsAssignableTo(typeof(Grid)))
        {
            return others.Length;
        }

        bool horizontal = IsHorizontal(parent);
        for (int i = 0; i < others.Length; i++)
        {
            if (others[i].View is { } view
                && (horizontal ? position.X < view.Bounds.X + (view.Bounds.Width / 2) : position.Y < view.Bounds.Y + (view.Bounds.Height / 2)))
            {
                return i;
            }
        }

        return others.Length;
    }

    // HorizontalStackLayout, a StackLayout with Orientation="Horizontal", and a FlexLayout in a row (its default).
    private static bool IsHorizontal(ModelItem parent)
    {
        if (parent.ItemType.IsAssignableTo(typeof(HorizontalStackLayout)))
        {
            return true;
        }

        if (parent.ItemType.IsAssignableTo(typeof(FlexLayout)))
        {
            return parent.Properties["Direction"].SourceText?.Trim() is null or "Row" or "RowReverse";
        }

        return parent.Properties["Orientation"].SourceText?.Trim() == "Horizontal";
    }
}

/// <summary>
/// Single-child containers (ContentPage, ContentView, Border, ScrollView) take one view, when they have no content
/// yet.
/// </summary>
public sealed class SingleChildParentAdapter : ParentAdapter
{
    /// <inheritdoc/>
    public override bool CanParent(ModelItem parent, Type childType)
    {
        ArgumentNullException.ThrowIfNull(parent);
        return typeof(View).IsAssignableFrom(childType)
            && parent.Content.Count == 0
            && !parent.Properties["Content"].IsSet;
    }
}
