// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Diagnostics;
using System.Net.WebSockets;
using System.Text.Json;
using K4os.Compression.LZ4;
using MauiNT.Designer.Protocol.Frames;

namespace MauiNT.Designer.Server.Tests;

/// <summary>
/// The WPF-NT Designer's ThirdPartyTests on MAUI NT (M8): samples/ThirdPartyControl loads from a package-shaped folder
/// (<c>lib/net10.0</c> and <c>design/</c>) and its smart tag, context menu entry, property editor, custom adorner and
/// toolbox icon work through the protocol; its throwing designer falls back without ending the session. GaugeView.xaml:
/// e0 AbsoluteLayout, e1 Gauge "gauge" at 20,20 200x16, e2 BrokenPanel at 20,100, e3 Button "inside" in it at 10,10.
/// </summary>
public sealed class ThirdPartyTests : IClassFixture<ThirdPartyTests.VendorPackage>, IAsyncLifetime
{
    private readonly VendorPackage package;
    private readonly List<(string Method, JsonElement Params)> notifications = [];
    private readonly List<Frame> frames = [];
    private TestServer server = null!;
    private TestClient client = null!;
    private string view = null!;
    private int documentId;
    private int nextId = 10;

    public ThirdPartyTests(VendorPackage package) => this.package = package;

    /// <summary>
    /// A copy of samples/ThirdPartyControl, built once: the vendor's two assemblies laid out as NuGet lays out a package
    /// (the runtime assembly in lib/&lt;tfm&gt;, the design assembly in design/), and the consumer built against it.
    /// </summary>
    public sealed class VendorPackage : IAsyncLifetime
    {
        public string Root { get; } = Path.Combine(Golden.RepoRoot, "artifacts", "test-projects", "vendor-" + Guid.NewGuid().ToString("N"));

        public string Consumer => Path.Combine(Root, "consumer");

        public string Project => Path.Combine(Consumer, "Consumer.csproj");

        public async Task InitializeAsync()
        {
            Lay(Root);
            await TestProjects.BuildAsync(Path.Combine(Root, "Vendor.Gauge.Design", "Vendor.Gauge.Design.csproj"));
            Package(Root);
            await TestProjects.BuildAsync(Project);
        }

        public Task DisposeAsync()
        {
            TestProjects.Delete(Root);
            return Task.CompletedTask;
        }

        /// <summary>Copies the sample's projects into a folder (the consumer into consumer/), with the samples' build files.</summary>
        public static void Lay(string root)
        {
            string samples = Path.Combine(Golden.RepoRoot, "samples");
            string source = Path.Combine(samples, "ThirdPartyControl");
            foreach ((string from, string to) in new[] { ("Vendor.Gauge", "Vendor.Gauge"), ("Vendor.Gauge.Design", "Vendor.Gauge.Design"), ("Consumer", "consumer") })
            {
                string target = Directory.CreateDirectory(Path.Combine(root, to)).FullName;
                foreach (string file in Directory.GetFiles(Path.Combine(source, from)).Where(f => Path.GetExtension(f) is ".cs" or ".csproj" or ".xaml" or ".svg"))
                {
                    File.Copy(file, Path.Combine(target, Path.GetFileName(file)));
                }
            }

            foreach (string name in new[] { "Directory.Build.props", "Directory.Build.targets", "Directory.Packages.props" })
            {
                File.WriteAllText(Path.Combine(root, name), $"<Project>\n  <Import Project=\"{Path.Combine(samples, name)}\" />\n</Project>\n");
            }

            File.Copy(Path.Combine(samples, "nuget.config"), Path.Combine(root, "nuget.config"));
        }

        /// <summary>The package folder (package/lib/net10.0 and package/design) from the built vendor assemblies.</summary>
        public static void Package(string root)
        {
            string lib = Directory.CreateDirectory(Path.Combine(root, "package", "lib", "net10.0")).FullName;
            string design = Directory.CreateDirectory(Path.Combine(root, "package", "design")).FullName;
            File.Copy(Path.Combine(root, "Vendor.Gauge", "artifacts", "bin", "Vendor.Gauge", "Debug", "net10.0", "Vendor.Gauge.dll"), Path.Combine(lib, "Vendor.Gauge.dll"), overwrite: true);
            File.Copy(Path.Combine(root, "Vendor.Gauge.Design", "artifacts", "bin", "Vendor.Gauge.Design", "Debug", "net10.0", "Vendor.Gauge.Design.dll"), Path.Combine(design, "Vendor.Gauge.Design.dll"), overwrite: true);
        }
    }

