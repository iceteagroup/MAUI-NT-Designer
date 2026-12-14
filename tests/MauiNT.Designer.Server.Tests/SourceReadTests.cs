// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Text.Json;
using MauiNT.Designer.Server.Tests.Editing;

namespace MauiNT.Designer.Server.Tests;

/// <summary>
/// Phase 16r: standalone shows a file a problem names read-only (<c>source/read</c>). The server reads only files the
/// document's own problems name, never any path a client asks for; a problem in a merged dictionary names the dictionary.
/// </summary>
public sealed class SourceReadTests : IDisposable
{
    private readonly string dir = Directory.CreateTempSubdirectory("designer-source-read-").FullName;

    public void Dispose()
    {
        try
        {
            Directory.Delete(dir, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    [Fact]
    public async Task OnlyAFileTheDocumentsProblemsNameIsRead()
    {
        const string Ns = "xmlns=\"http://schemas.microsoft.com/dotnet/2021/maui\" xmlns:x=\"http://schemas.microsoft.com/winfx/2009/xaml\"";
        string dictionary = Path.Combine(dir, "Brushes.xaml");
        string brushes = $"<ResourceDictionary {Ns}>\n  <SolidColorBrush x:Key=\"Accent\" Color=\"NoSuchColor\"/>\n</ResourceDictionary>\n";
        await File.WriteAllTextAsync(dictionary, brushes);
        string other = Path.Combine(dir, "Secret.txt");
        await File.WriteAllTextAsync(other, "not for the designer");
        string view = Path.Combine(dir, "View.xaml");
        await File.WriteAllTextAsync(view, $"<Grid {Ns} WidthRequest=\"100\" HeightRequest=\"100\">\n  <Grid.Resources>\n    <ResourceDictionary>\n      <ResourceDictionary.MergedDictionaries>\n        <ResourceDictionary Source=\"Brushes.xaml\"/>\n      </ResourceDictionary.MergedDictionaries>\n    </ResourceDictionary>\n  </Grid.Resources>\n</Grid>\n");

        await using TestServer server = await TestServer.StartAsync();
        using Peer designer = await Peer.ConnectAsync(server);
        JsonElement opened = await designer.Request("document/open", $$$"""{"path":{{{JsonSerializer.Serialize(view)}}}}""");
        JsonElement problem = Assert.Single(opened.GetProperty("diagnostics").EnumerateArray());
        Assert.Equal(dictionary, problem.GetProperty("path").GetString());
        Assert.Equal(2, problem.GetProperty("line").GetInt32());
        int documentId = opened.GetProperty("documentId").GetInt32();

        JsonElement read = await designer.Request("source/read", $$$"""{"documentId":{{{documentId}}},"path":{{{JsonSerializer.Serialize(dictionary)}}}}""");
        Assert.Equal(brushes, read.GetProperty("text").GetString());
        Assert.Equal(-32602, await designer.ErrorOf("source/read", $$$"""{"documentId":{{{documentId}}},"path":{{{JsonSerializer.Serialize(other)}}}}"""));
        Assert.Equal(-32602, await designer.ErrorOf("source/read", $$$"""{"documentId":{{{documentId}}},"path":{{{JsonSerializer.Serialize(Path.Combine(dir, "..", Path.GetFileName(dir), "Secret.txt"))}}}}"""));
    }

    // A merged dictionary's Source can climb out of the document's folder with "../": the designer does not give MAUI a
    // file outside the document's (and project's) folder, and source/read refuses it; nor does it read a file over 2 MB,
    // even when a problem names it.
    [Fact]
    public async Task AFileOutsideTheDocumentsFolderOrTooLargeIsRefused()
    {
        const string Ns = "xmlns=\"http://schemas.microsoft.com/dotnet/2021/maui\" xmlns:x=\"http://schemas.microsoft.com/winfx/2009/xaml\"";
        string broken = $"<ResourceDictionary {Ns}>\n  <SolidColorBrush x:Key=\"Accent\" Color=\"NoSuchColor\"/>\n</ResourceDictionary>\n";
        string outside = Directory.CreateTempSubdirectory("designer-source-outside-").FullName;
        try
        {
            string far = Path.Combine(outside, "Far.xaml");
            await File.WriteAllTextAsync(far, broken);
            string big = Path.Combine(dir, "Big.xaml");
            await File.WriteAllTextAsync(big, broken.Replace("\n</ResourceDictionary>", $"\n<!-- {new string('x', 3 * 1024 * 1024)} -->\n</ResourceDictionary>", StringComparison.Ordinal));

            await using TestServer server = await TestServer.StartAsync();
            using Peer designer = await Peer.ConnectAsync(server);
            foreach ((string source, string file) in new[] { ($"../{Path.GetFileName(outside)}/Far.xaml", far), ("Big.xaml", big) })
            {
                string view = Path.Combine(dir, $"View{Path.GetFileNameWithoutExtension(file)}.xaml");
                await File.WriteAllTextAsync(view, $"<Grid {Ns} WidthRequest=\"100\" HeightRequest=\"100\">\n  <Grid.Resources>\n    <ResourceDictionary>\n      <ResourceDictionary.MergedDictionaries>\n        <ResourceDictionary Source=\"{source}\"/>\n      </ResourceDictionary.MergedDictionaries>\n    </ResourceDictionary>\n  </Grid.Resources>\n</Grid>\n");
                JsonElement opened = await designer.Request("document/open", $$$"""{"path":{{{JsonSerializer.Serialize(view)}}}}""");
                bool named = opened.GetProperty("diagnostics").EnumerateArray().Any(d => d.TryGetProperty("path", out JsonElement path) && path.GetString() == file);
                Assert.Equal(file == big, named);
                int documentId = opened.GetProperty("documentId").GetInt32();
                Assert.Equal(-32602, await designer.ErrorOf("source/read", $$$"""{"documentId":{{{documentId}}},"path":{{{JsonSerializer.Serialize(file)}}}}"""));
            }
        }
        finally
        {
            Directory.Delete(outside, recursive: true);
        }
    }
}
