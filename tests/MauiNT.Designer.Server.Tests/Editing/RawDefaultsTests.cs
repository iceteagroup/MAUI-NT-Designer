// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Text.Json;

namespace MauiNT.Designer.Server.Tests.Editing;

/// <summary>
/// B18: the property grid shows a default MAUI leaves to the platform (NaN padding, a -1 border width or corner radius)
/// empty, Visual by its XAML name, and marks as a style's only what a style set (not IsEnabled, which MAUI sets itself).
/// </summary>
public sealed class RawDefaultsTests : IAsyncLifetime
{
    private readonly string dir = Directory.CreateTempSubdirectory("designer-defaults-").FullName;
    private TestServer server = null!;
    private Peer designer = null!;

    public async Task InitializeAsync()
    {
        server = await TestServer.StartAsync();
        designer = await Peer.ConnectAsync(server);
    }

    public async Task DisposeAsync()
    {
        designer.Dispose();
        await server.DisposeAsync();
        Directory.Delete(dir, recursive: true);
    }

    [Fact]
    public async Task DefaultsAreShownAsValuesAndOnlyAStylesValuesAsAStyles()
    {
        string file = Path.Combine(dir, "View.xaml");
        await File.WriteAllTextAsync(file, """
            <ContentPage xmlns="http://schemas.microsoft.com/dotnet/2021/maui">
                <VerticalStackLayout>
                    <Button Text="A"/>
                    <ImageButton/>
                </VerticalStackLayout>
            </ContentPage>
            """);
        int id = (await designer.Request("document/open", $$$"""{"path":{{{JsonSerializer.Serialize(file)}}}}""")).GetProperty("documentId").GetInt32();

        Dictionary<string, (string? Value, string Source)> button = await Rows(id, "e2");
        Assert.Equal(("MatchParent", "default"), button["Visual"]);
        Assert.Equal("default", button["IsEnabled"].Source);
        Assert.Equal("default", button["InputTransparent"].Source);
        Assert.Equal("style", button["FontSize"].Source);

        Dictionary<string, (string? Value, string Source)> image = await Rows(id, "e3");
        foreach (string name in new[] { "Padding", "BorderWidth", "CornerRadius" })
        {
            Assert.DoesNotContain("NaN", image[name].Value ?? string.Empty, StringComparison.Ordinal);
            Assert.NotEqual("-1", image[name].Value);
        }
    }

    private async Task<Dictionary<string, (string? Value, string Source)>> Rows(int id, string element)
    {
        JsonElement list = await designer.Request("property/list", $$$"""{"documentId":{{{id}}},"componentIds":["{{{element}}}"]}""");
        return list.GetProperty("properties").EnumerateArray().ToDictionary(
            r => r.GetProperty("name").GetString()!,
            r => (r.TryGetProperty("displayValue", out JsonElement d) && d.ValueKind == JsonValueKind.String ? d.GetString() : null, r.GetProperty("valueSource").GetString()!));
    }
}
