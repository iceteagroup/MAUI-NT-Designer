// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

namespace MauiNT.Designer.ProjectSystem;

/// <summary>What the designer needs to load a project's code, read by a design-time build.</summary>
public sealed record ProjectInfo
{
    /// <summary>Gets the project file.</summary>
    public required string ProjectPath { get; init; }

    /// <summary>Gets the project's output assembly (it exists only after the project was built).</summary>
    public required string TargetPath { get; init; }

    /// <summary>Gets the project's assembly name.</summary>
    public required string AssemblyName { get; init; }

    /// <summary>Gets the target framework.</summary>
    public required string TargetFramework { get; init; }

    /// <summary>
    /// Gets the assemblies the project copies to its output folder itself (references, packages, project references;
    /// not satellite assemblies, which go to a culture folder).
    /// </summary>
    public required IReadOnlyList<string> CopyLocalPaths { get; init; }

    /// <summary>
    /// Gets every runtime file the project copies to its output, for this platform, with the folder under the output it
    /// goes to: assemblies, satellite assemblies (<c>fr/</c>) and native libraries; the runtime-specific files of the best
    /// matching runtime go to the output folder itself, as a runtime-specific build puts them.
    /// </summary>
    public IReadOnlyList<CopyLocalFile> CopyLocalFiles { get; init; } = [];

    /// <summary>Gets the application definition (App.xaml), whose resources every document can use, if any.</summary>
    public string? ApplicationDefinition { get; init; }
}

/// <summary>A runtime file a project copies to its output.</summary>
/// <param name="Path">The file.</param>
/// <param name="SubDirectory">The folder under the output it goes to (<c>fr/</c>), or empty for the output folder.</param>
public sealed record CopyLocalFile(string Path, string SubDirectory);

/// <summary>The result of a design-time build: the project information, or the errors that prevented it.</summary>
/// <param name="Project">The project information, when the build succeeded.</param>
/// <param name="Errors">Errors for people (MSBuild messages, never file contents).</param>
public sealed record DesignTimeBuildResult(ProjectInfo? Project, IReadOnlyList<string> Errors);
