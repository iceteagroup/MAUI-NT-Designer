// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

namespace MauiNT.Designer.Core.Hosting;

/// <summary>
/// The surface host's log on stderr (Phase 16r). The server relays a line that starts with <see cref="SafePrefix"/> at
/// warning: the host writes only names, operations and exception types there. Anything else (an exception's message or
/// stack, which can quote the XAML or user code, and whatever the runtime prints) goes to the server's debug level only.
/// </summary>
public static class HostStderr
{
    /// <summary>The prefix of a line the server may log at warning.</summary>
    public const string SafePrefix = "[safe] ";

    /// <summary>Writes a safe summary line and, when given, a detail line for the debug log.</summary>
    public static void Write(string summary, string? detail = null)
    {
        Console.Error.WriteLine(SafePrefix + "surface host: " + summary.ReplaceLineEndings(" "));
        if (detail is not null)
        {
            Console.Error.WriteLine("surface host detail: " + detail);
        }
    }
}