    public async Task InitializeAsync()
    {
        view = Path.Combine(package.Consumer, $"GaugeView{Guid.NewGuid():N}.xaml");
        File.Copy(Path.Combine(Golden.RepoRoot, "samples", "ThirdPartyControl", "Consumer", "GaugeView.xaml"), view);
        server = await TestServer.StartAsync(package.Project);
        client = await server.ConnectAsync();
        await client.InitializeAsync();
        JsonElement opened = await Request("document/open", $$$"""{"path":{{{JsonSerializer.Serialize(view)}}}}""");
        documentId = opened.GetProperty("documentId").GetInt32();
        Assert.True(opened.GetProperty("diagnostics").GetArrayLength() == 0, opened.GetProperty("diagnostics").ToString());
        await Request("viewport/set", $$$"""{"documentId":{{{documentId}}},"zoom":1,"dpr":1,"scrollX":0,"scrollY":0,"width":400,"height":300}""");
    }

    public async Task DisposeAsync()
    {
        client?.Dispose();
        if (server is not null)
        {
            await server.DisposeAsync();
        }

        File.Delete(view);
    }

    [Fact]
    public async Task TheSmartTagListsAndRunsTheVendorsActions()
    {
        JsonElement result = await Request("action/list", $$$"""{"documentId":{{{documentId}}},"componentId":"e1"}""");
        string[] items = [.. result.GetProperty("items").EnumerateArray().Select(i => $"{i.GetProperty("kind").GetString()} {i.GetProperty("displayName").GetString()}")];
        // The vendor's actions first (most specific), then the built-in layout actions every view has.
        Assert.Equal(["header Gauge", "method Fill", "method Empty", "property Value", "text Vendor sample designer"], items[..5]);
        Assert.Contains("header Layout", items[5..]);
        string fill = result.GetProperty("items")[1].GetProperty("id").GetString()!;

        await Request("action/invoke", $$$"""{"documentId":{{{documentId}}},"componentId":"e1","actionId":"{{{fill}}}"}""");
        await Request("document/save", $$$"""{"documentId":{{{documentId}}}}""");
        Assert.Contains("<v:Gauge x:Name=\"gauge\" AbsoluteLayout.LayoutBounds=\"20,20,200,16\" Value=\"100\"/>", await File.ReadAllTextAsync(view), StringComparison.Ordinal);
        (string _, JsonElement changed) = notifications.Last(n => n.Method == "document/sourceChanged");
        // One minimal edit: "30" -> "100" keeps the shared trailing "0".
        JsonElement edit = Assert.Single(changed.GetProperty("edits").EnumerateArray());
        Assert.Equal("10", edit.GetProperty("newText").GetString());
        Assert.Equal(1, edit.GetProperty("length").GetInt32());

        // One undo step.
        await Request("undo", $$$"""{"documentId":{{{documentId}}}}""");
        await Request("document/save", $$$"""{"documentId":{{{documentId}}}}""");
        Assert.Contains("Value=\"30\"/>", await File.ReadAllTextAsync(view), StringComparison.Ordinal);
    }

