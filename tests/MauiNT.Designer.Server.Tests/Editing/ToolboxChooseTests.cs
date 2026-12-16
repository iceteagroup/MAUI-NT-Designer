// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Text.Json;

namespace MauiNT.Designer.Server.Tests.Editing;

/// <summary>
/// Phase 16o: Choose Items (<c>toolbox/choose</c>) for MAUI. The toolbox is what the project uses, every control of it
/// chosen until the project removes it: MAUI's and MAUI NT's controls and those of the project's references (a copy of
/// samples/CustomControls that references a library with a view). A removal is kept in the designer's settings, and a
/// control put back drops again.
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

            // MAUI's controls and the referenced library's, all chosen; not the project's own (always in its toolbox).
            JsonElement[] offered = await ChoicesAsync(designer, documentId, "{}");
            Assert.True(Choice(offered, "maui:Button").GetProperty("chosen").GetBoolean());
            JsonElement presenter = Choice(offered, "maui:ContentPresenter");
            Assert.True(presenter.GetProperty("chosen").GetBoolean());
            Assert.Equal("Microsoft.Maui.Controls.ContentPresenter", presenter.GetProperty("typeName").GetString());
            Assert.DoesNotContain(offered, c => c.GetProperty("id").GetString() is "maui:ContentPage" or "maui:View" or "maui:Map");
            JsonElement gizmo = Choice(offered, Gizmo);
            Assert.Equal("Vendor", gizmo.GetProperty("assemblyName").GetString());
            Assert.True(gizmo.GetProperty("chosen").GetBoolean());
            Assert.DoesNotContain(offered, c => c.GetProperty("id").GetString()!.StartsWith("project:CustomControls:", StringComparison.Ordinal));
            // MAUI NT's own assemblies offer only the controls they put in MAUI's XAML namespace: the modern ones (M5).
            Assert.DoesNotContain(offered, c => c.GetProperty("assemblyName").GetString()!.StartsWith("MauiNt", StringComparison.Ordinal) && c.GetProperty("assemblyName").GetString() != "MauiNt.Modern");
            Assert.Equal("MauiNt.Modern", Choice(offered, "maui:KanbanBoard").GetProperty("assemblyName").GetString());

            // The referenced library's control is in the toolbox under its assembly's name.
            JsonElement[] items = await ListAsync(designer, documentId);
            JsonElement listed = Assert.Single(items, i => i.GetProperty("id").GetString() == Gizmo);
            Assert.Equal(("Vendor", "Reference (Vendor.dll)"), (listed.GetProperty("category").GetString(), listed.GetProperty("source").GetString()));

            // Remove a MAUI control and the vendor's.
            JsonElement[] chosen = await ChoicesAsync(designer, documentId, $$$"""{"remove":["maui:Button","{{{Gizmo}}}"]}""");
            Assert.False(Choice(chosen, "maui:Button").GetProperty("chosen").GetBoolean());
            Assert.False(Choice(chosen, Gizmo).GetProperty("chosen").GetBoolean());
            items = await ListAsync(designer, documentId);
            Assert.DoesNotContain(items, i => i.GetProperty("id").GetString() is "maui:Button" or Gizmo);
        }

        // A new server for the same project: the removals are still there, and the controls put back drop.
        await using (TestServer server = await TestServer.StartAsync(built.Project, settingsDir: settings))
        {
            using Peer designer = await Peer.ConnectAsync(server);
            int documentId = await OpenAsync(designer);
            JsonElement[] items = await ListAsync(designer, documentId);
            Assert.DoesNotContain(items, i => i.GetProperty("id").GetString() is "maui:Button" or Gizmo);
            Assert.Single(items, i => i.GetProperty("id").GetString() == "maui:ContentPresenter");

            JsonElement[] reset = await ChoicesAsync(designer, documentId, $$$"""{"add":["maui:Button","{{{Gizmo}}}"]}""");
            Assert.True(Choice(reset, "maui:Button").GetProperty("chosen").GetBoolean());
            Assert.True(Choice(reset, Gizmo).GetProperty("chosen").GetBoolean());

            await designer.Request("component/add", $$$"""{"documentId":{{{documentId}}},"toolboxItemId":"maui:ContentPresenter","parentId":"e0","bounds":{"x":20,"y":30,"width":0,"height":0}}""");
            await designer.Request("component/add", $$$"""{"documentId":{{{documentId}}},"toolboxItemId":"{{{Gizmo}}}","parentId":"e0","bounds":{"x":20,"y":130,"width":0,"height":0}}""");
            string text = (await designer.Request("document/text", $$$"""{"documentId":{{{documentId}}}}""")).GetProperty("text").GetString()!;
            Assert.Contains("<ContentPresenter AbsoluteLayout.LayoutBounds=\"20,30,", text, StringComparison.Ordinal);
            // The vendor's control under a prefix declared for its clr-namespace.
            System.Text.RegularExpressions.Match declared = System.Text.RegularExpressions.Regex.Match(text, "xmlns:(\\w+)=\"clr-namespace:Vendor;assembly=Vendor\"");
            Assert.True(declared.Success, text);
            Assert.Contains($"<{declared.Groups[1].Value}:Gizmo AbsoluteLayout.LayoutBounds=\"20,130,", text, StringComparison.Ordinal);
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
