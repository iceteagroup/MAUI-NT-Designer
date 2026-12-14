// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using MauiNT.Designer.Extensibility.Interaction;
using MauiNT.Designer.Extensibility.Model;
using Microsoft.Maui.Controls;

namespace MauiNT.Designer.Design;

/// <summary>
/// Smart-tag layout actions for every view. Reset size removes the size requests (in an AbsoluteLayout, the size in
/// <c>AbsoluteLayout.LayoutBounds</c> becomes <c>AutoSize</c>, as the context menu's Reset Size does). Fill parent removes
/// the size requests, the margin and the options, so the view fills its cell (MAUI's <c>Fill</c> is the default); in an
/// AbsoluteLayout it gets the whole layout: <c>LayoutBounds="0,0,1,1"</c> with <c>LayoutFlags="All"</c>.
/// </summary>
public sealed class LayoutActions : ActionProvider
{
    private static readonly string[] SizeProperties = ["WidthRequest", "HeightRequest"];
    private static readonly string[] FillProperties = ["WidthRequest", "HeightRequest", "Margin", "HorizontalOptions", "VerticalOptions"];

    /// <inheritdoc/>
    public override IEnumerable<DesignerAction> GetActions(ModelItem item)
    {
        yield return new DesignerActionHeader("Layout");
        yield return new DesignerActionMethod("Reset size", ResetSize) { Description = "Removes WidthRequest and HeightRequest, so the view takes its natural size." };
        yield return new DesignerActionMethod("Fill parent", Fill) { Description = "Removes the size requests, the margin and the options, so the view fills its cell." };
    }

    private static void ResetSize(ModelItem item)
    {
        Clear(item, SizeProperties);
        if (InAbsoluteLayout(item) && item.Properties[typeof(AbsoluteLayout), "LayoutBounds"] is { IsSet: true } bounds
            && bounds.SourceText?.Split(',', StringSplitOptions.TrimEntries) is [string x, string y, _, _])
        {
            bounds.SetValue($"{x},{y},AutoSize,AutoSize");
        }
    }

    private static void Fill(ModelItem item)
    {
        Clear(item, FillProperties);
        if (InAbsoluteLayout(item))
        {
            item.Properties[typeof(AbsoluteLayout), "LayoutBounds"].SetValue("0,0,1,1");
            item.Properties[typeof(AbsoluteLayout), "LayoutFlags"].SetValue("All");
        }
    }

    private static bool InAbsoluteLayout(ModelItem item) => item.Parent?.ItemType is { } parent && typeof(AbsoluteLayout).IsAssignableFrom(parent);

    private static void Clear(ModelItem item, string[] names)
    {
        foreach (string name in names)
        {
            if (item.Properties[name].IsSet)
            {
                item.Properties[name].ClearValue();
            }
        }
    }
}

/// <summary>
/// Smart-tag actions of the stack layouts: their orientation and spacing. A StackLayout has an <c>Orientation</c>
/// property; a VerticalStackLayout or HorizontalStackLayout has its orientation in its type, so arranging it the other
/// way changes the element to the other type (children, spacing and everything else written on it stay).
/// </summary>
public sealed class StackActions : ActionProvider
{
    /// <inheritdoc/>
    public override IEnumerable<DesignerAction> GetActions(ModelItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        Type type = item.ItemType;
        if (typeof(VerticalStackLayout).IsAssignableFrom(type))
        {
            yield return new DesignerActionHeader("Vertical stack layout");
            yield return new DesignerActionMethod("Arrange horizontally", e => e.ChangeType(typeof(HorizontalStackLayout)))
            {
                Description = "Makes it a HorizontalStackLayout.",
            };
        }
        else if (typeof(HorizontalStackLayout).IsAssignableFrom(type))
        {
            yield return new DesignerActionHeader("Horizontal stack layout");
            yield return new DesignerActionMethod("Arrange vertically", e => e.ChangeType(typeof(VerticalStackLayout)))
            {
                Description = "Makes it a VerticalStackLayout.",
            };
        }
        else
        {
            yield return new DesignerActionHeader("Stack layout");
            yield return new DesignerActionProperty("Orientation", PropertyIdentifier.Of("Orientation"));
            yield return new DesignerActionMethod("Arrange horizontally", e => e.Properties["Orientation"].SetValue("Horizontal"));
            yield return new DesignerActionMethod("Arrange vertically", e =>
            {
                if (e.Properties["Orientation"].IsSet)
                {
                    e.Properties["Orientation"].ClearValue(); // Vertical is the default
                }
            });
        }

        yield return new DesignerActionProperty("Spacing", PropertyIdentifier.Of("Spacing"));
    }
}

/// <summary>Smart-tag actions of a FlexLayout: its direction (its orientation) and wrapping.</summary>
public sealed class FlexLayoutActions : ActionProvider
{
    /// <inheritdoc/>
    public override IEnumerable<DesignerAction> GetActions(ModelItem item)
    {
        yield return new DesignerActionHeader("Flex layout");
        yield return new DesignerActionProperty("Direction", PropertyIdentifier.Of("Direction"));
        yield return new DesignerActionProperty("Wrap", PropertyIdentifier.Of("Wrap"));
    }
}
