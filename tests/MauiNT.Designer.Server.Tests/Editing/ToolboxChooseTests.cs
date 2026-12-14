// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Text.Json;

namespace MauiNT.Designer.Server.Tests.Editing;

/// <summary>
/// Phase 16o: Choose Items (<c>toolbox/choose</c>) for MAUI. It offers MAUI's own controls (the built-in items chosen,
/// the others not) and the controls of the project's referenced assemblies: a copy of samples/CustomControls that
/// references a library with a view. A choice is kept in the designer's settings, and a chosen control drops.
/// </summary>
public sealed class ToolboxChooseTests : IClassFixture<ToolboxChooseTests.BuiltProject>, IAsyncLifetime
{
    private const string Gizmo = "project:Vendor:Vendor.Gizmo";
    private readonly BuiltProject built;
    private readonly string settings = Directory.CreateTempSubdirectory("designer-settings-").FullName;
    private readonly string view;

    public ToolboxChooseTests(BuiltProject built)
    {
        this.built = built;
        view = Path.Combine(built.Folder, $"Choose{Guid.NewGuid():N}.xaml");
    }

    /// <summary>The project, and the library it references, built once.</summary>
    public sealed class BuiltProject : IAsyncLifetime
    {
        public string Folder { get; } = TestProjects.Copy("CustomControls");

        public string Vendor { get; } = TestProjects.Copy("CustomControls", "vendor-");

        public string Project => Path.Combine(Folder, "CustomControls.csproj");

        public async Task InitializeAsync()
        {
            // The library: the sample's project file renamed, with one view of its own.
            foreach (string file in Directory.GetFiles(Vendor).Where(f => Path.GetExtension(f) is ".cs" or ".xaml" or ".csproj"))
            {
                File.Delete(file);
            }

            await File.WriteAllTextAsync(Path.Combine(Vendor, "Vendor.csproj"), (await File.ReadAllTextAsync(Path.Combine(Folder, "CustomControls.csproj"))).Replace("<RootNamespace>CustomControls</RootNamespace>", "<RootNamespace>Vendor</RootNamespace>", StringComparison.Ordinal));
            await File.WriteAllTextAsync(Path.Combine(Vendor, "Gizmo.cs"), """
                namespace Vendor;

                /// <summary>A vendor's view.</summary>
                public class Gizmo : Microsoft.Maui.Controls.ContentView
                {
                }
                """);
            string project = await File.ReadAllTextAsync(Project);
            await File.WriteAllTextAsync(Project, project.Replace("</Project>", $"  <ItemGroup>\n    <ProjectReference Include=\"{Path.Combine(Vendor, "Vendor.csproj")}\" />\n  </ItemGroup>\n</Project>", StringComparison.Ordinal));
            await TestProjects.BuildAsync(Project);
        }

        public Task DisposeAsync()
        {
            TestProjects.Delete(Folder);
            TestProjects.Delete(Vendor);
            return Task.CompletedTask;
        }
    }

    public async Task InitializeAsync() =>
        await File.WriteAllTextAsync(view, "<AbsoluteLayout xmlns=\"http://schemas.microsoft.com/dotnet/2021/maui\" WidthRequest=\"400\" HeightRequest=\"300\">\n</AbsoluteLayout>\n");

    public Task DisposeAsync()
    {
        File.Delete(view);
        Directory.Delete(settings, recursive: true);
        return Task.CompletedTask;
    }

