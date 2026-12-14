// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Text.Json;
using ModelContextProtocol.Protocol;

namespace MauiNT.Designer.Server.Tests.Mcp;

/// <summary>
/// M8 done-when: an agent drives the designer through the official MCP client on a sample page. It lists the
/// documents, adds a Button into a Grid cell, sets its Text, renders the page and reads the XAML back, while the
/// open designer follows every step.
/// </summary>
public sealed class McpEndToEndTests
{
    private const string Page = """
        <ContentView xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                     xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
                     WidthRequest="420" HeightRequest="260">
            <Grid x:Name="form" Margin="8">
                <Grid.RowDefinitions>
                    <RowDefinition Height="Auto"/>
                    <RowDefinition Height="Auto"/>
                </Grid.RowDefinitions>
                <Grid.ColumnDefinitions>
                    <ColumnDefinition Width="120"/>
                    <ColumnDefinition/>
                </Grid.ColumnDefinitions>
                <Label Text="Customer"/>
                <Entry x:Name="customer" Grid.Column="1"/>
            </Grid>
        </ContentView>
        """;

    [Fact]
    public async Task AnAgentAddsAButtonToAGridCellAndChecksTheResult()
    {
        await using McpFixture mcp = await McpFixture.StartAsync(Page);

        // List: the page open in the designer.
        JsonElement document = (await mcp.Call("maui_list_documents", new { })).GetProperty("documents").EnumerateArray().Single();
        int id = document.GetProperty("document").GetInt32();
        Assert.Equal("ContentView", document.GetProperty("rootType").GetString());

        // Add a Button into row 1, column 1 of the Grid, then set its Text: two undo steps.
        string button = (await mcp.Call("maui_add_component", new { document = id, type = "Button", parent = "form", placement = new { row = 1, column = 1 } })).GetProperty("element").GetString()!;
        await mcp.Call("maui_set_properties", new { document = id, element = button, values = new { Text = "Place order", HorizontalOptions = "End" } });

        // The open designer saw both changes.
        await mcp.Designer.WaitFor("document/sourceChanged", p => p.GetProperty("documentId").GetInt32() == id);
        await mcp.Designer.WaitFor("document/sourceChanged", p => p.GetProperty("documentId").GetInt32() == id && p.GetProperty("edits").GetRawText().Contains("Place order", StringComparison.Ordinal));

        // The outline places it in the cell.
        JsonElement added = (await mcp.Call("maui_get_outline", new { document = id })).GetProperty("elements").EnumerateArray().Single(e => e.GetProperty("id").GetString() == button);
        Assert.Equal((1, 1), (added.GetProperty("slot").GetProperty("row").GetInt32(), added.GetProperty("slot").GetProperty("column").GetInt32()));
        Assert.Equal("End", added.GetProperty("layout").GetProperty("HorizontalOptions").GetString());

        // Render: a PNG of the page's size.
        CallToolResult render = await mcp.CallRaw("maui_render", new { document = id });
        byte[] png = render.Content.OfType<ImageContentBlock>().Single().DecodedData.ToArray();
        Assert.Equal((420, 260), (System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16)), System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(20))));

        // Read the XAML: one Button, written by the designer's serializer, nothing else changed.
        string source = McpFixture.Text(await mcp.CallRaw("maui_get_source", new { document = id }));
        Assert.Equal(
            Page.ReplaceLineEndings("\n").Replace(
                "        <Entry x:Name=\"customer\" Grid.Column=\"1\"/>\n",
                "        <Entry x:Name=\"customer\" Grid.Column=\"1\"/>\n        <Button Text=\"Place order\" Grid.Row=\"1\" Grid.Column=\"1\" HorizontalOptions=\"End\"/>\n",
                StringComparison.Ordinal),
            source);

        // Not saved until asked.
        Assert.Equal(Page.ReplaceLineEndings("\n"), await File.ReadAllTextAsync(mcp.File));
        await mcp.Call("maui_save", new { document = id });
        Assert.Equal(source, await File.ReadAllTextAsync(mcp.File));
    }
}
