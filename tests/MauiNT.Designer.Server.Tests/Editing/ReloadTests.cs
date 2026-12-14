// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Text.Json;

namespace MauiNT.Designer.Server.Tests.Editing;

/// <summary>
/// M6: a standalone page that reloads takes its document over. The server keeps the documents of a standalone page's
/// closed connection for a while; <c>document/open</c> with <c>resume</c> gets the same document, unsaved edits and
/// all. A document kept no longer, or another file, opens the file again; a document without unsaved edits and an IDE
/// host's documents are not kept. Neither are the documents of a page that could not store itself for a reload; a
/// kept document whose page opened another file closes at once: their panel clients are told right away (M7).
/// </summary>
public sealed class ReloadTests : IAsyncLifetime
{
    private const string Xaml = """
        <AbsoluteLayout xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                        xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml">
            <BoxView x:Name="box" AbsoluteLayout.LayoutBounds="20,20,80,40"/>
        </AbsoluteLayout>
        """;

    private readonly string dir = Directory.CreateTempSubdirectory("designer-reload-").FullName;
    private string file = null!;
    private TestServer server = null!;

    public async Task InitializeAsync()
    {
        file = Path.Combine(dir, "View.xaml");
        await File.WriteAllTextAsync(file, Xaml);
        server = await TestServer.StartAsync();
    }

    public async Task DisposeAsync()
    {
        await server.DisposeAsync();
        Directory.Delete(dir, recursive: true);
    }

    [Fact]
    public async Task AReloadedPageTakesItsDocumentOverWithItsUnsavedEdits()
    {
        (int id, string edited) = await OpenAndEditThenCloseAsync("standalone");

        using Peer reloaded = await Peer.ConnectAsync(server);
        JsonElement opened = await reloaded.Request("document/open", Open(file, id));
        Assert.Equal(id, opened.GetProperty("documentId").GetInt32());
        Assert.True(opened.GetProperty("dirty").GetBoolean());
        Assert.Equal(edited, await TextAsync(reloaded, id));
        Assert.Equal(Xaml, await File.ReadAllTextAsync(file));

        // Its undo history came along.
        await reloaded.Request("undo", $$$"""{"documentId":{{{id}}}}""");
        Assert.Equal(Xaml, await TextAsync(reloaded, id));
    }

    [Fact]
    public async Task ADocumentNoLongerKeptOrOfAnotherFileOpensTheFileAgain()
    {
        (int id, _) = await OpenAndEditThenCloseAsync("standalone");
        string other = Path.Combine(dir, "Other.xaml");
        await File.WriteAllTextAsync(other, Xaml);

        // Another path does not take it over.
        using Peer reloaded = await Peer.ConnectAsync(server);
        JsonElement opened = await reloaded.Request("document/open", Open(other, id));
        Assert.NotEqual(id, opened.GetProperty("documentId").GetInt32());
        Assert.False(opened.TryGetProperty("dirty", out _));

        // Once the time is up, the kept document is closed.
        server.Server.Documents.KeepAfterClose = TimeSpan.FromMilliseconds(50);
        (int second, _) = await OpenAndEditThenCloseAsync("standalone");
        DateTime until = DateTime.UtcNow.AddSeconds(10);
        while (server.Server.Documents.TryGet(second, out _) && DateTime.UtcNow < until)
        {
            await Task.Delay(20);
        }

        Assert.False(server.Server.Documents.TryGet(second, out _));
        JsonElement fresh = await reloaded.Request("document/open", Open(file, second));
        Assert.NotEqual(second, fresh.GetProperty("documentId").GetInt32());
        Assert.Equal(Xaml, await TextAsync(reloaded, fresh.GetProperty("documentId").GetInt32()));
    }

