// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Globalization;
using MauiNT.Designer.Core.Hosting;
using MauiNT.Designer.Design;
using MauiNT.Designer.Serialization.Xaml;

namespace MauiNT.Designer.SurfaceHost;

/// <summary>
/// The design-time view state (Phase 16c) as MAUI has it: a ScrollView's content scrolled on the surface
/// (<c>ScrollOffset</c>, "horizontal,vertical"), and what page roots show (M6): the Shell content or tab shown
/// (<c>Shown</c>) and a flyout shown open (<c>FlyoutOpen</c>). The designer is the only one that scrolls a ScrollView on the surface,
/// so every offset is its state. It is never written to the source; the server keeps it as element paths (the layout
/// reports it) and shows it again on a restarted host. Use on the UI thread.
/// </summary>
internal sealed partial class HostDesign
{
    /// <summary>The kind of state a ScrollView's offsets are.</summary>
    public const string ScrollOffsetKind = "ScrollOffset";

    /// <summary>
    /// The kind of state of what a page root shows (M6): the ShellContent a Shell shows (or the page MAUI made one
    /// around), the page a TabbedPage shows. Its value is "true".
    /// </summary>
    public const string ShownKind = "Shown";

    /// <summary>The kind of state of a Shell's or a FlyoutPage's flyout shown open on the surface (M6). Its value is "true".</summary>
    public const string FlyoutOpenKind = "FlyoutOpen";

    /// <summary>Gets the design-time view state as element paths in the current document.</summary>
    public HostViewState[] ViewState => ViewStateOf(chosenOnly: false);

    /// <summary>
    /// Gets the view state a reload carries to the new text: <see cref="ViewState"/> without what a page root shows when
    /// that is the root's first content or page, which a load shows anyway. So after the shown content is deleted (the
    /// root falls back to its first), undoing the delete shows the restored content, as a reload does (MAUI-3).
    /// </summary>
    public HostViewState[] ChosenViewState => ViewStateOf(chosenOnly: true);

    private HostViewState[] ViewStateOf(bool chosenOnly)
    {
        XamlDocument document = Model.Document;
        var states = new List<HostViewState>();
        foreach ((int index, object instance) in load.Objects.OrderBy(o => o.Key))
        {
            if (instance is ScrollView { ScrollX: var x, ScrollY: var y } && (x > 0 || y > 0) && index < document.Elements.Count)
            {
                XamlElement element = document.Elements[index];
                states.Add(new HostViewState(XamlTextQueries.PathOf(element), element.LocalName, ScrollOffsetKind, FormatOffset(x, y), null));
            }
        }

        Func<object?, int> indexOf = PageParts.Indexer(load, intoPages: true);
        void Add(int index, string kind)
        {
            if (index >= 0 && index < document.Elements.Count)
            {
                XamlElement element = document.Elements[index];
                states.Add(new HostViewState(XamlTextQueries.PathOf(element), element.LocalName, kind, "true", null));
            }
        }

        foreach ((int index, object instance) in load.Objects.OrderBy(o => o.Key))
        {
            switch (instance)
            {
                case Shell shell:
                    if (!chosenOnly || !ShowsFirst(shell))
                    {
                        Add(indexOf(shell.CurrentItem?.CurrentItem?.CurrentItem), ShownKind);
                    }

                    if (shell.FlyoutBehavior == FlyoutBehavior.Flyout && shell.FlyoutIsPresented)
                    {
                        Add(index, FlyoutOpenKind);
                    }

                    break;
                case TabbedPage tabbed:
                    if (!chosenOnly || tabbed.CurrentPage != tabbed.Children.FirstOrDefault())
                    {
                        Add(indexOf(tabbed.CurrentPage), ShownKind);
                    }

                    break;
                case FlyoutPage { IsPresented: true } flyout when ((IFlyoutPageController)flyout).CanChangeIsPresented:
                    Add(index, FlyoutOpenKind);
                    break;
            }
        }

        return [.. states.DistinctBy(s => (s.Path, s.Kind)).OrderBy(s => s.Path.Length)];
    }

