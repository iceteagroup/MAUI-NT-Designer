// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Net.WebSockets;
using System.Text.Json;
using K4os.Compression.LZ4;
using MauiNT.Designer.Core.Rendering;
using MauiNT.Designer.Protocol.Frames;
using MauiNT.Designer.Serialization.Xaml;

namespace MauiNT.Designer.Server.Tests;

/// <summary>XAML files opened through the server: rendered by the surface host, diagnostics reported.</summary>
public sealed class XamlDocumentTests : IAsyncLifetime
{
    private readonly string dir = Directory.CreateTempSubdirectory("designer-xaml-").FullName;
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
        Directory.Delete(dir, recursive: true);
    }

    private async Task<JsonElement> OpenAsync(string path) =>
        (await client.RequestAsync($$$"""{"jsonrpc":"2.0","id":2,"method":"document/open","params":{"path":{{{JsonSerializer.Serialize(path)}}}}}""")).GetProperty("result");

    [Fact]
    public async Task XamlFilesRenderExactlyAsLoaded()
    {
        string file = Path.Combine(dir, "property-elements.xaml");
        await File.WriteAllTextAsync(file, """
            <Grid xmlns="http://schemas.microsoft.com/dotnet/2021/maui" WidthRequest="420" HeightRequest="260" BackgroundColor="White">
              <Grid.ColumnDefinitions>
                <ColumnDefinition Width="120"/>
                <ColumnDefinition/>
              </Grid.ColumnDefinitions>
              <BoxView Color="SteelBlue"/>
              <Label Grid.Column="1" Text="Property elements" Margin="8"/>
            </Grid>
            """);
        JsonElement opened = await OpenAsync(file);
        int documentId = opened.GetProperty("documentId").GetInt32();
        Assert.Equal(420, opened.GetProperty("rootBounds").GetProperty("width").GetDouble());
        Assert.Equal(0, opened.GetProperty("diagnostics").GetArrayLength());

        await client.SendAsync($$$"""{"jsonrpc":"2.0","id":3,"method":"viewport/set","params":{"documentId":{{{documentId}}},"zoom":1,"dpr":1,"scrollX":0,"scrollY":0,"width":420,"height":260}}""");
        Frame frame;
        while (true)
        {
            (WebSocketMessageType type, byte[] data) = await client.ReceiveRawAsync();
            if (type == WebSocketMessageType.Binary)
            {
                frame = FrameCodec.Decode(data);
                break;
            }
        }

        byte[] pixels = new byte[420 * 260 * 4];
        LZ4Codec.Decode(frame.Rects[0].Payload.Span, pixels);

        // A render of the file by the surface host (the server never loads MAUI): not one colour.
        Assert.True(Enumerable.Range(0, pixels.Length / 4).Select(i => BitConverter.ToInt32(pixels, i * 4)).Distinct().Skip(1).Any(), "The frame is blank.");
    }

    [Fact]
    public async Task LoadProblemsAreDiagnostics()
    {
        string file = Path.Combine(dir, "broken.xaml");
        await File.WriteAllTextAsync(file, """
            <VerticalStackLayout xmlns="http://schemas.microsoft.com/dotnet/2021/maui" WidthRequest="100" HeightRequest="100">
                <Button BackgroundColor="{StaticResource Missing}"/>
            </VerticalStackLayout>
            """);
        JsonElement diagnostic = (await OpenAsync(file)).GetProperty("diagnostics")[0];
        Assert.Equal("warning", diagnostic.GetProperty("severity").GetString());
        Assert.Contains("StaticResource not found for key Missing", diagnostic.GetProperty("message").GetString(), StringComparison.Ordinal);
        Assert.Equal(2, diagnostic.GetProperty("line").GetInt32());
        Assert.Equal(file, diagnostic.GetProperty("path").GetString());
    }

    [Fact]
    public async Task MalformedFilesStillOpenWithAnError()
    {
        string file = Path.Combine(dir, "malformed.xaml");
        await File.WriteAllTextAsync(file, "<Grid xmlns=\"http://schemas.microsoft.com/dotnet/2021/maui\">\n  <Button>\n</Grid>\n");
        JsonElement opened = await OpenAsync(file);
        JsonElement diagnostic = opened.GetProperty("diagnostics")[0];
        Assert.Equal("error", diagnostic.GetProperty("severity").GetString());
        Assert.Contains("does not match", diagnostic.GetProperty("message").GetString(), StringComparison.Ordinal);
        Assert.Equal(3, diagnostic.GetProperty("line").GetInt32());
    }
}
