// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

namespace MauiNT.Designer.Core.Hosting;

/// <summary>
/// The MAUI NT variables a surface host may inherit. MAUI NT reads many <c>MAUINT_*</c> and <c>MG_*</c> variables meant
/// for applications (<c>MAUINT_QUIT_AFTER</c> ends the process, <c>MAUINT_SNAPSHOT</c> writes a file, <c>MAUINT_MCP</c>
/// starts a server, <c>MG_A11Y_DUMP</c> and <c>MAUINT_VERBOSE</c> print): a designer started from a shell or an IDE
/// that has them set must not pass them on. Only the designer's own variables and the preview's are kept.
/// </summary>
public static class HostEnvironment
{
    // The preview's variables (the server sets them for each host; M5) and the designer's own.
    private static readonly string[] Kept = ["MAUINT_THEME", "MAUINT_DEVICE_PLATFORM", "MAUINT_DEVICE_IDIOM", "MAUINT_PLATFORM"];

    /// <summary>Gets a value indicating whether a surface host may inherit a variable.</summary>
    public static bool IsInherited(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        bool maui = name.StartsWith("MAUINT_", StringComparison.OrdinalIgnoreCase) || name.StartsWith("MG_", StringComparison.OrdinalIgnoreCase);
        return !maui
            || name.StartsWith("MAUINT_DESIGNER_", StringComparison.OrdinalIgnoreCase)
            || Kept.Contains(name, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Removes from an environment the variables a surface host must not inherit.</summary>
    public static void Clean(IDictionary<string, string?> environment)
    {
        ArgumentNullException.ThrowIfNull(environment);
        foreach (string name in environment.Keys.Where(n => !IsInherited(n)).ToArray())
        {
            environment.Remove(name);
        }
    }

    /// <summary>Removes from this process the variables a surface host must not inherit (the host, at its start).</summary>
    public static void CleanProcess()
    {
        foreach (string name in Environment.GetEnvironmentVariables().Keys.Cast<object>().Select(k => k.ToString()!).Where(n => !IsInherited(n)).ToArray())
        {
            Environment.SetEnvironmentVariable(name, null);
        }
    }
}