    /// <summary>
    /// Shows the server's copy of the design-time view state (after a host restart) on this document and returns whether
    /// the view changed. Its paths belong to <paramref name="fromText"/> (null: this text); the elements are followed from
    /// there, and a state whose element is gone, was replaced or is no longer a ScrollView is dropped.
    /// </summary>
    /// <param name="states">The states.</param>
    /// <param name="fromText">The text the paths belong to, or null for this one.</param>
    /// <param name="layout">Lays the document out (a ScrollView scrolls within its laid-out content).</param>
    public bool ApplyViewState(IEnumerable<HostViewState> states, string? fromText, Action layout)
    {
        ArgumentNullException.ThrowIfNull(states);
        ArgumentNullException.ThrowIfNull(layout);
        XamlDocument document = Model.Document;
        XamlDocument from = document;
        if (fromText is not null && fromText != document.Text)
        {
            try
            {
                from = XamlDocument.Parse(fromText);
            }
            catch (XamlSyntaxException)
            {
                return false; // the paths belong to a text that cannot be read: nothing is shown
            }
        }

        Func<XamlElement, XamlElement?> follow = ReferenceEquals(from, document) ? e => e : XamlTextQueries.Follow(from, document);
        layout();
        bool changed = false;
        foreach (HostViewState state in states.OrderBy(s => s.Path.Length))
        {
            if (XamlTextQueries.AtPath(from, state.Path) is not { } old || follow(old) is not { } element
                || element.LocalName != state.Element || load.Objects.GetValueOrDefault(element.Index) is not { } instance)
            {
                continue;
            }

            switch (state.Kind)
            {
                case ScrollOffsetKind when instance is ScrollView view && ParseOffset(state.Value) is (double x, double y):
                    if (view.ScrollX != x || view.ScrollY != y)
                    {
                        _ = view.ScrollToAsync(x, y, animated: false);
                        changed = true;
                    }

                    break;
                case ShownKind:
                    changed |= Show(instance);
                    break;
                case FlyoutOpenKind when instance is Shell shell:
                    changed |= PageRootDesign.SetFlyoutOpen(shell, true);
                    break;
                case FlyoutOpenKind when instance is FlyoutPage page:
                    changed |= PageRootDesign.SetFlyoutOpen(page, true);
                    break;
            }
        }

        if (changed)
        {
            layout();
        }

        return changed;
    }

    // Whether a Shell shows the first content of the first section of its first item, as a load shows it.
    private static bool ShowsFirst(Shell shell) =>
        shell.CurrentItem is { } item && item == shell.Items.FirstOrDefault()
        && item.CurrentItem is { } section && section == item.Items.FirstOrDefault()
        && section.CurrentItem is { } content && content == section.Items.FirstOrDefault();

    // Shows a page root's content, section, item or page: the current one of the Shell or TabbedPage it is in.
    private static bool Show(object instance)
    {
        switch (instance)
        {
            case BaseShellItem item:
                return PageRootDesign.Show(item);
            case Page { Parent: ShellContent content }:
                return PageRootDesign.Show(content);
            case Page { Parent: TabbedPage tabbed } page when tabbed.CurrentPage != page:
                tabbed.CurrentPage = page;
                return true;
            default:
                return false;
        }
    }

    private static string FormatOffset(double x, double y) => string.Create(CultureInfo.InvariantCulture, $"{x:R},{y:R}");

    private static (double X, double Y)? ParseOffset(string value)
    {
        string[] parts = value.Split(',');
        return parts.Length == 2
            && double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double x)
            && double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double y)
            && double.IsFinite(x) && double.IsFinite(y) && x >= 0 && y >= 0
            ? (x, y)
            : null;
    }
}
