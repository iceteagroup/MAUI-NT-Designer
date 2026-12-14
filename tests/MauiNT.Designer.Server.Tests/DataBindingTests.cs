// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Text.Json;

namespace MauiNT.Designer.Server.Tests;

/// <summary>
/// M4's data binding and resources through the server and the surface host: the project's data types, the design-time
/// BindingContext (set, read back, undone), its members, controls bound to a dropped member, the resources in scope
/// (the application's from App.xaml), and resources created, defined in App.xaml and applied.
/// </summary>
public sealed class DataBindingTests : IClassFixture<DataBindingTests.BuiltProject>, IAsyncLifetime
{
    private const string View = """
        <AbsoluteLayout xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                        xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
                        WidthRequest="600" HeightRequest="400">
            <Entry x:Name="box" AbsoluteLayout.LayoutBounds="10,10,100,40"/>
        </AbsoluteLayout>
        """;

    private readonly BuiltProject built;
    private readonly string view;
    private TestServer server = null!;
    private Editing.Peer designer = null!;
    private int documentId;

    public DataBindingTests(BuiltProject built)
    {
        this.built = built;
        view = Path.Combine(built.Folder, $"Orders{Guid.NewGuid():N}.xaml");
    }

    /// <summary>A copy of samples/CustomControls with data types, built once.</summary>
    public sealed class BuiltProject : IAsyncLifetime
    {
        public string Folder { get; } = TestProjects.Copy("CustomControls");

        public string Project => Path.Combine(Folder, "CustomControls.csproj");

        public async Task InitializeAsync()
        {
            // The sample's OrderViewModel, Customer and OrderLine, and a type the designer cannot create.
            await File.WriteAllTextAsync(Path.Combine(Folder, "Invoice.cs"), """
                namespace CustomControls;

                /// <summary>Not creatable by the designer.</summary>
                public class Invoice
                {
                    public Invoice(string number) => Number = number;

                    public string Number { get; }
                }
                """);
            await TestProjects.BuildAsync(Project);
        }

        public Task DisposeAsync()
        {
            TestProjects.Delete(Folder);
            return Task.CompletedTask;
        }
    }

    public async Task InitializeAsync()
    {
        await File.WriteAllTextAsync(view, View.ReplaceLineEndings("\n"));
        server = await TestServer.StartAsync(built.Project);
        designer = await Editing.Peer.ConnectAsync(server);
        documentId = (await designer.Request("document/open", $$$"""{"path":{{{JsonSerializer.Serialize(view)}}}}""")).GetProperty("documentId").GetInt32();
    }

    public async Task DisposeAsync()
    {
        designer.Dispose();
        await server.DisposeAsync();
        File.Delete(view);
    }

    private async Task<string> Text() =>
        (await designer.Request("document/text", $$$"""{"documentId":{{{documentId}}}}""")).GetProperty("text").GetString()!.ReplaceLineEndings("\n");

    [Fact]
    public async Task TheProjectsDataTypesAreListedWithoutItsControls()
    {
        JsonElement[] types = [.. (await designer.Request("binding/types", $$$"""{"documentId":{{{documentId}}}}""")).GetProperty("types").EnumerateArray()];
        string[] ids = [.. types.Select(t => t.GetProperty("id").GetString()!)];
        Assert.Contains("CustomControls:CustomControls.OrderViewModel", ids);
        Assert.Contains("CustomControls:CustomControls.Customer", ids);
        Assert.DoesNotContain("CustomControls:CustomControls.Badge", ids);
        JsonElement vm = types.Single(t => t.GetProperty("name").GetString() == "OrderViewModel");
        Assert.Equal("An order with its customer and lines.", vm.GetProperty("description").GetString());
    }

