// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

namespace MauiNT.Designer.Server.Tests.Mcp;

/// <summary>
/// open_document opens files of the user's projects only (the folder of a document the user opened, or its project's
/// folder): not a file elsewhere, and not through a link inside the project that leads out of it.
/// </summary>
public sealed class McpContainmentTests
{
    private const string Other = """
        <ContentView xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                     xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml">
            <VerticalStackLayout x:Name="panel"/>
        </ContentView>
        """;

    [Fact]
    public async Task AFileOutsideTheProjectIsRefused()
    {
        await using McpFixture mcp = await McpFixture.StartAsync();
        string outside = Directory.CreateTempSubdirectory("designer-outside-").FullName;
        try
        {
            string file = Path.Combine(outside, "Outside.xaml");
            await File.WriteAllTextAsync(file, Other);
            Assert.Contains("outside the user's project", await mcp.Error("maui_open_document", new { path = file }), StringComparison.Ordinal);
            Assert.Contains("outside the user's project", await mcp.Error("maui_open_document", new { path = Path.Combine(mcp.Dir, "..", Path.GetFileName(outside), "Outside.xaml") }), StringComparison.Ordinal);

            // A file of the project opens.
            string inside = Path.Combine(mcp.Dir, "Sub", "Inside.xaml");
            Directory.CreateDirectory(Path.GetDirectoryName(inside)!);
            await File.WriteAllTextAsync(inside, Other);
            await mcp.Call("maui_open_document", new { path = inside });
        }
        finally
        {
            Directory.Delete(outside, recursive: true);
        }
    }

    [Fact]
    public async Task ALinkThatLeadsOutOfTheProjectIsRefused()
    {
        await using McpFixture mcp = await McpFixture.StartAsync();
        string outside = Directory.CreateTempSubdirectory("designer-outside-").FullName;
        try
        {
            string target = Path.Combine(outside, "Target.xaml");
            await File.WriteAllTextAsync(target, Other);
            string fileLink = Path.Combine(mcp.Dir, "Linked.xaml");
            string folderLink = Path.Combine(mcp.Dir, "LinkedFolder");
            try
            {
                File.CreateSymbolicLink(fileLink, target);
                Directory.CreateSymbolicLink(folderLink, outside);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return; // no right to make links (Windows without developer mode)
            }

            Assert.Contains("leads to", await mcp.Error("maui_open_document", new { path = fileLink }), StringComparison.Ordinal);
            Assert.Contains("leads to", await mcp.Error("maui_open_document", new { path = Path.Combine(folderLink, "Target.xaml") }), StringComparison.Ordinal);
            Assert.Equal(Other, await File.ReadAllTextAsync(target));
        }
        finally
        {
            Directory.Delete(outside, recursive: true);
        }
    }
}
