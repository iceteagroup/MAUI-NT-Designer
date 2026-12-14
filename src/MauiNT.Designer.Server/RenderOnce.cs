// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Diagnostics;
using MauiNT.Designer.Core.Hosting;
using MauiNT.Designer.ProjectSystem;
using MauiNT.Designer.Server.SurfaceHost;

namespace MauiNT.Designer.Server;

/// <summary>
/// <c>--render-out</c>: renders a document once with the same renderer as the live surface and writes the pixels to
/// a file. The end-to-end tests compare it with a screenshot of the web client, pixel for pixel. MAUI NT runs only in
/// the surface host, so the server runs the host with the same arguments and passes its output through.
/// </summary>
internal static class RenderOnce
{
    public static async Task<int> RunAsync(ServerOptions options, string output)
    {
        var info = SurfaceHostProcess.HostStartInfo();
        info.RedirectStandardInput = info.RedirectStandardOutput = info.RedirectStandardError = false;
        info.ArgumentList.Add("--render-out");
        info.ArgumentList.Add(output);
        info.ArgumentList.Add("--file");
        info.ArgumentList.Add(options.File!);
        info.ArgumentList.Add("--render-scale");
        info.ArgumentList.Add(options.RenderScale.ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (options.RenderSize is (double width, double height))
        {
            info.ArgumentList.Add("--render-size");
            info.ArgumentList.Add(FormattableString.Invariant($"{width}x{height}"));
        }

        // The MAUI preview (M5), in the environment the live surface host gets it in.
        if (options.RenderPreview is { } preview && Editing.Preview.Change(Editing.Preview.Defaults, preview).Settings is { } settings)
        {
            foreach ((string name, string? value) in Editing.Preview.Environment(settings))
            {
                if (value is null)
                {
                    info.Environment.Remove(name);
                }
                else
                {
                    info.Environment[name] = value;
                }
            }
        }

        // With --project, the host renders with the project's assembly and App.xaml, as the live surface does.
        string? manifestPath = null;
        if (options.Project is { } project)
        {
            DesignTimeBuildResult result = await DesignTimeBuild.RunAsync(project, "Debug");
            if (result.Project is { } info2 && File.Exists(info2.TargetPath))
            {
                manifestPath = Path.Combine(Path.GetTempPath(), $"mauint-designer-render-{Guid.NewGuid():N}.json");
                await File.WriteAllTextAsync(manifestPath, HostChannel.Serialize(SurfaceHost.SurfaceHostManager.ManifestOf(info2)));
                info.ArgumentList.Add("--manifest");
                info.ArgumentList.Add(manifestPath);
            }
            else
            {
                Console.Error.WriteLine(result.Project is null
                    ? $"warning: the project could not be read: {string.Join("; ", result.Errors)}"
                    : "warning: the project has not been built; rendering without its assembly.");
            }
        }

        try
        {
            using Process process = Process.Start(info) ?? throw new InvalidOperationException("The surface host did not start.");
            await process.WaitForExitAsync();
            return process.ExitCode;
        }
        finally
        {
            if (manifestPath is not null)
            {
                File.Delete(manifestPath);
            }
        }
    }
}
