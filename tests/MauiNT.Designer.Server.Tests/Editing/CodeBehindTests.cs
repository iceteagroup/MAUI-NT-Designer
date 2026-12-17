// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using MauiNT.Designer.Server.Editing;

namespace MauiNT.Designer.Server.Tests.Editing;

/// <summary>A new handler's sender in a nullable context is <c>object?</c>, as EventHandler declares it (no CS8622).</summary>
public sealed class CodeBehindTests : IDisposable
{
    private const string Code = """
        namespace App;

        public partial class MainPage : ContentPage
        {
            public MainPage()
            {
                InitializeComponent();
            }
        }
        """;

    private readonly string dir = Directory.CreateTempSubdirectory("designer-codebehind-").FullName;

    public void Dispose() => Directory.Delete(dir, recursive: true);

    [Fact]
    public void TheSenderIsNullableInANullableContext()
    {
        string[] parameters = ["object sender", "System.EventArgs e"];
        Assert.Contains("private void OnOk(object? sender, System.EventArgs e)", CodeBehind.AddHandler(Code, "App.MainPage", "OnOk", parameters, nullable: true).NewText, StringComparison.Ordinal);
        Assert.Contains("private void OnOk(object sender, System.EventArgs e)", CodeBehind.AddHandler(Code, "App.MainPage", "OnOk", parameters).NewText, StringComparison.Ordinal);
    }

    [Fact]
    public void TheNullableContextIsTheFilesDirectiveElseTheProjects()
    {
        string code = Path.Combine(dir, "MainPage.xaml.cs");
        File.WriteAllText(Path.Combine(dir, "App.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><Nullable>enable</Nullable></PropertyGroup></Project>");
        Assert.True(CodeBehind.IsNullableEnabled(code, Code));
        Assert.False(CodeBehind.IsNullableEnabled(code, "#nullable disable\n" + Code));

        File.WriteAllText(Path.Combine(dir, "App.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\"/>");
        Assert.False(CodeBehind.IsNullableEnabled(code, Code));
        Assert.True(CodeBehind.IsNullableEnabled(code, "#nullable enable\n" + Code));
        File.WriteAllText(Path.Combine(dir, "Directory.Build.props"), "<Project><PropertyGroup><Nullable>enable</Nullable></PropertyGroup></Project>");
        Assert.True(CodeBehind.IsNullableEnabled(code, Code));
    }
}
