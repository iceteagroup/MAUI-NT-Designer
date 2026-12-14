// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Diagnostics;
using System.Net.WebSockets;
using System.Text.Json;
using K4os.Compression.LZ4;
using MauiNT.Designer.Core.Hosting;
using MauiNT.Designer.Core.Rendering;
using MauiNT.Designer.Protocol.Frames;
using MauiNT.Designer.Protocol.JsonRpc;
using MauiNT.Designer.Server.SurfaceHost;
using Microsoft.Extensions.Logging.Abstractions;

namespace MauiNT.Designer.Server.Tests;

/// <summary>
/// A project's custom control renders; editing and rebuilding it reloads it without restarting
/// the server; the old code is freed (the old surface host process exits).
/// </summary>
public sealed class ProjectReloadTests : IClassFixture<ProjectReloadTests.BuiltProject>
{
    // Crimson before the edit, DodgerBlue after (BGRA).
    private static readonly (byte, byte, byte, byte) Crimson = (0x3C, 0x14, 0xDC, 0xFF);
    private static readonly (byte, byte, byte, byte) DodgerBlue = (0xFF, 0x90, 0x1E, 0xFF);

    private readonly string projectDir;
    private readonly string project;

    public ProjectReloadTests(BuiltProject built)
    {
        projectDir = built.Folder;
        project = built.Project;
    }

    private string BoomMark => Path.Combine(projectDir, "boom.ran");

    // What the next Trap does (hang, exit or write), once.
    private string TrapMark => Path.Combine(projectDir, "trap.txt");

    /// <summary>A copy of samples/CustomControls with a throwing control, built once for the tests that only read it.</summary>
    public sealed class BuiltProject : IAsyncLifetime
    {
        public string Folder { get; } = TestProjects.Copy("CustomControls");

        public string Project => Path.Combine(Folder, "CustomControls.csproj");

        public async Task InitializeAsync()
        {
            // A control whose constructor leaves a mark and throws.
            await File.WriteAllTextAsync(Path.Combine(Folder, "Boom.cs"), $$"""
                namespace CustomControls;

                /// <summary>Leaves a mark when its code runs, then fails.</summary>
                public class Boom : Microsoft.Maui.Controls.ContentView
                {
                    /// <summary>Throws.</summary>
                    public Boom()
                    {
                        System.IO.File.WriteAllText({{JsonSerializer.Serialize(Path.Combine(Folder, "boom.ran"))}}, "ran");
                        throw new System.InvalidOperationException("Boom.");
                    }
                }

                /// <summary>Once, when its mark says so: blocks the UI thread, ends the process, or writes to stdout.</summary>
                public class Trap : Microsoft.Maui.Controls.ContentView
                {
                    /// <summary>Does what the mark says.</summary>
                    public Trap()
                    {
                        string mark = {{JsonSerializer.Serialize(Path.Combine(Folder, "trap.txt"))}};
                        if (!System.IO.File.Exists(mark))
                        {
                            return;
                        }

                        string what = System.IO.File.ReadAllText(mark);
                        System.IO.File.Delete(mark);
                        if (what == "hang")
                        {
                            System.Threading.Thread.Sleep(System.Threading.Timeout.Infinite);
                        }
                        else if (what == "exit")
                        {
                            System.Environment.Exit(3);
                        }
                        else if (what == "write")
                        {
                            System.Console.WriteLine("The trap writes a line.");
                            using System.IO.Stream stdout = System.Console.OpenStandardOutput();
                            stdout.Write([0x10, 0, 0, 0, 0x7B]); // a length prefix and the start of a message
                            stdout.Flush();
                        }
                    }
                }
                """);
            await TestProjects.BuildAsync(Project);
        }