    [Fact]
    public async Task MauisControlsAndTheReferencedOnesAreOfferedChosenAndKept()
    {
        await using (TestServer server = await TestServer.StartAsync(built.Project, settingsDir: settings))
        {
            using Peer designer = await Peer.ConnectAsync(server);
            int documentId = await OpenAsync(designer);

            // MAUI's controls (the built-in items chosen) and the referenced library's, not the project's own.
            JsonElement[] offered = await ChoicesAsync(designer, documentId, "{}");
            Assert.True(Choice(offered, "maui:Button").GetProperty("chosen").GetBoolean());
            JsonElement presenter = Choice(offered, "maui:ContentPresenter");
            Assert.False(presenter.GetProperty("chosen").GetBoolean());
            Assert.Equal("Microsoft.Maui.Controls.ContentPresenter", presenter.GetProperty("typeName").GetString());
            Assert.DoesNotContain(offered, c => c.GetProperty("id").GetString() is "maui:ContentPage" or "maui:View" or "maui:Map");
            JsonElement gizmo = Choice(offered, Gizmo);
            Assert.Equal("Vendor", gizmo.GetProperty("assemblyName").GetString());
            Assert.False(gizmo.GetProperty("chosen").GetBoolean());
            Assert.DoesNotContain(offered, c => c.GetProperty("id").GetString()!.StartsWith("project:CustomControls:", StringComparison.Ordinal));
            // MAUI NT's own assemblies offer only their modern controls (M5), the toolbox's or the others.
            Assert.DoesNotContain(offered, c => c.GetProperty("assemblyName").GetString()!.StartsWith("MauiNt", StringComparison.Ordinal) && c.GetProperty("assemblyName").GetString() != "MauiNt.Modern");
            Assert.Equal("MauiNt.Modern", Choice(offered, "maui:KanbanBoard").GetProperty("assemblyName").GetString());

            // Add a MAUI control and the vendor's, remove a built-in.
            JsonElement[] chosen = await ChoicesAsync(designer, documentId, $$$"""{"add":["maui:ContentPresenter","{{{Gizmo}}}"],"remove":["maui:Button"]}""");
            Assert.True(Choice(chosen, "maui:ContentPresenter").GetProperty("chosen").GetBoolean());
            Assert.False(Choice(chosen, "maui:Button").GetProperty("chosen").GetBoolean());
            JsonElement[] items = await ListAsync(designer, documentId);
            Assert.Equal("Chosen items", Assert.Single(items, i => i.GetProperty("id").GetString() == "maui:ContentPresenter").GetProperty("category").GetString());
            Assert.Equal("Reference (Vendor.dll)", Assert.Single(items, i => i.GetProperty("id").GetString() == Gizmo).GetProperty("source").GetString());
            Assert.DoesNotContain(items, i => i.GetProperty("id").GetString() == "maui:Button");
        }

        // A new server for the same project: the choices are still there, and the chosen controls drop.
        await using (TestServer server = await TestServer.StartAsync(built.Project, settingsDir: settings))
        {
            using Peer designer = await Peer.ConnectAsync(server);
            int documentId = await OpenAsync(designer);
            JsonElement[] items = await ListAsync(designer, documentId);
            Assert.Single(items, i => i.GetProperty("id").GetString() == "maui:ContentPresenter");
            Assert.Single(items, i => i.GetProperty("id").GetString() == Gizmo);

            await designer.Request("component/add", $$$"""{"documentId":{{{documentId}}},"toolboxItemId":"maui:ContentPresenter","parentId":"e0","bounds":{"x":20,"y":30,"width":0,"height":0}}""");
            await designer.Request("component/add", $$$"""{"documentId":{{{documentId}}},"toolboxItemId":"{{{Gizmo}}}","parentId":"e0","bounds":{"x":20,"y":130,"width":0,"height":0}}""");
            string text = (await designer.Request("document/text", $$$"""{"documentId":{{{documentId}}}}""")).GetProperty("text").GetString()!;
            Assert.Contains("<ContentPresenter AbsoluteLayout.LayoutBounds=\"20,30,", text, StringComparison.Ordinal);
            // The vendor's control under a prefix declared for its clr-namespace.
            System.Text.RegularExpressions.Match declared = System.Text.RegularExpressions.Regex.Match(text, "xmlns:(\\w+)=\"clr-namespace:Vendor;assembly=Vendor\"");
            Assert.True(declared.Success, text);
            Assert.Contains($"<{declared.Groups[1].Value}:Gizmo AbsoluteLayout.LayoutBounds=\"20,130,", text, StringComparison.Ordinal);

            JsonElement[] reset = await ChoicesAsync(designer, documentId, $$$"""{"add":["maui:Button"],"remove":["maui:ContentPresenter","{{{Gizmo}}}"]}""");
            Assert.True(Choice(reset, "maui:Button").GetProperty("chosen").GetBoolean());
            Assert.False(Choice(reset, Gizmo).GetProperty("chosen").GetBoolean());
        }
    }

    private static JsonElement Choice(JsonElement[] choices, string id) => Assert.Single(choices, c => c.GetProperty("id").GetString() == id);

    private async Task<int> OpenAsync(Peer designer) =>
        (await designer.Request("document/open", $$$"""{"path":{{{JsonSerializer.Serialize(view)}}}}""")).GetProperty("documentId").GetInt32();

    private static async Task<JsonElement[]> ChoicesAsync(Peer designer, int documentId, string changes)
    {
        string parameters = changes == "{}" ? $$$"""{"documentId":{{{documentId}}}}""" : $$$"""{"documentId":{{{documentId}}},{{{changes[1..]}}}""";
        return [.. (await designer.Request("toolbox/choose", parameters)).GetProperty("controls").EnumerateArray()];
    }

    private static async Task<JsonElement[]> ListAsync(Peer designer, int documentId) =>
        [.. (await designer.Request("toolbox/list", $$$"""{"documentId":{{{documentId}}}}""")).GetProperty("items").EnumerateArray()];
}
