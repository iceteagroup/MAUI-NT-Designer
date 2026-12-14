// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Globalization;
using MauiNT.Designer.Protocol.Messages;

namespace MauiNT.Designer.Server.Editing;

/// <summary>
/// The MAUI preview's choices (M5) and how the surface host gets them: MAUI NT reads the platform, the idiom and the
/// theme from its environment (<c>MAUINT_DEVICE_PLATFORM</c>, <c>MAUINT_DEVICE_IDIOM</c>, <c>MAUINT_THEME</c>), and
/// the host sizes a page to the device's screen (<c>MAUINT_DESIGNER_DEVICE_SIZE</c>). The server does not load MAUI,
/// so the theme families are MAUI NT's built-in ones by name.
/// </summary>
internal static class Preview
{
    /// <summary>The variable the surface host sizes pages by (<c>WxH</c>).</summary>
    public const string DeviceSizeVariable = "MAUINT_DESIGNER_DEVICE_SIZE";

    /// <summary>The value that leaves a setting to MAUI NT.</summary>
    public const string Default = "Default";

    public static readonly PreviewSettings Defaults = new() { Device = "desktop", Platform = Default, Idiom = Default, AppTheme = "System", NtTheme = "Native" };

    public static readonly PreviewDevice[] Devices =
    [
        new() { Id = "desktop", DisplayName = "Design size", Platform = Default, Idiom = Default },
        new() { Id = "phone-android", DisplayName = "Android phone (412 × 915)", Width = 412, Height = 915, Platform = "Android", Idiom = "Phone" },
        new() { Id = "phone-ios", DisplayName = "iPhone (393 × 852)", Width = 393, Height = 852, Platform = "iOS", Idiom = "Phone" },
        new() { Id = "tablet-android", DisplayName = "Android tablet (800 × 1280)", Width = 800, Height = 1280, Platform = "Android", Idiom = "Tablet" },
        new() { Id = "tablet-ios", DisplayName = "iPad (820 × 1180)", Width = 820, Height = 1180, Platform = "iOS", Idiom = "Tablet" },
        new() { Id = "desktop-windows", DisplayName = "Windows desktop (1366 × 768)", Width = 1366, Height = 768, Platform = "WinUI", Idiom = "Desktop" },
        new() { Id = "desktop-mac", DisplayName = "Mac desktop (1440 × 900)", Width = 1440, Height = 900, Platform = "MacCatalyst", Idiom = "Desktop" },
    ];

    public static readonly string[] Platforms = [Default, "Android", "iOS", "MacCatalyst", "WinUI"];

    public static readonly string[] Idioms = [Default, "Phone", "Tablet", "Desktop", "TV", "Watch"];

    public static readonly string[] AppThemes = ["System", "Light", "Dark"];

    public static readonly string[] NtThemes = ["Native", "Fluent", "Material", "iOS", "Bootstrap", "Breeze", "Aero2"];

    /// <summary>The settings with every unknown value (a file of another version) replaced by its default.</summary>
    public static PreviewSettings Normalize(PreviewSettings? settings) => settings is null ? Defaults : new PreviewSettings
    {
        Device = Devices.Any(d => d.Id == settings.Device) ? settings.Device : Defaults.Device,
        Platform = Platforms.Contains(settings.Platform) ? settings.Platform : Defaults.Platform,
        Idiom = Idioms.Contains(settings.Idiom) ? settings.Idiom : Defaults.Idiom,
        AppTheme = AppThemes.Contains(settings.AppTheme) ? settings.AppTheme : Defaults.AppTheme,
        NtTheme = NtThemes.Contains(settings.NtTheme) ? settings.NtTheme : Defaults.NtTheme,
    };

    /// <summary>The settings after a change: a new device brings its platform and idiom unless they are given too.</summary>
    /// <returns>The settings, or an error for people.</returns>
    public static (PreviewSettings? Settings, string? Error) Change(PreviewSettings current, SetPreviewParams change)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(change);
        if (change.Device is { } id && Devices.FirstOrDefault(d => d.Id == id) is null)
        {
            return (null, $"'{id}' is not a device ({string.Join(", ", Devices.Select(d => d.Id))}).");
        }

        string? error = Check(change.Platform, Platforms, "platform") ?? Check(change.Idiom, Idioms, "idiom")
            ?? Check(change.AppTheme, AppThemes, "app theme") ?? Check(change.NtTheme, NtThemes, "MAUI NT theme");
        if (error is not null)
        {
            return (null, error);
        }

        PreviewDevice? device = change.Device is { } chosen ? Devices.First(d => d.Id == chosen) : null;
        return (new PreviewSettings
        {
            Device = device?.Id ?? current.Device,
            Platform = change.Platform ?? device?.Platform ?? current.Platform,
            Idiom = change.Idiom ?? device?.Idiom ?? current.Idiom,
            AppTheme = change.AppTheme ?? current.AppTheme,
            NtTheme = change.NtTheme ?? current.NtTheme,
        }, null);
    }

    private static string? Check(string? value, string[] values, string what) =>
        value is null || values.Contains(value) ? null : $"'{value}' is not a {what} ({string.Join(", ", values)}).";

    /// <summary>The surface host's environment for the settings: a variable with a null value is removed.</summary>
    public static Dictionary<string, string?> Environment(PreviewSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        PreviewDevice? device = Devices.FirstOrDefault(d => d.Id == settings.Device);
        return new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["MAUINT_DEVICE_PLATFORM"] = settings.Platform == Default ? null : settings.Platform,
            ["MAUINT_DEVICE_IDIOM"] = settings.Idiom == Default ? null : settings.Idiom,
            // A family that follows the app theme, or its fixed variant (Fluent.Dark; Native.Dark is the system's family).
            ["MAUINT_THEME"] = settings.AppTheme == "System" ? (settings.NtTheme == "Native" ? null : settings.NtTheme) : $"{settings.NtTheme}.{settings.AppTheme}",
            [DeviceSizeVariable] = device is { Width: { } width, Height: { } height }
                ? string.Create(CultureInfo.InvariantCulture, $"{width}x{height}")
                : null,
        };
    }
}
