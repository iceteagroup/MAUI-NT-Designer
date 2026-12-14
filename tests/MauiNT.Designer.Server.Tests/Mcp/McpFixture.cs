// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Text.Json;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using MauiNT.Designer.Server.Tests.Editing;

namespace MauiNT.Designer.Server.Tests.Mcp;

/// <summary>
/// A server with the MCP endpoint, a designer (a protocol client) that opened a document, and the official MCP C# SDK
/// client on the endpoint (M8). Golden XAML files live next to the tests (MAUINT_UPDATE_GOLDEN=1 rewrites them).
/// </summary>
internal sealed class McpFixture : IAsyncDisposable
{
    public const string View = """
        <ContentView x:Class="Sample.Views.OrderView"
                     xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                     xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
                     WidthRequest="400" HeightRequest="300">
            <Grid x:Name="layout">
                <Grid.RowDefinitions>
                    <RowDefinition Height="Auto"/>
                    <RowDefinition/>
                </Grid.RowDefinitions>
                <Grid.ColumnDefinitions>
                    <ColumnDefinition Width="160"/>
                    <ColumnDefinition/>
                </Grid.ColumnDefinitions>
                <Label x:Name="title" Text="Order" Grid.ColumnSpan="2"/>
                <AbsoluteLayout x:Name="board" Grid.Row="1">
                    <BoxView x:Name="badge" AbsoluteLayout.LayoutBounds="10,10,40,20" Color="Gold"/>
                    <BoxView x:Name="bar" AbsoluteLayout.LayoutBounds="0.5,1,0.8,AutoSize" AbsoluteLayout.LayoutFlags="PositionProportional,WidthProportional" HeightRequest="4" Color="Gray"/>
                </AbsoluteLayout>
                <VerticalStackLayout x:Name="panel" Grid.Row="1" Grid.Column="1">
                    <HorizontalStackLayout x:Name="stack" HorizontalOptions="End">
                        <Button x:Name="ok" Text="OK"/>
                    </HorizontalStackLayout>
                </VerticalStackLayout>
            </Grid>
        </ContentView>
        """;

    private const string Code = """
        using Microsoft.Maui.Controls;

        namespace Sample.Views;

        public partial class OrderView : ContentView
        {
            public OrderView()
            {
                InitializeComponent();
            }
        }
        """;

    private McpFixture(string dir, string file, TestServer server, Peer designer, int documentId, McpClient client)
    {
        Dir = dir;
        File = file;
        Server = server;
        Designer = designer;
        DocumentId = documentId;
        Client = client;
    }

    public string Dir { get; }

    public string File { get; }

    public TestServer Server { get; }

    public Peer Designer { get; }

    public int DocumentId { get; }

    public McpClient Client { get; }

    public static async Task<McpFixture> StartAsync(string view = View, string? mcpDiscoveryRoot = null)
    {
        string dir = Directory.CreateTempSubdirectory("designer-mcp-").FullName;
        string file = Path.Combine(dir, "OrderView.xaml");
        await System.IO.File.WriteAllTextAsync(file, view.ReplaceLineEndings("\n"));
        await System.IO.File.WriteAllTextAsync(file + ".cs", Code.ReplaceLineEndings("\n"));
        TestServer server = await TestServer.StartAsync(mcp: true, mcpDiscoveryRoot: mcpDiscoveryRoot);
        Peer designer = await Peer.ConnectAsync(server);
        int documentId = (await designer.Request("document/open", $$$"""{"path":{{{JsonSerializer.Serialize(file)}}}}""")).GetProperty("documentId").GetInt32();
        McpClient client = await ConnectAsync(server.Port, TestServer.Token);
        return new McpFixture(dir, file, server, designer, documentId, client);
    }

    public static Task<McpClient> ConnectAsync(int port, string token) =>
        McpClient.CreateAsync(new HttpClientTransport(new HttpClientTransportOptions
        {
            Endpoint = new Uri($"http://127.0.0.1:{port}/mcp"),
            TransportMode = HttpTransportMode.StreamableHttp,
            AdditionalHeaders = new Dictionary<string, string> { ["Authorization"] = $"Bearer {token}" },
        }));

    /// <summary>Calls a tool; a tool error fails the test with its text.</summary>
    public async Task<JsonElement> Call(string tool, object arguments)
    {
        CallToolResult result = await CallRaw(tool, arguments);
        string text = Text(result);
        Assert.False(result.IsError == true, $"{tool} failed: {text}");
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    /// <summary>Calls a tool that must fail, and returns its error text.</summary>
    public async Task<string> Error(string tool, object arguments)
    {
        CallToolResult result = await CallRaw(tool, arguments);
        Assert.True(result.IsError == true, $"{tool} should have failed: {Text(result)}");
        return Text(result);
    }

    public async Task<CallToolResult> CallRaw(string tool, object arguments)
    {
        Dictionary<string, object?> args = JsonSerializer.Deserialize<Dictionary<string, object?>>(JsonSerializer.Serialize(arguments))!;
        return await Client.CallToolAsync(tool, args, cancellationToken: TestServer.Timeout());
    }

    public static string Text(CallToolResult result) => string.Concat(result.Content.OfType<TextContentBlock>().Select(t => t.Text));

    public async Task<string> Source() => (await Designer.Request("document/text", $$$"""{"documentId":{{{DocumentId}}}}""")).GetProperty("text").GetString()!.ReplaceLineEndings("\n");

    /// <summary>Compares the document's source with a golden file next to the tests.</summary>
    public async Task CheckGolden(string name)
    {
        string actual = await Source();
        string path = Path.Combine(Golden.RepoRoot, "tests", "MauiNT.Designer.Server.Tests", "Mcp", "Golden", name);
        if (Environment.GetEnvironmentVariable("MAUINT_UPDATE_GOLDEN") == "1")
        {
            await System.IO.File.WriteAllTextAsync(path, actual);
            return;
        }

        Assert.True(System.IO.File.Exists(path), $"Golden file Mcp/Golden/{name} is missing. Run the tests with MAUINT_UPDATE_GOLDEN=1 to create it.");
        Assert.Equal((await System.IO.File.ReadAllTextAsync(path)).ReplaceLineEndings("\n"), actual);
    }

    public async ValueTask DisposeAsync()
    {
        await Client.DisposeAsync();
        Designer.Dispose();
        await Server.DisposeAsync();
        Directory.Delete(Dir, recursive: true);
    }
}
