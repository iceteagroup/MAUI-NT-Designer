// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Reflection;

namespace MauiNT.Designer.ProjectSystem.Tests;

public sealed class DesignTimeBuildTests
{
    private static readonly string RepoRoot = typeof(DesignTimeBuildTests).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>().Single(a => a.Key == "RepoRoot").Value!;

    // samples/MauiNtApp, built against MAUI NT like the other samples (the MAUI-NT checkout or package, eng/MauiNt.props).
    [Fact]
    public async Task ReadsTargetPathAndRuntimeReferences()
    {
        string project = Path.Combine(RepoRoot, "samples", "MauiNtApp", "MauiNtApp.csproj");
        DesignTimeBuildResult result = await DesignTimeBuild.RunAsync(project, "Debug");
        Assert.True(result.Project is not null, string.Join("\n", result.Errors));
        ProjectInfo info = result.Project;
        Assert.Equal("MauiNtApp", info.AssemblyName);
        Assert.Equal("MauiNtApp.dll", Path.GetFileName(info.TargetPath));
        // The sample targets net10.0 and net11.0: the framework of the running .NET is designed.
        Assert.Equal($"net{Environment.Version.Major}.0", info.TargetFramework);
        Assert.Contains("Debug", info.TargetPath, StringComparison.Ordinal);

        // MAUI has no ApplicationDefinition: App.xaml is the MauiXaml file whose root is an Application.
        Assert.Equal("App.xaml", Path.GetFileName(info.ApplicationDefinition));

        // MAUI NT is a runtime reference of the project.
        Assert.Contains(info.CopyLocalPaths, p => Path.GetFileName(p) == "Microsoft.Maui.Controls.dll");
    }

    [Theory]
    [InlineData("net10.0;net11.0", "running")]
    [InlineData("net8.0-android;net9.0", "net9.0")]
    [InlineData("net8.0-android", "net8.0-android")]
    [InlineData("", null)]
    public void AMultiTargetedProjectIsDesignedWithOneFramework(string targetFrameworks, string? expected)
    {
        string running = $"net{Environment.Version.Major}.{Environment.Version.Minor}";
        Assert.Equal(expected == "running" ? running : expected, MSBuildDesignTimeBuild.ChooseTargetFramework(targetFrameworks));
    }

    [Fact]
    public void RuntimeSpecificFilesAreChosenForThisPlatform()
    {
        string rid = System.Runtime.InteropServices.RuntimeInformation.RuntimeIdentifier;
        string other = rid.StartsWith("win", StringComparison.Ordinal) ? "linux-x64" : "win-x64";
        CopyLocalFile[] selected = MSBuildDesignTimeBuild.SelectForThisPlatform(
        [
            ("/p/lib/A.dll", string.Empty),
            ("/p/runtimes/" + other + "/lib/net10.0/A.dll", "runtimes/" + other + "/lib/net10.0/"),
            ("/p/runtimes/" + rid + "/lib/net10.0/A.dll", "runtimes/" + rid + "/lib/net10.0/"),
            ("/p/lib/B.dll", string.Empty),
        ]);
        Assert.Equal([new("/p/lib/A.dll", ""), new("/p/lib/B.dll", ""), new("/p/runtimes/" + rid + "/lib/net10.0/A.dll", "")], selected);
    }

    // Satellite assemblies keep their culture folder (they share a file name), native libraries of the runtime are kept.
    [Fact]
    public void SatelliteAssembliesKeepTheirCultureAndNativeLibrariesTheirRuntime()
    {
        CopyLocalFile[] selected = MSBuildDesignTimeBuild.SelectForPlatform(
        [
            ("/p/lib/A.dll", string.Empty),
            ("/p/lib/fr/A.resources.dll", "fr\\"),
            ("/p/lib/de/A.resources.dll", "de/"),
            ("/p/runtimes/linux-x64/native/libe_sqlite3.so", "runtimes/linux-x64/native/"),
            ("/p/runtimes/linux-musl-x64/native/libe_sqlite3.so", "runtimes/linux-musl-x64/native/"),
            ("/p/runtimes/win-x64/native/e_sqlite3.dll", "runtimes/win-x64/native/"),
        ], "linux-x64");
        Assert.Equal(
            [new("/p/lib/A.dll", ""), new("/p/lib/de/A.resources.dll", "de/"), new("/p/lib/fr/A.resources.dll", "fr/"), new("/p/runtimes/linux-x64/native/libe_sqlite3.so", "")],
            selected);
    }

    [Theory]
    [InlineData("linux-x64", "linux-x64,linux,unix")]
    [InlineData("linux-musl-x64", "linux-musl-x64,linux-musl,linux-x64,linux,unix")]
    [InlineData("linux-musl-arm64", "linux-musl-arm64,linux-musl,linux-arm64,linux,unix")]
    [InlineData("osx-arm64", "osx-arm64,osx,unix")]
    [InlineData("win-x64", "win-x64,win")]
    public void RuntimeFallbacksFollowTheRuntimeGraph(string rid, string expected) =>
        Assert.Equal(expected.Split(','), MSBuildDesignTimeBuild.RuntimeFallbacks(rid));

    // A failure other than a project error (no SDK to register, MSBuild throwing) is the build's error, not an exception.
    [Fact]
    public async Task AnUnexpectedFailureIsAnErrorNotAnException()
    {
        string dir = Directory.CreateTempSubdirectory("designer-throwing-").FullName;
        string project = Path.Combine(dir, "Any.csproj");
        await File.WriteAllTextAsync(project, "<Project Sdk=\"Microsoft.NET.Sdk\" />");
        DesignTimeBuild.BuildHook = () => throw new InvalidOperationException("No .NET SDK was found.");
        try
        {
            DesignTimeBuildResult result = await DesignTimeBuild.RunAsync(project);
            Assert.Null(result.Project);
            Assert.Contains("No .NET SDK was found.", Assert.Single(result.Errors), StringComparison.Ordinal);
        }
        finally
        {
            DesignTimeBuild.BuildHook = null;
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task MissingProjectIsAnError()
    {
        DesignTimeBuildResult result = await DesignTimeBuild.RunAsync("/no/such/project.csproj");
        Assert.Null(result.Project);
        Assert.Contains("does not exist", Assert.Single(result.Errors), StringComparison.Ordinal);
    }

    [Fact]
    public async Task BrokenProjectReportsMSBuildErrors()
    {
        string dir = Directory.CreateTempSubdirectory("designer-broken-").FullName;
        try
        {
            string project = Path.Combine(dir, "Broken.csproj");
            await File.WriteAllTextAsync(project, "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup><Import Project=\"missing.targets\" /></Project>");
            DesignTimeBuildResult result = await DesignTimeBuild.RunAsync(project);
            Assert.Null(result.Project);
            Assert.Contains("missing.targets", string.Join("\n", result.Errors), StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
