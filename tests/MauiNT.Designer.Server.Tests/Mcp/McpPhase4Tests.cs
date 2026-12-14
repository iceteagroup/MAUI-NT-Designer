// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Text.Json;
using ModelContextProtocol.Client;
using MauiNT.Designer.Server.Tests.Editing;

namespace MauiNT.Designer.Server.Tests.Mcp;

/// <summary>
/// maui_open_document (through the IDE's designer, or headless), and the bindings, resources and preview tools: the
/// data context's members, set_binding with its path checked, set_data_context, create_resource, apply_resource and
/// maui_set_preview.
/// </summary>
public sealed class McpPhase4Tests
{
    private const string Other = """
        <ContentView xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                     xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
                     WidthRequest="200" HeightRequest="100">
            <VerticalStackLayout x:Name="panel"/>
        </ContentView>
        """;

    [Fact]
    public async Task OpenDocumentOpensHeadlessWithoutAnIde_AndTheToolsActOnIt()
    {
        await using McpFixture mcp = await McpFixture.StartAsync();
        string other = Path.Combine(mcp.Dir, "Other.xaml");
        await File.WriteAllTextAsync(other, Other.ReplaceLineEndings("\n"));

        Assert.Contains("not a .xaml file", await mcp.Error("maui_open_document", new { path = mcp.File + ".cs" }), StringComparison.Ordinal);
        Assert.Contains("does not exist", await mcp.Error("maui_open_document", new { path = Path.Combine(mcp.Dir, "Missing.xaml") }), StringComparison.Ordinal);

        JsonElement opened = await mcp.Call("maui_open_document", new { path = other });
        Assert.Equal("headless", opened.GetProperty("shownIn").GetString());
        int id = opened.GetProperty("document").GetInt32();
        Assert.NotEqual(mcp.DocumentId, id);

        // It is the active document now: the tools act on it without a document.
        Assert.Equal(id, (await mcp.Call("maui_get_context", new { })).GetProperty("document").GetProperty("document").GetInt32());
        await mcp.Call("maui_apply", new { operations = new object[] { new { op = "add", type = "Button", parent = "panel", values = new Dictionary<string, object> { ["Text"] = "Go" } } } });
        Assert.Contains("Text=\"Go\"", McpFixture.Text(await mcp.CallRaw("maui_get_source", new { })), StringComparison.Ordinal);

        // Opening it again only makes it active.
        await mcp.Call("maui_get_context", new { });
        JsonElement again = await mcp.Call("maui_open_document", new { path = other });
        Assert.Equal(id, again.GetProperty("document").GetInt32());
        Assert.True(again.GetProperty("alreadyOpen").GetBoolean());

        await mcp.Call("maui_save", new { });
        Assert.Contains("Text=\"Go\"", await File.ReadAllTextAsync(other), StringComparison.Ordinal);
    }

    [Fact]
    public async Task OpenDocumentAsksTheIdeWhenOneIsAttached()
    {
        await using McpFixture mcp = await McpFixture.StartAsync();
        string other = Path.Combine(mcp.Dir, "Other.xaml");
        await File.WriteAllTextAsync(other, Other.ReplaceLineEndings("\n"));
        using FakeIde ide = await FakeIde.ConnectAsync(mcp.Server, mcp.DocumentId, []);

        // The IDE opens its designer, whose page opens the document.
        Peer page = await Peer.ConnectAsync(mcp.Server);
        ide.OpenDocument = async path =>
        {
            await page.Request("document/open", $$$"""{"path":{{{JsonSerializer.Serialize(path)}}}}""");
            return """{"opened":true}""";
        };
        JsonElement opened = await mcp.Call("maui_open_document", new { path = other });
        Assert.Equal("ide", opened.GetProperty("shownIn").GetString());
        Assert.Equal([Path.GetFullPath(other)], ide.Opened);
        Assert.Equal(opened.GetProperty("document").GetInt32(), (await mcp.Call("maui_get_context", new { })).GetProperty("document").GetProperty("document").GetInt32());

        // An IDE that does not open it: the server opens it alone, and says so.
        string third = Path.Combine(mcp.Dir, "Third.xaml");
        await File.WriteAllTextAsync(third, Other.ReplaceLineEndings("\n"));
        ide.OpenDocument = null;
        JsonElement headless = await mcp.Call("maui_open_document", new { path = third });
        Assert.Equal("headless", headless.GetProperty("shownIn").GetString());
        Assert.Contains("does not open documents", headless.GetProperty("note").GetString(), StringComparison.Ordinal);
        page.Dispose();
    }

