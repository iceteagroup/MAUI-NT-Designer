// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using MauiNT.Designer.Hosts;

namespace MauiNT.Designer.Server.Tests;

/// <summary>
/// M7: which XAML files the IDE hosts offer the designer on, and which bundled server designs a project
/// (hosts/common/MauiNtProjects.cs, compiled into the Visual Studio extension and the Rider backend; VS Code's
/// src/projects.ts has the same rules and its own tests).
/// </summary>
public sealed class MauiNtProjectsTests : IDisposable
{
    private const string Maui = "xmlns=\"http://schemas.microsoft.com/dotnet/2021/maui\" xmlns:x=\"http://schemas.microsoft.com/winfx/2009/xaml\"";
    private readonly string folder = Directory.CreateTempSubdirectory("mauint-projects-").FullName;

    public void Dispose() => Directory.Delete(folder, recursive: true);

    [Theory]
    [InlineData("<Project Sdk=\"MAUI-NT/0.1.0-preview.1\"></Project>", null, true)]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><PackageReference Include=\"MAUI-NT\" Version=\"0.1.0\" /></ItemGroup></Project>", null, true)]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><UseMauiNt>true</UseMauiNt></PropertyGroup></Project>", null, true)]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk\"><Import Project=\"$(MauiNtRoot)/samples/MauiNt.Sample.props\" /></Project>", null, true)]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk\"></Project>", "{\"libraries\":{\"MAUI-NT/0.1.0\":{}}}", true)]
    // The package id since the IceTeaGroup.* prefix (the old MAUI-NT above is still recognized).
    [InlineData("<Project Sdk=\"IceTeaGroup.MAUI-NT/1.0.0-preview.1\"></Project>", null, true)]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><PackageReference Include=\"IceTeaGroup.MAUI-NT\" Version=\"1.0.0\" /></ItemGroup></Project>", null, true)]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk\"></Project>", "{\"libraries\":{\"IceTeaGroup.MAUI-NT/1.0.0\":{}}}", true)]
    // Stock MAUI, WPF NT, a comment that names MAUI NT, and a WPF project are not MAUI NT's.
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><UseMaui>true</UseMaui></PropertyGroup></Project>", "{\"libraries\":{\"Microsoft.Maui.Controls/10.0.0\":{}}}", false)]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><PackageReference Include=\"WpfNt\" /></ItemGroup></Project>", null, false)]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk\"><!-- not MauiNt yet --></Project>", null, false)]
    [InlineData("<Project Sdk=\"MAUI-NT/0.1.0\"><PropertyGroup><UseWPF>true</UseWPF></PropertyGroup></Project>", null, false)]
    public void TellsMauiNtProjects(string project, string? assets, bool expected) =>
        Assert.Equal(expected, MauiNtProjects.IsMauiNtProjectText(project, assets));

    [Theory]
    [InlineData("<ContentPage " + Maui + "/>", true)]
    [InlineData("<?xml version=\"1.0\"?>\n<!-- <Window xmlns=\"x\"/> -->\n<Shell " + Maui + " Title=\"a > b\"/>", true)]
    [InlineData("<m:ContentView xmlns:m=\"http://schemas.microsoft.com/dotnet/2021/maui\" xmlns=\"urn:other\"/>", true)]
    [InlineData("<Application " + Maui + "/>", true)]
    // MAUI's global namespace, and MAUI's implicit xmlns (no default namespace declared).
    [InlineData("<ContentPage xmlns=\"http://schemas.microsoft.com/dotnet/maui/global\"/>", true)]
    [InlineData("<ContentPage x:Class=\"App.Page\"><Label/></ContentPage>", true)]
    [InlineData("<m:ContentPage x:Class=\"App.Page\"/>", false)]
    // WPF, WinUI and Xamarin.Forms XAML, and MAUI's namespace on a prefix the root does not use.
    [InlineData("<Window xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\"/>", false)]
    [InlineData("<Page xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:m=\"http://schemas.microsoft.com/dotnet/2021/maui\"/>", false)]
    [InlineData("<ContentPage xmlns=\"http://xamarin.com/schemas/2014/forms\"/>", false)]
    [InlineData("not xaml", false)]
    public void TellsMauiXaml(string text, bool expected) => Assert.Equal(expected, MauiNtProjects.IsMauiXaml(text));

    [Fact]
    public void OffersTheDesignerOnMauiXamlOfMauiNtProjectsAndOfNoProject()
    {
        string page = "<ContentPage " + Maui + "/>";
        string wpf = "<Window xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\"/>";

        // No project: MAUI XAML only.
        Assert.Null(MauiNtProjects.NearestProject(Write("loose/Page.xaml", page)));
        Assert.True(MauiNtProjects.IsDesignableFile(Path.Combine(folder, "loose/Page.xaml")));
        Assert.False(MauiNtProjects.IsDesignableFile(Write("loose/Window.xaml", wpf)));

        // A MAUI NT project, found from a page in a subfolder.
        string nt = Write("nt/App.csproj", "<Project Sdk=\"MAUI-NT/0.1.0\"></Project>");
        string ntPage = Write("nt/Views/Page.xaml", page);
        Assert.Equal(nt, MauiNtProjects.NearestProject(ntPage));
        Assert.True(MauiNtProjects.IsDesignableFile(ntPage));

        // A stock MAUI project keeps its XAML for Microsoft's MAUI tooling.
        Write("maui/App.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><UseMaui>true</UseMaui></PropertyGroup></Project>");
        Assert.False(MauiNtProjects.IsDesignableFile(Write("maui/Page.xaml", page)));
        Assert.False(MauiNtProjects.IsDesignableFile(Path.Combine(folder, "missing.xaml")));
    }

    [Theory]
    [InlineData("<Project Sdk=\"MAUI-NT/0.1.0\"></Project>", "net10.0")]
    [InlineData("<Project Sdk=\"IceTeaGroup.MAUI-NT/1.0.0\"></Project>", "net10.0")]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>", "net10.0")]
    [InlineData("<Project Sdk=\"MAUI-NT/0.1.0\"><PropertyGroup><TargetFrameworks>net10.0;net11.0</TargetFrameworks></PropertyGroup></Project>", "net10.0")]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFrameworks>net10.0-android;net10.0</TargetFrameworks></PropertyGroup></Project>", "net10.0")]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net12.0</TargetFramework></PropertyGroup></Project>", "net10.0")]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net9.0</TargetFramework></PropertyGroup></Project>", "net10.0")]
    [InlineData(null, "net10.0")]
    public void ChoosesTheServerOfTheProjectsFramework(string? project, string expected) =>
        Assert.Equal(expected, MauiNtProjects.ServerFramework(project, _ => true));

    // Only .NET 10 installed: the targeted framework whose runtime is there, else the installed one (which runs and
    // tells what the project needs), never a server that cannot start.
    [Theory]
    [InlineData("<Project Sdk=\"MAUI-NT/0.1.0\"></Project>", "net10.0")]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>", "net10.0")]
    [InlineData("<Project Sdk=\"MAUI-NT/0.1.0\"><PropertyGroup><TargetFrameworks>net10.0;net11.0</TargetFrameworks></PropertyGroup></Project>", "net10.0")]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net12.0</TargetFramework></PropertyGroup></Project>", "net10.0")]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>$(Tfm)</TargetFramework></PropertyGroup></Project>", "net10.0")]
    [InlineData(null, "net10.0")]
    public void ChoosesAServerThatRuns(string? project, string expected) =>
        Assert.Equal(expected, MauiNtProjects.ServerFramework(project, major => major == 10));

    // No runtime found: the project's framework.
    [Theory]
    [InlineData("<Project Sdk=\"MAUI-NT/0.1.0\"></Project>", "net10.0")]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>", "net10.0")]
    [InlineData(null, "net10.0")]
    public void ChoosesTheProjectsServerWithNoRuntimeFound(string? project, string expected) =>
        Assert.Equal(expected, MauiNtProjects.ServerFramework(project, _ => false));

    [Fact]
    public void ReadsFrameworksAndMauiNtFromDirectoryBuildPropsAndArtifacts()
    {
        // The frameworks of a Directory.Build.props; MAUI NT brought by it.
        Write("repo/Directory.Build.props", "<Project><PropertyGroup><TargetFramework>net10.0</TargetFramework><UseMauiNt>true</UseMauiNt></PropertyGroup></Project>");
        string app = Write("repo/src/App/App.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"></Project>");
        Assert.Equal(["net10.0"], MauiNtProjects.TargetFrameworks(MauiNtProjects.FrameworksText(app)!));
        Assert.True(MauiNtProjects.IsMauiNtProject(app));

        // UseArtifactsOutput: the restore in artifacts/obj/<project>/, its frameworks when no file names them.
        Write("arts/Directory.Build.props", "<Project><PropertyGroup><UseArtifactsOutput>true</UseArtifactsOutput></PropertyGroup></Project>");
        string lib = Write("arts/src/Lib/Lib.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"></Project>");
        Assert.False(MauiNtProjects.IsMauiNtProject(lib));
        string assets = Write("arts/artifacts/obj/Lib/project.assets.json", "{\"targets\":{\"net10.0\":{\"MauiNt.Drawn/1.0.0\":{}}},\"libraries\":{\"MauiNt.Drawn/1.0.0\":{}}}");
        Assert.Equal(assets, MauiNtProjects.AssetsFile(lib));
        Assert.True(MauiNtProjects.IsMauiNtProject(lib));
        Assert.Equal(["net10.0"], MauiNtProjects.TargetFrameworks(MauiNtProjects.FrameworksText(lib)!));

        // An obj folder the project names.
        string named = Write("named/App.csproj", "<Project><PropertyGroup><MSBuildProjectExtensionsPath>$(MSBuildProjectDirectory)/../build/$(MSBuildProjectName)/</MSBuildProjectExtensionsPath></PropertyGroup></Project>");
        string namedAssets = Write("build/App/project.assets.json", "{}");
        Assert.Equal(Path.GetFullPath(namedAssets), MauiNtProjects.AssetsFile(named));

        // A stock MAUI project beside a repository-wide property that only names MAUI NT's folder stays stock.
        Write("mixed/Directory.Build.props", "<Project><PropertyGroup><MauiNtRoot>../MAUI-NT</MauiNtRoot></PropertyGroup></Project>");
        Assert.False(MauiNtProjects.IsMauiNtProject(Write("mixed/Maui/Maui.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><UseMaui>true</UseMaui></PropertyGroup></Project>")));

        // UseMauiNt with a condition; frameworks the props names only by a property, from the restore instead; an obj
        // folder written with backslashes.
        Write("cond/Directory.Build.props", "<Project><PropertyGroup><TargetFramework>$(NetVersion)</TargetFramework><UseMauiNt Condition=\"'$(UseMauiNt)' == ''\">true</UseMauiNt><MSBuildProjectExtensionsPath>$(MSBuildThisFileDirectory)obj\\$(MSBuildProjectName)\\</MSBuildProjectExtensionsPath></PropertyGroup></Project>");
        string conditioned = Write("cond/src/App/App.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"></Project>");
        Assert.True(MauiNtProjects.IsMauiNtProject(conditioned));
        string declared = Write("cond/obj/App/project.assets.json", "{\"targets\":{\"net10.0\":{}}}");
        Assert.Equal(Path.GetFullPath(declared), MauiNtProjects.AssetsFile(conditioned));
        Assert.Equal(["net10.0"], MauiNtProjects.TargetFrameworks(MauiNtProjects.FrameworksText(conditioned)!));
    }

    [Fact]
    public void FindsTheBundledServerOfTheProjectsFramework()
    {
        string server = Path.Combine(folder, "server");
        Assert.Null(MauiNtProjects.BundledServer(server, null, _ => true));
        string net10 = Write("server/net10.0/MauiNT.Designer.Server.dll", string.Empty);
        string project10 = Write("p10/App.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>");
        string sdkProject = Write("p11/App.csproj", "<Project Sdk=\"MAUI-NT/0.1.0\"></Project>");

        // The designer is built for net10.0 only (MAUI NT's framework): its server designs every project.
        Assert.Equal(net10, MauiNtProjects.BundledServer(server, project10, _ => true));
        Assert.Equal(net10, MauiNtProjects.BundledServer(server, sdkProject, _ => true));
        Assert.Equal(net10, MauiNtProjects.BundledServer(server, null, _ => true));
        Assert.Equal(net10, MauiNtProjects.BundledServer(server, null, major => major == 10));

        // A server directly in the folder (no framework folder).
        File.Delete(net10);
        string flat = Write("server/MauiNT.Designer.Server.dll", string.Empty);
        Assert.Equal(flat, MauiNtProjects.BundledServer(server, sdkProject, _ => true));
    }

    [Fact]
    public void ReadsTheInstalledRuntimes()
    {
        const string output = "Microsoft.AspNetCore.App 11.0.1 [/d/shared/Microsoft.AspNetCore.App]\nMicrosoft.NETCore.App 10.0.2 [/d/shared/Microsoft.NETCore.App]\n";
        // The server needs ASP.NET Core's runtime as well.
        Assert.False(MauiNtProjects.ListsRuntime(output, 10));
        Assert.False(MauiNtProjects.ListsRuntime(output, 11));
        Assert.True(MauiNtProjects.ListsRuntime(output + "Microsoft.AspNetCore.App 10.0.2 [/d/shared/Microsoft.AspNetCore.App]\n", 10));
        Assert.True(MauiNtProjects.HasRuntime(Environment.Version.Major)); // the runtime these tests run on
    }

    private string Write(string relative, string text)
    {
        string path = Path.GetFullPath(Path.Combine(folder, relative)); // with the system's separators
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }
}
