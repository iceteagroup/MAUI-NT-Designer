// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Text.Json;

namespace MauiNT.Designer.Server.Tests.Editing;

/// <summary>
/// Phase 16f: completion in the split view's XAML pane (<c>xaml/complete</c>) on MAUI types. The text is sent as the
/// pane shows it with the caret at <c>|</c>. The surface host answers the type questions: a type's properties and
/// events, the attached properties of its parent's type and those every view takes (MAUI's semantic properties, MAUI
/// NT's <c>MgSemanticProperties</c> under the document's prefix), and a property's values.
/// </summary>
public sealed class CompletionTests : IAsyncLifetime
{
    private const string View = """
        <ContentView xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                     xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
                     xmlns:mg="clr-namespace:Microsoft.Maui.Platform.MauiGraphics;assembly=MauiNt.Drawn">
            <Grid RowDefinitions="*,*">
                <Button Text="OK"/>
                <AbsoluteLayout Grid.Row="1">
                    <Label Text="Hi"/>
                </AbsoluteLayout>
            </Grid>
        </ContentView>
        """;

    private readonly string folder = Directory.CreateTempSubdirectory("designer-completion-").FullName;
    private TestServer server = null!;
    private Peer designer = null!;
    private int documentId;

    public async Task InitializeAsync()
    {
        string view = Path.Combine(folder, "Completion.xaml");
        await File.WriteAllTextAsync(view, View.ReplaceLineEndings("\n"));
        server = await TestServer.StartAsync();
        designer = await Peer.ConnectAsync(server);
        documentId = (await designer.Request("document/open", $$$"""{"path":{{{JsonSerializer.Serialize(view)}}}}""")).GetProperty("documentId").GetInt32();
    }

    public async Task DisposeAsync()
    {
        designer.Dispose();
        await server.DisposeAsync();
        Directory.Delete(folder, recursive: true);
    }

    [Fact]
    public async Task InAStartTagTheTypesAttributesAndTheAttachedPropertiesItTakesAreOffered()
    {
        (Item[] items, int start, int length, string text) = await Complete(View.Replace("<Button Text", "<Button |Text", StringComparison.Ordinal));
        Assert.Equal((text.IndexOf("<Button ", StringComparison.Ordinal) + "<Button ".Length, 0), (start, length));

        // The parent is a Grid: its attached properties, and those every view takes (MAUI NT's under the mg prefix).
        string[] attached = [.. items.Where(i => i.Kind == "attachedProperty").Select(i => i.Label)];
        Assert.Contains("Grid.Row", attached);
        Assert.Contains("Grid.ColumnSpan", attached);
        Assert.Contains("SemanticProperties.Description", attached);
        Assert.Contains("ToolTipProperties.Text", attached);
        Assert.Contains("mg:MgSemanticProperties.TabIndex", attached);
        Assert.DoesNotContain(attached, a => a.StartsWith("AbsoluteLayout.", StringComparison.Ordinal));
        Assert.Equal(["x:Name"], items.Where(i => i.Kind == "directive").Select(i => i.Label));
        Item width = Assert.Single(items, i => i.Label == "WidthRequest");
        Assert.Equal(("property", "WidthRequest=\"\"", 14), (width.Kind, width.InsertText, width.CaretOffset));
        Assert.Contains(items, i => i.Label == "Clicked" && i.Kind == "event");
        // Attributes the tag has already are not offered again; read-only properties never are.
        Assert.DoesNotContain(items, i => i.Label == "Text");
        Assert.DoesNotContain(items, i => i.Label == "Width");

        // In an AbsoluteLayout: its own attached properties, not the Grid's.
        (items, _, _, _) = await Complete(View.Replace("<Label Text", "<Label |Text", StringComparison.Ordinal));
        attached = [.. items.Where(i => i.Kind == "attachedProperty").Select(i => i.Label)];
        Assert.Contains("AbsoluteLayout.LayoutBounds", attached);
        Assert.Contains("AbsoluteLayout.LayoutFlags", attached);
        Assert.DoesNotContain("Grid.Row", attached);
    }

