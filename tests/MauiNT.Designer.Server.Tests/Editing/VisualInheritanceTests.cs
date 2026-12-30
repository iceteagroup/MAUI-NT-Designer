// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Text.Json;

namespace MauiNT.Designer.Server.Tests.Editing;

/// <summary>
/// Visual inheritance: a XAML file whose root is a class of the project with XAML of its own. The inherited elements are in
/// the outline, on the surface and in the property grid; an edit writes an element with the inherited one's name that
/// has only what was changed.
/// </summary>
public sealed class VisualInheritanceTests : IAsyncLifetime
{
    private const string BaseView = """
        <ContentView x:Class="CustomControls.BaseView"
            xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
            xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
            WidthRequest="300" HeightRequest="200">
            <AbsoluteLayout>
                <VerticalStackLayout x:Name="panel" x:FieldModifier="protected" AbsoluteLayout.LayoutBounds="10,10,120,150">
                    <Label x:Name="title" x:FieldModifier="protected" Text="Base" HeightRequest="16" />
                    <Button x:Name="ok" x:FieldModifier="protected" Text="OK" HeightRequest="24" MinimumHeightRequest="0" />
                </VerticalStackLayout>
                <Button x:Name="close" x:FieldModifier="protected" AbsoluteLayout.LayoutBounds="150,10,80,24" MinimumHeightRequest="0" Text="Close" />
                <Entry x:Name="secret" AbsoluteLayout.LayoutBounds="150,60,80,24" Text="hidden" />
            </AbsoluteLayout>
        </ContentView>
        """;

    private const string BaseCode = """
        namespace CustomControls;

        /// <summary>A view to derive from.</summary>
        public partial class BaseView : Microsoft.Maui.Controls.ContentView
        {
            /// <summary>Loads the XAML.</summary>
            public BaseView() => InitializeComponent();
        }
        """;

    private const string Derived = """
        <local:BaseView x:Class="CustomControls.DerivedView"
            xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
            xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
            xmlns:local="clr-namespace:CustomControls">
            <Button x:Name="close" Text="Cancel" />
        </local:BaseView>
        """;