    [Fact]
    public async Task TheDesignTimeContextIsSetReadAndUndoneInOneStepEach()
    {
        string before = await Text();
        JsonElement none = await designer.Request("binding/members", $$$"""{"documentId":{{{documentId}}}}""");
        Assert.Equal("none", none.GetProperty("contextSource").GetString());

        await designer.Request("binding/setContext", $$$"""{"documentId":{{{documentId}}},"typeId":"CustomControls:CustomControls.OrderViewModel"}""");
        Assert.Equal(
            """
            <AbsoluteLayout xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                            xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
                            WidthRequest="600" HeightRequest="400" xmlns:d="http://schemas.microsoft.com/dotnet/2021/maui/design" xmlns:mc="http://schemas.openxmlformats.org/markup-compatibility/2006" mc:Ignorable="d" xmlns:local="clr-namespace:CustomControls;assembly=CustomControls">
                <d:AbsoluteLayout.BindingContext>
                    <local:OrderViewModel/>
                </d:AbsoluteLayout.BindingContext>
                <Entry x:Name="box" AbsoluteLayout.LayoutBounds="10,10,100,40"/>
            </AbsoluteLayout>
            """,
            await Text());

        JsonElement root = await designer.Request("binding/members", $$$"""{"documentId":{{{documentId}}},"componentId":"e3"}""");
        Assert.Equal("CustomControls.OrderViewModel", root.GetProperty("contextTypeName").GetString());
        Assert.Equal("designInstance", root.GetProperty("contextSource").GetString());
        Assert.Equal("e0", root.GetProperty("declaredOnId").GetString());
        Assert.Equal(
            ["Number:string:scalar", "IsExpress:bool:scalar", "Customer:Customer:object", "Lines:ObservableCollection<OrderLine>:collection", "Tags:List<string>:collection", "Total:decimal:scalar"],
            root.GetProperty("members").EnumerateArray().Select(m => $"{m.GetProperty("name").GetString()}:{m.GetProperty("typeName").GetString()}:{m.GetProperty("kind").GetString()}"));

        // A type the designer cannot create is refused with what to do instead; nothing changes.
        string set = await Text();
        InvalidOperationException refused = await Assert.ThrowsAsync<InvalidOperationException>(() => designer.Request("binding/setContext", $$$"""{"documentId":{{{documentId}}},"typeId":"CustomControls:CustomControls.Invoice"}"""));
        Assert.StartsWith("Invoice has no public parameterless constructor", Editing.Peer.MessageOf(refused), StringComparison.Ordinal);
        Assert.Equal(set, await Text());

        await designer.Request("binding/setContext", $$$"""{"documentId":{{{documentId}}},"componentId":"e0"}""");
        Assert.DoesNotContain("BindingContext", await Text(), StringComparison.Ordinal);
        await designer.Request("undo", $$$"""{"documentId":{{{documentId}}}}""");
        Assert.Equal(set, await Text());
        await designer.Request("undo", $$$"""{"documentId":{{{documentId}}}}""");
        Assert.Equal(before, await Text());
    }

