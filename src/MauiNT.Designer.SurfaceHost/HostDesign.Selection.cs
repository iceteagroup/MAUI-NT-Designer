// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using MauiNT.Designer.Core.Hosting;
using MauiNT.Designer.Extensibility.Interaction;
using MauiNT.Designer.Extensibility.Model;
using MauiNT.Designer.Model;

namespace MauiNT.Designer.SurfaceHost;

/// <summary>Selection behaviors: design-time views that follow the selection (a ScrollView bringing it into view).</summary>
internal sealed partial class HostDesign
{
    /// <summary>
    /// Runs the selection behaviors of the selected element and its ancestors (Phase 16e: only when the primary selection
    /// changed, so a refresh keeps what the user scrolled). They change the live view only, never the source.
    /// </summary>
    /// <param name="index">The primary selection, or -1.</param>
    /// <param name="failures">The extension failures while they ran, or null.</param>
    /// <returns>Whether a behavior changed the live view.</returns>
    public bool RunSelectionBehaviors(int index, out HostDiagnostic[]? failures)
    {
        failures = null;
        if (index < 0 || index >= Model.Document.Elements.Count)
        {
            return false;
        }

        var reported = new List<FeatureFailure>();
        Features.Failed += reported.Add;
        try
        {
            bool changed = false;
            XamlModelItem selected = Model.ItemAt(index);
            for (ModelItem? owner = selected; owner is not null; owner = owner.Parent)
            {
                foreach (SelectionBehavior behavior in Features.Get<SelectionBehavior>(owner.ItemType))
                {
                    try
                    {
                        changed |= behavior.OnSelectionWithin(owner, selected);
                    }
                    catch (Exception e)
                    {
                        Features.ReportFailure(behavior.GetType(), e);
                    }
                }
            }

            failures = Failures(reported);
            return changed;
        }
        finally
        {
            Features.Failed -= reported.Add;
        }
    }
}
