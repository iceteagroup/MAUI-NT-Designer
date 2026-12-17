// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using MauiNT.Designer.Core.Hosting;
using MauiNT.Designer.Extensibility.Interaction;
using MauiNT.Designer.Extensibility.Model;
using MauiNT.Designer.Model;
using GridTracks = MauiNT.Designer.Design.GridTracks;
using Selection = MauiNT.Designer.Extensibility.Selection;

namespace MauiNT.Designer.SurfaceHost;

/// <summary>
/// M4: a Grid's rows and columns (the rails' <c>grid/track</c>), smart tags (the <see cref="ActionProvider"/>s of an
/// element) and the context menu entries of designer extensions (<see cref="ContextMenuProvider"/>s). Extension code
/// runs isolated: a provider that throws is reported (and disabled after <see cref="FeatureHost.FailureLimit"/>
/// failures), and what a command changed before it threw is reverted.
/// </summary>
internal sealed partial class HostDesign
{
    // ------------------------------------------------------------ Grid tracks

    // A rail gesture or a rail menu command: one undo step.
    private CommandResult GridTrack(HostEdit edit)
    {
        HostTrack t = edit.Track ?? throw new ArgumentException("A Grid track edit needs its track.");
        string description = t.Action switch
        {
            "insert" or "insertBefore" or "insertAfter" => "Add ",
            "remove" or "delete" => "Remove ",
            "moveBefore" or "moveAfter" => "Move ",
            "setKind" => "Change size of ",
            _ => "Resize ",
        } + (t.Rows ? "row" : "column");
        return InScope(description, [Model.ItemAt(edit.Target ?? -1)], items =>
        {
            ModelItem grid = items[0];
            if (!typeof(Grid).IsAssignableFrom(grid.ItemType))
            {
                throw new ArgumentException($"{grid.ItemType.Name} is not a Grid.");
            }

            switch (t.Action)
            {
                case "insert":
                    GridTracks.Insert(grid, t.Rows, t.Position);
                    break;
                case "insertBefore":
                case "insertAfter":
                    GridTracks.InsertAt(grid, t.Rows, t.Index, after: t.Action == "insertAfter");
                    break;
                case "remove":
                case "delete":
                    GridTracks.Remove(grid, t.Rows, t.Index);
                    break;
                case "moveBefore":
                case "moveAfter":
                    GridTracks.Move(grid, t.Rows, t.Index, t.Action == "moveAfter" ? 1 : -1);
                    break;
                case "setKind":
                    GridTracks.SetSizeKind(grid, t.Rows, t.Index, t.SizeKind ?? string.Empty);
                    break;
                case "resize":
                    GridTracks.Resize(grid, t.Rows, t.Index, t.Size);
                    break;
                default:
                    throw new ArgumentException($"'{t.Action}' is not a Grid track action.");
            }
        });
    }

    // ------------------------------------------------------------ smart tags

    /// <summary>Whether an element has smart-tag actions.</summary>
    public bool HasActions(int index) =>
        index >= 0 && index < Model.Document.Elements.Count && Features.Get<ActionProvider>(Model.ItemAt(index).ItemType).Count > 0;

    /// <summary>
    /// The snap lines an element's <see cref="SnapLineProvider"/>s declare, most specific first, or null for none. Only
    /// the first baseline counts. A provider that throws is reported and its lines left out.
    /// </summary>
    public HostSnapLine[]? SnapLines(int index)
    {
        if (index < 0 || index >= Model.Document.Elements.Count)
        {
            return null;
        }

        ModelItem item = Model.ItemAt(index);
        IReadOnlyList<SnapLineProvider> providers = Features.Get<SnapLineProvider>(item.ItemType);
        if (providers.Count == 0)
        {
            return null;
        }

        var lines = new List<HostSnapLine>();
        bool baseline = false;
        foreach (SnapLineProvider provider in providers)
        {
            try
            {
                foreach (SnapLine line in provider.GetSnapLines(item)?.ToArray() ?? [])
                {
                    if (line is null || (line.Type == SnapLineType.Baseline && baseline))
                    {
                        continue;
                    }

                    baseline |= line.Type == SnapLineType.Baseline;
                    lines.Add(new HostSnapLine { Type = line.Type.ToString().ToLowerInvariant(), Offset = line.Offset });
                }
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                Features.ReportFailure(provider.GetType(), e);
            }
        }

        return lines.Count == 0 ? null : [.. lines];
    }