    // A vendor's ContextMenuProvider adds "Reset needle"; contextMenu/run runs it as one undo step.
    [Fact]
    public async Task TheContextMenuListsAndRunsTheVendorsResetNeedleAsOneUndoStep()
    {
        JsonElement result = await Request("contextMenu/items", $$$"""{"documentId":{{{documentId}}},"componentIds":["e1"]}""");
        string[] items = [.. result.GetProperty("items").EnumerateArray().Select(i =>
            $"{i.GetProperty("id").GetString()} {i.GetProperty("title").GetString()} enabled={i.GetProperty("enabled").GetBoolean()} builtIn={i.TryGetProperty("builtIn", out JsonElement b) && b.GetBoolean()}")];
        // The vendor's entry (most specific type first), then the built-in Edit Additional Templates, disabled for a gauge.
        Assert.Equal(["0:0 Reset needle enabled=True builtIn=False", "1:0 Edit Additional Templates enabled=False builtIn=True"], items);

        // The vendor reads the Tool context item the designer sets from tool/set: no reset while placing a control.
        await Request("selection/set", $$$"""{"documentId":{{{documentId}}},"componentIds":["e1"]}""");
        await Request("tool/set", $$$"""{"documentId":{{{documentId}}},"toolboxItemId":"maui:Button"}""");
        JsonElement placing = await Request("contextMenu/items", $$$"""{"documentId":{{{documentId}}},"componentIds":["e1"]}""");
        Assert.False(placing.GetProperty("items")[0].GetProperty("enabled").GetBoolean());
        await Request("tool/set", $$$"""{"documentId":{{{documentId}}}}""");
        Assert.True((await Request("contextMenu/items", $$$"""{"documentId":{{{documentId}}},"componentIds":["e1"]}""")).GetProperty("items")[0].GetProperty("enabled").GetBoolean());

        await Request("contextMenu/run", $$$"""{"documentId":{{{documentId}}},"componentIds":["e1"],"itemId":"0:0"}""");
        await Request("document/save", $$$"""{"documentId":{{{documentId}}}}""");
        Assert.Contains("<v:Gauge x:Name=\"gauge\" AbsoluteLayout.LayoutBounds=\"20,20,200,16\"/>", await File.ReadAllTextAsync(view), StringComparison.Ordinal);

        // Nothing left to reset: the entry is disabled and refused.
        JsonElement after = await Request("contextMenu/items", $$$"""{"documentId":{{{documentId}}},"componentIds":["e1"]}""");
        Assert.False(after.GetProperty("items")[0].GetProperty("enabled").GetBoolean());
        Assert.NotNull(await RequestError("contextMenu/run", $$$"""{"documentId":{{{documentId}}},"componentIds":["e1"],"itemId":"0:0"}"""));

        // One undo step brings the value back.
        await Request("undo", $$$"""{"documentId":{{{documentId}}}}""");
        await Request("document/save", $$$"""{"documentId":{{{documentId}}}}""");
        Assert.Contains("AbsoluteLayout.LayoutBounds=\"20,20,200,16\" Value=\"30\"/>", await File.ReadAllTextAsync(view), StringComparison.Ordinal);

        // A built-in entry that is a designer command is not run by the server.
        Assert.NotNull(await RequestError("contextMenu/run", $$$"""{"documentId":{{{documentId}}},"componentIds":["e1"],"itemId":"1:0"}"""));
    }

    [Fact]
    public async Task TheVendorsAdornerIsDrawnInTheGlyphLayer()
    {
        frames.Clear();
        await Request("selection/set", $$$"""{"documentId":{{{documentId}}},"componentIds":["e1"]}""");
        Frame layer = await NextGlyphFrameAsync();
        Assert.True((layer.Header.Flags & FrameFlags.FullFrame) != 0);
        Assert.Equal(0u, layer.Header.FrameSeq);
        Assert.Single(layer.Rects);

        // The gold badge below the gauge (20,20 200x16 + 4): x 20..68, y 40..56; transparent elsewhere.
        byte[] pixels = Pixels(layer, 0);
        int width = layer.Rects[0].Width;
        Assert.Equal((0x00, 0xD7, 0xFF, 0xFF), Pixel(pixels, width, 22, 42));
        Assert.Equal(0, Pixel(pixels, width, 100, 150).Item4);
        Assert.Equal(0, Pixel(pixels, width, 22, 30).Item4);

        // Selecting something without adorners clears the layer.
        frames.Clear();
        await Request("selection/set", $$$"""{"documentId":{{{documentId}}},"componentIds":["e3"]}""");
        Frame cleared = await NextGlyphFrameAsync();
        Assert.Empty(cleared.Rects);
    }

