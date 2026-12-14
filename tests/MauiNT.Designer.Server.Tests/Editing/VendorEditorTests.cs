// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Diagnostics;
using System.Net.WebSockets;
using System.Text.Json;
using K4os.Compression.LZ4;
using MauiNT.Designer.Protocol.Frames;

namespace MauiNT.Designer.Server.Tests.Editing;

/// <summary>
/// The extended editor of a project's design assembly (the WPF-NT Designer's PropertyEditorTests and EditorThemeTests
/// for its vendor sample, M8): samples/CustomControls with Design/, whose CustomControls.Design.dll is built next to
/// CustomControls.dll and has BadgeShapeEditor for Badge.Shape. Its extended part: a button per shape at 8,8, 80,8 and
/// 152,8, each 64x56; the block is 224x72.
/// </summary>
public sealed class VendorEditorTests : IClassFixture<VendorEditorTests.BuiltProject>, IAsyncLifetime
{
    private readonly BuiltProject built;
    private readonly List<Frame> frames = [];
    private TestServer server = null!;
    private TestClient client = null!;
    private string view = null!;
    private int documentId;
    private int nextId = 10;

    public VendorEditorTests(BuiltProject built) => this.built = built;

    /// <summary>The copy of samples/CustomControls with its design assembly, built once.</summary>
    public sealed class BuiltProject : IAsyncLifetime
    {
        public string Folder { get; } = TestProjects.Copy("CustomControls", "design-", withDesign: true);

        public string Project => Path.Combine(Folder, "CustomControls.csproj");

        public async Task InitializeAsync()
        {
            await TestProjects.BuildAsync(Project);
            Assert.True(File.Exists(Path.Combine(Folder, "artifacts", "bin", "CustomControls", "Debug", "net10.0", "CustomControls.Design.dll")), "The design assembly was not built next to the project's.");
        }

        public Task DisposeAsync()
        {
            TestProjects.Delete(Folder);
            return Task.CompletedTask;
        }
    }