    /// <summary>The smart-tag entries of an element: every action provider's, most specific first.</summary>
    public HostResponse Actions(long id, int index)
    {
        if (index < 0 || index >= Model.Document.Elements.Count)
        {
            throw new ArgumentException("The element is not in the document.");
        }

        var failures = new List<FeatureFailure>();
        Features.Failed += failures.Add;
        try
        {
            var actions = new List<HostAction>();
            foreach ((DesignerAction action, string actionId) in ActionsOf(Model.ItemAt(index)))
            {
                string kind = action switch
                {
                    DesignerActionMethod => "method",
                    DesignerActionProperty => "property",
                    DesignerActionHeader => "header",
                    _ => "text",
                };
                actions.Add(new HostAction(actionId, kind, action.DisplayName, action.Category, action.Description, (action as DesignerActionProperty)?.Property.ToString()));
            }

            return new HostResponse { Id = id, Ok = true, Actions = [.. actions], Failures = Failures(failures) };
        }
        finally
        {
            Features.Failed -= failures.Add;
        }
    }

    // The actions of every provider of the element's type with their ids ("provider:action"); a provider that throws
    // adds none.
    private List<(DesignerAction Action, string Id)> ActionsOf(XamlModelItem item)
    {
        var result = new List<(DesignerAction, string)>();
        IReadOnlyList<ActionProvider> providers = Features.Get<ActionProvider>(item.ItemType);
        for (int p = 0; p < providers.Count; p++)
        {
            ActionProvider provider = providers[p];
            try
            {
                int a = 0;
                foreach (DesignerAction action in provider.GetActions(item).ToArray())
                {
                    result.Add((action, $"{p}:{a++}"));
                }
            }
            catch (Exception e)
            {
                Features.ReportFailure(provider.GetType(), e);
            }
        }

        return result;
    }

    // Runs a smart-tag command in one editing scope (one undo step); reverted and reported when it throws.
    private CommandResult InvokeAction(int index, string actionId)
    {
        XamlModelItem item = Model.ItemAt(index);
        (DesignerAction action, _) = ActionsOf(item).FirstOrDefault(a => a.Id == actionId);
        if (action is not DesignerActionMethod method)
        {
            throw new ArgumentException($"'{actionId}' is not a command of {item.ItemType.Name}.");
        }

        ModelCommit? commit = null;
        void OnCommit(ModelCommit c) => commit = c;
        Model.Committed += OnCommit;
        Selection before = Model.Context.Items.GetValue<Selection>();
        try
        {
            using ModelEditingScope scope = Model.BeginEdit(method.DisplayName);
            try
            {
                method.Invoke(item);
            }
            catch (Exception e)
            {
                // Extension code: reverted and reported against its provider; the session goes on.
                Features.ReportFailure(ProviderOf<ActionProvider>(item, actionId) ?? typeof(DesignerActionMethod), e);
                Model.Context.Items.SetValue(before);
                return new CommandResult(null, [index]);
            }

            scope.Complete();
        }
        finally
        {
            Model.Committed -= OnCommit;
        }

        return new CommandResult(commit, SelectionAfter(before, item.IsAttached ? [item.Element.Index] : []));
    }

    // What a command selected (the Selection context item it set: the tab it added, M6), else what it ran on.
    private int[] SelectionAfter(Selection before, int[] otherwise)
    {
        Selection after = Model.Context.Items.GetValue<Selection>();
        if (ReferenceEquals(after, before))
        {
            return otherwise;
        }

        int[] chosen = [.. after.SelectedObjects.OfType<XamlModelItem>().Where(i => i.IsAttached).Select(i => i.Element.Index)];
        return chosen.Length > 0 ? chosen : otherwise;
    }

    // The type of the provider an action or menu entry id ("provider:entry") comes from.
    private Type? ProviderOf<TFeature>(XamlModelItem item, string id)
        where TFeature : FeatureProvider
    {
        IReadOnlyList<TFeature> providers = Features.Get<TFeature>(item.ItemType);
        return int.TryParse(id.AsSpan(0, Math.Max(0, id.IndexOf(':', StringComparison.Ordinal))), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int p)
            && p < providers.Count ? providers[p].GetType() : null;
    }

    // ------------------------------------------------------------ context menu entries of extensions

