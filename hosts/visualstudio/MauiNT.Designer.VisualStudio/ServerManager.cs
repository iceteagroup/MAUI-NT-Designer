// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using MauiNT.Designer.Hosts;
using Microsoft.VisualStudio.Threading;

namespace MauiNT.Designer.VisualStudio;

/// <summary>
/// One designer server per project, started with <see cref="ServerLauncher"/> (<c>--host vs</c>, <c>--parent-pid</c>
/// of devenv, so closing Visual Studio stops it). The server is MAUINT_DESIGNER_SERVER, else the one bundled in the
/// extension for the project's framework (<c>server\net11.0\</c>, <c>server\net10.0\</c>).
/// </summary>
internal sealed class ServerManager : IDisposable
{
    private readonly Dictionary<string, Task<RunningServer>> starting = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, RunningServer> running = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> withMcp = new(StringComparer.OrdinalIgnoreCase);
    // The connections that receive each server's log (Phase 16r), by project; the server's stderr is shown until then.
    private readonly Dictionary<string, RpcConnection> logs = new(StringComparer.OrdinalIgnoreCase);
    private readonly Action<string> log;
    private readonly Func<bool> mcp;
    private readonly Func<SnapSettings> snapping;

    public ServerManager(Action<string> log, Func<bool> mcp, Func<SnapSettings> snapping)
    {
        this.log = log;
        this.mcp = mcp;
        this.snapping = snapping;
    }

    /// <summary>A running server started with the MCP endpoint (Phase 14), preferring the given project's.</summary>
    public RunningServer? WithMcp(string? project)
    {
        lock (running)
        {
            string key = project ?? string.Empty;
            if (withMcp.Contains(key) && running.TryGetValue(key, out RunningServer? own) && !own.Process.HasExited)
            {
                return own;
            }

            foreach (KeyValuePair<string, RunningServer> server in running)
            {
                if (withMcp.Contains(server.Key) && !server.Value.Process.HasExited)
                {
                    return server.Value;
                }
            }

            return null;
        }
    }

    /// <summary>
    /// The server for a project: MAUINT_DESIGNER_SERVER, else the one the VSIX bundles for the project's framework
    /// (<c>server\net11.0\</c> or <c>server\net10.0\</c>, <see cref="MauiNtProjects.BundledServer"/>).
    /// </summary>
    public static string ServerPath(string? project)
    {
        string? configured = Environment.GetEnvironmentVariable("MAUINT_DESIGNER_SERVER");
        if (!string.IsNullOrEmpty(configured) && File.Exists(configured))
        {
            return configured!;
        }

        string folder = Path.Combine(Path.GetDirectoryName(typeof(ServerManager).Assembly.Location)!, "server");
        return MauiNtProjects.BundledServer(folder, project)
            ?? throw new InvalidOperationException("The designer server was not found. Set MAUINT_DESIGNER_SERVER to MauiNT.Designer.Server.dll.");
    }

    public async Task<RunningServer> ForProjectAsync(string? project)
    {
        // Choosing the server reads the project and asks dotnet for its runtimes: not on the UI thread, nor in the lock.
        await TaskScheduler.Default;
        string key = project ?? string.Empty;
        Task<RunningServer>? start;
        string? serverPath = null;
        for (;;)
        {
            lock (running)
            {
                if (running.TryGetValue(key, out RunningServer? server) && !server.Process.HasExited)
                {
                    return server;
                }

                if (starting.TryGetValue(key, out start) || serverPath is not null)
                {
                    break;
                }
            }

            serverPath = ServerPath(project);
        }

        lock (running)
        {
            if (running.TryGetValue(key, out RunningServer? live) && !live.Process.HasExited)
            {
                return live;
            }

            if (start is null && !starting.TryGetValue(key, out start))
            {
                // A server that exited: its log connection goes, so the new server's stderr is shown until it has its own.
                running.Remove(key);
                if (logs.TryGetValue(key, out RpcConnection? stale))
                {
                    stale.Dispose();
                    logs.Remove(key);
                }

                bool on = mcp();
                start = ServerLauncher.StartAsync(serverPath!, "dotnet", project, line => StartupLog(key, line), host: "vs", mcp: on, snapping: snapping());
                starting[key] = start;
                if (on)
                {
                    withMcp.Add(key);
                }
                else
                {
                    withMcp.Remove(key);
                }
            }
        }

        try
        {
            RunningServer started = await start.ConfigureAwait(false);
            lock (running)
            {
                running[key] = started;
            }

            started.Process.EnableRaisingEvents = true;
            started.Process.Exited += (_, _) => Forget(key, started);
            if (started.Process.HasExited)
            {
                Forget(key, started);
            }

            await SubscribeLogAsync(key, started).ConfigureAwait(false);
            return started;
        }
        finally
        {
            lock (running)
            {
                if (starting.TryGetValue(key, out Task<RunningServer>? current) && current == start)
                {
                    starting.Remove(key);
                }
            }
        }
    }

    // The server's stderr, until the extension's own connection gets its log (log/subscribe).
    private void StartupLog(string key, string line)
    {
        lock (running)
        {
            if (logs.ContainsKey(key))
            {
                return;
            }
        }

        log(line);
    }

    // Phase 16r: the server's warnings and errors in the Output pane, from a connection of the extension's own.
    private async Task SubscribeLogAsync(string key, RunningServer server)
    {
        try
        {
            RpcConnection connection = await RpcConnection.ConnectAsync(server.Port, server.Token, dark: false).ConfigureAwait(false);
            connection.On(HostLog.EntryMethod, entry => log(HostLog.Line((string?)entry["level"], (string?)entry["category"], (string?)entry["message"])));
            await connection.NotifyAsync(HostLog.SubscribeMethod, new Newtonsoft.Json.Linq.JObject { ["level"] = "warning" }).ConfigureAwait(false);
            lock (running)
            {
                if (!running.TryGetValue(key, out RunningServer? current) || current != server)
                {
                    connection.Dispose(); // the server exited meanwhile
                    return;
                }

                if (logs.TryGetValue(key, out RpcConnection? old))
                {
                    old.Dispose();
                }

                logs[key] = connection;
            }
        }
        catch (Exception e)
        {
            // The log is a convenience: whatever goes wrong here must not keep the designer from opening.
            log($"The designer server's log is not shown here: {e.Message}");
        }
    }

    // A server that exited: no longer running, and its log connection closed.
    private void Forget(string key, RunningServer server)
    {
        lock (running)
        {
            if (running.TryGetValue(key, out RunningServer? current) && current == server)
            {
                running.Remove(key);
                if (logs.TryGetValue(key, out RpcConnection? connection))
                {
                    connection.Dispose();
                    logs.Remove(key);
                }
            }
        }
    }

    public void Dispose()
    {
        lock (running)
        {
            // Starts still pending are stopped as they finish.
            foreach (Task<RunningServer> start in starting.Values)
            {
                ServerLauncher.Stop(start);
            }

            starting.Clear();
            foreach (RpcConnection connection in logs.Values)
            {
                connection.Dispose();
            }

            logs.Clear();
            foreach (RunningServer server in running.Values)
            {
                try
                {
                    if (!server.Process.HasExited)
                    {
                        server.Process.Kill();
                    }
                }
                catch (InvalidOperationException)
                {
                }
            }

            running.Clear();
        }
    }
}
