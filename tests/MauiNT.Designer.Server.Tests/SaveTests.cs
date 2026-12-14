// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Text.Json;
using MauiNT.Designer.Server.Tests.Editing;

namespace MauiNT.Designer.Server.Tests;

/// <summary>Saving a document in standalone mode.</summary>
public sealed class SaveTests
{
    // A save whose write fails (the folder is gone, a full disk) is an error and leaves the document dirty: it was marked
    // clean before the write, so its edits were dropped by a reload or close as if saved.
    [Fact]
    public async Task AFailedWriteLeavesTheDocumentDirty()
    {
        string folder = Directory.CreateTempSubdirectory("designer-save-").FullName;
        string view = Path.Combine(folder, "View.xaml");
        const string text = "<AbsoluteLayout xmlns=\"http://schemas.microsoft.com/dotnet/2021/maui\" WidthRequest=\"300\" HeightRequest=\"200\">\n</AbsoluteLayout>\n";
        await File.WriteAllTextAsync(view, text);
        try
        {
            await using TestServer server = await TestServer.StartAsync();
            using Peer designer = await Peer.ConnectAsync(server);
            int documentId = (await designer.Request("document/open", $$$"""{"path":{{{JsonSerializer.Serialize(view)}}}}""")).GetProperty("documentId").GetInt32();
            await designer.Request("component/add", $$$"""{"documentId":{{{documentId}}},"toolboxItemId":"maui:Button","parentId":"e0","bounds":{"x":20,"y":30,"width":0,"height":0}}""");
            await designer.WaitFor("document/dirtyChanged", p => p.GetProperty("isDirty").GetBoolean());

            Directory.Delete(folder, recursive: true);
            InvalidOperationException refused = await Assert.ThrowsAsync<InvalidOperationException>(() => designer.Request("document/save", $$$"""{"documentId":{{{documentId}}}}"""));
            Assert.Contains("could not be saved", Peer.MessageOf(refused), StringComparison.Ordinal);
            Assert.False(designer.Received("document/dirtyChanged"));

            // Still dirty: the next save that writes says it is clean now, and writes the edit.
            Directory.CreateDirectory(folder);
            await designer.Request("document/save", $$$"""{"documentId":{{{documentId}}}}""");
            Assert.True(designer.Received("document/dirtyChanged"));
            Assert.Contains("<Button", await File.ReadAllTextAsync(view), StringComparison.Ordinal);
        }
        finally
        {
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }
        }
    }
}

/// <summary>Names and paths the session checks.</summary>
public sealed class SessionChecksTests
{
    // "$" matched before a final newline: "OnClick\n" was a valid handler name, written into the code-behind.
    [Theory]
    [InlineData("OnClick", true)]
    [InlineData("_ok2", true)]
    [InlineData("OnClick\n", false)]
    [InlineData("2nd", false)]
    [InlineData("On Click", false)]
    public void HandlerNames(string name, bool valid) =>
        Assert.Equal(valid, MauiNT.Designer.Server.Rpc.DesignerSession.IsHandlerName(name));

    // MAUI's ResourceDictionary sources: relative to the XAML file, rooted at the project, or in this project's assembly.
    [Fact]
    public void ResourceDictionarySourcesResolveTheMauiWay()
    {
        string project = Directory.CreateTempSubdirectory("designer-sources-").FullName;
        try
        {
            string views = Directory.CreateDirectory(Path.Combine(project, "Views")).FullName;
            string styles = Directory.CreateDirectory(Path.Combine(project, "Resources", "Styles")).FullName;
            File.WriteAllText(Path.Combine(styles, "Colors.xaml"), "<ResourceDictionary />");
            File.WriteAllText(Path.Combine(views, "Local.xaml"), "<ResourceDictionary />");
            string page = Path.Combine(views, "Page.xaml");
            string csproj = Path.Combine(project, "App.csproj");
            string colors = Path.Combine(styles, "Colors.xaml");

            Assert.Equal(Path.Combine(views, "Local.xaml"), MauiNT.Designer.Server.Rpc.DesignerSession.ResolveSource(page, "Local.xaml", csproj, "App"));
            Assert.Equal(colors, MauiNT.Designer.Server.Rpc.DesignerSession.ResolveSource(page, "/Resources/Styles/Colors.xaml", csproj, "App"));
            Assert.Equal(colors, MauiNT.Designer.Server.Rpc.DesignerSession.ResolveSource(page, "Resources/Styles/Colors.xaml;assembly=App", csproj, "App"));
            Assert.Null(MauiNT.Designer.Server.Rpc.DesignerSession.ResolveSource(page, "Resources/Styles/Colors.xaml;assembly=OtherLib", csproj, "App"));
            Assert.Null(MauiNT.Designer.Server.Rpc.DesignerSession.ResolveSource(page, "/App;component/Resources/Styles/Colors.xaml", csproj, "App"));
        }
        finally
        {
            Directory.Delete(project, recursive: true);
        }
    }
}
