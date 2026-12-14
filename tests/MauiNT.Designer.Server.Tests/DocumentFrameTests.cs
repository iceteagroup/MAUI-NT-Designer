// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Net.WebSockets;
using System.Text.Json;
using K4os.Compression.LZ4;
using MauiNT.Designer.Core.Rendering;
using MauiNT.Designer.Core.Samples;
using MauiNT.Designer.Protocol.Frames;
using MauiNT.Designer.Protocol.JsonRpc;

namespace MauiNT.Designer.Server.Tests;

/// <summary>document/open, viewport/set and frame/ack over a real WebSocket.</summary>
public sealed class DocumentFrameTests : IAsyncLifetime
{
    private TestServer server = null!;
    private TestClient client = null!;

    public async Task InitializeAsync()
    {
        server = await TestServer.StartAsync();
        client = await server.ConnectAsync();
        await client.InitializeAsync();
    }

    public async Task DisposeAsync()
    {
        client.Dispose();
        await server.DisposeAsync();
    }

    private static int ErrorCode(JsonElement response) => response.GetProperty("error").GetProperty("code").GetInt32();

    private async Task<int> OpenAsync(string path = "sample:basic")
    {
        JsonElement response = await client.RequestAsync($$$"""{"jsonrpc":"2.0","id":2,"method":"document/open","params":{"path":"{{{path}}}"}}""");
        return response.GetProperty("result").GetProperty("documentId").GetInt32();
    }

    private Task SetViewportAsync(int documentId, int id, double width, double height, double zoom = 1, double scrollX = 0) =>
        client.SendAsync($$$"""{"jsonrpc":"2.0","id":{{{id}}},"method":"viewport/set","params":{"documentId":{{{documentId}}},"zoom":{{{zoom}}},"dpr":1,"scrollX":{{{scrollX}}},"scrollY":0,"width":{{{width}}},"height":{{{height}}}}}""");

