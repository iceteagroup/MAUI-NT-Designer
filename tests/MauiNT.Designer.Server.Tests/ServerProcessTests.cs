// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Reflection;
using System.Text.Json;

namespace MauiNT.Designer.Server.Tests;

/// <summary>Runs the built server as a real process, as an IDE adapter would.</summary>
public sealed class ServerProcessTests : IDisposable
{
    private static readonly string ServerDll = typeof(ServerProcessTests).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>().Single(a => a.Key == "ServerDll").Value!;

    private readonly string clientDir;
    private readonly List<ServerProcess> processes = [];

    public ServerProcessTests()
    {
        clientDir = Directory.CreateTempSubdirectory("designer-client-").FullName;
        File.WriteAllText(Path.Combine(clientDir, "index.html"), "<!doctype html>");
    }

    [Fact]
    public async Task PrintsStartupJsonAsTheFirstLine()
    {
        ServerProcess server = Start("--host", "standalone", "--port", "0", "--no-browser", "--client-dir", clientDir);
        JsonElement startup = JsonDocument.Parse(await server.FirstLineAsync()).RootElement;
        int port = startup.GetProperty("port").GetInt32();
        Assert.InRange(port, 1, 65535);
        var url = new Uri(startup.GetProperty("url").GetString()!);
        Assert.Equal("127.0.0.1", url.Host);
        Assert.Equal(port, url.Port);
        Assert.Matches("^\\?token=[A-Za-z0-9_-]{43}$", url.Query);
    }

