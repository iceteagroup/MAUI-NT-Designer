// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;

namespace MauiNT.Designer.VisualStudio;

/// <summary>GUIDs and command ids (keep in sync with Commands.vsct).</summary>
internal static class PackageIds
{
    public const string PackageGuidString = "09f630c5-f2f3-43e5-af35-d5956afdda01";
    public const string XamlSelectedContextGuidString = "09f630c5-f2f3-43e5-af35-d5956afdda0a";
    public const string EditorFactoryGuidString = "09f630c5-f2f3-43e5-af35-d5956afdda02";
    public const string CommandSetGuidString = "09f630c5-f2f3-43e5-af35-d5956afdda03";
    public const string PropertiesWindowGuidString = "09f630c5-f2f3-43e5-af35-d5956afdda04";
    public const string OutlineWindowGuidString = "09f630c5-f2f3-43e5-af35-d5956afdda05";
    public const string ToolboxWindowGuidString = "09f630c5-f2f3-43e5-af35-d5956afdda06";
    public const string DataWindowGuidString = "09f630c5-f2f3-43e5-af35-d5956afdda08";
    public const string ResourcesWindowGuidString = "09f630c5-f2f3-43e5-af35-d5956afdda09";
    public const string OptionsPageGuidString = "09f630c5-f2f3-43e5-af35-d5956afdda0b"; // also in registration.json

    public static readonly Guid CommandSet = new(CommandSetGuidString);

    public const int ShowProperties = 0x0100;
    public const int ShowOutline = 0x0101;
    public const int ShowToolbox = 0x0102;
    public const int ShowData = 0x0103;
    public const int CopyMcpConfiguration = 0x0104;
    public const int OpenInDesigner = 0x0105;
    public const int ShowResources = 0x0106;
    public const int OpenInDesignerFromTools = 0x0107; // the Tools menu's copy, always visible
}