    // Reads messages until a binary frame arrives; text messages (responses) are returned separately.
    private async Task<(Frame Frame, List<JsonElement> Responses)> NextFrameAsync(TimeSpan? timeout = null)
    {
        var responses = new List<JsonElement>();
        while (true)
        {
            (WebSocketMessageType type, byte[] data) = await client.ReceiveRawAsync(timeout);
            if (type == WebSocketMessageType.Binary)
            {
                return (FrameCodec.Decode(data), responses);
            }

            responses.Add(JsonDocument.Parse(data).RootElement.Clone());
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

    [Fact]
    public async Task OpenReturnsTheRootBounds()
    {
        JsonElement response = await client.RequestAsync("""{"jsonrpc":"2.0","id":2,"method":"document/open","params":{"path":"sample:basic"}}""");
        JsonElement result = response.GetProperty("result");
        Assert.Equal(1, result.GetProperty("documentId").GetInt32());
        Assert.Equal(800, result.GetProperty("rootBounds").GetProperty("width").GetDouble());
        Assert.Equal(600, result.GetProperty("rootBounds").GetProperty("height").GetDouble());
        Assert.Equal(0, result.GetProperty("diagnostics").GetArrayLength());
    }

    [Fact]
    public async Task ViewportSetStreamsTheServerRender()
    {
        int documentId = await OpenAsync();
        await SetViewportAsync(documentId, 3, 800, 600);
        (Frame frame, _) = await NextFrameAsync();

        Assert.Equal(FrameFlags.FullFrame, frame.Header.Flags);
        Assert.Equal((uint)documentId, frame.Header.DocumentId);
        Assert.Equal((800, 600), (frame.Header.ViewportWidth, frame.Header.ViewportHeight));
        Assert.Equal(FrameCompression.Lz4, frame.Header.Compression);

        // The streamed pixels are a render of the page (the surface host's; the server never loads MAUI): not one colour.
        byte[] pixels = Pixels(frame, 0);
        Assert.Equal(800 * 600 * 4, pixels.Length);
        Assert.True(Enumerable.Range(0, pixels.Length / 4).Select(i => BitConverter.ToInt32(pixels, i * 4)).Distinct().Skip(1).Any(), "The frame is blank.");
    }

    [Fact]
    public async Task ZoomAndScrollAreInTheHeader()
    {
        int documentId = await OpenAsync();
        await SetViewportAsync(documentId, 3, 300, 200, zoom: 2, scrollX: 100);
        (Frame frame, _) = await NextFrameAsync();
        Assert.Equal(2f, frame.Header.Scale);
        Assert.Equal(200, frame.Header.ViewportX);
        Assert.Equal((300, 200), (frame.Header.ViewportWidth, frame.Header.ViewportHeight));
    }

    [Fact]
    public async Task BackPressureHoldsFramesUntilAcknowledged()
    {
        int documentId = await OpenAsync();

        // Two frames go out without acknowledgements.
        await SetViewportAsync(documentId, 10, 100, 100);
        (Frame first, _) = await NextFrameAsync();
        await SetViewportAsync(documentId, 11, 110, 100);
        (Frame second, _) = await NextFrameAsync();
        Assert.Equal((1u, 2u), (first.Header.FrameSeq, second.Header.FrameSeq));

        // Further changes are held while two frames are in flight: after a pause, the next messages are only
        // responses. (Cancelling a WebSocket receive would abort the connection, so this avoids a timeout read.)
        await SetViewportAsync(documentId, 12, 120, 100);
        await SetViewportAsync(documentId, 13, 130, 100);
        await Task.Delay(700);
        await client.SendAsync("""{"jsonrpc":"2.0","id":99,"method":"toolbox/list","params":{}}""");
        while (true)
        {
            (WebSocketMessageType type, byte[] data) = await client.ReceiveRawAsync();
            Assert.Equal(WebSocketMessageType.Text, type);
            if (JsonDocument.Parse(data).RootElement.GetProperty("id").GetInt32() == 99)
            {
                break;
            }
        }

        // One acknowledgement releases one frame, rendered from the latest state: the held changes are merged.
        await client.SendAsync($$$"""{"jsonrpc":"2.0","method":"frame/ack","params":{"documentId":{{{documentId}}},"seq":1}}""");
        (Frame third, _) = await NextFrameAsync();
        Assert.Equal(3u, third.Header.FrameSeq);
        Assert.Equal(130, third.Header.ViewportWidth);
    }

    [Fact]
    public async Task ErrorsForDocumentsAndViewports()
    {
        JsonElement xaml = await client.RequestAsync("""{"jsonrpc":"2.0","id":2,"method":"document/open","params":{"path":"/no/such/MainPage.xaml"}}""");
        Assert.Equal(RpcErrorCodes.DocumentOpenFailed, ErrorCode(xaml));
        Assert.Contains("could not be read", xaml.GetProperty("error").GetProperty("message").GetString(), StringComparison.Ordinal);

        JsonElement other = await client.RequestAsync("""{"jsonrpc":"2.0","id":8,"method":"document/open","params":{"path":"/etc/passwd"}}""");
        Assert.Equal(RpcErrorCodes.DocumentOpenFailed, ErrorCode(other));
        Assert.Contains("Only .xaml files", other.GetProperty("error").GetProperty("message").GetString(), StringComparison.Ordinal);

        JsonElement unknownSample = await client.RequestAsync("""{"jsonrpc":"2.0","id":3,"method":"document/open","params":{"path":"sample:nope"}}""");
        Assert.Equal(RpcErrorCodes.DocumentOpenFailed, ErrorCode(unknownSample));

        JsonElement noDocument = await client.RequestAsync("""{"jsonrpc":"2.0","id":4,"method":"viewport/set","params":{"documentId":42,"zoom":1,"dpr":1,"scrollX":0,"scrollY":0,"width":10,"height":10}}""");
        Assert.Equal(RpcErrorCodes.DocumentNotFound, ErrorCode(noDocument));

        int documentId = await OpenAsync();
        JsonElement badZoom = await client.RequestAsync($$$"""{"jsonrpc":"2.0","id":5,"method":"viewport/set","params":{"documentId":{{{documentId}}},"zoom":20,"dpr":1,"scrollX":0,"scrollY":0,"width":10,"height":10}}""");
        Assert.Equal(RpcErrorCodes.InvalidParams, ErrorCode(badZoom));

        JsonElement closed = await client.RequestAsync($$$"""{"jsonrpc":"2.0","id":6,"method":"document/close","params":{"documentId":{{{documentId}}}}}""");
        Assert.Equal(JsonValueKind.Object, closed.GetProperty("result").ValueKind);
        JsonElement again = await client.RequestAsync($$$"""{"jsonrpc":"2.0","id":7,"method":"document/close","params":{"documentId":{{{documentId}}}}}""");
        Assert.Equal(RpcErrorCodes.DocumentNotFound, ErrorCode(again));
    }
}
