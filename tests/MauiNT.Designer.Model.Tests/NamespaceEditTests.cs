// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using MauiNT.Designer.SurfaceHost;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;

namespace MauiNT.Designer.Model.Tests;

/// <summary>
/// Documents whose MAUI namespace has a prefix, and project controls: each case edits a document through the
/// designer's commands and compares the whole result, golden; the result must load again with nothing to report.
/// </summary>
public sealed class NamespaceEditTests
{
    private const string Prefixed = """
        <maui:AbsoluteLayout xmlns:maui="http://schemas.microsoft.com/dotnet/2021/maui"
                             xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
                             WidthRequest="400" HeightRequest="300">
            <maui:Button x:Name="ok" maui:AbsoluteLayout.LayoutBounds="20,20,80,24" BackgroundColor="Red" Text="OK"/>
        </maui:AbsoluteLayout>
        """;

    private const string Plain = """
        <AbsoluteLayout xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                        xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
                        WidthRequest="400" HeightRequest="300">
            <Button x:Name="ok" AbsoluteLayout.LayoutBounds="20,20,80,24" Text="OK"/>
        </AbsoluteLayout>
        """;

    [Fact]
    public Task ADropIntoADocumentWhoseMauiNamespaceHasAPrefix() => Check(Prefixed, doc =>
        doc.Commands.Add(typeof(Border), 0, new Rect(200, 100, 0, 0), new Size(100, 100)), """
        <maui:AbsoluteLayout xmlns:maui="http://schemas.microsoft.com/dotnet/2021/maui"
                             xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
                             WidthRequest="400" HeightRequest="300">
            <maui:Button x:Name="ok" maui:AbsoluteLayout.LayoutBounds="20,20,80,24" BackgroundColor="Red" Text="OK"/>
            <maui:Border Stroke="Black" StrokeThickness="1" maui:AbsoluteLayout.LayoutBounds="200,100,100,100"/>
        </maui:AbsoluteLayout>
        """);

    [Fact]
    public Task AProjectControlIsWrittenWithAClrNamespace() => Check(Plain, doc =>
        doc.Commands.Add(typeof(TestBadge), 0, new Rect(20, 200, 0, 0), new Size(120, 16)), """
        <AbsoluteLayout xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                        xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
                        WidthRequest="400" HeightRequest="300" xmlns:local="clr-namespace:MauiNT.Designer.Model.Tests;assembly=MauiNT.Designer.Model.Tests">
            <Button x:Name="ok" AbsoluteLayout.LayoutBounds="20,20,80,24" Text="OK"/>
            <local:TestBadge AbsoluteLayout.LayoutBounds="20,200,120,16"/>
        </AbsoluteLayout>
        """);

    [Fact]
    public Task AProjectControlInAPrefixedDocumentGetsItsOwnPrefixToo() => Check(Prefixed, doc =>
        doc.Commands.Add(typeof(TestBadge), 0, new Rect(20, 200, 0, 0), new Size(120, 16)), """
        <maui:AbsoluteLayout xmlns:maui="http://schemas.microsoft.com/dotnet/2021/maui"
                             xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
                             WidthRequest="400" HeightRequest="300" xmlns:local="clr-namespace:MauiNT.Designer.Model.Tests;assembly=MauiNT.Designer.Model.Tests">
            <maui:Button x:Name="ok" maui:AbsoluteLayout.LayoutBounds="20,20,80,24" BackgroundColor="Red" Text="OK"/>
            <local:TestBadge maui:AbsoluteLayout.LayoutBounds="20,200,120,16"/>
        </maui:AbsoluteLayout>
        """);

    [Fact]
    public Task MarkupIsWrittenWithTheDocumentsPrefix() => Check(Prefixed, doc =>
        doc.Commands.AddMarkup("Add Label", "<Label Text=\"{}{Binding Name}\" TextColor=\"{StaticResource Accent}\"/>", 0, new Rect(20, 100, 0, 0), new Size(120, 24)), """
        <maui:AbsoluteLayout xmlns:maui="http://schemas.microsoft.com/dotnet/2021/maui"
                             xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
                             WidthRequest="400" HeightRequest="300">
            <maui:Button x:Name="ok" maui:AbsoluteLayout.LayoutBounds="20,20,80,24" BackgroundColor="Red" Text="OK"/>
            <maui:Label Text="{}{Binding Name}" TextColor="{maui:StaticResource Accent}" maui:AbsoluteLayout.LayoutBounds="20,100,120,24"/>
        </maui:AbsoluteLayout>
        """, reloads: false);

    private static Task<bool> Check(string source, Func<LiveDocument, CommandResult> edit, string expected, bool reloads = true) => LiveDocument.RunAsync(source, doc =>
    {
        edit(doc);
        Assert.Empty(doc.Features.Failures);
        Assert.Equal(expected.ReplaceLineEndings("\n"), doc.Text);

        // What was written loads again, with nothing to report.
        if (reloads)
        {
            LoadedDocument reloaded = MauiXamlLoader.Load(doc.Text, null);
            Assert.True(reloaded.Diagnostics.Length == 0, string.Join("\n", reloaded.Diagnostics.Select(d => d.Message)));
        }

        return true;
    });
}