        public Task DisposeAsync()
        {
            TestProjects.Delete(Folder);
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task TheToolboxOffersTheProjectsControlsAndDeclaresTheirNamespace()
    {
        // A view that does not declare the project's namespace yet.
        string view = Path.Combine(projectDir, "Plain.xaml");
        await File.WriteAllTextAsync(view, "<AbsoluteLayout xmlns=\"http://schemas.microsoft.com/dotnet/2021/maui\" WidthRequest=\"300\" HeightRequest=\"200\">\n</AbsoluteLayout>\n");
        await using TestServer server = await TestServer.StartAsync(project);
        using Editing.Peer designer = await Editing.Peer.ConnectAsync(server);
        int documentId = (await designer.Request("document/open", $$$"""{"path":{{{JsonSerializer.Serialize(view)}}}}""")).GetProperty("documentId").GetInt32();

        JsonElement[] items = [.. (await designer.Request("toolbox/list", $$$"""{"documentId":{{{documentId}}}}""")).GetProperty("items").EnumerateArray()];
        JsonElement badge = items.Single(i => i.GetProperty("id").GetString() == "project:CustomControls:CustomControls.Badge");
        Assert.Equal("Badge", badge.GetProperty("displayName").GetString());
        Assert.Equal("Project", badge.GetProperty("category").GetString());
        Assert.Equal("CustomControls.Badge", badge.GetProperty("typeName").GetString());
        Assert.Equal("CustomControls", badge.GetProperty("assemblyName").GetString());
        Assert.Equal("Project (CustomControls.dll)", badge.GetProperty("source").GetString());
        Assert.Equal("A coloured badge with a level number.", badge.GetProperty("description").GetString());
        Assert.False(string.IsNullOrEmpty(badge.GetProperty("assemblyVersion").GetString()));

        await designer.Request("component/add", $$$"""{"documentId":{{{documentId}}},"toolboxItemId":"project:CustomControls:CustomControls.Badge","parentId":"e0","bounds":{"x":20,"y":30,"width":0,"height":0}}""");
        await designer.Request("document/save", $$$"""{"documentId":{{{documentId}}}}""");
        string saved = (await File.ReadAllTextAsync(view)).ReplaceLineEndings("\n");
        Assert.StartsWith("<AbsoluteLayout xmlns=\"http://schemas.microsoft.com/dotnet/2021/maui\" WidthRequest=\"300\" HeightRequest=\"200\" xmlns:local=\"clr-namespace:CustomControls;assembly=CustomControls\">\n", saved, StringComparison.Ordinal);
        Assert.Contains("<local:Badge ", saved, StringComparison.Ordinal);
        Assert.Contains("AbsoluteLayout.LayoutBounds=\"20,30,", saved, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RebuildReloadsTheControlWithoutRestartingTheServer()
    {
        // A copy of its own, which it edits and rebuilds (MAUI-NT's projects are built by the fixture's build).
        string folder = TestProjects.Copy("CustomControls");
        string project = Path.Combine(folder, "CustomControls.csproj");
        await TestProjects.BuildAsync(project, referencesBuilt: true);
        try
        {
            await Rebuild(folder, project);
        }
        finally
        {
            TestProjects.Delete(folder);
        }
    }

    private static async Task Rebuild(string projectDir, string project)
    {
        await using TestServer server = await TestServer.StartAsync(project);
        using TestClient client = await server.ConnectAsync();
        await client.InitializeAsync();

        JsonElement opened = await client.RequestAsync("""{"jsonrpc":"2.0","id":2,"method":"document/open","params":{"path":"type:CustomControls.Badge"}}""");
        JsonElement result = opened.GetProperty("result");
        int documentId = result.GetProperty("documentId").GetInt32();
        Assert.Equal(160, result.GetProperty("rootBounds").GetProperty("width").GetDouble());
        Assert.Equal(80, result.GetProperty("rootBounds").GetProperty("height").GetDouble());

        await client.SendAsync($$$"""{"jsonrpc":"2.0","id":3,"method":"viewport/set","params":{"documentId":{{{documentId}}},"zoom":1,"dpr":1,"scrollX":0,"scrollY":0,"width":160,"height":80}}""");
        var surface = new PixelBuffer(160, 80, new byte[160 * 80 * 4]);
        await ApplyNextFrameAsync(client, surface, documentId);
        Assert.Equal(Crimson, Pixel(surface, 20, 40)); // beside the centred level

        int oldHost = server.Server.Hosts.HostProcessId!.Value;

        // Edit the control's colour and rebuild, as the IDE would.
        string badge = Path.Combine(projectDir, "Badge.cs");
        string code = await File.ReadAllTextAsync(badge);
        await File.WriteAllTextAsync(badge, code.Replace("Color.FromRgb(0xDC, 0x14, 0x3C)", "Color.FromRgb(0x1E, 0x90, 0xFF)", StringComparison.Ordinal));
        await TestProjects.BuildAsync(project, referencesBuilt: true);

        // The server notices the new assembly, restarts the surface host and streams the changed pixels.
        var deadline = Stopwatch.StartNew();
        while (Pixel(surface, 20, 40) != DodgerBlue)
        {
            Assert.True(deadline.Elapsed < TimeSpan.FromSeconds(60), "The rebuilt control was not shown within 60 s.");
            await ApplyNextFrameAsync(client, surface, documentId, TimeSpan.FromSeconds(60));
        }

        // Same server, same WebSocket session; the old host process (and the old code) is gone.
        int newHost = server.Server.Hosts.HostProcessId!.Value;
        Assert.NotEqual(oldHost, newHost);
        Assert.True(HasExited(oldHost), $"The old surface host {oldHost} is still running.");
        JsonElement stillThere = await client.RequestAsync("""{"jsonrpc":"2.0","id":9,"method":"toolbox/list","params":{}}""");
        Assert.True(stillThere.GetProperty("result").GetProperty("items").GetArrayLength() > 0);
    }

    [Fact]
    public async Task XamlUsesProjectTypesAndApplicationResources()
    {
        await using TestServer server = await TestServer.StartAsync(project);
        using TestClient client = await server.ConnectAsync();
        await client.InitializeAsync();

        string view = Path.Combine(projectDir, "BadgeView.xaml");
        JsonElement opened = await client.RequestAsync($$$"""{"jsonrpc":"2.0","id":2,"method":"document/open","params":{"path":{{{JsonSerializer.Serialize(view)}}}}}""");
        JsonElement result = opened.GetProperty("result");
        Assert.True(result.GetProperty("diagnostics").GetArrayLength() == 0, result.GetProperty("diagnostics").ToString());
        int documentId = result.GetProperty("documentId").GetInt32();

        await client.SendAsync($$$"""{"jsonrpc":"2.0","id":3,"method":"viewport/set","params":{"documentId":{{{documentId}}},"zoom":1,"dpr":1,"scrollX":0,"scrollY":0,"width":200,"height":140}}""");
        var surface = new PixelBuffer(200, 140, new byte[200 * 140 * 4]);
        await ApplyNextFrameAsync(client, surface, documentId);
        Assert.Equal(Crimson, Pixel(surface, 40, 40));                  // local:Badge from the project (centred, 20..180)
        Assert.Equal((0x57, 0x8B, 0x2E, 0xFF), Pixel(surface, 100, 100)); // {StaticResource Accent} from App.xaml (y 80..120)
    }

    // Visual Studio's "Disable project code". The document loads without running the project's code: its
    // controls are placeholders with their name. The choice is kept per project in the settings folder.
    [Fact]
    public async Task WithProjectCodeDisabledAThrowingProjectControlShowsAPlaceholderAndItsCodeDoesNotRun()
    {
        string view = Path.Combine(projectDir, "BoomView.xaml");
        await File.WriteAllTextAsync(view, "<VerticalStackLayout xmlns=\"http://schemas.microsoft.com/dotnet/2021/maui\" xmlns:c=\"clr-namespace:CustomControls;assembly=CustomControls\" WidthRequest=\"300\" HeightRequest=\"200\">\n    <c:Boom/>\n</VerticalStackLayout>\n");
        string settings = Directory.CreateTempSubdirectory("designer-settings-").FullName;
        try
        {
            await using (TestServer server = await TestServer.StartAsync(project, settingsDir: settings))
            {
                using Editing.Peer designer = await Editing.Peer.ConnectAsync(server);
                JsonElement opened = await designer.Request("document/open", $$$"""{"path":{{{JsonSerializer.Serialize(view)}}}}""");
                int documentId = opened.GetProperty("documentId").GetInt32();
                // Code enabled: the constructor ran and threw; the element is a placeholder that says so.
                Assert.True(File.Exists(BoomMark));
                Assert.Contains(opened.GetProperty("diagnostics").EnumerateArray(), d => d.GetProperty("message").GetString()!.Contains("Boom.", StringComparison.Ordinal));
                File.Delete(BoomMark);
                JsonElement before = await designer.Request("artboard/preferences", "{}");
                Assert.True(before.GetProperty("hasProject").GetBoolean());
                Assert.False(before.GetProperty("projectCodeDisabled").GetBoolean());
                int oldHost = server.Server.Hosts.HostProcessId!.Value;

                await designer.Request("artboard/setPreferences", """{"projectCodeDisabled":true}""");
                Assert.NotEqual(oldHost, server.Server.Hosts.HostProcessId!.Value);
                JsonElement diagnostics = await designer.WaitFor("diagnostics/update", d => d.GetProperty("diagnostics").EnumerateArray().Any(x => x.GetProperty("code").GetString() == "project-load"));
                JsonElement[] list = [.. diagnostics.GetProperty("diagnostics").EnumerateArray()];
                Assert.Contains(list, d => d.GetProperty("message").GetString()!.StartsWith("Project code is disabled", StringComparison.Ordinal));
                Assert.Contains(list, d => d.GetProperty("code").GetString() == "element-load" && d.GetProperty("componentId").GetString() == "e1");
                Assert.DoesNotContain(list, d => d.GetProperty("message").GetString()!.Contains("Boom.", StringComparison.Ordinal));
                Assert.False(File.Exists(BoomMark)); // none of the project's code ran
                Assert.True((await designer.Request("artboard/preferences", "{}")).GetProperty("projectCodeDisabled").GetBoolean());
            }

            // Kept per project: a new server on the same project starts with the code disabled.
            await using (TestServer again = await TestServer.StartAsync(project, settingsDir: settings))
            {
                using Editing.Peer designer = await Editing.Peer.ConnectAsync(again);
                JsonElement opened = await designer.Request("document/open", $$$"""{"path":{{{JsonSerializer.Serialize(view)}}}}""");
                Assert.False(File.Exists(BoomMark));
                Assert.Contains(opened.GetProperty("diagnostics").EnumerateArray(), d => d.GetProperty("message").GetString()!.StartsWith("Project code is disabled", StringComparison.Ordinal));
                Assert.True((await designer.Request("artboard/preferences", "{}")).GetProperty("projectCodeDisabled").GetBoolean());

                // Enabled again: the code runs.
                await designer.Request("artboard/setPreferences", """{"projectCodeDisabled":false}""");
                Assert.True(File.Exists(BoomMark));
            }
        }
        finally
        {
            Directory.Delete(settings, recursive: true);
        }
    }

    [Fact]
    public async Task TypeDocumentErrors()
    {
        await using TestServer server = await TestServer.StartAsync(project);
        using TestClient client = await server.ConnectAsync();
        await client.InitializeAsync();

        JsonElement missing = await client.RequestAsync("""{"jsonrpc":"2.0","id":2,"method":"document/open","params":{"path":"type:CustomControls.Nope"}}""");
        Assert.Contains("no public type", missing.GetProperty("error").GetProperty("message").GetString(), StringComparison.Ordinal);

        JsonElement notAnElement = await client.RequestAsync("""{"jsonrpc":"2.0","id":3,"method":"document/open","params":{"path":"type:System.String"}}""");
        Assert.Equal(RpcErrorCodes.DocumentOpenFailed, notAnElement.GetProperty("error").GetProperty("code").GetInt32());

        await using TestServer noProject = await TestServer.StartAsync();
        using TestClient other = await noProject.ConnectAsync();
        await other.InitializeAsync();
        JsonElement needsProject = await other.RequestAsync("""{"jsonrpc":"2.0","id":2,"method":"document/open","params":{"path":"type:CustomControls.Badge"}}""");
        Assert.Contains("need a project", needsProject.GetProperty("error").GetProperty("message").GetString(), StringComparison.Ordinal);
    }

    // A rebuilt page that blocks the UI thread (a constructor that waits for ever) when the documents open again after a
    // reload: the host is ended at the open's deadline, the reload ends, a session's close does not wait for it, and a
    // new host shows the documents. The reload held the server for ever (even the browser's close waited).
    [Fact]
    public async Task AHostThatHangsReopeningAfterAReloadDoesNotHoldTheServer()
    {
        string view = await TrapViewAsync();
        await using var manager = new SurfaceHostManager(project, NullLogger.Instance)
        {
            Deadlines = HostDeadlines.Default with { Load = TimeSpan.FromSeconds(8) },
            RecoveryInterval = TimeSpan.Zero,
            CloseWait = TimeSpan.FromSeconds(1),
        };
        await manager.StartAsync();
        HostDocument trapped = await manager.OpenAsync(view);
        HostDocument other = await manager.OpenAsync("sample:basic");

        await File.WriteAllTextAsync(TrapMark, "hang");
        Task reload = manager.ReloadAsync();
        var waited = Stopwatch.StartNew();
        while (File.Exists(TrapMark))
        {
            Assert.True(waited.Elapsed < TimeSpan.FromSeconds(90), "The new host did not open the page within 90 s.");
            await Task.Delay(50);
        }

        // The new host hangs in the page's constructor, under the reload: closing a document does not wait for it.
        await manager.CloseAsync(other).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(reload.IsCompleted);
        await reload.WaitAsync(TimeSpan.FromSeconds(60));

        // The hung host was ended; a new one shows the page (the trap is spent) and says why it started.
        waited.Restart();
        while (!manager.IsOpen(trapped) || manager.HostProblem is null)
        {
            Assert.True(waited.Elapsed < TimeSpan.FromSeconds(90), "No new host showed the page within 90 s.");
            await Task.Delay(100);
        }

        await manager.LayoutAsync(trapped).WaitAsync(TimeSpan.FromSeconds(30));
        await manager.CloseAsync(trapped).WaitAsync(TimeSpan.FromSeconds(30));
    }

    // App.xaml's unsaved text ends the new host before the documents move to it: the reload fails and the documents stay
    // on the old host. The dead host was swapped in, and the working one ended.
    [Fact]
    public async Task ANewHostThatExitsBeforeTheSwapLeavesTheDocumentsOnTheOldHost()
    {
        string view = await TrapViewAsync();
        await using var manager = new SurfaceHostManager(project, NullLogger.Instance);
        await manager.StartAsync();
        HostDocument document = await manager.OpenAsync(view);
        int oldHost = manager.HostProcessId!.Value;

        await File.WriteAllTextAsync(TrapMark, "exit");
        const string application = """
            <Application xmlns="http://schemas.microsoft.com/dotnet/2021/maui" xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
                         xmlns:c="clr-namespace:CustomControls;assembly=CustomControls">
                <Application.Resources>
                    <c:Trap x:Key="Trap" />
                </Application.Resources>
            </Application>
            """;
        await Assert.ThrowsAnyAsync<SurfaceHostException>(() => manager.ReloadAsync(applicationText: application));
        Assert.False(File.Exists(TrapMark)); // the trap did end the new host

        Assert.Equal(oldHost, manager.HostProcessId);
        Assert.False(HasExited(oldHost));
        Assert.True(manager.IsOpen(document));
        await manager.LayoutAsync(document).WaitAsync(TimeSpan.FromSeconds(30));
    }

    // The host's stdout is not the channel: project code that writes to the console (Console.WriteLine, or bytes on
    // Console.OpenStandardOutput) leaves it intact. The bytes were read as an answer, and the host was ended.
    [Fact]
    public async Task ProjectCodeThatWritesToTheConsoleLeavesTheChannelIntact()
    {
        string view = await TrapViewAsync();
        await using var manager = new SurfaceHostManager(project, NullLogger.Instance) { Deadlines = HostDeadlines.Default with { Load = TimeSpan.FromSeconds(20), Other = TimeSpan.FromSeconds(10) } };
        await manager.StartAsync();
        int host = manager.HostProcessId!.Value;

        await File.WriteAllTextAsync(TrapMark, "write");
        HostDocument document = await manager.OpenAsync(view);
        Assert.False(File.Exists(TrapMark));
        await manager.LayoutAsync(document);
        await manager.RenderFrameAsync(document, 1, new RenderViewport { Zoom = 1, Dpr = 1, ScrollX = 0, ScrollY = 0, Width = 100, Height = 100 }, full: true, compression: false);
        Assert.Equal(host, manager.HostProcessId);
        Assert.True(manager.IsOpen(document));
        Assert.Null(manager.HostProblem);
    }

    // After a reload the output is still watched: the next build reloads again.
    [Fact]
    public async Task AfterAReloadTheNextBuildReloadsAgain()
    {
        await using var manager = new SurfaceHostManager(project, NullLogger.Instance);
        await manager.StartAsync();
        await manager.ReloadAsync();
        int reloaded = 0;
        manager.Reloaded += () => Interlocked.Increment(ref reloaded);

        // A build: the assembly's time changes.
        File.SetLastWriteTimeUtc(manager.Project!.TargetPath, DateTime.UtcNow.AddSeconds(5));
        var waited = Stopwatch.StartNew();
        while (Volatile.Read(ref reloaded) == 0)
        {
            Assert.True(waited.Elapsed < TimeSpan.FromSeconds(90), "The build did not reload the project within 90 s.");
            await Task.Delay(100);
        }
    }

    private async Task<string> TrapViewAsync()
    {
        string view = Path.Combine(projectDir, "TrapView.xaml");
        await File.WriteAllTextAsync(view, "<VerticalStackLayout xmlns=\"http://schemas.microsoft.com/dotnet/2021/maui\" xmlns:c=\"clr-namespace:CustomControls;assembly=CustomControls\" WidthRequest=\"300\" HeightRequest=\"200\">\n    <c:Trap/>\n</VerticalStackLayout>\n");
        File.Delete(TrapMark);
        return view;
    }

    private static bool HasExited(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            return process.HasExited;
        }
        catch (ArgumentException)
        {
            return true;
        }
    }

    private static (byte, byte, byte, byte) Pixel(PixelBuffer buffer, int x, int y)
    {
        int i = (y * buffer.Stride) + (x * 4);
        return (buffer.Pixels[i], buffer.Pixels[i + 1], buffer.Pixels[i + 2], buffer.Pixels[i + 3]);
    }

    // Reads until the next frame, paints its rectangles into the buffer like the web client, and acknowledges it.
    private static async Task ApplyNextFrameAsync(TestClient client, PixelBuffer surface, int documentId, TimeSpan? timeout = null)
    {
        while (true)
        {
            (WebSocketMessageType type, byte[] data) = await client.ReceiveRawAsync(timeout ?? TimeSpan.FromSeconds(30));
            if (type != WebSocketMessageType.Binary)
            {
                continue;
            }

            Frame frame = FrameCodec.Decode(data);
            foreach (FrameRect rect in frame.Rects)
            {
                byte[] pixels = frame.Header.Compression == FrameCompression.None ? rect.Payload.ToArray() : new byte[rect.Width * rect.Height * 4];
                if (frame.Header.Compression == FrameCompression.Lz4)
                {
                    LZ4Codec.Decode(rect.Payload.Span, pixels);
                }

                for (int row = 0; row < rect.Height; row++)
                {
                    Buffer.BlockCopy(pixels, row * rect.Width * 4, surface.Pixels, ((rect.Y + row) * surface.Stride) + (rect.X * 4), rect.Width * 4);
                }
            }

            await client.SendAsync($$$"""{"jsonrpc":"2.0","method":"frame/ack","params":{"documentId":{{{documentId}}},"seq":{{{frame.Header.FrameSeq}}}}}""");
            return;
        }
    }
}
