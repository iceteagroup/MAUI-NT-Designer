// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using MauiNT.Designer.Design;
using MauiNT.Designer.Extensibility.PropertyEditing;
using Microsoft.Maui;
using Microsoft.Maui.Controls;

namespace MauiNT.Designer.Model.Tests;

/// <summary>The built-in collection and category editors: their rows in the grid, and their changes to the document.</summary>
public sealed class EditorTests
{
    private const string Form = """
        <ContentView xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                     xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
                     WidthRequest="400" HeightRequest="300">
            <VerticalStackLayout x:Name="stack">
                <Grid x:Name="grid" RowDefinitions="Auto,*" HeightRequest="80"/>
                <Label x:Name="title" Text="Title" FontAttributes="Italic"/>
                <BoxView x:Name="box" HeightRequest="20">
                    <BoxView.Background>
                        <LinearGradientBrush x:Name="brush"><GradientStop Color="Red" Offset="0"/></LinearGradientBrush>
                    </BoxView.Background>
                </BoxView>
            </VerticalStackLayout>
        </ContentView>
        """;

    private static IEnumerable<View> Descendants(Element root)
    {
        foreach (Element child in ((IElementController)root).LogicalChildren)
        {
            if (child is View view)
            {
                yield return view;
                foreach (View inner in Descendants(view))
                {
                    yield return inner;
                }
            }
        }
    }

    private static void Click(View editor, string text) =>
        ((IButtonController)Assert.Single(Descendants(editor).OfType<Button>(), b => b.Text == text || SemanticProperties.GetDescription(b) == text)).SendClicked();

    private static View Editor(LiveDocument doc, string name, string property)
    {
        View? editor = doc.Design.CreateEditor(doc.IndexOf(name), property, catalog: null, out Type? provider);
        Assert.NotNull(provider);
        return Assert.IsAssignableFrom<View>(editor);
    }

    [Fact]
    public Task CollectionsWithAnEditorListAsCollectionRows() => LiveDocument.RunAsync(Form, doc =>
    {
        PropertyRow[] stack = PropertyGrid.List([doc.Model.ItemAt(doc.IndexOf("stack"))], doc.Features, withEvents: false).Properties;
        PropertyRow children = Assert.Single(stack, r => r.Name == "Children");
        // Its number of items, not "(Collection)": a collection with items does not look empty.
        Assert.Equal(("(3 Items)", true), (children.DisplayValue, children.HasEditor));
        Assert.Contains(stack, r => r.Name == "GestureRecognizers" && r.HasEditor);

        PropertyRow[] grid = PropertyGrid.List([doc.Model.ItemAt(doc.IndexOf("grid"))], doc.Features, withEvents: false).Properties;
        Assert.True(Assert.Single(grid, r => r.Name == "RowDefinitions").HasEditor);
        Assert.Equal("(2 Items)", Assert.Single(grid, r => r.Name == "RowDefinitions").DisplayValue);
        Assert.Equal("(0 Items)", Assert.Single(grid, r => r.Name == "ColumnDefinitions").DisplayValue);
        Assert.True(Assert.Single(grid, r => r.Name == "ColumnDefinitions").HasEditor);
        return true;
    });

    [Fact]
    public Task ADialogEditorNamesItsDialogAndAnInlineOneLeavesItToTheProperty() => LiveDocument.RunAsync(Form, doc =>
    {
        // The dialog of a dialog editor (the Shell's routes, the collections) is titled by the editor itself (M7).
        Assert.NotNull(doc.Design.CreateEditor(doc.IndexOf("stack"), "Children", catalog: null, out _, out string? title));
        Assert.Equal("Children", title);
        Assert.Null(doc.Design.CreateEditor(doc.IndexOf("title"), "NoSuchProperty", catalog: null, out _, out string? none));
        Assert.Null(none);
        return true;
    });

    [Fact]
    public Task TheChildrenEditorAddsRemovesAndMovesItemsAsUndoSteps() => LiveDocument.RunAsync(Form, doc =>
    {
        View editor = Editor(doc, "stack", "Children");
        EditorListView list = Descendants(editor).OfType<EditorListView>().First();
        Assert.Equal(3, list.Items.Count);

        Click(editor, "Add");
        Assert.Contains("""<Label Text="Item 4"/>""", doc.Text, StringComparison.Ordinal);

        // Rebuilt after the reload as the host does it: the new item is last.
        editor = Editor(doc, "stack", "Children");
        list = Descendants(editor).OfType<EditorListView>().First();
        Assert.Equal(4, list.Items.Count);
        list.SelectedIndex = 3;
        Click(editor, "Move up");
        int added = doc.Text.IndexOf("Item 4", StringComparison.Ordinal);
        Assert.True(added < doc.Text.IndexOf("x:Name=\"box\"", StringComparison.Ordinal));

        editor = Editor(doc, "stack", "Children");
        list = Descendants(editor).OfType<EditorListView>().First();
        list.SelectedIndex = 2;
        Click(editor, "Remove");
        Assert.DoesNotContain("Item 4", doc.Text, StringComparison.Ordinal);
        return true;
    });

