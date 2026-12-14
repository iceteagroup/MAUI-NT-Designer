// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using MauiNT.Designer.Core.Hosting;
using MauiNT.Designer.Extensibility.PropertyEditing;
using MauiNT.Designer.Model;

namespace MauiNT.Designer.SurfaceHost;

/// <summary>The property editors of a document's elements (Phase 7, 16d): MAUI NT views the editor surfaces show.</summary>
internal sealed partial class HostDesign
{
    /// <summary>
    /// Creates the editor of a property: the <see cref="PropertyValueEditorAttribute"/> on the property, else on the
    /// property's type (a dialog editor's content, else the inline editor). With
    /// <see cref="HostDocumentPaths.ExtendedEditorPrefix"/> it is the extended part of an
    /// <see cref="ExtendedPropertyValueEditor"/>; with <see cref="HostDocumentPaths.CategoryEditorPrefix"/> a category
    /// editor of the element (Phase 16d). Returns null when there is none; names the editor's type (its provider).
    /// </summary>
    public View? CreateEditor(int index, string property, ItemTypeCatalog? catalog, out Type? provider) => CreateEditor(index, property, catalog, out provider, out _);

    /// <summary>
    /// Creates the editor of a property as <see cref="CreateEditor(int, string, ItemTypeCatalog?, out Type?)"/> does, and
    /// names the dialog it is shown in (M7): a dialog editor's <see cref="DialogPropertyValueEditor.Title"/>, else null.
    /// </summary>
    public View? CreateEditor(int index, string property, ItemTypeCatalog? catalog, out Type? provider, out string? title)
    {
        provider = null;
        title = null;
        XamlModelItem item = Model.ItemAt(index);
        if (catalog is not null)
        {
            // What "Add another item" offers (Phase 16e), as Visual Studio's Select Object.
            Context.Services.Publish(catalog);
        }

        if (property.StartsWith(HostDocumentPaths.CategoryEditorPrefix, StringComparison.Ordinal))
        {
            return PropertyGrid.CreateCategoryEditor(item, Features, property[HostDocumentPaths.CategoryEditorPrefix.Length..], out provider);
        }

        bool extended = property.StartsWith(HostDocumentPaths.ExtendedEditorPrefix, StringComparison.Ordinal);
        if (extended)
        {
            property = property[HostDocumentPaths.ExtendedEditorPrefix.Length..];
        }

        Type? editorType = PropertyGrid.EditorType(item, Features, property, item.ItemType.GetProperty(property)?.PropertyType);
        if (editorType is null || (extended && !typeof(ExtendedPropertyValueEditor).IsAssignableFrom(editorType)))
        {
            return null;
        }

        provider = editorType;
        try
        {
            var editor = (PropertyValueEditor)Activator.CreateInstance(editorType)!;
            var value = new PropertyValue(item.Properties[property]);
            return editor switch
            {
                ExtendedPropertyValueEditor x when extended => x.CreateExtendedEditor(value),
                DialogPropertyValueEditor dialog => Titled(dialog, out title).CreateDialogContent(value),
                _ => editor.CreateInlineEditor(value),
            };
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            Features.ReportFailure(editorType, e is System.Reflection.TargetInvocationException { InnerException: { } inner } ? inner : e);
            return null;
        }
    }

    private static DialogPropertyValueEditor Titled(DialogPropertyValueEditor dialog, out string? title)
    {
        title = string.IsNullOrWhiteSpace(dialog.Title) ? null : dialog.Title;
        return dialog;
    }
}