    // The MAUI-NT package that the designer and the samples are built with may be older than visual inheritance.
    private static readonly bool Supported =
        File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "surface-host", "Microsoft.Maui.Controls.Xaml.dll")).AsSpan().IndexOf("VisualInheritance"u8) >= 0;

    private readonly string projectDir = TestProjects.Copy("CustomControls");
    private TestServer server = null!;
    private Peer designer = null!;
    private int documentId;

    public async Task InitializeAsync()
    {
        if (!Supported)
        {
            return;
        }

        await File.WriteAllTextAsync(Path.Combine(projectDir, "BaseView.xaml"), BaseView);
        await File.WriteAllTextAsync(Path.Combine(projectDir, "BaseView.xaml.cs"), BaseCode);
        string project = Path.Combine(projectDir, "CustomControls.csproj");
        await TestProjects.BuildAsync(project);

        // Written after the build, which would refuse the derived class without its code.
        string view = Path.Combine(projectDir, "DerivedView.xaml");
        await File.WriteAllTextAsync(view, Derived.ReplaceLineEndings("\n"));
        server = await TestServer.StartAsync(project);
        designer = await Peer.ConnectAsync(server);
        JsonElement opened = await designer.Request("document/open", $$$"""{"path":{{{JsonSerializer.Serialize(view)}}}}""");
        Assert.True(opened.GetProperty("diagnostics").GetArrayLength() == 0, opened.GetRawText());
        documentId = opened.GetProperty("documentId").GetInt32();
    }

    public async Task DisposeAsync()
    {
        designer?.Dispose();
        if (server is not null)
        {
            await server.DisposeAsync();
        }

        TestProjects.Delete(projectDir);
    }

    private async Task<JsonElement[]> Outline() =>
        [.. (await designer.Request("document/outline", $$$"""{"documentId":{{{documentId}}}}""")).GetProperty("nodes").EnumerateArray()];

    private async Task<JsonElement> Node(string name) => (await Outline()).Single(n => n.TryGetProperty("name", out JsonElement v) && v.GetString() == name);

    private async Task<string> Id(string name) => (await Node(name)).GetProperty("componentId").GetString()!;

    private async Task<string> Text() => (await designer.Request("document/text", $$$"""{"documentId":{{{documentId}}}}""")).GetProperty("text").GetString()!;

    private async Task<string> Content()
    {
        string text = await Text();
        int start = text.IndexOf('\n', text.IndexOf("clr-namespace", StringComparison.Ordinal)) + 1;
        return text[start..text.LastIndexOf('\n')].Replace("    ", string.Empty, StringComparison.Ordinal);
    }

    private async Task Set(string name, string property, string? value) =>
        await designer.Request("property/set", $$$"""{"documentId":{{{documentId}}},"componentIds":["{{{await Id(name)}}}"],"name":"{{{property}}}"{{{(value is null ? string.Empty : $",\"text\":\"{value}\"")}}}}""");

    private async Task Drag(string kind, string name, double dx, double dy, double dw = 0, double dh = 0)
    {
        JsonElement node = await Node(name);
        string id = node.GetProperty("componentId").GetString()!;
        JsonElement b = node.GetProperty("bounds");
        double At(string p) => b.GetProperty(p).GetDouble();
        string handle = kind == "resize" ? "\"handle\":\"bottomRight\"," : string.Empty;
        JsonElement package = await designer.Request("drag/begin", $$$"""{"documentId":{{{documentId}}},"kind":"{{{kind}}}",{{{handle}}}"componentIds":["{{{id}}}"],"pointer":{"x":0,"y":0}}""");
        await designer.Request("drag/commit", FormattableString.Invariant($"{{\"sessionId\":\"{package.GetProperty("sessionId").GetString()}\",\"bounds\":[{{\"componentId\":\"{id}\",\"bounds\":{{\"x\":{At("x") + dx},\"y\":{At("y") + dy},\"width\":{At("width") + dw},\"height\":{At("height") + dh}}}}}]}}"));
    }

    private async Task Refused(string message, string method, string parameters)
    {
        string before = await Text();
        InvalidOperationException e = await Assert.ThrowsAsync<InvalidOperationException>(() => designer.Request(method, parameters));
        Assert.Contains(message, Peer.MessageOf(e), StringComparison.Ordinal);
        Assert.Equal(before, await Text());
    }

    [SkippableFact]
    public async Task InheritedElementsAreListedSelectedAndEdited()
    {
        if (!Supported)
        {
            throw new SkipException("The MAUI-NT package is older than visual inheritance.");
        }

        // The outline has the inherited elements where the base class has them.
        JsonElement[] nodes = await Outline();
        string Describe(JsonElement n) => $"{n.GetProperty("componentId").GetString()} {(n.TryGetProperty("parentId", out JsonElement p) ? p.GetString() : "-")} {(n.TryGetProperty("name", out JsonElement v) ? v.GetString() : "root")} "
            + $"{(n.TryGetProperty("isInherited", out JsonElement i) && i.GetBoolean() ? "inherited" : string.Empty)}{(n.TryGetProperty("isReadOnly", out JsonElement r) && r.GetBoolean() ? " private" : string.Empty)}";
        Assert.Equal(["e0 - root ", "e2 e0 panel inherited", "e3 e2 title inherited", "e4 e2 ok inherited", "e1 e0 close inherited", "e5 e0 secret inherited private"], nodes.Select(Describe));
        Assert.Equal(Derived.ReplaceLineEndings("\n"), await Text());

        // A click hits the inherited element, in the panel drawn under it.
        JsonElement hit = await designer.Request("selection/hitTest", $$$"""{"documentId":{{{documentId}}},"position":{"x":60,"y":36}}""");
        Assert.Equal("e4", hit.GetProperty("componentId").GetString());
        await designer.Request("selection/set", $$$"""{"documentId":{{{documentId}}},"componentIds":["e4"],"primaryId":"e4"}""");
        JsonElement glyphs = await designer.WaitFor("glyphs/update", p => p.GetProperty("glyphs").EnumerateArray().Any(g => g.GetProperty("kind").GetString() == "grabHandle"));
        Assert.Contains(glyphs.GetProperty("glyphs").EnumerateArray(), g => g.GetProperty("kind").GetString() == "inherited" && g.GetProperty("componentId").GetString() == "e4");

        // The property grid shows the base class's values.
        JsonElement listed = await designer.Request("property/list", $$$"""{"documentId":{{{documentId}}},"componentIds":["e4"]}""");
        JsonElement Row(string name) => listed.GetProperty("properties").EnumerateArray().Single(p => p.GetProperty("name").GetString() == name);
        Assert.Equal(("OK", "inherited"), (Row("Text").GetProperty("displayValue").GetString(), Row("Text").GetProperty("valueSource").GetString()));

        // Only what is changed is written; without a change left, the element goes.
        await Set("ok", "Text", "Apply");
        Assert.Equal("<Button x:Name=\"close\" Text=\"Cancel\" />\n<Button x:Name=\"ok\" Text=\"Apply\" />", await Content());
        Assert.Equal("e2", await Id("ok"));
        await Set("ok", "Text", null);
        Assert.Equal(Derived.ReplaceLineEndings("\n"), await Text());
        listed = await designer.Request("property/list", $$$"""{"documentId":{{{documentId}}},"componentIds":["{{{await Id("ok")}}}"]}""");
        Assert.Equal("OK", Row("Text").GetProperty("displayValue").GetString());

        // Undo and redo.
        await designer.Request("undo", $$$"""{"documentId":{{{documentId}}}}""");
        Assert.EndsWith("<Button x:Name=\"ok\" Text=\"Apply\" />", await Content(), StringComparison.Ordinal);
        await designer.Request("undo", $$$"""{"documentId":{{{documentId}}}}""");
        Assert.Equal(Derived.ReplaceLineEndings("\n"), await Text());
    }

    [SkippableFact]
    public async Task InheritedElementsMoveAndResizeWhereTheBaseClassHasThem()
    {
        if (!Supported)
        {
            throw new SkipException("The MAUI-NT package is older than visual inheritance.");
        }

        await Drag("move", "close", 15, 5);
        Assert.Equal("<Button x:Name=\"close\" Text=\"Cancel\" AbsoluteLayout.LayoutBounds=\"165,15,80,24\" />", await Content());
        await Drag("resize", "close", 0, 0, 20, 6);
        Assert.Equal("<Button x:Name=\"close\" Text=\"Cancel\" AbsoluteLayout.LayoutBounds=\"165,15,100,30\" />", await Content());

        // In a flow panel a move changes the position among the children.
        await Drag("move", "ok", 0, -20);
        Assert.EndsWith("<Button x:Name=\"ok\" x:ChildIndex=\"0\" />", await Content(), StringComparison.Ordinal);
        JsonElement[] nodes = await Outline();
        Assert.True(Array.FindIndex(nodes, n => n.TryGetProperty("name", out JsonElement v) && v.GetString() == "ok") < Array.FindIndex(nodes, n => n.TryGetProperty("name", out JsonElement v) && v.GetString() == "title"));
    }

    [SkippableFact]
    public async Task NewElementsGoIntoAnInheritedPanel()
    {
        if (!Supported)
        {
            throw new SkipException("The MAUI-NT package is older than visual inheritance.");
        }

        await designer.Request("component/add", $$$"""{"documentId":{{{documentId}}},"toolboxItemId":"maui:CheckBox","parentId":"{{{await Id("panel")}}}","bounds":{"x":10,"y":60,"width":0,"height":0}}""");
        string content = await Content();
        Assert.Contains("<VerticalStackLayout x:Name=\"panel\">\n<CheckBox", content, StringComparison.Ordinal);
        JsonElement added = (await Outline()).Single(n => n.GetProperty("typeName").GetString() == "CheckBox");
        Assert.Equal(await Id("panel"), added.GetProperty("parentId").GetString());
        Assert.False(added.TryGetProperty("isInherited", out _));

        // It is an element of this document: it can be deleted, and the panel's element goes with it.
        await designer.Request("component/delete", $$$"""{"documentId":{{{documentId}}},"componentIds":["{{{added.GetProperty("componentId").GetString()}}}"]}""");
        Assert.DoesNotContain("CheckBox", await Text(), StringComparison.Ordinal);
    }

    [SkippableFact]
    public async Task WhatOnlyTheBaseClassCanChangeIsRefused()
    {
        if (!Supported)
        {
            throw new SkipException("The MAUI-NT package is older than visual inheritance.");
        }

        string ids(string id) => $$$"""{"documentId":{{{documentId}}},"componentIds":["{{{id}}}"]}""";
        string close = await Id("close"), secret = await Id("secret"), ok = await Id("ok");
        await Refused("'close' is inherited from BaseView and cannot be deleted", "component/delete", ids(close));
        await Refused("'ok' is inherited from BaseView and cannot be deleted", "component/delete", ids(ok));
        await Refused("cannot be copied", "clipboard/copy", ids(ok));
        await Refused("cannot be cut", "clipboard/cut", ids(ok));
        await Refused("its name cannot be changed", "property/set", $$$"""{"documentId":{{{documentId}}},"componentIds":["{{{ok}}}"],"name":"Name","text":"other"}""");
        await Refused("cannot be moved to another parent", "component/reparent", $$$"""{"documentId":{{{documentId}}},"componentIds":["{{{ok}}}"],"parentId":"e0","index":0}""");
        await Refused("'secret' is private in BaseView", "property/set", $$$"""{"documentId":{{{documentId}}},"componentIds":["{{{secret}}}"],"name":"Text","text":"x"}""");
        JsonElement listed = await designer.Request("property/list", ids(secret));
        Assert.All(listed.GetProperty("properties").EnumerateArray(), p => Assert.True(p.GetProperty("isReadOnly").GetBoolean()));
    }
}
