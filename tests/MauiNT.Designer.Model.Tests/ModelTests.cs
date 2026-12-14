// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using MauiNT.Designer.Extensibility;
using MauiNT.Designer.Extensibility.Model;
using MauiNT.Designer.Serialization.Xaml;

namespace MauiNT.Designer.Model.Tests;

/// <summary>The XAML-backed model: items, properties, content, scopes and identity across edits.</summary>
public sealed class ModelTests
{
    private const string Form = """
        <Grid xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
              xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
              WidthRequest="600" HeightRequest="400">
            <Button x:Name="ok" Grid.Row="2" Grid.Column="1" Text="OK"/>
            <VerticalStackLayout x:Name="stack">
                <Label Text="One"/>
                <Label Text="Two"/>
            </VerticalStackLayout>
            <Grid x:Name="grid">
                <Grid.RowDefinitions>
                    <RowDefinition/>
                </Grid.RowDefinitions>
            </Grid>
        </Grid>
        """;

    private static (XamlModelService Model, List<ModelCommit> Commits) Create(string text = Form, Action<ModelItem>? init = null)
    {
        var model = new XamlModelService(XamlDocument.Parse(text.ReplaceLineEndings("\n")), new EditingContext(), initializeDefaults: init);
        var commits = new List<ModelCommit>();
        model.Committed += commits.Add;
        return (model, commits);
    }

    [Fact]
    public void AControlOfAnotherNamespaceDeclaresItOnTheRoot()
    {
        (XamlModelService model, _) = Create();
        ModelItem stack = model.Root.Content.Single(i => i.Name == "stack");
        stack.Content.Add(ModelFactory.CreateItem(model.Context, typeof(TestBadge)));
        stack.Content.Add(ModelFactory.CreateItem(model.Context, typeof(TestBadge)));
        string text = model.Document.Text;
        string ns = $"xmlns:local=\"clr-namespace:{typeof(TestBadge).Namespace};assembly={typeof(TestBadge).Assembly.GetName().Name}\"";
        Assert.Equal(1, text.Split(ns).Length - 1);
        Assert.Equal(2, text.Split("<local:TestBadge/>").Length - 1);
        string expected = Form.ReplaceLineEndings("\n")
            .Replace("WidthRequest=\"600\" HeightRequest=\"400\">", "WidthRequest=\"600\" HeightRequest=\"400\" " + ns + ">", StringComparison.Ordinal)
            .Replace("<Label Text=\"Two\"/>\n", "<Label Text=\"Two\"/>\n        <local:TestBadge/>\n        <local:TestBadge/>\n", StringComparison.Ordinal);
        Assert.Equal(expected, text);
    }

    [Fact]
    public void ATypeOfTheMauiNamespaceUsesThePrefixTheDocumentDeclaresForIt()
    {
        (XamlModelService model, _) = Create("""
            <ContentView xmlns:maui="http://schemas.microsoft.com/dotnet/2021/maui"
                         xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
                         xmlns="clr-namespace:Elsewhere">
                <maui:VerticalStackLayout x:Name="stack"/>
            </ContentView>
            """);
        ModelItem stack = model.FromName("stack")!;
        Assert.Equal(typeof(VerticalStackLayout), stack.ItemType);
        stack.Content.Add(ModelFactory.CreateItem(model.Context, typeof(Button)));
        Assert.Contains("<maui:VerticalStackLayout x:Name=\"stack\">\n        <maui:Button/>\n    </maui:VerticalStackLayout>", model.Document.Text, StringComparison.Ordinal);
        Assert.Equal("maui:", model.MauiQualifier);
    }

    [Fact]
    public void ItemsExposeTypeNameParentAndContent()
    {
        var (model, _) = Create();
        ModelItem root = model.Root;
        Assert.Equal(typeof(Grid), root.ItemType);
        Assert.Null(root.Parent);
        Assert.Equal(["ok", "stack", "grid"], root.Content.Select(c => c.Name));
        ModelItem ok = model.FromName("ok")!;
        Assert.Equal(typeof(Button), ok.ItemType);
        Assert.Same(root, ok.Parent);
        Assert.Equal(2, model.FromName("stack")!.Content.Count);

        // Property elements are not content.
        Assert.Empty(model.FromName("grid")!.Content);
        Assert.Same(ok, model.FromName("ok"));
    }

