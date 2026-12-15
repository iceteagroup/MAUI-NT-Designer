// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using MauiNT.Designer.SurfaceHost;

// Exit codes: 0 normal, 2 usage error, 3 no MAUI NT (no project, or one without it).
// MAUI NT's variables meant for applications (MAUINT_QUIT_AFTER, MAUINT_SNAPSHOT, MAUINT_MCP...) are not the designer's.
MauiNT.Designer.Core.Hosting.HostEnvironment.CleanProcess();

// MAUI NT draws headless here, whatever the machine has: the designer never opens a window of its own.
Environment.SetEnvironmentVariable("MAUINT_PLATFORM", "headless");

// The designer ships no MAUI NT: the project's, from the manifest (ProjectFramework), before any of the host's code uses it.
string? manifestArgument = args.Length >= 1 && args[0] == "--surface-host"
    ? (args.Length >= 3 && args[1] == "--channel" ? args[3..] : args[1..]) is [string only] ? only : null
    : Array.IndexOf(args, "--manifest") is int at and >= 0 && at + 1 < args.Length ? args[at + 1] : null;
ProjectFramework.Install(manifestArgument);
if (!ProjectFramework.HasMauiNt && args.Length >= 1 && args[0] is "--surface-host" or "--render-out")
{
    Console.Error.WriteLine("MAUI NT comes from the project being designed, and there is none: open a XAML file of a project that references IceTeaGroup.MAUI-NT, and build it.");
    return 3;
}

if (args.Length >= 1 && args[0] == "--surface-host")
{
    // --surface-host [--channel <pipe>] [manifest.json]: the server passes the pipe of the channel; without one the
    // channel is stdin and stdout.
    string? channel = args.Length >= 3 && args[1] == "--channel" ? args[2] : null;
    string[] rest = args[(channel is null ? 1 : 3)..];
    if (rest.Length <= 1)
    {
        return await SurfaceHostMain.RunAsync(rest.Length == 1 ? rest[0] : null, channel);
    }
}

if (args.Length >= 1 && args[0] == "--render-out")
{
    return await RenderOnce.RunAsync(args);
}

Console.Error.WriteLine("usage: MauiNT.Designer.SurfaceHost --surface-host [--channel <pipe>] [manifest.json]");
Console.Error.WriteLine("       MauiNT.Designer.SurfaceHost --render-out <file> --file <xaml|sample:name> [--render-scale s] [--render-size WxH]");
return 2;
