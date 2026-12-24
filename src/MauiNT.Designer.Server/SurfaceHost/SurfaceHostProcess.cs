// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Diagnostics;
using System.IO.Pipes;
using Microsoft.Extensions.Logging;
using MauiNT.Designer.Core.Hosting;
using MauiNT.Designer.Core.Rendering;

namespace MauiNT.Designer.Server.SurfaceHost;

/// <summary>The server's handle on one surface host process: starts it and sends it one request at a time.</summary>
internal sealed partial class SurfaceHostProcess : IAsyncDisposable
{
    private readonly Process process;
    private readonly NamedPipeServerStream pipe;
    private readonly HostChannel channel;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly ILogger logger;
    private readonly string? manifestPath;
    private long nextId = 1;

    private SurfaceHostProcess(Process process, NamedPipeServerStream pipe, string? manifestPath, ILogger logger, HostDeadlines deadlines)
    {
        this.process = process;
        this.pipe = pipe;
        this.manifestPath = manifestPath;
        this.logger = logger;
        Deadlines = deadlines;
        channel = new HostChannel(pipe, pipe);
        process.Exited += (_, _) => RaiseFailed();
    }

    /// <summary>Raised once when the host exits or is ended by its channel, unless it is being disposed.</summary>
    public event Action<SurfaceHostProcess>? Failed;

    private volatile bool disposing;
    private int failed;

    private void RaiseFailed()
    {
        if (!disposing && Interlocked.Exchange(ref failed, 1) == 0)
        {
            Failed?.Invoke(this);
        }
    }

    /// <summary>Gets or sets how long the host may take to answer each kind of request before it is ended.</summary>
    public HostDeadlines Deadlines { get; set; }

    /// <summary>Gets the process id.</summary>
    public int ProcessId => process.Id;

    /// <summary>Gets a value indicating whether the process has exited.</summary>
    public bool HasExited => process.HasExited;

    /// <summary>
    /// Starts a host, with or without project code, and waits until it answers. <paramref name="startInfo"/> replaces
    /// <see cref="HostStartInfo"/> (tests: a process that stands in for the host).
    /// </summary>
    public static async Task<SurfaceHostProcess> StartAsync(HostProjectManifest? manifest, ILogger logger, CancellationToken cancellationToken = default, IReadOnlyDictionary<string, string?>? environment = null, HostDeadlines? deadlines = null, ProcessStartInfo? startInfo = null)
    {
        deadlines ??= HostDeadlines.Default;
        string? manifestPath = null;
        if (manifest is not null)
        {
            manifestPath = Path.Combine(Path.GetTempPath(), $"mauint-designer-host-{Guid.NewGuid():N}.json");
            await File.WriteAllTextAsync(manifestPath, HostChannel.Serialize(manifest), cancellationToken);
        }

        ProcessStartInfo info = startInfo ?? HostStartInfo();
        info.ArgumentList.Add("--surface-host");

        // The channel is a pipe of its own (a Unix domain socket on Linux and macOS), never the host's stdout: what the
        // project's code, a native library or a child process writes to fd 1 cannot reach it. stdout is only relayed.
        string pipeName = $"mauint-designer-{Guid.NewGuid():N}"[..32];
        var pipe = new NamedPipeServerStream(pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        info.ArgumentList.Add("--channel");
        info.ArgumentList.Add(pipeName);
        foreach ((string name, string? value) in environment ?? new Dictionary<string, string?>())
        {
            // The MAUI preview (M5): MAUI NT's device and theme variables; null removes an inherited one.
            if (value is null)
            {
                info.Environment.Remove(name);
            }
            else
            {
                info.Environment[name] = value;
            }
        }

        if (manifestPath is not null)
        {
            info.ArgumentList.Add(manifestPath);
        }

        var process = new Process { StartInfo = info, EnableRaisingEvents = true };
        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is not null)
            {
                RelayHostOutput(logger, e.Data);
            }
        };
        process.OutputDataReceived += (_, e) =>
        {
            if (e.Data is not null)
            {
                LogHostDetail(logger, e.Data); // whatever reached stdout: it can quote anything, so at debug only
            }
        };
        try
        {
            process.Start();
        }
        catch
        {
            process.Dispose();
            await pipe.DisposeAsync();
            DeleteManifest(manifestPath);
            throw;
        }