    [Fact]
    public async Task ADocumentWithoutUnsavedEditsIsNotKept()
    {
        int id;
        using (Peer page = await Peer.ConnectAsync(server))
        {
            id = (await page.Request("document/open", $$$"""{"path":{{{JsonSerializer.Serialize(file)}}}}""")).GetProperty("documentId").GetInt32();
        }

        DateTime until = DateTime.UtcNow.AddSeconds(10);
        while (server.Server.Documents.TryGet(id, out _) && DateTime.UtcNow < until)
        {
            await Task.Delay(20);
        }

        Assert.False(server.Server.Documents.TryGet(id, out _));
    }

    [Fact]
    public async Task AnIdeHostsDocumentsAreNotKept()
    {
        (int id, _) = await OpenAndEditThenCloseAsync("vscode");
        DateTime until = DateTime.UtcNow.AddSeconds(10);
        while (server.Server.Documents.TryGet(id, out _) && DateTime.UtcNow < until)
        {
            await Task.Delay(20);
        }

        Assert.False(server.Server.Documents.TryGet(id, out _));
    }

    [Fact]
    public async Task APageThatCannotReloadLeavesNothingKeptAndItsPanelsAreToldAtOnce()
    {
        // Days of keeping: only the closing can tell the panel.
        server.Server.Documents.KeepAfterClose = TimeSpan.FromDays(1);
        using Peer panel = await Peer.ConnectAsync(server);
        (int id, _) = await OpenAndEditThenCloseAsync("standalone", reloadable: false, panel);
        JsonElement closed = await panel.WaitFor("document/closed", p => p.GetProperty("documentId").GetInt32() == id).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(id, closed.GetProperty("documentId").GetInt32());
        Assert.False(server.Server.Documents.TryGet(id, out _));
    }

    [Fact]
    public async Task AKeptDocumentWhosePageOpensAnotherFileClosesAndItsPanelsAreTold()
    {
        server.Server.Documents.KeepAfterClose = TimeSpan.FromDays(1);
        using Peer panel = await Peer.ConnectAsync(server);
        (int id, _) = await OpenAndEditThenCloseAsync("standalone", reloadable: true, panel);
        Assert.True(server.Server.Documents.TryGet(id, out _));

        // The reloaded page opens another file: the document cannot be taken over any more.
        string other = Path.Combine(dir, "Other.xaml");
        await File.WriteAllTextAsync(other, Xaml);
        using Peer reloaded = await Peer.ConnectAsync(server);
        await reloaded.Request("document/open", Open(other, id));
        JsonElement closed = await panel.WaitFor("document/closed", p => p.GetProperty("documentId").GetInt32() == id).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(id, closed.GetProperty("documentId").GetInt32());
        Assert.False(server.Server.Documents.TryGet(id, out _));
    }

    private static string Open(string path, int resume) =>
        $$$"""{"path":{{{JsonSerializer.Serialize(path)}}},"resume":{{{resume}}},"reloadable":true}""";

    private static async Task<string> TextAsync(Peer peer, int id) =>
        (await peer.Request("document/text", $$$"""{"documentId":{{{id}}}}""")).GetProperty("text").GetString()!;

    // Opens the file in a page, moves the box (unsaved) and closes the page's connection.
    // A panel client, when given, attaches to the document before the page closes.
    private async Task<(int Id, string Text)> OpenAndEditThenCloseAsync(string host, bool reloadable = true, Peer? panel = null)
    {
        using Peer page = await Peer.ConnectAsync(server, host);
        int id = (await page.Request("document/open", $$$"""{"path":{{{JsonSerializer.Serialize(file)}}},"reloadable":{{{(reloadable ? "true" : "false")}}}}""")).GetProperty("documentId").GetInt32();
        if (panel is not null)
        {
            await panel.Request("document/attach", $$$"""{"documentId":{{{id}}}}""");
        }

        await page.Request("property/set", $$$"""{"documentId":{{{id}}},"componentIds":["e1"],"name":"AbsoluteLayout.LayoutBounds","text":"30,20,80,40"}""");
        string text = await TextAsync(page, id);
        Assert.Contains("30,20,80,40", text, StringComparison.Ordinal);
        return (id, text);
    }
}
