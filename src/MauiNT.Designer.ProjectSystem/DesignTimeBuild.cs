// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Runtime.CompilerServices;

namespace MauiNT.Designer.ProjectSystem;

/// <summary>
/// Runs an MSBuild design-time build (no compilation) of an SDK-style project and reads its output path and the
/// runtime files it copies locally. Uses the installed SDK's MSBuild through <see cref="MSBuildRegistration"/>.
/// </summary>
public static class DesignTimeBuild
{
    private static readonly SemaphoreSlim Gate = new(1, 1);

    /// <summary>Runs the design-time build.</summary>
    /// <param name="projectPath">The project file.</param>
    /// <param name="configuration">The configuration (Debug or Release).</param>
    /// <param name="cancellationToken">Cancels waiting for an earlier build.</param>
    /// <returns>The project information or the errors.</returns>
    public static async Task<DesignTimeBuildResult> RunAsync(string projectPath, string configuration = "Debug", CancellationToken cancellationToken = default)
    {
        if (!File.Exists(projectPath))
        {
            return new DesignTimeBuildResult(null, [$"The project '{projectPath}' does not exist."]);
        }

        // MSBuild's BuildManager runs one build at a time per process.
        await Gate.WaitAsync(cancellationToken);
        try
        {
            return await Task.Run(() => Build(Path.GetFullPath(projectPath), configuration), CancellationToken.None);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            // No SDK to register, an MSBuild that throws something other than a project error, a logger that fails: the
            // project cannot be read, which documents report; it must not end the server.
            return new DesignTimeBuildResult(null, [$"The design-time build failed: {e.Message}"]);
        }
        finally
        {
            Gate.Release();
        }
    }

    /// <summary>Gets or sets work run before each design-time build (tests only: a build that throws).</summary>
    internal static Action? BuildHook { get; set; }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static DesignTimeBuildResult Build(string projectPath, string configuration)
    {
        BuildHook?.Invoke();
        MSBuildRegistration.EnsureRegistered();
        return BuildRegistered(projectPath, configuration);
    }

    // Kept separate so no MSBuild type is loaded before MSBuildRegistration ran.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static DesignTimeBuildResult BuildRegistered(string projectPath, string configuration) =>
        MSBuildDesignTimeBuild.Build(projectPath, configuration);
}