        process.BeginErrorReadLine();
        process.BeginOutputReadLine();
        var host = new SurfaceHostProcess(process, pipe, manifestPath, logger, deadlines);
        try
        {
            // The host connects first, then loads the project and MAUI NT, then answers: one deadline for all of it. A
            // host that exits before it connects ends the wait at once.
            using var started = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            started.CancelAfter(deadlines.Start);
            Task connected = pipe.WaitForConnectionAsync(started.Token);
            if (await Task.WhenAny(connected, process.WaitForExitAsync(started.Token)) != connected || !connected.IsCompletedSuccessfully)
            {
                cancellationToken.ThrowIfCancellationRequested();
                _ = connected.Exception; // observed
                throw new SurfaceHostException(process.HasExited ? $"The surface host exited (code {process.ExitCode}) before it connected." : $"The surface host did not connect within {deadlines.Start.TotalSeconds:0} s.");
            }

            await host.SendAsync(new HostRequest { Id = 0, Operation = HostOperation.Ping }, cancellationToken, deadlines.Start);
        }
        catch
        {
            // A host that does not answer its first request (or a start that was cancelled) is ended, with its manifest.
            await host.DisposeAsync();
            throw;
        }

        LogStarted(logger, process.Id, manifest is not null);
        return host;
    }

    /// <summary>Opens a document in the host.</summary>
    public async Task<(int DocumentId, double Width, double Height, HostDiagnostic[] Diagnostics, string? Title)> OpenAsync(string path, CancellationToken cancellationToken = default, MauiNT.Designer.Protocol.Messages.EditorTheme? theme = null)
    {
        (HostResponse response, _) = await SendAsync(new HostRequest { Id = 0, Operation = HostOperation.Open, Path = path, Theme = theme }, cancellationToken);
        return (response.DocumentId!.Value, response.RootWidth!.Value, response.RootHeight!.Value, response.Diagnostics ?? [], response.Title);
    }

    /// <summary>Renders a document and returns the encoded frame, or null when nothing changed.</summary>
    public async Task<byte[]?> RenderFrameAsync(int documentId, uint frameDocumentId, RenderViewport viewport, bool full, bool compression, CancellationToken cancellationToken = default)
    {
        (_, byte[] frame) = await SendAsync(
            new HostRequest { Id = 0, Operation = HostOperation.RenderFrame, DocumentId = documentId, FrameDocumentId = frameDocumentId, Viewport = viewport, Full = full, Compression = compression },
            cancellationToken);
        return frame.Length == 0 ? null : frame;
    }

    /// <summary>Gets the layout of a XAML document's elements.</summary>
    public async Task<(HostElementLayout[] Elements, HostViewState[]? ViewState, HostInheritedElement[] Inherited)> LayoutAsync(int documentId, CancellationToken cancellationToken = default)
    {
        (HostResponse response, _) = await SendAsync(new HostRequest { Id = 0, Operation = HostOperation.Layout, DocumentId = documentId }, cancellationToken);
        return (response.Elements ?? [], response.ViewState, response.Inherited ?? []);
    }

    /// <summary>Rebuilds a XAML document's live tree from new text.</summary>
    public async Task<(double Width, double Height, HostDiagnostic[] Diagnostics, bool InPlace)> ReloadAsync(int documentId, string text, CancellationToken cancellationToken = default, (int Start, int Length)? removed = null)
    {
        (HostResponse response, _) = await SendAsync(new HostRequest { Id = 0, Operation = HostOperation.Reload, DocumentId = documentId, Text = text, RemovedSpan = removed is var (start, length) ? [start, length] : null }, cancellationToken);
        return (response.RootWidth!.Value, response.RootHeight!.Value, response.Diagnostics ?? [], response.InPlace);
    }

    /// <summary>Lists an element's smart-tag actions.</summary>
    public async Task<HostResponse> ActionsAsync(int documentId, int index, CancellationToken cancellationToken = default)
    {
        (HostResponse response, _) = await SendAsync(new HostRequest { Id = 0, Operation = HostOperation.Actions, DocumentId = documentId, Index = index }, cancellationToken);
        return response;
    }

    /// <summary>Renders the glyph layer for a primary selection (-1 for none); returns the encoded frame.</summary>
    public async Task<(HostResponse Response, byte[] Frame)> AdornersAsync(int documentId, int index, RenderViewport viewport, uint frameDocumentId, bool compression, bool selectionChanged = true, CancellationToken cancellationToken = default, int[]? selection = null)
    {
        (HostResponse response, ReadOnlyMemory<byte> frame) = await SendAsync(new HostRequest { Id = 0, Operation = HostOperation.Adorners, DocumentId = documentId, Index = index, Selection = selection, Viewport = viewport, FrameDocumentId = frameDocumentId, Compression = compression, SelectionChanged = selectionChanged }, cancellationToken);
        return (response, frame.ToArray());
    }

    /// <summary>Sends a request and returns the response (for simple queries).</summary>
    public async Task<HostResponse> QueryAsync(HostRequest request, CancellationToken cancellationToken = default)
    {
        (HostResponse response, _) = await SendAsync(request, cancellationToken);
        return response;
    }

    /// <summary>Runs an edit command (Phase 6).</summary>
    public async Task<HostResponse> EditAsync(int documentId, HostEdit edit, CancellationToken cancellationToken = default)
    {
        (HostResponse response, _) = await SendAsync(new HostRequest { Id = 0, Operation = HostOperation.Edit, DocumentId = documentId, Edit = edit }, cancellationToken);
        return response;
    }

    /// <summary>Closes a document.</summary>
    public Task CloseAsync(int documentId, CancellationToken cancellationToken = default) =>
        SendAsync(new HostRequest { Id = 0, Operation = HostOperation.Close, DocumentId = documentId }, cancellationToken);

    /// <summary>Ends the host: closes its channel and stdin (it exits by itself), then kills it if it does not.</summary>
    public async ValueTask DisposeAsync()
    {
        disposing = true;
        try
        {
            ClosePipe();
            process.StandardInput.Close();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (Exception e) when (e is OperationCanceledException or InvalidOperationException or IOException)
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync(CancellationToken.None);
            }
        }

        LogStopped(logger, process.Id);
        process.Dispose();
        DeleteManifest(manifestPath);
    }

    private static void DeleteManifest(string? path)
    {
        try
        {
            if (path is not null)
            {
                File.Delete(path);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The temp folder's cleanup removes it.
        }
    }

    /// <summary>Gets a value indicating whether the channel failed (the host was ended): every later request fails at once.</summary>
    public bool IsBroken => broken;

    private volatile bool broken;

    private async Task<(HostResponse Response, byte[] Binary)> SendAsync(HostRequest request, CancellationToken cancellationToken, TimeSpan? deadline = null)
    {
        // Every request has a deadline, whether its caller can cancel or not: a host that never answers (project code
        // that blocks the UI thread) is ended, so it cannot hold the server's locks for ever.
        TimeSpan limit = deadline ?? Deadlines.For(request.Operation);
        await gate.WaitAsync(cancellationToken);
        Task<(HostResponse Response, byte[] Binary)> exchange;
        try
        {
            if (broken)
            {
                throw new SurfaceHostException("The surface host connection failed earlier; the host was ended.");
            }

            if (process.HasExited)
            {
                throw new SurfaceHostException($"The surface host exited (code {process.ExitCode}).");
            }

            request = request with { Id = nextId++ };
        }
        catch
        {
            gate.Release();
            throw;
        }

        // The request and its answer are one exchange, never cut in two by the caller's token: a length-prefixed answer
        // left half read would be taken for the answer of the next request. The exchange releases the gate.
        exchange = ExchangeAsync(request);
        var waited = Stopwatch.StartNew();
        (HostResponse Response, byte[] Binary) reply;
        try
        {
            reply = await exchange.WaitAsync(limit, cancellationToken);
        }
        catch (TimeoutException)
        {
            Break();
            _ = ObserveAsync(exchange);
            throw new SurfaceHostException($"The surface host did not answer ({request.Operation}) within {limit.TotalSeconds:0.#} s; it was ended.");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested && !exchange.IsCompleted)
        {
            _ = EndIfUnansweredAsync(exchange, limit - waited.Elapsed, request.Operation);
            throw;
        }

        return reply.Response.Ok ? reply : throw new SurfaceHostRefusedException(reply.Response.Error ?? "The surface host reported an error.");
    }

    private async Task<(HostResponse Response, byte[] Binary)> ExchangeAsync(HostRequest request)
    {
        try
        {
            await channel.WriteAsync(request, CancellationToken.None);
            (HostResponse Response, byte[] Binary) reply = await channel.ReadResponseAsync(CancellationToken.None)
                ?? throw new SurfaceHostException("The surface host closed its output.");
            return reply.Response.Id == request.Id
                ? reply
                : throw new SurfaceHostException($"The surface host answered request {reply.Response.Id} instead of {request.Id}.");
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            // The channel is out of step or gone (a broken pipe, a truncated or malformed answer): no later answer can be
            // trusted, so the host is ended and the next request says so; the manager starts a new host on its next reload.
            Break();
            throw e as SurfaceHostException ?? new SurfaceHostException($"The surface host connection failed: {e.Message}");
        }
        finally
        {
            gate.Release();
        }
    }

    // The answer of a request whose caller gave up is still read (the channel stays in step) until the request's
    // deadline: a host that never answers would hold every later request. A document the host opened for nobody is
    // closed again, or it would stay in the host until the host ends.
    private async Task EndIfUnansweredAsync(Task<(HostResponse Response, byte[] Binary)> exchange, TimeSpan remaining, HostOperation operation)
    {
        if (await Task.WhenAny(exchange, Task.Delay(remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero)) != exchange)
        {
            Break();
        }

        if (exchange.IsCompletedSuccessfully
            && operation == HostOperation.Open
            && exchange.Result.Response is { Ok: true, DocumentId: int opened })
        {
            try
            {
                await CloseAsync(opened);
            }
            catch (SurfaceHostException)
            {
                // The host is gone, and the document with it.
            }
        }

        _ = exchange.Exception; // observed
    }

    private static async Task ObserveAsync(Task exchange)
    {
        try
        {
            await exchange;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            // The host was ended: whatever the exchange met, its caller was told.
        }
    }

    private void Break()
    {
        broken = true;
        RaiseFailed();

        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
        {
            // Already gone.
        }

        // A read of the channel ends now even if the host could not be ended (or something else still holds its pipe).
        ClosePipe();
    }

    private void ClosePipe()
    {
        try
        {
            pipe.Dispose();
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException or InvalidOperationException)
        {
            // Already closed.
        }
    }

    /// <summary>
    /// The surface host executable (MauiNT.Designer.SurfaceHost, the only process that loads MAUI NT): the
    /// <c>MAUINT_DESIGNER_SURFACE_HOST</c> environment variable, else <c>surface-host/</c> next to the server.
    /// </summary>
    public static string HostAssemblyPath() =>
        Environment.GetEnvironmentVariable("MAUINT_DESIGNER_SURFACE_HOST") is { Length: > 0 } configured
            ? configured
            : Path.Combine(AppContext.BaseDirectory, "surface-host", "MauiNT.Designer.SurfaceHost.dll");

    /// <summary>The start information of a surface host process, without its arguments after the assembly.</summary>
    public static ProcessStartInfo HostStartInfo()
    {
        var info = new ProcessStartInfo(DotnetHost())
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        info.ArgumentList.Add("exec");
        info.ArgumentList.Add(HostAssemblyPath());
        info.Environment.Remove("MAUINT_DESIGNER_TOKEN"); // the host needs no token
        HostEnvironment.Clean(info.Environment); // MAUI NT's variables for applications (MAUINT_QUIT_AFTER...) are not the host's
        MauiNT.Designer.ProjectSystem.MSBuildRegistration.ForgetIn(info); // user code that builds must not get this process's MSBuild
        return info;
    }

    private static string DotnetHost()
    {
        if (Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") is { Length: > 0 } hostPath && File.Exists(hostPath))
        {
            return hostPath;
        }

        string? current = Environment.ProcessPath;
        return current is not null && Path.GetFileNameWithoutExtension(current).Equals("dotnet", StringComparison.OrdinalIgnoreCase)
            ? current
            : "dotnet";
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Surface host {Pid} started (project code: {HasProject}).")]
    private static partial void LogStarted(ILogger logger, int pid, bool hasProject);

    [LoggerMessage(Level = LogLevel.Information, Message = "Surface host {Pid} stopped.")]
    private static partial void LogStopped(ILogger logger, int pid);

    /// <summary>
    /// Relays a line of the surface host's stderr (Phase 16r): the host's safe summaries (<see cref="HostStderr.SafePrefix"/>:
    /// names, operations, exception types) at warning; anything else, which can quote the XAML or user code (an
    /// exception's message or stack, a runtime crash dump), at debug only.
    /// </summary>
    internal static void RelayHostOutput(ILogger logger, string line)
    {
        if (line.StartsWith(HostStderr.SafePrefix, StringComparison.Ordinal))
        {
            LogHostOutput(logger, line[HostStderr.SafePrefix.Length..]);
        }
        else
        {
            LogHostDetail(logger, line);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Surface host: {Line}")]
    private static partial void LogHostOutput(ILogger logger, string line);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Surface host output: {Line}")]
    private static partial void LogHostDetail(ILogger logger, string line);
}

/// <summary>How long a surface host may take to answer, by kind of request, before it is ended.</summary>
/// <param name="Start">The start: the host connects, loads the project and MAUI NT, and answers its first ping.</param>
/// <param name="Load">Requests that load XAML and run the project's code (open, reload, the application's resources, the toolbox).</param>
/// <param name="Ping">A ping after the start.</param>
/// <param name="Other">Every other request (render, layout, edits, queries, close).</param>
internal sealed record HostDeadlines(TimeSpan Start, TimeSpan Load, TimeSpan Ping, TimeSpan Other)
{
    /// <summary>Gets the deadlines the server uses.</summary>
    public static HostDeadlines Default { get; } = new(TimeSpan.FromSeconds(120), TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(30));

    /// <summary>Gets the deadline of a kind of request.</summary>
    public TimeSpan For(HostOperation operation) => operation switch
    {
        HostOperation.Open or HostOperation.Reload or HostOperation.ApplicationResources or HostOperation.ToolboxTypes => Load,
        HostOperation.Ping => Ping,
        _ => Other,
    };
}

/// <summary>A surface host operation failed; the message is for people.</summary>
internal class SurfaceHostException(string message) : Exception(message);

/// <summary>An answer of the surface host that refuses a request, with its message for people (not a failure of the host).</summary>
internal sealed class SurfaceHostRefusedException(string message) : SurfaceHostException(message);
