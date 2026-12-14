// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

namespace MauiNT.Designer.Protocol.Messages;

/// <summary>
/// The MAUI preview (M5): the device a page is shown on, the platform and idiom the XAML sees (OnPlatform, OnIdiom,
/// <c>DeviceInfo</c>), the app theme (AppThemeBinding, light or dark) and the MAUI NT theme the controls are drawn
/// with. Every document of the server is shown with the same settings, kept per user.
/// </summary>
public sealed record PreviewSettings
{
    /// <summary>Gets the device's id (<see cref="PreviewDevice.Id"/>); <c>desktop</c> shows documents at their design size.</summary>
    public required string Device { get; init; }

    /// <summary>Gets the platform the XAML sees: <c>Default</c> (MAUI NT's own, the operating system's), <c>Android</c>, <c>iOS</c>, <c>MacCatalyst</c> or <c>WinUI</c>.</summary>
    public required string Platform { get; init; }

    /// <summary>Gets the idiom the XAML sees: <c>Default</c>, <c>Phone</c>, <c>Tablet</c>, <c>Desktop</c>, <c>TV</c> or <c>Watch</c>.</summary>
    public required string Idiom { get; init; }

    /// <summary>Gets the app theme: <c>System</c> (the default), <c>Light</c> or <c>Dark</c>.</summary>
    public required string AppTheme { get; init; }

    /// <summary>Gets the MAUI NT theme family: <c>Native</c> (the system's family, the default), <c>Fluent</c>, <c>Material</c>, <c>iOS</c>, <c>Bootstrap</c>, <c>Breeze</c> or <c>Aero2</c>.</summary>
    public required string NtTheme { get; init; }
}

/// <summary>A device of the preview: the screen a page fills, and the platform and idiom it stands for.</summary>
public sealed record PreviewDevice
{
    /// <summary>Gets the id (<c>phone-android</c>).</summary>
    public required string Id { get; init; }

    /// <summary>Gets the name shown (<c>Android phone</c>).</summary>
    public required string DisplayName { get; init; }

    /// <summary>Gets the screen's width in device-independent units, or null for the design size (<c>desktop</c>).</summary>
    public double? Width { get; init; }

    /// <summary>Gets the screen's height in device-independent units, or null for the design size.</summary>
    public double? Height { get; init; }

    /// <summary>Gets the platform the device sets.</summary>
    public required string Platform { get; init; }

    /// <summary>Gets the idiom the device sets.</summary>
    public required string Idiom { get; init; }
}

/// <summary>Reads the preview settings and their choices.</summary>
[RpcMethod("preview/options", RpcMessageKind.Request, Result = typeof(PreviewOptionsResult))]
public sealed record PreviewOptionsParams
{
}

/// <summary>Result of <c>preview/options</c>.</summary>
public sealed record PreviewOptionsResult
{
    /// <summary>Gets the current settings.</summary>
    public required PreviewSettings Settings { get; init; }

    /// <summary>Gets the devices.</summary>
    public required PreviewDevice[] Devices { get; init; }

    /// <summary>Gets the platforms.</summary>
    public required string[] Platforms { get; init; }

    /// <summary>Gets the idioms.</summary>
    public required string[] Idioms { get; init; }

    /// <summary>Gets the app themes.</summary>
    public required string[] AppThemes { get; init; }

    /// <summary>Gets the MAUI NT theme families.</summary>
    public required string[] NtThemes { get; init; }
}

/// <summary>
/// Changes the preview; omitted values are unchanged. A device also sets its platform and idiom, unless they are given.
/// The surface host restarts with the new settings and every document loads again (its view state kept); every session
/// is told with <c>preview/changed</c>.
/// </summary>
[RpcMethod("preview/set", RpcMessageKind.Request, Result = typeof(EmptyResult))]
public sealed record SetPreviewParams
{
    /// <summary>Gets the device's id.</summary>
    public string? Device { get; init; }

    /// <summary>Gets the platform.</summary>
    public string? Platform { get; init; }

    /// <summary>Gets the idiom.</summary>
    public string? Idiom { get; init; }

    /// <summary>Gets the app theme.</summary>
    public string? AppTheme { get; init; }

    /// <summary>Gets the MAUI NT theme family.</summary>
    public string? NtTheme { get; init; }
}

/// <summary>The preview changed (from any page or IDE of the server): the new settings.</summary>
[RpcMethod("preview/changed", RpcMessageKind.ServerNotification)]
public sealed record PreviewChangedParams
{
    /// <summary>Gets the settings.</summary>
    public required PreviewSettings Settings { get; init; }
}