    [Fact]
    public async Task DroppedMembersBecomeBoundControls()
    {
        await designer.Request("binding/setContext", $$$"""{"documentId":{{{documentId}}},"typeId":"CustomControls:CustomControls.OrderViewModel"}""");
        await designer.Request("component/add", $$$"""{"documentId":{{{documentId}}},"toolboxItemId":"data:e0:Number","parentId":"e0","bounds":{"x":20,"y":80,"width":0,"height":0}}""");
        await designer.Request("component/add", $$$"""{"documentId":{{{documentId}}},"toolboxItemId":"data:e0:Total","parentId":"e0","bounds":{"x":20,"y":140,"width":0,"height":0}}""");
        string text = await Text();
        Assert.Contains("<Entry Text=\"{Binding Number}\" AbsoluteLayout.LayoutBounds=\"20,80,160,44\"/>", text, StringComparison.Ordinal);
        Assert.Contains("<Label Text=\"{Binding Total}\" AbsoluteLayout.LayoutBounds=\"20,140,120,20\"/>", text, StringComparison.Ordinal);

        await designer.Request("undo", $$$"""{"documentId":{{{documentId}}}}""");
        Assert.DoesNotContain("{Binding Total}", await Text(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ResourcesAreListedCreatedInTheApplicationAndApplied()
    {
        // The document's own resources, then App.xaml's, with its file.
        await designer.Request("resource/create", $$$"""{"documentId":{{{documentId}}},"componentId":"e0","kind":"convert","propertyName":"WidthRequest","key":"PageWidth"}""");
        Assert.Contains("    <AbsoluteLayout.Resources>\n        <x:Double x:Key=\"PageWidth\">600</x:Double>\n    </AbsoluteLayout.Resources>", await Text(), StringComparison.Ordinal);
        Assert.Contains("WidthRequest=\"{DynamicResource PageWidth}\"", await Text(), StringComparison.Ordinal);
        JsonElement[] resources = [.. (await designer.Request("binding/resources", $$$"""{"documentId":{{{documentId}}},"componentId":"e3"}""")).GetProperty("resources").EnumerateArray()];
        string[] listed = [.. resources.Select(r => $"{r.GetProperty("key").GetString()}:{r.GetProperty("typeName").GetString()}:{(r.TryGetProperty("source", out JsonElement s) ? s.GetString() : string.Empty)}")];
        Assert.Equal("PageWidth:Double:", listed[0]);
        Assert.Contains("Accent:Color:App.xaml", listed);

        // A brush property lists the application's colour (MAUI converts it), and dropping it sets the background colour.
        JsonElement[] brushes = [.. (await designer.Request("binding/resources", $$$"""{"documentId":{{{documentId}}},"componentId":"e3","propertyName":"Background","includeSystem":true}""")).GetProperty("resources").EnumerateArray()];
        Assert.Contains(brushes, r => r.GetProperty("key").GetString() == "Accent");
        Assert.DoesNotContain(brushes, r => r.TryGetProperty("isSystem", out _));
        JsonElement applied = await designer.Request("resource/apply", $$$"""{"documentId":{{{documentId}}},"componentId":"e3","key":"Accent"}""");
        Assert.Equal("BackgroundColor", applied.GetProperty("propertyName").GetString());
        Assert.Contains("BackgroundColor=\"{StaticResource Accent}\"", await Text(), StringComparison.Ordinal);

        // Defined in App.xaml: the value goes there, the reference here.
        string app = Path.Combine(built.Folder, "App.xaml");
        string appBefore = await File.ReadAllTextAsync(app);
        try
        {
            JsonElement created = await designer.Request("resource/create", $$$"""{"documentId":{{{documentId}}},"componentId":"e0","kind":"convert","propertyName":"HeightRequest","key":"PageHeight","targetPath":{{{JsonSerializer.Serialize(app)}}}}""");
            Assert.Equal("PageHeight", created.GetProperty("key").GetString());
            Assert.Contains("HeightRequest=\"{StaticResource PageHeight}\"", await Text(), StringComparison.Ordinal);
            Assert.Contains("        <Color x:Key=\"Accent\">#FF2E8B57</Color>\n        <x:Double x:Key=\"PageHeight\">400</x:Double>\n    </Application.Resources>", (await File.ReadAllTextAsync(app)).ReplaceLineEndings("\n"), StringComparison.Ordinal);
        }
        finally
        {
            await File.WriteAllTextAsync(app, appBefore);
        }
    }

    [Fact]
    public async Task TemplatesAreRefusedWhereMauiHasNone()
    {
        InvalidOperationException refused = await Assert.ThrowsAsync<InvalidOperationException>(() => designer.Request("resource/create", $$$"""{"documentId":{{{documentId}}},"componentId":"e1","kind":"templateCopy"}"""));
        Assert.Equal("Entry has no ControlTemplate: MAUI draws it with its platform handler, not a template. Only templated views (ContentView, ContentPage, TemplatedView, RadioButton) take one.", Editing.Peer.MessageOf(refused));
    }
}
