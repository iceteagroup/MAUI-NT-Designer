// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using MauiNT.Designer.Core.Hosting;

namespace MauiNT.Designer.SurfaceHost.Tests;

/// <summary>
/// Markup alone must not run code on the machine when a document opens: no object of a system type that reaches it
/// (a file, a process) and no x:FactoryMethod call on one. Other factory methods run, unless project code is disabled.
/// </summary>
[Collection(nameof(MarkupPolicyTests))]
public sealed class MarkupPolicyTests : IDisposable
{
    private const string Namespaces = """xmlns="http://schemas.microsoft.com/dotnet/2021/maui" xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml" xmlns:sys="clr-namespace:System;assembly=System.Runtime" xmlns:io="clr-namespace:System.IO;assembly=System.Runtime" """;

    private readonly string dir = Directory.CreateTempSubdirectory("designer-markup-policy-").FullName;

    static MarkupPolicyTests() => Environment.SetEnvironmentVariable("MAUINT_PLATFORM", "headless");

    public void Dispose() => Directory.Delete(dir, recursive: true);

    private string Marker => Path.Combine(dir, "ran.txt");

    private static async Task<HostDiagnostic[]> LoadAsync(string xaml)
    {
        MauiUi ui = await MauiUi.StartAsync();
        return await ui.InvokeAsync(() => MauiXamlLoader.Load(xaml, null).Diagnostics);
    }

    [Fact]
    public async Task AFactoryMethodOnAFileTypeIsNotCalled()
    {
        string xaml = $$"""
            <ContentView {{Namespaces}}>
                <ContentView.Resources>
                    <io:FileStream x:Key="file" x:FactoryMethod="io:File.Create">
                        <x:Arguments><x:String>{{Marker}}</x:String></x:Arguments>
                    </io:FileStream>
                </ContentView.Resources>
                <VerticalStackLayout>
                    <io:FileInfo x:FactoryMethod="new"><x:Arguments><x:String>{{Marker}}</x:String></x:Arguments></io:FileInfo>
                    <Label Text="OK"/>
                </VerticalStackLayout>
            </ContentView>
            """;
        HostDiagnostic[] diagnostics = await LoadAsync(xaml);

        Assert.False(File.Exists(Marker));
        Assert.Contains(diagnostics, d => d.Message.Contains("System.IO", StringComparison.Ordinal) && d.Message.Contains("does not", StringComparison.Ordinal));
    }

    [Fact]
    public async Task OtherFactoryMethodsRunUnlessProjectCodeIsDisabled()
    {
        string xaml = $$"""
            <ContentView {{Namespaces}}>
                <ContentView.Resources>
                    <x:Int32 x:Key="five" x:FactoryMethod="Parse"><x:Arguments><x:String>5</x:String></x:Arguments></x:Int32>
                </ContentView.Resources>
                <Label Text="OK"/>
            </ContentView>
            """;
        Assert.DoesNotContain(await LoadAsync(xaml), d => d.Message.Contains("x:FactoryMethod", StringComparison.Ordinal));

        MarkupPolicy.ProjectCodeDisabled = true;
        try
        {
            Assert.Contains(await LoadAsync(xaml), d => d.Message.Contains("project code is disabled", StringComparison.Ordinal));
        }
        finally
        {
            MarkupPolicy.ProjectCodeDisabled = false;
        }
    }
}