    [Fact]
    public void PropertiesReadAndWriteAttributesIncludingAttachedOnes()
    {
        var (model, commits) = Create();
        ModelItem ok = model.FromName("ok")!;
        Assert.Equal("2", ok.Properties[typeof(Grid), "Row"].SourceText);
        Assert.True(ok.Properties["Text"].IsSet);
        Assert.False(ok.Properties["WidthRequest"].IsSet);
        Assert.Contains(ok.Properties, p => p.Identifier == PropertyIdentifier.Attached(typeof(Grid), "Column"));

        ok.Properties["WidthRequest"].SetValue(75.0);
        ok.Properties[typeof(Grid), "Row"].SetValue(3);
        ok.Properties["Text"].ClearValue();
        Assert.Contains("<Button x:Name=\"ok\" Grid.Row=\"3\" Grid.Column=\"1\" WidthRequest=\"75\"/>", model.Document.Text, StringComparison.Ordinal);

        // Outside a scope every change is its own undo step.
        Assert.Equal(3, commits.Count);

        // Values without a XAML spelling of their own are written the way MAUI's converters read them.
        ok.Properties["Margin"].SetValue(new Thickness(1, 2, 3.5, 4));
        Assert.Equal("1,2,3.5,4", ok.Properties["Margin"].SourceText);
        ok.Properties["HorizontalOptions"].SetValue(LayoutOptions.Start);
        Assert.Equal("Start", ok.Properties["HorizontalOptions"].SourceText);
        ok.Properties["TextColor"].SetValue(Colors.Red);
        Assert.Equal("#FFFF0000", ok.Properties["TextColor"].SourceText);
    }

    [Fact]
    public void ReadingAnAttachedPropertyDeclaresNothingAndFindsItUnderAnyPrefixInScope()
    {
        Type owner = typeof(Microsoft.Maui.Platform.MauiGraphics.MgSemanticProperties);
        string ns = $"clr-namespace:{owner.Namespace};assembly={owner.Assembly.GetName().Name}";
        var (model, commits) = Create($"""
            <VerticalStackLayout xmlns="http://schemas.microsoft.com/dotnet/2021/maui">
                <Label Text="A"/>
                <Grid xmlns:m="{ns}">
                    <Label m:MgSemanticProperties.TabIndex="1" Text="B"/>
                </Grid>
            </VerticalStackLayout>
            """);
        string before = model.Document.Text;
        ModelItem a = model.Root.Content[0];
        Assert.False(a.Properties[owner, "TabIndex"].IsSet);
        Assert.Null(a.Properties[owner, "TabIndex"].SourceText);
        a.Properties[owner, "TabIndex"].ClearValue();
        Assert.Equal(before, model.Document.Text);
        Assert.Empty(commits);

        // Declared on an element below the root: read, and written in place, under its own prefix.
        ModelItem b = model.Root.Content[1].Content[0];
        Assert.Equal("1", b.Properties[owner, "TabIndex"].SourceText);
        Assert.Contains(b.Properties, p => p.Identifier == PropertyIdentifier.Attached(owner, "TabIndex"));
        b.Properties[owner, "TabIndex"].SetValue(2);
        Assert.Equal(before.Replace("TabIndex=\"1\"", "TabIndex=\"2\"", StringComparison.Ordinal), model.Document.Text);
    }