    [Fact]
    public async Task UsesTheTokenFromTheEnvironment()
    {
        ServerProcess server = Start(["--port", "0", "--no-browser", "--client-dir", clientDir], token: "host-token-0123456789abcdef");
        JsonElement startup = JsonDocument.Parse(await server.FirstLineAsync()).RootElement;
        Assert.EndsWith("?token=host-token-0123456789abcdef", startup.GetProperty("url").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheVSCodeHostNeedsTheHostTokenAndServesNoClient()
    {
        ServerProcess without = Start("--host", "vscode", "--port", "0");
        Assert.Equal(2, await without.ExitAsync());
        Assert.Contains("MAUINT_DESIGNER_TOKEN", without.Stderr, StringComparison.Ordinal);

        ServerProcess server = Start(["--host", "vscode", "--port", "0"], token: "host-token-0123456789abcdef");
        JsonElement startup = JsonDocument.Parse(await server.FirstLineAsync()).RootElement;
        Assert.InRange(startup.GetProperty("port").GetInt32(), 1, 65535);
        Assert.False(startup.TryGetProperty("url", out _));
    }

    [Fact]
    public async Task TheRiderHostNeedsTheHostTokenAndServesTheClient()
    {
        ServerProcess without = Start("--host", "rider", "--port", "0", "--client-dir", clientDir);
        Assert.Equal(2, await without.ExitAsync());
        Assert.Contains("MAUINT_DESIGNER_TOKEN", without.Stderr, StringComparison.Ordinal);

        // The frontend loads the client from the server; no browser is opened, even without --no-browser.
        ServerProcess server = Start(["--host", "rider", "--port", "0", "--client-dir", clientDir], token: "host-token-0123456789abcdef");
        JsonElement startup = JsonDocument.Parse(await server.FirstLineAsync()).RootElement;
        Assert.EndsWith("?token=host-token-0123456789abcdef", startup.GetProperty("url").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheVisualStudioHostNeedsTheHostTokenAndServesTheClient()
    {
        ServerProcess without = Start("--host", "vs", "--port", "0", "--client-dir", clientDir);
        Assert.Equal(2, await without.ExitAsync());
        Assert.Contains("MAUINT_DESIGNER_TOKEN", without.Stderr, StringComparison.Ordinal);

        ServerProcess server = Start(["--host", "vs", "--port", "0", "--client-dir", clientDir], token: "host-token-0123456789abcdef");
        JsonElement startup = JsonDocument.Parse(await server.FirstLineAsync()).RootElement;
        Assert.EndsWith("?token=host-token-0123456789abcdef", startup.GetProperty("url").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task UsageErrorsExitWithCode2()
    {
        ServerProcess server = Start("--port", "nope");
        int exitCode = await server.ExitAsync();
        string stderr = server.Stderr;
        Assert.Equal(2, exitCode);
        Assert.Contains("--port must be", stderr, StringComparison.Ordinal);
        Assert.Contains("Usage:", stderr, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ExitsWhenTheParentProcessExits()
    {
        ServerProcess parent = Start("--port", "0", "--no-browser", "--client-dir", clientDir);
        await parent.FirstLineAsync();
        ServerProcess child = Start("--port", "0", "--no-browser", "--client-dir", clientDir, "--parent-pid", parent.Id.ToString(System.Globalization.CultureInfo.InvariantCulture));
        await child.FirstLineAsync();

        parent.Kill();
        Assert.Equal(0, await child.ExitAsync(TimeSpan.FromSeconds(20)));
    }

    [Fact]
    public async Task WritesTheLogFile()
    {
        string log = Path.Combine(clientDir, "logs", "server.log");
        ServerProcess server = Start("--port", "0", "--no-browser", "--client-dir", clientDir, "--log", log);
        await server.FirstLineAsync();
        server.Kill();
        await server.ExitAsync();
        Assert.Contains("Listening on 127.0.0.1:", await File.ReadAllTextAsync(log), StringComparison.Ordinal);
    }

    [Fact]
    public async Task RenderOutWritesTheSurfacePixels()
    {
        string output = Path.Combine(clientDir, "basic.bgra");
        ServerProcess server = Start("--file", "sample:basic", "--render-out", output, "--render-scale", "2", "--render-size", "100x50");
        Assert.Equal(0, await server.ExitAsync(TimeSpan.FromSeconds(60)));
        byte[] data = await File.ReadAllBytesAsync(output);
        Assert.Equal("BGRA"u8.ToArray(), data[..4]);
        Assert.Equal(200, BitConverter.ToInt32(data, 4));
        Assert.Equal(100, BitConverter.ToInt32(data, 8));
        Assert.Equal(12 + (200 * 100 * 4), data.Length);
    }

    [Theory]
    [InlineData("Border", "BackgroundColor=\"Red\" StrokeThickness=\"0\"")]
    [InlineData("BoxView", "Color=\"Red\"")]
    public async Task MauiNtRendersAShadow(string view, string attributes)
    {
        // A red square on white, without and with a Shadow: MAUI NT casts it down and to the right of the square, at the
        // shadow's full color without a radius and blurred with one.
        async Task<byte[]> Render(string shadow)
        {
            string name = Path.Combine(clientDir, $"shadow-{view}{shadow.Length}.xaml");
            await File.WriteAllTextAsync(name, $"""
                <Grid xmlns="http://schemas.microsoft.com/dotnet/2021/maui" WidthRequest="200" HeightRequest="200" BackgroundColor="White">
                    <{view} WidthRequest="80" HeightRequest="80" {attributes}>{shadow}</{view}>
                </Grid>
                """);
            string output = name + ".bgra";
            ServerProcess server = Start("--file", name, "--render-out", output);
            Assert.Equal(0, await server.ExitAsync(TimeSpan.FromSeconds(60)));
            return (await File.ReadAllBytesAsync(output))[12..];
        }

        static (byte B, byte G, byte R) Pixel(byte[] data, int x, int y) => (data[((y * 200) + x) * 4], data[(((y * 200) + x) * 4) + 1], data[(((y * 200) + x) * 4) + 2]);

        byte[] plain = await Render(string.Empty);
        byte[] sharp = await Render($"<{view}.Shadow><Shadow Offset=\"10,10\" Radius=\"0\" Brush=\"Black\" Opacity=\"1\"/></{view}.Shadow>");
        byte[] blurred = await Render($"<{view}.Shadow><Shadow Offset=\"10,10\" Radius=\"20\" Brush=\"Black\" Opacity=\"1\"/></{view}.Shadow>");

        // The square covers 60..140; the shadow 70..150.
        Assert.Equal((255, 255, 255), Pixel(plain, 145, 145));
        Assert.Equal((0, 0, 0), Pixel(sharp, 145, 145));
        Assert.Equal((255, 255, 255), Pixel(sharp, 152, 145));
        Assert.Equal((0, 0, 255), Pixel(sharp, 100, 100));

        // Blurred, it fades across its edge: darker inside than out, and still there past it.
        (byte inside, _, _) = Pixel(blurred, 140, 110);
        (byte edge, _, _) = Pixel(blurred, 150, 110);
        (byte outside, _, _) = Pixel(blurred, 160, 110);
        Assert.True(inside < edge && edge < outside && outside < 255, $"Not blurred: {inside}, {edge}, {outside}.");
        Assert.Equal((0, 0, 255), Pixel(blurred, 100, 100));
    }

    public void Dispose()
    {
        foreach (ServerProcess p in processes)
        {
            p.Dispose();
        }

        Directory.Delete(clientDir, recursive: true);
    }

    private ServerProcess Start(params string[] args) => Start(args, token: null);

    private ServerProcess Start(string[] args, string? token)
    {
        var server = new ServerProcess(ServerDll, args, token);
        processes.Add(server);
        return server;
    }
}

/// <summary>
/// A server process whose output is read with events (never blocking reads on the pipes), so a test cannot hang on
/// a read: every wait has a timeout and reports the server's stderr.
/// </summary>
internal sealed class ServerProcess : IDisposable
{
    private readonly System.Diagnostics.Process process;
    private readonly TaskCompletionSource<string> firstLine = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource<int> exited = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly System.Text.StringBuilder stderr = new();

    public ServerProcess(string serverDll, string[] args, string? token)
    {
        var info = new System.Diagnostics.ProcessStartInfo("dotnet")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            UseShellExecute = false,
        };
        MauiNT.Designer.ProjectSystem.MSBuildRegistration.ForgetIn(info);
        info.ArgumentList.Add(serverDll);
        foreach (string a in args)
        {
            info.ArgumentList.Add(a);
        }

        info.Environment.Remove("MAUINT_DESIGNER_TOKEN");
        if (token is not null)
        {
            info.Environment["MAUINT_DESIGNER_TOKEN"] = token;
        }

        process = new System.Diagnostics.Process { StartInfo = info, EnableRaisingEvents = true };
        process.OutputDataReceived += (_, e) =>
        {
            if (e.Data is not null)
            {
                firstLine.TrySetResult(e.Data);
            }
        };
        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is not null)
            {
                lock (stderr)
                {
                    stderr.AppendLine(e.Data);
                }
            }
        };
        process.Exited += (_, _) =>
        {
            // Let the output events drain before reporting the exit.
            process.WaitForExit();
            firstLine.TrySetException(new InvalidOperationException("The server exited before printing its startup line. stderr:\n" + Stderr));
            exited.TrySetResult(process.ExitCode);
        };
        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
    }

    public int Id => process.Id;

    public string Stderr
    {
        get
        {
            lock (stderr)
            {
                return stderr.ToString();
            }
        }
    }

    public async Task<string> FirstLineAsync()
    {
        Task done = await Task.WhenAny(firstLine.Task, Task.Delay(TimeSpan.FromSeconds(30)));
        Assert.True(done == firstLine.Task, "The server printed no startup line within 30 s. stderr:\n" + Stderr);
        return await firstLine.Task;
    }

    public async Task<int> ExitAsync(TimeSpan? timeout = null)
    {
        Task done = await Task.WhenAny(exited.Task, Task.Delay(timeout ?? TimeSpan.FromSeconds(30)));
        Assert.True(done == exited.Task, "The server did not exit in time. stderr:\n" + Stderr);
        return await exited.Task;
    }

    public void Kill() => process.Kill();

    public void Dispose()
    {
        if (!process.HasExited)
        {
            process.Kill();
            process.WaitForExit(10_000);
        }

        process.Dispose();
    }
}
