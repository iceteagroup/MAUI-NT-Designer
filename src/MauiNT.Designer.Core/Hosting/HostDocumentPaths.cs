// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

namespace MauiNT.Designer.Core.Hosting;

/// <summary>The kinds of document paths the server opens in the surface host, besides .xaml files and samples.</summary>
public static class HostDocumentPaths
{
    /// <summary>A property editor streamed like a surface: <c>editor:&lt;document&gt;:&lt;element&gt;:&lt;property&gt;</c>.</summary>
    public const string EditorPrefix = "editor:";

    /// <summary>A control type of the project: <c>type:Namespace.Class</c>.</summary>
    public const string TypePrefix = "type:";

    /// <summary>The property name of an extended editor (a design assembly's own editor for a property).</summary>
    public const string ExtendedEditorPrefix = "@extended:";

    /// <summary>The property name of a category editor.</summary>
    public const string CategoryEditorPrefix = "@category:";
}