    public async Task InitializeAsync()
    {
        view = Path.Combine(built.Folder, $"Badges{Guid.NewGuid():N}.xaml");
        await File.WriteAllTextAsync(view, """
            <VerticalStackLayout xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                                 xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
                                 xmlns:local="clr-namespace:CustomControls;assembly=CustomControls"
                                 WidthRequest="300" HeightRequest="200" BackgroundColor="White">
                <local:Badge x:Name="badge" Level="2"/>
            </VerticalStackLayout>

            """.ReplaceLineEndings("\n"));
        server = await TestServer.StartAsync(built.Project);
        client = await server.ConnectAsync();
        await client.InitializeAsync();
        JsonElement opened = await Request("document/open", $$$"""{"path":{{{JsonSerializer.Serialize(view)}}}}""");
        documentId = opened.GetProperty("documentId").GetInt32();
        Assert.True(opened.GetProperty("diagnostics").GetArrayLength() == 0, opened.GetProperty("diagnostics").ToString());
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
    public async Task TheDesignAssemblysEditorIsAnExtendedEditor()
    {
        JsonElement badge = await Request("property/list", $$$"""{"documentId":{{{documentId}}},"componentIds":["e1"]}""");
        JsonElement shape = Row(badge, "Shape");
        Assert.True(shape.GetProperty("hasEditor").GetBoolean());
        Assert.True(shape.GetProperty("extendedEditor").GetBoolean());
        Assert.False(Row(badge, "Level").TryGetProperty("extendedEditor", out _));

        // Not for several components (editors edit one), as hasEditor.
        JsonElement several = await Request("property/list", $$$"""{"documentId":{{{documentId}}},"componentIds":["e1","e1"]}""");
        Assert.False(Row(several, "Shape").TryGetProperty("extendedEditor", out _));
    }

    [Fact]
    public async Task TheVendorSamplesEditorOpensAndWritesItsValueAsOneUndoStep()
    {
        string original = await Saved();
        int editor = await Open($$$"""{"documentId":{{{documentId}}},"componentIds":["e1"],"name":"Shape","extended":true}""");
        await Click(editor, 112, 36);
        Assert.Contains("""<local:Badge x:Name="badge" Level="2" Shape="Square"/>""", await Saved(), StringComparison.Ordinal);
        JsonElement list = await Request("property/list", $$$"""{"documentId":{{{documentId}}},"componentIds":["e1"]}""");
        Assert.Equal("Square", Row(list, "Shape").GetProperty("displayValue").GetString());

        // The rebuilt editor writes again.
        await Click(editor, 184, 36);
        Assert.Contains("""Shape="Pill"/>""", await Saved(), StringComparison.Ordinal);

        // One undo step per click.
        await Request("undo", $$$"""{"documentId":{{{documentId}}}}""");
        Assert.Contains("""Shape="Square"/>""", await Saved(), StringComparison.Ordinal);
        await Request("undo", $$$"""{"documentId":{{{documentId}}}}""");
        Assert.Equal(original, await Saved());

        // The extended part is only for an extended editor.
        await Assert.ThrowsAsync<InvalidOperationException>(() => Request("property/openEditor", $$$"""{"documentId":{{{documentId}}},"componentIds":["e1"],"name":"Level","extended":true}"""));
    }

    [Fact]
    public async Task AThirdPartyEditorStaysOnALightSurfaceInTheDarkTheme()
    {
        // Written for a light surface, it stays light in a dark designer.
        int editor = await Open($$$"""{"documentId":{{{documentId}}},"componentIds":["e1"],"name":"Shape","extended":true,"theme":{"kind":"dark"}}""");
        frames.Clear();
        await Request("viewport/set", $$$"""{"documentId":{{{editor}}},"zoom":1,"dpr":1,"scrollX":0,"scrollY":0,"width":224,"height":72}""");
        Frame frame = await NextFrameAsync(f => f.Header.DocumentId == (uint)editor && (f.Header.Flags & FrameFlags.GlyphLayer) == 0);
        byte[] pixels = Pixels(frame, 0);
        int width = frame.Rects[0].Width;
        Assert.True(Luminance(pixels, width, 4, 4) > 200, "the surface around the buttons is not light");
        Assert.True(Luminance(pixels, width, 220, 68) > 200, "the surface around the buttons is not light");
    }

    private static JsonElement Row(JsonElement list, string name) =>
        list.GetProperty("properties").EnumerateArray().Single(p => p.GetProperty("name").GetString() == name);

    private async Task<int> Open(string parameters)
    {
        JsonElement opened = await Request("property/openEditor", parameters);
        Assert.Equal(224, opened.GetProperty("size").GetProperty("width").GetDouble());
        Assert.Equal(72, opened.GetProperty("size").GetProperty("height").GetDouble());
        return opened.GetProperty("editorDocumentId").GetInt32();
    }

    private async Task Click(int editor, double x, double y)
    {
        foreach (string kind in new[] { "down", "up" })
        {
            await Request("input/pointer", $$$"""{"documentId":{{{editor}}},"kind":"{{{kind}}}","position":{"x":{{{x}}},"y":{{{y}}}},"buttons":1,"modifiers":{"shift":false,"ctrl":false,"alt":false,"meta":false},"clickCount":1}""");
        }
    }

    private async Task<string> Saved()
    {
        await Request("document/save", $$$"""{"documentId":{{{documentId}}}}""");
        return (await File.ReadAllTextAsync(view)).ReplaceLineEndings("\n");
    }

    private async Task<JsonElement> Request(string method, string parameters)
    {
        int id = nextId++;
        await client.SendAsync($$$"""{"jsonrpc":"2.0","id":{{{id}}},"method":"{{{method}}}","params":{{{parameters}}}}""");
        while (true)
        {
            if (await PumpAsync() is { } m && m.TryGetProperty("id", out JsonElement got) && got.ValueKind == JsonValueKind.Number && got.GetInt32() == id)
            {
                return m.TryGetProperty("error", out JsonElement error)
                    ? throw new InvalidOperationException($"{method} failed: {error}")
                    : m.GetProperty("result");
            }
        }
    }

    // Reads one message: a frame (kept, surface frames acknowledged) or a text message.
    private async Task<JsonElement?> PumpAsync()
    {
        (WebSocketMessageType type, byte[] data) = await client.ReceiveRawAsync(TimeSpan.FromSeconds(60));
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

        return JsonDocument.Parse(data).RootElement.Clone();
    }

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
            await PumpAsync();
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

    // BGRA: the perceived brightness of a pixel.
    private static double Luminance(byte[] bgra, int width, int x, int y)
    {
        int i = ((y * width) + x) * 4;
        return (0.0722 * bgra[i]) + (0.7152 * bgra[i + 1]) + (0.2126 * bgra[i + 2]);
    }
}
