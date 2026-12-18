// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Buffers.Binary;
using System.Globalization;
using MauiNT.Designer.Core.Hosting;
using MauiNT.Designer.Core.Rendering;

namespace MauiNT.Designer.SurfaceHost;

/// <summary>
/// <c>--render-out &lt;file&gt; --file &lt;xaml|sample:name&gt; [--render-scale s] [--render-size WxH]</c>: renders a document
/// once with the live surface's renderer and writes the pixels as raw BGRA (a 12-byte header: "BGRA", width, height).
/// The end-to-end tests compare it with a screenshot of the web client; <c>.png</c> output is for people.
/// </summary>
internal static class RenderOnce
{
    public static async Task<int> RunAsync(string[] args)
    {
        // The result line is this command's output: what the project's code writes to the console goes to stderr.
        TextWriter result = Console.Out;
        Console.SetOut(Console.Error);
        string? output = null, file = null, manifest = null;
        double scale = 1;
        (double Width, double Height)? size = null;
        for (int i = 0; i < args.Length - 1; i += 2)
        {
            switch (args[i])
            {
                case "--render-out":
                    output = args[i + 1];
                    break;
                case "--file":
                    file = args[i + 1];
                    break;
                case "--manifest":
                    manifest = args[i + 1];
                    break;
                case "--render-scale":
                    scale = double.Parse(args[i + 1], CultureInfo.InvariantCulture);
                    break;
                case "--render-size":
                    string[] parts = args[i + 1].Split('x');
                    size = (double.Parse(parts[0], CultureInfo.InvariantCulture), double.Parse(parts[1], CultureInfo.InvariantCulture));
                    break;
                default:
                    Console.Error.WriteLine($"error: unknown option {args[i]}");
                    return 2;
            }
        }

        if (output is null || file is null)
        {
            Console.Error.WriteLine("error: --render-out needs --file.");
            return 2;
        }

        if (manifest is not null)
        {
            foreach (HostDiagnostic problem in await SurfaceHostMain.LoadProjectAsync(manifest))
            {
                Console.Error.WriteLine($"warning: {problem.Message}");
            }
        }

        MauiUi ui = await MauiUi.StartAsync();
        (PixelBuffer? buffer, string? error, string[] problems) = await ui.InvokeAsync(() =>
        {
            (SurfaceHostMain.HostSurface? surface, string? openError) = SurfaceHostMain.Open(ui, Path.GetFullPath(file) is var full && file.StartsWith("sample:", StringComparison.Ordinal) ? file : full);
            if (surface is null)
            {
                return ((PixelBuffer?)null, openError, Array.Empty<string>());
            }

            if (size is (double w, double h) && surface.Renderer.Host.Root?.VirtualWindow is Window window)
            {
                // Laid out at the size asked for (F-22), not drawn at the root's size and cropped or padded to it: a
                // previewed device's page shows its bottom (a Shell's tab bar) at the bottom of the shot.
                window.Width = w;
                window.Height = h;
                surface.Renderer.UpdateLayout();
            }

            (double width, double height) = size ?? surface.Renderer.RootSize;
            PixelBuffer pixels = surface.Renderer.Render(new RenderViewport
            {
                Zoom = scale,
                Dpr = 1,
                ScrollX = 0,
                ScrollY = 0,
                Width = width * scale,
                Height = height * scale,
            });
            return (pixels, null, surface.Load.Diagnostics.Select(d => $"{d.Line}:{d.Column} {d.Message}").ToArray());
        });
        foreach (string problem in problems)
        {
            Console.Error.WriteLine($"warning: {problem}");
        }

        if (buffer is null)
        {
            Console.Error.WriteLine($"error: {error}");
            return 2;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output))!);
        if (output.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
        {
            await File.WriteAllBytesAsync(output, Png.FromPremultipliedBgra(buffer.Pixels, buffer.Width, buffer.Height));
        }
        else
        {
            byte[] header = new byte[12];
            "BGRA"u8.CopyTo(header);
            BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(4), (uint)buffer.Width);
            BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(8), (uint)buffer.Height);
            await using FileStream stream = File.Create(output);
            await stream.WriteAsync(header);
            await stream.WriteAsync(buffer.Pixels);
        }

        await result.WriteLineAsync($"{buffer.Width}x{buffer.Height} -> {output}");
        await result.FlushAsync();
        return 0;
    }
}
