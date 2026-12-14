// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using Microsoft.Build.Locator;

namespace MauiNT.Designer.ProjectSystem;

/// <summary>
/// Points this process at the MSBuild of the installed .NET SDK. Must run before any MSBuild type is loaded, so
/// this class mentions none in its signatures and <see cref="DesignTimeBuild"/> calls it first.
/// </summary>
public static class MSBuildRegistration
{
    private static readonly Lock Gate = new();
    private static string? msbuildPath;

    /// <summary>Gets the path of the registered MSBuild, or null before registration.</summary>
    public static string? MSBuildPath => msbuildPath;

    // The variables MSBuildLocator sets in this process when it registers an SDK.
    private static readonly string[] LocatorVariables = ["MSBUILD_EXE_PATH", "MSBuildExtensionsPath", "MSBuildSDKsPath"];

    /// <summary>
    /// Keeps a child process from inheriting the MSBuild this process registered. On net10.0 that is the newest SDK
    /// the runtime can load (10.x), and a <c>dotnet build</c> run by another SDK (the one global.json picks) would
    /// still start that MSBuild's worker nodes through <c>MSBUILD_EXE_PATH</c>, mixing two SDKs in one build.
    /// </summary>
    /// <param name="info">The child's start information.</param>
    public static void ForgetIn(System.Diagnostics.ProcessStartInfo info)
    {
        ArgumentNullException.ThrowIfNull(info);
        foreach (string name in LocatorVariables)
        {
            info.Environment.Remove(name);
        }
    }

    /// <summary>Registers the newest installed .NET SDK's MSBuild once per process.</summary>
    /// <returns>The MSBuild directory.</returns>
    /// <exception cref="InvalidOperationException">No .NET SDK was found.</exception>
    public static string EnsureRegistered()
    {
        lock (Gate)
        {
            if (msbuildPath is not null)
            {
                return msbuildPath;
            }

            if (MSBuildLocator.IsRegistered)
            {
                msbuildPath = "(registered by the host process)";
                return msbuildPath;
            }

            VisualStudioInstance? sdk = MSBuildLocator.QueryVisualStudioInstances()
                .OrderByDescending(i => i.Version)
                .FirstOrDefault();
            if (sdk is null)
            {
                throw new InvalidOperationException("No .NET SDK was found. The designer needs the .NET SDK to read projects (dotnet --list-sdks).");
            }

            MSBuildLocator.RegisterInstance(sdk);
            msbuildPath = sdk.MSBuildPath;
            return msbuildPath;
        }
    }
}
