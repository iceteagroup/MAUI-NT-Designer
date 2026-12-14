// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using Microsoft.Maui.Controls;

// A project namespace mapped to MAUI's global namespace, as .NET 10's templates do.
[assembly: XmlnsDefinition(MauiNT.Designer.Serialization.Xaml.XamlNamespaces.MauiGlobal, "MauiNT.Designer.Model.Tests.Global")]

namespace MauiNT.Designer.Model.Tests.Global;

/// <summary>A project type in a namespace mapped to MAUI's global namespace.</summary>
public sealed class GlobalItem
{
    /// <summary>Gets or sets the title.</summary>
    public string? Title { get; set; }
}