    [Fact]
    public Task TheRowsEditorWritesACompactFormAsElementsFirst() => LiveDocument.RunAsync(Form, doc =>
    {
        View editor = Editor(doc, "grid", "RowDefinitions");
        EditorListView list = Descendants(editor).OfType<EditorListView>().First();
        Assert.Equal(2, list.Items.Count);

        Click(editor, "Add");
        Assert.DoesNotContain("RowDefinitions=\"Auto,*\"", doc.Text, StringComparison.Ordinal);
        Assert.Contains("""<RowDefinition Height="Auto"/>""", doc.Text, StringComparison.Ordinal);
        Assert.Equal(3, System.Text.RegularExpressions.Regex.Count(doc.Text, "<RowDefinition"));
        return true;
    });

    [Fact]
    public Task ATriggerOfAProjectControlNamesItsTypeWithItsPrefix() => LiveDocument.RunAsync(
        """
        <ContentView xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                     xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
                     xmlns:local="clr-namespace:MauiNT.Designer.Model.Tests;assembly=MauiNT.Designer.Model.Tests">
            <VerticalStackLayout>
                <local:TestBadge x:Name="badge"/>
                <Label x:Name="label"/>
            </VerticalStackLayout>
        </ContentView>
        """,
        doc =>
        {
            Click(Editor(doc, "badge", "Triggers"), "Add");
            Assert.Contains("TargetType=\"local:TestBadge\"", doc.Text, StringComparison.Ordinal);
            Click(Editor(doc, "label", "Triggers"), "Add");
            Assert.Contains("TargetType=\"Label\"", doc.Text, StringComparison.Ordinal);
            return true;
        });

    [Fact]
    public Task TheGradientStopsEditorAddsAStopAtTheEnd() => LiveDocument.RunAsync(Form, doc =>
    {
        View editor = Editor(doc, "brush", "GradientStops");
        Click(editor, "Add");
        Assert.Contains("""<GradientStop Color="Black" Offset="1"/>""", doc.Text, StringComparison.Ordinal);
        return true;
    });

    [Fact]
    public Task TheTextCategoryEditorTakesOverTheFontRows() => LiveDocument.RunAsync(Form, doc =>
    {
        (PropertyRow[] rows, _) = PropertyGrid.List([doc.Model.ItemAt(doc.IndexOf("title"))], doc.Features, withEvents: false);
        CategoryEditorRow text = Assert.Single(
            PropertyGrid.CategoryEditors(doc.Model.ItemAt(doc.IndexOf("title")), doc.Features, rows.Select(r => (r.Name, r.Category))),
            e => e.Category == "Text");
        Assert.Equal(["FontAttributes", "FontFamily", "FontSize"], text.Properties.Order());

        View? editor = PropertyGrid.CreateCategoryEditor(doc.Model.ItemAt(doc.IndexOf("title")), doc.Features, text.Id, out Type? provider);
        Assert.Equal(typeof(TextCategoryEditor), provider);
        Click(Assert.IsAssignableFrom<View>(editor), "B");
        Assert.Contains("""FontAttributes="Bold,Italic"/>""", doc.Text, StringComparison.Ordinal);
        return true;
    });

    [Fact]
    public void TheListViewMovesItsSelectionWithTheKeys()
    {
        var list = new EditorListView();
        list.Add("a");
        list.Add("b");
        list.Add("c");
        int changes = 0;
        list.SelectionChanged += (_, _) => changes++;

        Assert.True(list.HandleKey("ArrowDown"));
        Assert.Equal(0, list.SelectedIndex);
        list.HandleKey("End");
        Assert.Equal(2, list.SelectedIndex);
        list.HandleKey("ArrowDown");
        Assert.Equal(2, list.SelectedIndex);
        list.HandleKey("Home");
        Assert.Equal(0, list.SelectedIndex);
        Assert.False(list.HandleKey("Enter"));
        Assert.Equal(3, changes);
    }
}