    [Fact]
    public async Task InAValueTheStandardValuesAreOffered()
    {
        (Item[] items, int start, int length, string text) = await Complete(View.Replace("<Button Text=\"OK\"", "<Button HorizontalOptions=\"|\" Text=\"OK\"", StringComparison.Ordinal));
        Assert.Equal(["Start", "Center", "End", "Fill"], items.Select(i => i.Label)); // not the obsolete *AndExpand
        Assert.All(items, i => Assert.Equal("value", i.Kind));
        Assert.Equal((text.IndexOf("HorizontalOptions=\"", StringComparison.Ordinal) + "HorizontalOptions=\"".Length, 0), (start, length));

        (items, _, _, _) = await Complete(View.Replace("<Button Text=\"OK\"", "<Button IsEnabled=\"|\" Text=\"OK\"", StringComparison.Ordinal));
        Assert.Equal(["True", "False"], items.Select(i => i.Label));

        (items, _, _, _) = await Complete(View.Replace("<Button Text=\"OK\"", "<Button TextColor=\"Dark|\" Text=\"OK\"", StringComparison.Ordinal));
        Assert.Contains(items, i => i.Label == "DarkBlue");

        // An attached property's values come from its owner.
        (items, _, _, _) = await Complete(View.Replace("<Label Text", "<Label AbsoluteLayout.LayoutFlags=\"|\" Text", StringComparison.Ordinal));
        Assert.Contains(items, i => i.Label == "PositionProportional");
        (items, _, _, _) = await Complete(View.Replace("<Button Text=\"OK\"", "<Button mg:MgSemanticProperties.IsTabStop=\"|\" Text=\"OK\"", StringComparison.Ordinal));
        Assert.Equal(["True", "False"], items.Select(i => i.Label));

        // A property without standard values offers nothing.
        (items, _, _, _) = await Complete(View.Replace("<Button Text=\"OK\"", "<Button WidthRequest=\"|\" Text=\"OK\"", StringComparison.Ordinal));
        Assert.Empty(items);
    }

    [Fact]
    public async Task ADocumentOnMauisImplicitNamespacesCompletesWithTheImplicitPrefixes()
    {
        const string Implicit = """
            <Grid RowDefinitions="*,*">
                <Grid.Resources>
                    <Color x:Key="Accent">Red</Color>
                </Grid.Resources>
                <Button Text="OK"/>
            </Grid>
            """;
        (Item[] items, _, _, _) = await Complete(Implicit.Replace("<Button Text", "<Button |Text", StringComparison.Ordinal));
        Assert.Equal(["x:Name"], items.Where(i => i.Kind == "directive").Select(i => i.Label));
        Assert.Contains(items, i => i.Kind == "attachedProperty" && i.Label == "Grid.Row");

        // An attached property under the implicit maui prefix has its values; x: offers the language's extensions.
        (items, _, _, _) = await Complete(Implicit.Replace("<Button Text=\"OK\"", "<Button maui:AbsoluteLayout.LayoutFlags=\"|\" Text=\"OK\"", StringComparison.Ordinal));
        Assert.Contains(items, i => i.Label == "PositionProportional");
        (items, _, _, _) = await Complete(Implicit.Replace("<Button Text=\"OK\"", "<Button Text=\"{|\"", StringComparison.Ordinal));
        Assert.Contains(items, i => i.Label == "x:Static");

        // The resource panel writes MAUI's names under the implicit maui prefix where the default namespace is another.
        Assert.Equal("maui:", Server.Editing.ResourcePanel.WpfQualifier(Serialization.Xaml.XamlDocument.Parse("<Grid xmlns=\"clr-namespace:Other\"/>").Root));
        Assert.Equal(string.Empty, Server.Editing.ResourcePanel.WpfQualifier(Serialization.Xaml.XamlDocument.Parse(Implicit).Root));
    }

    private async Task<(Item[] Items, int Start, int Length, string Text)> Complete(string marked)
    {
        marked = marked.ReplaceLineEndings("\n");
        int offset = marked.IndexOf('|', StringComparison.Ordinal);
        string text = marked.Remove(offset, 1);
        JsonElement result = await designer.Request("xaml/complete", $$$"""{"documentId":{{{documentId}}},"offset":{{{offset}}},"text":{{{JsonSerializer.Serialize(text)}}}}""");
        Item[] items = [.. result.GetProperty("items").EnumerateArray().Select(i => new Item(
            i.GetProperty("kind").GetString()!,
            i.GetProperty("label").GetString()!,
            i.GetProperty("insertText").GetString()!,
            i.TryGetProperty("caretOffset", out JsonElement caret) ? caret.GetInt32() : null))];
        return (items, result.GetProperty("replaceStart").GetInt32(), result.GetProperty("replaceLength").GetInt32(), text);
    }

    private sealed record Item(string Kind, string Label, string InsertText, int? CaretOffset);
}