    [Fact]
    public async Task TheVendorsPropertyEditorIsAStreamedSurface()
    {
        JsonElement opened = await Request("property/openEditor", $$$"""{"documentId":{{{documentId}}},"componentIds":["e1"],"name":"Value"}""");
        int editor = opened.GetProperty("editorDocumentId").GetInt32();
        Assert.NotEqual(documentId, editor);
        Assert.Equal(160, opened.GetProperty("size").GetProperty("width").GetDouble());
        Assert.Equal(24, opened.GetProperty("size").GetProperty("height").GetDouble());

        frames.Clear();
        await Request("viewport/set", $$$"""{"documentId":{{{editor}}},"zoom":1,"dpr":1,"scrollX":0,"scrollY":0,"width":160,"height":24}""");
        Frame frame = await NextFrameAsync(f => f.Header.DocumentId == (uint)editor);
        byte[] pixels = Pixels(frame, 0);
        Assert.Contains(Enumerable.Range(0, pixels.Length / 4), i => pixels[(i * 4) + 3] != 0);

        JsonElement? missing = await RequestError("property/openEditor", $$$"""{"documentId":{{{documentId}}},"componentIds":["e1"],"name":"Maximum"}""");
        Assert.Contains("has no editor", missing!.Value.GetProperty("message").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AThrowingDesignerFallsBackWithoutEndingTheSession()
    {
        // Move the button inside BrokenPanel: the vendor's placement adapter throws; AbsoluteLayout's places it.
        JsonElement drag = await Request("drag/begin", $$$"""{"documentId":{{{documentId}}},"kind":"move","componentIds":["e3"],"pointer":{"x":50,"y":120}}""");
        string session = drag.GetProperty("sessionId").GetString()!;
        await Request("drag/commit", $$$"""{"sessionId":"{{{session}}}","bounds":[{"componentId":"e3","bounds":{"x":60,"y":130,"width":80,"height":24}}]}""");
        await Request("document/save", $$$"""{"documentId":{{{documentId}}}}""");
        Assert.Contains("<Button x:Name=\"inside\" AbsoluteLayout.LayoutBounds=\"40,30,80,24\" Text=\"Inside\"/>", await File.ReadAllTextAsync(view), StringComparison.Ordinal);

        (string _, JsonElement diagnostics) = notifications.Single(n => n.Method == "diagnostics/update");
        JsonElement diagnostic = diagnostics.GetProperty("diagnostics")[0];
        Assert.Equal("warning", diagnostic.GetProperty("severity").GetString());
        Assert.Equal("designer-extension", diagnostic.GetProperty("code").GetString());
        string message = diagnostic.GetProperty("message").GetString()!;
        Assert.Contains("Vendor.Design.BrokenPanelPlacement", message, StringComparison.Ordinal);
        Assert.Contains("fails on purpose", message, StringComparison.Ordinal);
        // One line: the stack is in the problem's exception (folded away in the problems strip), not in its text.
        Assert.DoesNotContain("\n", message, StringComparison.Ordinal);
        Assert.Contains(diagnostic.GetProperty("exception").GetProperty("frames").EnumerateArray(), f => f.GetProperty("method").GetString() == "Vendor.Design.BrokenPanelPlacement.SetPosition" && f.GetProperty("user").GetBoolean());

        // The session is alive and the rest of the vendor's designers still work.
        JsonElement outline = await Request("document/outline", $$$"""{"documentId":{{{documentId}}}}""");
        Assert.Equal(4, outline.GetProperty("nodes").GetArrayLength());
        JsonElement actions = await Request("action/list", $$$"""{"documentId":{{{documentId}}},"componentId":"e1"}""");
        Assert.Equal("header Gauge", $"{actions.GetProperty("items")[0].GetProperty("kind").GetString()} {actions.GetProperty("items")[0].GetProperty("displayName").GetString()}");
    }

    // The vendor's toolbox items: Choose Items offers the referenced gauge; chosen, the toolbox shows it with the icon of
    // its design assembly (Vendor.Gauge.Icon.svg, Visual Studio's convention), and a dropped gauge gets the vendor's
    // defaults (its DefaultInitializer) under the vendor's XAML namespace.
    [Fact]
    public async Task AChosenGaugeHasItsDesignAssemblysIconAndTheVendorsDefaultsOnDrop()
    {
        const string Gauge = "project:Vendor.Gauge:Vendor.Gauge";
        JsonElement offered = await Request("toolbox/choose", $$$"""{"documentId":{{{documentId}}}}""");
        Assert.Contains(offered.GetProperty("controls").EnumerateArray(), c => c.GetProperty("id").GetString() == Gauge);
        Assert.Contains(offered.GetProperty("controls").EnumerateArray(), c => c.GetProperty("id").GetString() == "project:Vendor.Gauge:Vendor.BrokenPanel");
        await Request("toolbox/choose", $$$"""{"documentId":{{{documentId}}},"add":["{{{Gauge}}}"]}""");
        JsonElement listed = await Request("toolbox/list", $$$"""{"documentId":{{{documentId}}}}""");
        JsonElement item = Assert.Single(listed.GetProperty("items").EnumerateArray(), i => i.GetProperty("id").GetString() == Gauge);
        Assert.StartsWith("data:image/svg+xml;base64,", item.GetProperty("iconUri").GetString(), StringComparison.Ordinal);

        await Request("component/add", $$$"""{"documentId":{{{documentId}}},"toolboxItemId":"{{{Gauge}}}","parentId":"e0","bounds":{"x":20,"y":250,"width":120,"height":16}}""");
        await Request("document/save", $$$"""{"documentId":{{{documentId}}}}""");
        // The vendor's defaults are written as the item is created, its bounds as it is placed.
        Assert.Contains("<v:Gauge Value=\"50\" Maximum=\"100\" AbsoluteLayout.LayoutBounds=\"20,250,120,16\"/>", await File.ReadAllTextAsync(view), StringComparison.Ordinal);
    }

    private async Task<JsonElement> Request(string method, string parameters)
    {
        JsonElement message = await Send(method, parameters);
        return message.TryGetProperty("error", out JsonElement error)
            ? throw new InvalidOperationException($"{method} failed: {error}")
            : message.GetProperty("result");
    }

    private async Task<JsonElement?> RequestError(string method, string parameters)
    {
        JsonElement message = await Send(method, parameters);
        return message.TryGetProperty("error", out JsonElement error) ? error : null;
    }

    // Sends a request and pumps messages until its response; notifications and frames are kept.
    private async Task<JsonElement> Send(string method, string parameters)
    {
        int id = nextId++;
        await client.SendAsync($$$"""{"jsonrpc":"2.0","id":{{{id}}},"method":"{{{method}}}","params":{{{parameters}}}}""");
        while (true)
        {
            JsonElement? message = await PumpAsync(TimeSpan.FromSeconds(60));
            if (message is { } m && m.TryGetProperty("id", out JsonElement got) && got.ValueKind == JsonValueKind.Number && got.GetInt32() == id)
            {
                return m;
            }
        }
    }

    // Reads one message: a frame (kept, surface frames acknowledged) or a text message (notifications kept).
    private async Task<JsonElement?> PumpAsync(TimeSpan timeout)
    {
        (WebSocketMessageType type, byte[] data) = await client.ReceiveRawAsync(timeout);
        if (type == WebSocketMessageType.Binary)
        {
            Frame frame = FrameCodec.Decode(data);
            frames.Add(frame);
            if ((frame.Header.Flags & FrameFlags.GlyphLayer) == 0)
            {
                await client.SendAsync($$$"""{"jsonrpc":"2.0","method":"frame/ack","params":{"documentId":{{{frame.Header.DocumentId}}},"seq":{{{frame.Header.FrameSeq}}}}}""");
            }

            return null;
        }

        JsonElement message = JsonDocument.Parse(data).RootElement.Clone();
        if (message.TryGetProperty("method", out JsonElement method))
        {
            notifications.Add((method.GetString()!, message.GetProperty("params")));
        }

        return message;
    }

    private Task<Frame> NextGlyphFrameAsync() => NextFrameAsync(f => (f.Header.Flags & FrameFlags.GlyphLayer) != 0);

    private async Task<Frame> NextFrameAsync(Func<Frame, bool> match)
    {
        var deadline = Stopwatch.StartNew();
        while (true)
        {
            if (frames.FirstOrDefault(match) is { } found)
            {
                return found;
            }

            Assert.True(deadline.Elapsed < TimeSpan.FromSeconds(30), "The expected frame did not arrive.");
            await PumpAsync(TimeSpan.FromSeconds(30));
        }
    }

    private static byte[] Pixels(Frame frame, int index)
    {
        FrameRect rect = frame.Rects[index];
        if (frame.Header.Compression == FrameCompression.None)
        {
            return rect.Payload.ToArray();
        }

        byte[] raw = new byte[rect.Width * rect.Height * 4];
        LZ4Codec.Decode(rect.Payload.Span, raw);
        return raw;
    }

    private static (byte, byte, byte, byte) Pixel(byte[] bgra, int width, int x, int y)
    {
        int i = ((y * width) + x) * 4;
        return (bgra[i], bgra[i + 1], bgra[i + 2], bgra[i + 3]);
    }
}
