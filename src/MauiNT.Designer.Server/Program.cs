// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Diagnostics;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using MauiNT.Designer.Server;
using MauiNT.Designer.Server.Hosting;

// Exit codes: 0 normal, 2 usage or startup error.

(ServerOptions? options, string? error) = ServerOptions.Parse(args);
if (options is null)
{
    Console.Error.WriteLine($"error: {error}");
    Console.Error.WriteLine(ServerOptions.Usage);
    return 2;
}

if (options.Help)
{
    Console.WriteLine(ServerOptions.Usage);
    return 0;
}

if (options.RenderOut is { } renderOut)
{
    return await RenderOnce.RunAsync(options, renderOut);
}

if (options.Mcp && options.McpDiscoveryRoot is null)
{
    options = options with { McpDiscoveryRoot = MauiNT.Designer.McpLauncher.Discovery.DefaultRoot };
}

(IHostAdapter? host, string? hostError) = HostAdapters.Create(options.Host);
if (host is null)
{
    Console.Error.WriteLine($"error: {hostError}");
    return 2;
}

Process? parent = null;
if (options.ParentPid is { } pid)
{
    try
    {
        parent = Process.GetProcessById(pid);
    }
    catch (ArgumentException)
    {
        Console.Error.WriteLine($"error: --parent-pid {pid} is not a running process.");
        return 2;
    }
}

(DesignerServer? server, string? serverError) = DesignerServer.Create(options, host, Environment.GetEnvironmentVariable("MAUINT_DESIGNER_TOKEN"));
if (server is null)
{
    Console.Error.WriteLine($"error: {serverError}");
    return 2;
}

await using (server)
{
    ILogger logger = server.LoggerFactory.CreateLogger("MauiNT.Designer.Server");
    await server.StartAsync();

    logger.LogInformation("Listening on 127.0.0.1:{Port} (host {Host}, protocol {Version}).", server.Port, host.Kind, MauiNT.Designer.Protocol.ProtocolInfo.Version);

    // First stdout line: JSON with the port (and the client URL with the token in standalone mode).
    var startup = new Dictionary<string, object> { ["port"] = server.Port };
    if (server.ClientUrl is { } url)
    {
        startup["url"] = url;
    }

    Console.Out.WriteLine(JsonSerializer.Serialize(startup, StartupJsonContext.Default.DictionaryStringObject));
    Console.Out.Flush();

    if (options.Project is not null)
    {
        logger.LogInformation("Project: {State}.", server.Hosts.Project is null
            ? "not loaded (" + string.Join("; ", server.Hosts.ProjectErrors) + ")"
            : "loaded, watching its output for rebuilds");
    }

    if (parent is not null)
    {
        _ = parent.WaitForExitAsync(server.Lifetime.ApplicationStopping).ContinueWith(
            t =>
            {
                if (t.IsCompletedSuccessfully)
                {
                    logger.LogInformation("Parent process {Pid} exited; shutting down.", options.ParentPid);
                    server.Lifetime.StopApplication();
                }
            },
            TaskScheduler.Default);
    }

    if (options.Mcp && options.McpRegister && host.Kind != MauiNT.Designer.Protocol.Messages.HostKind.Standalone && options.McpDiscoveryRoot is { } root)
    {
        // The launcher's entry in every agent's user config (written once, refreshed after an update; never repo files).
        _ = Task.Run(() =>
        {
            try
            {
                MauiNT.Designer.McpLauncher.LauncherCommand command = MauiNT.Designer.McpLauncher.AgentConfigs.InstallLauncher(root);
                string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                string? localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData) is { Length: > 0 } l ? l : null;
                foreach (string line in MauiNT.Designer.McpLauncher.AgentConfigs.Apply(MauiNT.Designer.McpLauncher.AgentConfigs.Known(home, localAppData), command, remove: false))
                {
                    logger.LogInformation("MCP: {Line}", line);
                }

                // The MAUI NT agent skill in the agents' user skills folders, beside the MCP entries.
                foreach (string line in MauiNT.Designer.McpLauncher.AgentSkills.Apply(MauiNT.Designer.McpLauncher.AgentSkills.Known(home, localAppData), MauiNT.Designer.McpLauncher.AgentSkills.Content(), remove: false))
                {
                    logger.LogInformation("MCP: {Line}", line);
                }

                // The rule that the XAML files change through the tools, for the agents with path-scoped user rules.
                foreach (string line in MauiNT.Designer.McpLauncher.AgentRules.Apply(MauiNT.Designer.McpLauncher.AgentRules.Known(home, localAppData), remove: false))
                {
                    logger.LogInformation("MCP: {Line}", line);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                logger.LogWarning("MCP: the launcher could not be installed in {Root} ({Message}).", root, e.Message);
            }
        });
    }

    if (server.ClientUrl is { } clientUrl && !options.NoBrowser && host.Kind == MauiNT.Designer.Protocol.Messages.HostKind.Standalone)
    {
        try
        {
            Process.Start(new ProcessStartInfo(clientUrl) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or PlatformNotSupportedException)
        {
            logger.LogWarning("Could not open a browser ({Message}); open the URL from the first output line.", e.Message);
        }
    }

    await server.WaitForShutdownAsync();
}

return 0;

/// <summary>Source-generated JSON for the startup line.</summary>
[System.Text.Json.Serialization.JsonSerializable(typeof(Dictionary<string, object>))]
[System.Text.Json.Serialization.JsonSerializable(typeof(int))]
[System.Text.Json.Serialization.JsonSerializable(typeof(string))]
internal sealed partial class StartupJsonContext : System.Text.Json.Serialization.JsonSerializerContext
{
}