    /// <summary>
    /// The context menu entries of the selection's <see cref="ContextMenuProvider"/>s (those of the primary selection's
    /// type, most specific first), flattened in menu order with their submenu's id.
    /// </summary>
    public HostResponse MenuItems(long id, int[] indexes)
    {
        var failures = new List<FeatureFailure>();
        Features.Failed += failures.Add;
        try
        {
            HostMenuItem[] items = [.. MenuOf(indexes).Select(m => new HostMenuItem(m.Id, m.Parent, m.Action.Title, m.Enabled, m.Action.Checked, m.Action.DesignerCommand, m.BuiltIn))];
            return new HostResponse { Id = id, Ok = true, MenuItems = items, Failures = Failures(failures) };
        }
        finally
        {
            Features.Failed -= failures.Add;
        }
    }

    private List<(MenuAction Action, string Id, string? Parent, bool Enabled, bool BuiltIn)> MenuOf(int[] indexes)
    {
        var result = new List<(MenuAction, string, string?, bool, bool)>();
        XamlModelItem[] selection = [.. indexes.Where(i => i >= 0 && i < Model.Document.Elements.Count).Select(Model.ItemAt)];
        if (selection.Length == 0)
        {
            return result;
        }

        IReadOnlyList<ContextMenuProvider> providers = Features.Get<ContextMenuProvider>(selection[0].ItemType);
        for (int p = 0; p < providers.Count; p++)
        {
            ContextMenuProvider provider = providers[p];
            bool builtIn = provider.GetType().Assembly == typeof(MauiNT.Designer.Design.BuiltInMetadata).Assembly;
            var entries = new List<(MenuAction, string, string?, bool, bool)>();
            try
            {
                int a = 0;
                foreach (MenuAction action in provider.GetItems(selection).ToArray())
                {
                    Add(entries, action, $"{p}:{a++}", null, builtIn);
                }
            }
            catch (Exception e)
            {
                // A provider that fails adds nothing (not half its entries).
                Features.ReportFailure(provider.GetType(), e);
                continue;
            }

            result.AddRange(entries);
        }

        return result;

        static void Add(List<(MenuAction, string, string?, bool, bool)> list, MenuAction action, string id, string? parent, bool builtIn)
        {
            list.Add((action, id, parent, action.Enabled, builtIn));
            int c = 0;
            foreach (MenuAction child in action.Children.ToArray())
            {
                Add(list, child, $"{id}/{c++}", id, builtIn);
            }
        }
    }

    // Runs an entry's Execute on the selection in one editing scope (one undo step); what it changed is reverted and
    // reported when it throws, as for a smart-tag command.
    private CommandResult RunMenuItem(int[] indexes, string itemId)
    {
        List<(MenuAction Action, string Id, string? Parent, bool Enabled, bool BuiltIn)> all = MenuOf(indexes);
        (MenuAction action, _, _, _, _) = all.FirstOrDefault(m => m.Id == itemId);
        if (action is null)
        {
            throw new ArgumentException($"'{itemId}' is not a context menu entry of the selection.");
        }

        if (!IsEnabled(itemId) || action.Children.Count > 0 || action.DesignerCommand is not null)
        {
            throw new ArgumentException($"'{action.Title}' cannot be run.");
        }

        XamlModelItem[] items = [.. indexes.Select(Model.ItemAt)];
        ModelCommit? commit = null;
        void OnCommit(ModelCommit c) => commit = c;
        Model.Committed += OnCommit;
        Selection before = Model.Context.Items.GetValue<Selection>();
        try
        {
            using ModelEditingScope scope = Model.BeginEdit(action.Title);
            try
            {
                action.Execute([.. items]);
            }
            catch (Exception e)
            {
                Features.ReportFailure(action.GetType() == typeof(MenuAction) ? ProviderOf<ContextMenuProvider>(items[0], itemId) ?? typeof(ContextMenuProvider) : action.GetType(), e);
                Model.Context.Items.SetValue(before);
                return new CommandResult(null, indexes);
            }

            scope.Complete();
        }
        finally
        {
            Model.Committed -= OnCommit;
        }

        return new CommandResult(commit, SelectionAfter(before, [.. items.Where(i => i.IsAttached).Select(i => i.Element.Index)]));

        // An entry inside a disabled submenu is disabled too.
        bool IsEnabled(string id)
        {
            for (string? at = id; at is not null;)
            {
                var entry = all.First(m => m.Id == at);
                if (!entry.Enabled)
                {
                    return false;
                }

                at = entry.Parent;
            }

            return true;
        }
    }
}
