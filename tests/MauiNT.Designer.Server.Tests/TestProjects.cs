// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Diagnostics;

namespace MauiNT.Designer.Server.Tests;

/// <summary>
/// Copies of the samples/ projects that tests edit and build: under artifacts/test-projects/, with build files that
/// import samples/' own, so a copy builds against MAUI NT as the sample does (the MAUI-NT checkout or package,
/// eng/MauiNt.props).
/// </summary>
internal static class TestProjects
{
    /// <summary>
    /// Copies a sample's top-level files into a new folder, with its design assembly's project (Design/) when
    /// <paramref name="withDesign"/>; returns the folder.
    /// </summary>
    public static string Copy(string sample, string prefix = "", bool withDesign = false)
    {
        string samples = Path.Combine(Golden.RepoRoot, "samples");
        string source = Path.Combine(samples, sample);
        string target = Path.Combine(Golden.RepoRoot, "artifacts", "test-projects", prefix + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(target);
        foreach (string file in Directory.GetFiles(source).Where(f => Path.GetExtension(f) is ".cs" or ".csproj" or ".xaml" or ".png"))
        {
            File.Copy(file, Path.Combine(target, Path.GetFileName(file)));
        }

        string design = Path.Combine(source, "Design");
        if (withDesign && Directory.Exists(design))
        {
            Directory.CreateDirectory(Path.Combine(target, "Design"));
            foreach (string file in Directory.GetFiles(design).Where(f => Path.GetExtension(f) is ".cs" or ".csproj" or ".svg" or ".png"))
            {
                File.Copy(file, Path.Combine(target, "Design", Path.GetFileName(file)));
            }
        }

        foreach (string name in new[] { "Directory.Build.props", "Directory.Build.targets", "Directory.Packages.props" })
        {
            File.WriteAllText(Path.Combine(target, name), $"<Project>\n  <Import Project=\"{Path.Combine(samples, name)}\" />\n</Project>\n");
        }

        File.Copy(Path.Combine(samples, "nuget.config"), Path.Combine(target, "nuget.config"));
        return target;
    }

    /// <summary>
    /// Builds a project (Debug), failing the test with the build's output when it fails. <paramref name="referencesBuilt"/>
    /// skips building MAUI-NT's projects again, once a build of the same configuration has.
    /// </summary>
    public static async Task BuildAsync(string project, bool referencesBuilt = false)
    {
        // One build at a time across test processes: the net10.0 and net11.0 runs of these tests go in parallel, and
        // two builds of MAUI-NT's projects into the same output folders wait on each other's files for many minutes.
        using FileStream gate = await LockAsync(Path.Combine(Golden.RepoRoot, "artifacts", "test-projects", ".build.lock"));

        // No build server or reused MSBuild node: either would inherit the redirected output and keep it open, so the
        // reads below would wait for it to exit.
        var info = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        info.Environment["MSBUILDDISABLENODEREUSE"] = "1";
        info.Environment["DOTNET_CLI_USE_MSBUILD_SERVER"] = "0";
        MauiNT.Designer.ProjectSystem.MSBuildRegistration.ForgetIn(info); // on net10.0 it points at SDK 10's MSBuild
        foreach (string arg in new[] { "build", project, "-c", "Debug", "-nologo", "-v:q", "-nodeReuse:false", "-p:UseSharedCompilation=false" })
        {
            info.ArgumentList.Add(arg);
        }

        if (referencesBuilt)
        {
            info.ArgumentList.Add("-p:BuildProjectReferences=false");
        }

        using var process = Process.Start(info)!;
        Task<string> output = process.StandardOutput.ReadToEndAsync();
        Task<string> errors = process.StandardError.ReadToEndAsync();
        using (var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(10)))
        {
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                process.Kill(entireProcessTree: true);
                Assert.Fail($"dotnet build {project} did not finish in 10 minutes.");
            }
        }

        Assert.True(process.ExitCode == 0, $"dotnet build failed:\n{await output}\n{await errors}");
    }

    // An exclusive lock on a file, waited for (up to 30 minutes); released when the stream is disposed.
    private static async Task<FileStream> LockAsync(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var waited = Stopwatch.StartNew();
        while (true)
        {
            try
            {
                return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException) when (waited.Elapsed < TimeSpan.FromMinutes(30))
            {
                await Task.Delay(500);
            }
        }
    }

    /// <summary>Deletes a copy, leaving it when a process still holds a file.</summary>
    public static void Delete(string folder)
    {
        try
        {
            Directory.Delete(folder, recursive: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }
}