    [Fact]
    public async Task ABindingToAnotherElementIsCheckedAgainstItsType_WithoutAProject()
    {
        await using McpFixture mcp = await McpFixture.StartAsync();
        string error = await mcp.Error("maui_apply", new { operations = new object[] { new { op = "set_binding", element = "title", property = "Text", path = "Txt", source = "ok" } } });
        Assert.Contains("'Txt' is not a member of", error, StringComparison.Ordinal);
        Assert.Contains("Text", error, StringComparison.Ordinal);
        Assert.Contains("are WPF", await mcp.Error("maui_apply", new { operations = new object[] { new { op = "set_binding", element = "title", property = "Text", path = "Text", elementName = "ok" } } }), StringComparison.Ordinal);
        JsonElement bound = await mcp.Call("maui_apply", new { operations = new object[] { new { op = "set_binding", element = "title", property = "Text", path = "Text", source = "ok", mode = "OneWay" } } });
        Assert.Equal("{Binding Text, Source={x:Reference ok}, Mode=OneWay}", bound.GetProperty("results")[0].GetProperty("binding").GetString());
        Assert.Contains("Text=\"{Binding Text, Source={x:Reference ok}, Mode=OneWay}\"", await mcp.Source(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task SetPreviewSetsTheDesignSizeAndTheArtboard()
    {
        await using McpFixture mcp = await McpFixture.StartAsync();
        JsonElement read = await mcp.Call("maui_set_preview", new { });
        Assert.Equal("plain", read.GetProperty("background").GetString());
        Assert.True(read.GetProperty("rootSetsSize").GetBoolean());

        JsonElement set = await mcp.Call("maui_set_preview", new { designWidth = 800, designHeight = 600, background = "checkerboard", effects = false });
        Assert.Equal(800, set.GetProperty("designSize").GetProperty("width").GetDouble());
        Assert.Equal("checkerboard", set.GetProperty("background").GetString());
        Assert.False(set.GetProperty("effects").GetBoolean());
        Assert.Contains("d:DesignWidth=\"800\"", await mcp.Source(), StringComparison.Ordinal);
        string dots = await mcp.Error("maui_set_preview", new { background = "dots" });
        Assert.True(dots.Contains("is not a background", StringComparison.Ordinal), dots);

        await mcp.Call("maui_set_preview", new { clearDesignSize = true, background = "plain", effects = true });
        Assert.DoesNotContain("d:DesignWidth", await mcp.Source(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task BindingsAreCheckedAgainstTheDataContext_AndResourcesAreCreatedAndApplied()
    {
        const string view = """
            <ContentView xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                         xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
                         WidthRequest="600" HeightRequest="400">
                <VerticalStackLayout x:Name="stack">
                    <Entry x:Name="box" WidthRequest="100"/>
                    <Entry x:Name="other" WidthRequest="100"/>
                </VerticalStackLayout>
            </ContentView>
            """;
        // Needs the MAUI-NT build tasks (as DataBindingTests): a copy of samples/CustomControls, built.
        string projectDir = TestProjects.Copy("CustomControls");
        string project = Path.Combine(projectDir, "CustomControls.csproj");
        await TestProjects.BuildAsync(project);
        string path = Path.Combine(projectDir, "Orders.xaml");
        await File.WriteAllTextAsync(path, view.ReplaceLineEndings("\n"));
        TestServer server = await TestServer.StartAsync(project, mcp: true);
        Peer designer = await Peer.ConnectAsync(server);
        McpClient client = await McpFixture.ConnectAsync(server.Port, TestServer.Token);
        try
        {
            int document = (await designer.Request("document/open", $$$"""{"path":{{{JsonSerializer.Serialize(path)}}}}""")).GetProperty("documentId").GetInt32();
            async Task<JsonElement> Call(string tool, object arguments)
            {
                var result = await client.CallToolAsync(tool, JsonSerializer.Deserialize<Dictionary<string, object?>>(JsonSerializer.Serialize(arguments))!, cancellationToken: TestServer.Timeout());
                string text = McpFixture.Text(result);
                Assert.False(result.IsError == true, $"{tool} failed: {text}");
                return JsonDocument.Parse(text).RootElement.Clone();
            }

            async Task<string> Error(string tool, object arguments)
            {
                var result = await client.CallToolAsync(tool, JsonSerializer.Deserialize<Dictionary<string, object?>>(JsonSerializer.Serialize(arguments))!, cancellationToken: TestServer.Timeout());
                Assert.True(result.IsError == true, $"{tool} should have failed: {McpFixture.Text(result)}");
                return McpFixture.Text(result);
            }

            async Task<string> Text() => (await designer.Request("document/text", $$$"""{"documentId":{{{document}}}}""")).GetProperty("text").GetString()!;

            // No context yet: the hint says how to set one; the types are listed.
            JsonElement none = await Call("maui_get_data_context", new { element = "box" });
            Assert.Equal(JsonValueKind.Null, none.GetProperty("contextType").ValueKind);
            Assert.Contains(
                (await Call("maui_get_data_context", new { types = true, filter = "Order" })).GetProperty("types").EnumerateArray(),
                t => t.GetProperty("type").GetString() == "CustomControls.OrderViewModel");

            // A context, a checked binding, a refused path: one apply, all or nothing.
            string before = await Text();
            string refused = await Error("maui_apply", new
            {
                operations = new object[]
                {
                    new { op = "set_data_context", type = "OrderViewModel" },
                    new { op = "set_binding", element = "box", property = "Text", path = "Customer.FulName" },
                },
            });
            Assert.Contains("'FulName' is not a member of", refused, StringComparison.Ordinal);
            Assert.Contains("FullName", refused, StringComparison.Ordinal);
            Assert.Equal(before, await Text());

            JsonElement applied = await Call("maui_apply", new
            {
                operations = new object[]
                {
                    new { op = "set_data_context", type = "OrderViewModel" },
                    new { op = "set_binding", element = "box", property = "Text", path = "Customer.FullName", mode = "TwoWay" },
                    new { op = "set_binding", element = "other", property = "Text", path = "Text", source = "box", mode = "OneWay" },
                },
            });
            Assert.Equal("{Binding Customer.FullName, Mode=TwoWay}", applied.GetProperty("results")[1].GetProperty("binding").GetString());
            string text = await Text();
            Assert.Contains("Text=\"{Binding Customer.FullName, Mode=TwoWay}\"", text, StringComparison.Ordinal);
            Assert.Contains("Text=\"{Binding Text, Source={x:Reference box}, Mode=OneWay}\"", text, StringComparison.Ordinal);
            Assert.Contains("OrderViewModel", text, StringComparison.Ordinal);

            JsonElement members = await Call("maui_get_data_context", new { element = "box", path = "Customer" });
            Assert.Equal("CustomControls.OrderViewModel", members.GetProperty("contextType").GetString());
            Assert.Contains(members.GetProperty("members").EnumerateArray(), m => m.GetProperty("name").GetString() == "Email");
            Assert.Contains("is not a binding mode", await Error("maui_apply", new { operations = new object[] { new { op = "set_binding", element = "box", property = "Text", path = "Number", mode = "Both" } } }), StringComparison.Ordinal);
            Assert.Contains("No resource 'Upper'", await Error("maui_apply", new { operations = new object[] { new { op = "set_binding", element = "box", property = "Text", path = "Number", converter = "Upper" } } }), StringComparison.Ordinal);

            // A style for one box, then used by the other.
            JsonElement created = await Call("maui_apply", new
            {
                operations = new object[]
                {
                    new { op = "create_resource", element = "box", kind = "styleEmpty", key = "BoxStyle" },
                    new { op = "apply_resource", element = "other", key = "BoxStyle" },
                },
            });
            Assert.Equal("BoxStyle", created.GetProperty("results")[0].GetProperty("key").GetString());
            Assert.Equal("Style", created.GetProperty("results")[1].GetProperty("property").GetString());
            string styled = await Text();
            Assert.True(styled.Split("Resource BoxStyle}").Length - 1 == 2, styled);
            Assert.Contains(
                (await Call("maui_list_resources", new { element = "other" })).GetProperty("resources").EnumerateArray(),
                r => r.GetProperty("key").GetString() == "BoxStyle");
            Assert.Contains("is not a kind", await Error("maui_apply", new { operations = new object[] { new { op = "create_resource", element = "box", kind = "brush" } } }), StringComparison.Ordinal);

            // One undo takes a whole apply back.
            await Call("maui_invoke_command", new { command = "undo" });
            Assert.DoesNotContain("BoxStyle", await Text(), StringComparison.Ordinal);
        }
        finally
        {
            await client.DisposeAsync();
            designer.Dispose();
            await server.DisposeAsync();
            TestProjects.Delete(projectDir);
        }
    }

}