    [Fact]
    public void PropertyElementsNamedAfterABaseTypeAreFoundNotDuplicated()
    {
        const string Local = "clr-namespace:MauiNT.Designer.Model.Tests;assembly=MauiNT.Designer.Model.Tests";
        var (model, _) = Create($"""
            <local:TestBadge xmlns="http://schemas.microsoft.com/dotnet/2021/maui" xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml" xmlns:local="{Local}">
                <ContentView.Resources>
                    <Color x:Key="accent">Red</Color>
                </ContentView.Resources>
                <local:TestGrid>
                    <Grid.RowDefinitions>
                        <RowDefinition Height="Auto"/>
                    </Grid.RowDefinitions>
                </local:TestGrid>
            </local:TestBadge>
            """);
        ModelItem grid = model.Root.Content[0];
        Assert.True(grid.Properties["RowDefinitions"].IsSet);
        Assert.Single(grid.Properties["RowDefinitions"].Collection);
        Assert.Single(model.Root.Properties["Resources"].Collection);

        using (ModelEditingScope scope = model.BeginEdit("Add"))
        {
            grid.Properties["RowDefinitions"].Collection.Insert(1, ModelFactory.CreateItem(model.Context, typeof(RowDefinition)));
            model.InsertResource("<Color x:Key=\"other\">Blue</Color>");
            scope.Complete();
        }

        string text = model.Document.Text;
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(text, "<ContentView.Resources>"));
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(text, "<Grid.RowDefinitions>"));
        Assert.Contains("<RowDefinition Height=\"Auto\"/>\n            <RowDefinition", text, StringComparison.Ordinal);
        Assert.Contains("<Color x:Key=\"accent\">Red</Color>\n        <Color x:Key=\"other\">Blue</Color>", text, StringComparison.Ordinal);
    }

    [Fact]
    public void AMovedElementKeepsTheItemsInsideIt()
    {
        var (model, _) = Create("""
            <VerticalStackLayout xmlns="http://schemas.microsoft.com/dotnet/2021/maui">
                <HorizontalStackLayout>
                    <Label Text="A"/>
                    <Label Text="B"/>
                </HorizontalStackLayout>
                <Grid/>
            </VerticalStackLayout>
            """);
        ModelItem row = model.Root.Content[0];
        ModelItem b = row.Content[1];
        ModelItem grid = model.Root.Content[1];
        grid.Content.Insert(0, row);

        Assert.True(((XamlModelItem)b).IsAttached);
        Assert.Same(row, grid.Content[0]);
        Assert.Same(b, grid.Content[0].Content[1]);
        b.Properties["Text"].SetValue("C");
        Assert.Contains("<Label Text=\"A\"/>\n            <Label Text=\"C\"/>", model.Document.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void ChangingTheTypeRenamesItsOwnTriggersTargetType()
    {
        var (model, _) = Create("""
            <ContentView xmlns="http://schemas.microsoft.com/dotnet/2021/maui">
                <VerticalStackLayout Spacing="4">
                    <VerticalStackLayout.Triggers>
                        <Trigger TargetType="VerticalStackLayout" Property="IsEnabled" Value="False">
                            <Setter Property="Opacity" Value="0.5"/>
                        </Trigger>
                        <Trigger TargetType="{x:Type VisualElement}" Property="IsFocused" Value="True"/>
                    </VerticalStackLayout.Triggers>
                    <VerticalStackLayout.Style>
                        <Style TargetType="VerticalStackLayout">
                            <Style.Triggers>
                                <Trigger TargetType="VerticalStackLayout" Property="IsVisible" Value="False"/>
                            </Style.Triggers>
                        </Style>
                    </VerticalStackLayout.Style>
                </VerticalStackLayout>
            </ContentView>
            """);
        model.Root.Content[0].ChangeType(typeof(HorizontalStackLayout));
        string text = model.Document.Text;
        Assert.Contains("<HorizontalStackLayout.Triggers>", text, StringComparison.Ordinal);
        Assert.Contains("<Trigger TargetType=\"HorizontalStackLayout\" Property=\"IsEnabled\"", text, StringComparison.Ordinal);
        Assert.Contains("TargetType=\"{x:Type VisualElement}\"", text, StringComparison.Ordinal);
        // Its style's own triggers too.
        Assert.Contains("<Style TargetType=\"HorizontalStackLayout\">", text, StringComparison.Ordinal);
        Assert.Contains("<Trigger TargetType=\"HorizontalStackLayout\" Property=\"IsVisible\"", text, StringComparison.Ordinal);
        Assert.DoesNotContain("\"VerticalStackLayout\"", text, StringComparison.Ordinal);
    }

    [Fact]
    public void TheContentPropertyWrittenAsTextIsSetAndReplacedNotDoubled()
    {
        var (model, _) = Create("""
            <VerticalStackLayout xmlns="http://schemas.microsoft.com/dotnet/2021/maui">
                <Label>Hello</Label>
                <Label>World</Label>
            </VerticalStackLayout>
            """);
        ModelItem first = model.Root.Content[0];
        Assert.True(first.Properties["Text"].IsSet);
        Assert.False(first.Properties["TextColor"].IsSet);
        first.Properties["Text"].SetValue("{Binding Greeting}");
        Assert.Contains("<Label Text=\"{Binding Greeting}\"></Label>", model.Document.Text, StringComparison.Ordinal);
        model.Root.Content[1].Properties["Text"].ClearValue();
        Assert.Contains("<Label></Label>", model.Document.Text, StringComparison.Ordinal);
        Assert.False(model.Root.Content[1].Properties["Text"].IsSet);
    }

    [Fact]
    public void InsertedMarkupIsMarkedAfterItsStartTagNotInsideAValue()
    {
        var (model, _) = Create();
        var stack = (XamlModelItem)model.FromName("stack")!;
        XamlModelItem grid = model.InsertMarkup(stack, 0, "<Grid AutomationId=\"a>b\"><Label Text='x/>y'/></Grid>");
        XamlModelItem label = model.InsertMarkup(stack, 0, "<Label Text='x/>y'/>");
        Assert.Equal(typeof(Grid), grid.ItemType);
        Assert.Equal(typeof(Label), label.ItemType);
        Assert.Contains("<Label Text='x/>y'/>\n        <Grid AutomationId=\"a>b\"><Label Text='x/>y'/></Grid>", model.Document.Text, StringComparison.Ordinal);

        // Not inside a comment before the element.
        XamlModelItem commented = model.InsertMarkup(stack, 0, "<!-- a <Note> --><Label Text=\"c\"/>");
        Assert.Equal(typeof(Label), commented.ItemType);
        Assert.Contains("<!-- a <Note> --><Label Text=\"c\"/>", model.Document.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void AnAddedAttributeTableKeepsItsMembersAttributes()
    {
        var first = new Extensibility.Metadata.AttributeTableBuilder();
        first.AddCustomAttributes(typeof(Button), new Extensibility.Metadata.PropertyValueEditorAttribute(typeof(string)));
        first.AddCustomAttributes(typeof(Button), "Text", new Extensibility.Metadata.PropertyValueEditorAttribute(typeof(int)));
        first.AddCustomAttributes(typeof(Button), "Grid.Row", new Extensibility.Metadata.PropertyValueEditorAttribute(typeof(long)));
        var builder = new Extensibility.Metadata.AttributeTableBuilder();
        builder.AddTable(first.CreateTable());
        Extensibility.Metadata.AttributeTable table = builder.CreateTable();
        Assert.Single(table.GetCustomAttributes(typeof(Button)));
        Assert.Equal(typeof(int), Assert.IsType<Extensibility.Metadata.PropertyValueEditorAttribute>(Assert.Single(table.GetCustomAttributes(typeof(Button), "Text"))).EditorType);
        Assert.Equal(typeof(long), Assert.IsType<Extensibility.Metadata.PropertyValueEditorAttribute>(Assert.Single(table.GetCustomAttributes(typeof(Button), "Grid.Row"))).EditorType);
    }

    [Fact]
    public void ValuesAreReadTypedAndObjectsAreWrittenAsPropertyElements()
    {
        var (model, _) = Create();
        ModelItem ok = model.FromName("ok")!;
        Assert.Equal(typeof(int), ok.Properties[typeof(Grid), "Row"].PropertyType);
        Assert.Equal(typeof(Thickness), ok.Properties["Margin"].PropertyType);
        Assert.Null(ok.Properties["NoSuchProperty"].PropertyType);
        Assert.Equal(2, ok.Properties[typeof(Grid), "Row"].Value);
        Assert.Equal("OK", ok.Properties["Text"].Value);
        ok.Properties["Margin"].SetValue("1,2");
        Assert.Equal(new Thickness(1, 2), ok.Properties["Margin"].Value);
        Assert.Null(ok.Properties["WidthRequest"].Value);

        // An object without a text form: a new item is written as a property element, a CLR object is refused (1.0
        // wrote its type name).
        Assert.Throws<ArgumentException>(() => ok.Properties["Shadow"].SetValue(new Shadow()));
        // Also when the converter refuses text (a Brush's).
        Assert.Throws<ArgumentException>(() => ok.Properties["Background"].SetValue(new SolidColorBrush(Colors.Red)));
        Assert.DoesNotContain("Microsoft.Maui.Controls.Shadow", model.Document.Text, StringComparison.Ordinal);
        ModelItem shadow = ModelFactory.CreateItem(model.Context, typeof(Shadow));
        shadow.Properties["Radius"].SetValue(4.0);
        ok.Properties["Shadow"].SetValue(shadow);
        Assert.Contains("<Button.Shadow>\n            <Shadow Radius=\"4\"/>\n        </Button.Shadow>", model.Document.Text, StringComparison.Ordinal);
        Assert.True(shadow.IsValid);
        Assert.Same(shadow, ok.Properties["Shadow"].Value);

        // A value in its place removes the property element again.
        ok.Properties["Shadow"].ClearValue();
        Assert.DoesNotContain("Button.Shadow", model.Document.Text, StringComparison.Ordinal);

        // A collection property's one item is not its value; the content property written as text is.
        ModelProperty rows = model.FromName("grid")!.Properties["RowDefinitions"];
        Assert.True(rows.IsSet);
        Assert.Null(rows.Value);
        var (text, _) = Create(Form.Replace("<Button x:Name=\"ok\" Grid.Row=\"2\" Grid.Column=\"1\" Text=\"OK\"/>", "<Label x:Name=\"hello\"> Hello &amp; welcome </Label>", StringComparison.Ordinal));
        Assert.Equal("Hello & welcome", text.FromName("hello")!.Properties["Text"].Value);
    }

    [Fact]
    public void AScopeIsOneCommitAndRevertRestoresTextAndItems()
    {
        var (model, commits) = Create();
        string original = model.Document.Text;
        ModelItem ok = model.FromName("ok")!;
        using (ModelEditingScope scope = ok.BeginEdit("Move"))
        {
            ok.Properties[typeof(Grid), "Row"].SetValue(4);
            ok.Properties[typeof(Grid), "Column"].SetValue(5);
            scope.Complete();
        }

        Assert.Single(commits);
        Assert.Equal("Move", commits[0].Description);
        Assert.Equal(original, commits[0].Before);

        string afterMove = model.Document.Text;
        using (ok.BeginEdit("Discarded"))
        {
            model.Root.Content.Remove(model.FromName("stack")!);
            ok.Properties["WidthRequest"].SetValue(10);
        }

        Assert.Equal(afterMove, model.Document.Text);
        Assert.Single(commits);
        Assert.True(ok.IsValid);
        Assert.Equal("4", ok.Properties[typeof(Grid), "Row"].SourceText);
        Assert.Equal(2, model.FromName("stack")!.Content.Count);
    }

    [Fact]
    public void ItemsKeepTheirIdentityAcrossEditsBeforeThem()
    {
        var (model, _) = Create();
        ModelItem stack = model.FromName("stack")!;
        ModelItem two = stack.Content[1];
        model.FromName("ok")!.Properties["AutomationId"].SetValue("A much longer attribute that shifts every later offset");
        Assert.True(two.IsValid);
        Assert.Equal("Two", two.Properties["Text"].SourceText);
        two.Properties["Text"].SetValue("2");
        Assert.Contains("<Label Text=\"2\"/>", model.Document.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void RemovedItemsBecomeInvalid()
    {
        var (model, _) = Create();
        ModelItem ok = model.FromName("ok")!;
        Assert.True(model.Root.Content.Remove(ok));
        Assert.False(ok.IsValid);
        Assert.DoesNotContain("x:Name=\"ok\"", model.Document.Text, StringComparison.Ordinal);
        Assert.Throws<InvalidOperationException>(() => ok.Properties["WidthRequest"].SetValue(1));
    }

    [Fact]
    public void MovingAnItemKeepsItsIdentityAndText()
    {
        var (model, _) = Create();
        ModelItem ok = model.FromName("ok")!;
        ModelItem stack = model.FromName("stack")!;
        stack.Content.Insert(1, ok);
        Assert.True(ok.IsValid);
        Assert.Same(stack, ok.Parent);
        Assert.Equal(["One", "OK", "Two"], stack.Content.Select(c => c.Properties["Text"].SourceText));
        Assert.Equal(1, stack.Content.IndexOf(ok));
        Assert.DoesNotContain("__designer_model", model.Document.Text, StringComparison.Ordinal);
        ok.Properties[typeof(Grid), "Row"].ClearValue();
        Assert.Contains("<Button x:Name=\"ok\" Grid.Column=\"1\" Text=\"OK\"/>", model.Document.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void NewItemsAreInsertedWithTheirPropertiesAndDefaults()
    {
        var (model, commits) = Create(init: item => item.Properties["Text"].SetValue("Button"));
        ModelItem button = ModelFactory.CreateItem(model.Context, typeof(Button), CreateOptions.InitializeDefaults);
        Assert.True(button.IsValid);
        Assert.Null(button.Parent);
        button.Properties["WidthRequest"].SetValue(75);
        ModelItem stack = model.FromName("stack")!;
        using (ModelEditingScope scope = stack.BeginEdit("Add Button"))
        {
            stack.Content.Add(button);
            scope.Complete();
        }

        Assert.Single(commits);
        Assert.Same(stack, button.Parent);
        Assert.Contains("<Label Text=\"Two\"/>\n        <Button WidthRequest=\"75\" Text=\"Button\"/>\n    </VerticalStackLayout>", model.Document.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("__designer_model", model.Document.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void PropertyElementCollectionsAreCreatedOnFirstInsert()
    {
        var (model, commits) = Create();
        ModelItem stack = model.FromName("stack")!;
        ModelItemCollection resources = stack.Properties["Resources"].Collection;
        Assert.Empty(resources);

        ModelItem grid = model.FromName("grid")!;
        ModelItemCollection rows = grid.Properties["RowDefinitions"].Collection;
        Assert.Single(rows);
        ModelItemCollection columns = grid.Properties["ColumnDefinitions"].Collection;
        Assert.Empty(columns);

        using (ModelEditingScope scope = grid.BeginEdit("Add columns"))
        {
            ModelItem first = ModelFactory.CreateItem(model.Context, typeof(ColumnDefinition));
            first.Properties["Width"].SetValue("100");
            columns.Add(first);
            columns.Add(ModelFactory.CreateItem(model.Context, typeof(ColumnDefinition)));
            rows.Add(ModelFactory.CreateItem(model.Context, typeof(RowDefinition)));
            scope.Complete();
        }

        Assert.Single(commits);
        Assert.Contains("""
                <Grid x:Name="grid">
                    <Grid.RowDefinitions>
                        <RowDefinition/>
                        <RowDefinition/>
                    </Grid.RowDefinitions>
                    <Grid.ColumnDefinitions>
                        <ColumnDefinition Width="100"/>
                        <ColumnDefinition/>
                    </Grid.ColumnDefinitions>
                </Grid>
            """.ReplaceLineEndings("\n"), model.Document.Text, StringComparison.Ordinal);
        Assert.Equal(2, columns.Count);
        Assert.Equal("100", columns[0].Properties["Width"].SourceText);
        Assert.Equal(typeof(ColumnDefinition), columns[1].ItemType);

        // Remove and move inside the collection.
        Assert.True(columns.Remove(columns[0]));
        Assert.Single(columns);
        rows.Insert(0, rows[1]);
        Assert.Equal(2, rows.Count);
        Assert.DoesNotContain("__designer_model", model.Document.Text, StringComparison.Ordinal);

        // Content is not affected; the property element goes with its last item.
        Assert.Empty(grid.Content);
        Assert.True(columns.Remove(columns[0]));
        Assert.DoesNotContain("Grid.ColumnDefinitions", model.Document.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void ContextPublishesTheModelServiceAndSelection()
    {
        var (model, _) = Create();
        Assert.Same(model, model.Context.Services.GetRequiredService<ModelService>());
        Selection changed = new();
        model.Context.Items.Subscribe<Selection>(s => changed = s);
        model.Context.Items.SetValue(new Selection([model.FromName("ok")!]));
        Assert.Equal("ok", changed.PrimarySelection!.Name);
        Assert.Equal("ok", model.Context.Items.GetValue<Selection>().PrimarySelection!.Name);
    }

    // The designer publishes the selection (selection/set) and the tool (toolbox picks) through these setters; the
    // surface host calls them with the server's state.
    [Fact]
    public void ASubscriberSeesTheSelectionFromSelectionSetAndAToolboxPickSetsTheTool()
    {
        var (model, _) = Create();
        int ok = ((XamlModelItem)model.FromName("ok")!).Element.Index;
        int stack = ((XamlModelItem)model.FromName("stack")!).Element.Index;
        var seen = new List<string>();
        model.Context.Items.Subscribe<Selection>(s => seen.Add("selection " + string.Join(",", s.SelectedObjects.Select(i => i.Name))));
        model.Context.Items.Subscribe<Tool>(t => seen.Add("tool " + (t.CreationToolboxItemId ?? "pointer")));

        Assert.True(model.SetSelection([stack, ok]));
        Assert.False(model.SetSelection([stack, ok])); // the same selection again: no call
        Assert.True(model.SetSelection([]));
        Assert.True(model.SetTool("maui:Button"));
        Assert.False(model.SetTool("maui:Button"));
        Assert.True(model.SetTool(null));

        Assert.Equal(["selection stack,ok", "selection ", "tool maui:Button", "tool pointer"], seen);
        Assert.Null(model.Context.Items.GetValue<Tool>().CreationToolboxItemId);
    }

    [Fact]
    public void AThrowingSubscriberIsReportedAndTheOthersStillGetTheChange()
    {
        var (model, _) = Create();
        var failures = new List<(Type, string)>();
        model.Context.Items.CallbackFailed = (type, e) =>
        {
            failures.Add((type, e.Message));
            return true;
        };
        string? tool = null;
        Action<Tool> failing = _ => throw new InvalidOperationException("broken subscriber");
        model.Context.Items.Subscribe(failing);
        model.Context.Items.Subscribe<Tool>(t => tool = t.CreationToolboxItemId);

        Assert.True(model.SetTool("maui:Border"));
        Assert.Equal("maui:Border", tool);
        (Type type, string message) = Assert.Single(failures);
        Assert.Equal(typeof(ModelTests), type);
        Assert.Equal("broken subscriber", message);

        // Unsubscribed, it is not called again.
        model.Context.Items.Unsubscribe(failing);
        model.SetTool(null);
        Assert.Single(failures);
    }
}

/// <summary>A control outside the MAUI namespace (a project control, as far as the model is concerned).</summary>
public sealed class TestBadge : ContentView
{
}

/// <summary>A grid subclass, whose definitions are written as Grid's property elements.</summary>
public sealed class TestGrid : Grid
{
}
