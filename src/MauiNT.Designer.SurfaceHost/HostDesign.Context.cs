// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using MauiNT.Designer.Core.Rendering;
using MauiNT.Designer.Extensibility;
using MauiNT.Designer.Extensibility.Interaction;
using MauiNT.Designer.Model;

namespace MauiNT.Designer.SurfaceHost;

/// <summary>
/// The context items of extensions (Phase 16r of the WPF-NT Designer) and the adorners of extension providers: the host
/// publishes the server's selection (sent with the Adorners request and <c>selection/set</c>), the tool
/// (<c>tool/set</c>) and the view (the viewport of each frame and the template scope) in the document's
/// <see cref="EditingContext"/>; after a reload the tool and the view carry over (<see cref="CarryOver"/>).
/// </summary>
internal sealed partial class HostDesign
{
    private readonly List<AdornerProvider> active = [];
    private readonly List<FeatureFailure> deferred = [];
    private RenderViewport? shownViewport;

    /// <summary>Publishes the server's selection (primary first) as the <see cref="Selection"/> context item, when it changed.</summary>
    public bool SetSelection(IEnumerable<int> indexes) => Model.SetSelection(indexes);

    /// <summary>Publishes the active tool (a toolbox item id, or null for the pointer) as the <see cref="Tool"/> context item.</summary>
    public bool SetTool(string? toolboxItemId) => Model.SetTool(toolboxItemId);

    /// <summary>Takes the viewport the surface is shown in and publishes the <see cref="DesignView"/> context item when it changed.</summary>
    public void ShowViewport(RenderViewport viewport)
    {
        shownViewport = viewport;
        // Frames report no failures: what a view subscriber did wrong is kept for the next request that reports them.
        Features.Failed += deferred.Add;
        try
        {
            PublishView();
        }
        finally
        {
            Features.Failed -= deferred.Add;
        }
    }

    /// <summary>Takes the failures of view subscribers kept since the last request that reported failures.</summary>
    public FeatureFailure[] TakeDeferredFailures()
    {
        FeatureFailure[] taken = [.. deferred];
        deferred.Clear();
        return taken;
    }

    /// <summary>Publishes the zoom, the visible area and the template scope as the <see cref="DesignView"/> context item.</summary>
    public void PublishView()
    {
        RenderViewport? v = shownViewport;
        Rect area = v is null ? default : new Rect(v.ScrollX, v.ScrollY, v.Width / v.Zoom, v.Height / v.Zoom);
        Model.SetView(v?.Zoom ?? 1, area, TemplateScope, TemplateProperty);
    }

    // The tool and the view go on to the next load of the document; the server sends the selection again.
    private static void CarryContext(HostDesign? previous, HostDesign? next)
    {
        if (previous is null || next is null)
        {
            return;
        }

        next.shownViewport = previous.shownViewport;
        next.SetTool(previous.Context.Items.GetValue<Tool>().CreationToolboxItemId);
        next.PublishView();
        previous.DeactivateAdorners();
    }

    /// <summary>
    /// Publishes the selection and the viewport, then activates the adorner providers of the primary selection
    /// (deactivating the previous ones) and returns their adorners with the bounds of the element they adorn.
    /// </summary>
    /// <param name="index">The primary selection, or -1.</param>
    /// <param name="viewport">The viewport.</param>
    /// <param name="selection">The whole selection, primary first; null: the primary alone.</param>
    public List<(VisualElement Adorner, Rect Bounds)> Adorners(int index, RenderViewport viewport, IReadOnlyList<int>? selection = null)
    {
        SetSelection(selection ?? (index >= 0 ? [index] : []));
        ShowViewport(viewport);
        DeactivateAdorners();
        var placed = new List<(VisualElement, Rect)>();
        if (index < 0 || index >= Model.Document.Elements.Count || Model.ItemAt(index) is not { View: { } view } item)
        {
            return placed;
        }

        foreach (AdornerProvider provider in Features.Get<AdornerProvider>(item.ItemType))
        {
            try
            {
                provider.Activate(item);
                active.Add(provider);
                Rect bounds = view.Bounds;
                foreach (VisualElement adorner in provider.Adorners.ToArray())
                {
                    placed.Add((adorner, bounds));
                }
            }
            catch (Exception e)
            {
                Features.ReportFailure(provider.GetType(), e);
            }
        }

        return placed;
    }

    /// <summary>The document closes: its adorner providers are deactivated (their Deactivate is extension code).</summary>
    public void Close() => DeactivateAdorners();

    private void DeactivateAdorners()
    {
        foreach (AdornerProvider provider in active)
        {
            try
            {
                provider.Deactivate();
            }
            catch (Exception e)
            {
                Features.ReportFailure(provider.GetType(), e);
            }
        }

        active.Clear();
    }
}
