// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Text.Json;
using MauiNT.Designer.Core.Hosting;
using MauiNT.Designer.Server.SurfaceHost;

namespace MauiNT.Designer.Server.Tests.Editing;

/// <summary>
/// M5: the MAUI preview over the protocol. <c>preview/set</c> restarts the surface host with the device, platform, idiom
/// and themes; every document loads again on the device's screen, sees its platform and idiom, keeps its view state, and
/// every session hears <c>preview/changed</c>. The settings are kept per user; the source never changes.
/// </summary>
public sealed class PreviewTests : IAsyncLifetime
{
    private const string View = """
        <ContentPage xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                     xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml">
            <VerticalStackLayout>
                <BoxView x:Name="platform" HeightRequest="{OnPlatform Default=10, Android=20, iOS=30}"/>
                <BoxView x:Name="idiom" HeightRequest="{OnIdiom Default=10, Phone=40, Tablet=50, Desktop=60}"/>
            </VerticalStackLayout>
        </ContentPage>
        """;

    private readonly string dir = Directory.CreateTempSubdirectory("designer-preview-").FullName;
    private readonly string settings = Directory.CreateTempSubdirectory("designer-preview-settings-").FullName;
    private string file = null!;
    private TestServer server = null!;
    private Peer designer = null!;
    private int documentId;

    public async Task InitializeAsync()
    {
        file = Path.Combine(dir, "Page.xaml");
        await File.WriteAllTextAsync(file, View.ReplaceLineEndings("\n"));
        (server, designer, documentId) = await StartAsync();
    }

    private async Task<(TestServer, Peer, int)> StartAsync()
    {
        TestServer started = await TestServer.StartAsync(settingsDir: settings);
        Peer peer = await Peer.ConnectAsync(started);
        int id = (await peer.Request("document/open", $$$"""{"path":{{{JsonSerializer.Serialize(file)}}}}""")).GetProperty("documentId").GetInt32();
        return (started, peer, id);
    }

    public async Task DisposeAsync()
    {
        designer.Dispose();
        await server.DisposeAsync();
        Directory.Delete(dir, recursive: true);
        Directory.Delete(settings, recursive: true);
    }

    [Fact]
    public async Task TheOptionsListTheChoicesAndTheDefaults()
    {
        JsonElement options = await designer.Request("preview/options", "{}");
        JsonElement current = options.GetProperty("settings");
        Assert.Equal(("desktop", "Default", "Default", "System", "Native"), Settings(current));
        Assert.Contains(options.GetProperty("devices").EnumerateArray(), d => d.GetProperty("id").GetString() == "phone-ios" && d.GetProperty("width").GetDouble() == 393);
        Assert.Equal(["Native", "Fluent", "Material", "iOS", "Bootstrap", "Breeze", "Aero2"], options.GetProperty("ntThemes").EnumerateArray().Select(t => t.GetString()));
        Assert.Equal((1024, 768), await RootSize());
    }

    [Fact]
    public async Task ADeviceShowsThePageOnItsScreenWithItsPlatformAndIdiom()
    {
        using Peer other = await Peer.ConnectAsync(server);
        int host = server.Server.Hosts.HostProcessId!.Value;
        Assert.Equal((10, 60), (await Height("platform"), await Height("idiom")));

        await designer.Request("preview/set", """{"device":"phone-android"}""");
        Assert.NotEqual(host, server.Server.Hosts.HostProcessId!.Value);
        Assert.Equal(("phone-android", "Android", "Phone", "System", "Native"), Settings((await designer.Request("preview/options", "{}")).GetProperty("settings")));
        Assert.Equal((412, 915), await RootSize());
        Assert.Equal((20, 40), (await Height("platform"), await Height("idiom")));
        await other.WaitFor("preview/changed", p => p.GetProperty("settings").GetProperty("device").GetString() == "phone-android");

        // The platform and idiom apart from the device's.
        await designer.Request("preview/set", """{"platform":"iOS","idiom":"Tablet"}""");
        Assert.Equal((30, 50), (await Height("platform"), await Height("idiom")));
        Assert.Equal((412, 915), await RootSize());

        // A theme: the host restarts with it; the same choice again restarts nothing.
        await designer.Request("preview/set", """{"appTheme":"Dark","ntTheme":"Material"}""");
        host = server.Server.Hosts.HostProcessId!.Value;
        await designer.Request("preview/set", """{"appTheme":"Dark"}""");
        Assert.Equal(host, server.Server.Hosts.HostProcessId!.Value);
        await other.WaitFor("preview/changed", p => p.GetProperty("settings").GetProperty("ntTheme").GetString() == "Material");

        // Back on the design size.
        await designer.Request("preview/set", """{"device":"desktop"}""");
        Assert.Equal((1024, 768), await RootSize());
        Assert.Equal((10, 60), (await Height("platform"), await Height("idiom")));
        Assert.Equal(View.ReplaceLineEndings("\n"), await File.ReadAllTextAsync(file));
    }

    [Fact]
    public async Task UnknownChoicesAreRefused()
    {
        Assert.Equal(-32602, await designer.ErrorOf("preview/set", """{"device":"toaster"}"""));
        Assert.Equal(-32602, await designer.ErrorOf("preview/set", """{"ntTheme":"Win95"}"""));
        Assert.Equal(-32602, await designer.ErrorOf("preview/set", """{"appTheme":"Sepia"}"""));
        Assert.Equal("desktop", (await designer.Request("preview/options", "{}")).GetProperty("settings").GetProperty("device").GetString());
    }

    [Fact]
    public async Task TheSettingsAreKeptForTheNextServer()
    {
        await designer.Request("preview/set", """{"device":"tablet-ios","ntTheme":"iOS"}""");
        designer.Dispose();
        await server.DisposeAsync();

        (server, designer, documentId) = await StartAsync();
        Assert.Equal(("tablet-ios", "iOS", "Tablet", "System", "iOS"), Settings((await designer.Request("preview/options", "{}")).GetProperty("settings")));
        Assert.Equal((820, 1180), await RootSize());
    }

    private static (string?, string?, string?, string?, string?) Settings(JsonElement s) =>
        (s.GetProperty("device").GetString(), s.GetProperty("platform").GetString(), s.GetProperty("idiom").GetString(), s.GetProperty("appTheme").GetString(), s.GetProperty("ntTheme").GetString());

    private HostDocument Host() =>
        server.Server.Documents.TryGet(documentId, out MauiNT.Designer.Server.Documents.SurfaceDocument document) ? document.Host : throw new InvalidOperationException("No document.");

    private async Task<(double, double)> RootSize()
    {
        HostElementLayout root = (await server.Server.Hosts.LayoutAsync(Host())).Single(l => l.Index == 0);
        return (root.Width, root.Height);
    }

    private async Task<double> Height(string name)
    {
        int index = name == "platform" ? 2 : 3;
        return (await server.Server.Hosts.LayoutAsync(Host())).Single(l => l.Index == index).Height;
    }
}
