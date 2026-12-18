// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

namespace MauiNT.Designer.Model.Tests;

/// <summary>The property grid's rows: MAUI's properties, their categories, values and sources, and the parent's attached properties.</summary>
public sealed class PropertyGridTests
{
    private const string Form = """
        <Grid xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
              xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
              RowDefinitions="Auto,*" ColumnDefinitions="*,*" WidthRequest="400" HeightRequest="300">
            <Grid.Resources>
                <Style TargetType="Label"><Setter Property="FontSize" Value="18"/></Style>
            </Grid.Resources>
            <Button x:Name="ok" Text="OK" Grid.Row="1" HorizontalOptions="Center" TextColor="Red"/>
            <Label x:Name="title" Text="{Binding Title}" Grid.Column="1"/>
            <BoxView x:Name="box" Grid.Row="1" Grid.Column="1">
                <BoxView.Background>
                    <LinearGradientBrush><GradientStop Color="Red" Offset="0"/><GradientStop Color="Blue" Offset="1"/></LinearGradientBrush>
                </BoxView.Background>
            </BoxView>
        </Grid>
        """;

    private static PropertyRow Row(PropertyRow[] rows, string name) => Assert.Single(rows, r => r.Name == name);

    [Fact]
    public Task AButtonListsItsPropertiesInMauiCategories() => LiveDocument.RunAsync(Form, doc =>
    {
        (PropertyRow[] rows, EventRow[] events) = PropertyGrid.List([doc.Model.ItemAt(doc.IndexOf("ok"))], doc.Features, withEvents: true);

        PropertyRow text = Row(rows, "Text");
        Assert.Equal(("Common", "String", "OK", "local", true), (text.Category, text.Type, text.DisplayValue, text.ValueSource, text.IsSet));
        Assert.True(text.IsBindable);

        PropertyRow options = Row(rows, "HorizontalOptions");
        Assert.Equal(("Layout", "Center"), (options.Category, options.DisplayValue));
        Assert.Equal(["Start", "Center", "End", "Fill"], options.StandardValues!); // not the obsolete *AndExpand
        Assert.Equal("Fill", Row(rows, "VerticalOptions").DisplayValue);
        Assert.Equal("default", Row(rows, "VerticalOptions").ValueSource);

        Assert.Equal(("Brush", "Red"), (Row(rows, "TextColor").Category, Row(rows, "TextColor").DisplayValue));
        Assert.Equal("Text", Row(rows, "FontSize").Category);
        Assert.Equal(["True", "False"], Row(rows, "IsEnabled").StandardValues!);
        Assert.Equal("Transform", Row(rows, "Rotation").Category);
        Assert.Contains("Bold", Row(rows, "FontAttributes").StandardValues!);

        // The Grid's attached properties, and the ones every view has.
        Assert.Equal(("Layout", "1", "local"), (Row(rows, "Grid.Row").Category, Row(rows, "Grid.Row").DisplayValue, Row(rows, "Grid.Row").ValueSource));
        Assert.Equal("0", Row(rows, "Grid.Column").DisplayValue);
        Assert.Equal("Accessibility", Row(rows, "SemanticProperties.Description").Category);

        // No plumbing, sorted by category.
        Assert.DoesNotContain(rows, r => r.Name is "Handler" or "Parent" or "BindingContext" or "Window");
        Assert.Equal("Common", rows[0].Category);
        Assert.Contains(events, e => e.Name == "Clicked");
        return true;
    });

    // M2: a FlexLayout's children list its attached properties; M3: AbsoluteLayout.LayoutFlags is a [Flags] enumeration
    // whose values the grid can combine.
    [Fact]
    public Task FlexAndAbsoluteChildrenListTheirLayoutsAttachedProperties() => LiveDocument.RunAsync("""
        <VerticalStackLayout xmlns="http://schemas.microsoft.com/dotnet/2021/maui" xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml">
            <FlexLayout><Label x:Name="flexed" Text="A" FlexLayout.Grow="1"/></FlexLayout>
            <AbsoluteLayout><Label x:Name="placed" Text="B" AbsoluteLayout.LayoutBounds="0,0,1,40" AbsoluteLayout.LayoutFlags="XProportional,WidthProportional"/></AbsoluteLayout>
            <Label x:Name="stacked" Text="C"/>
        </VerticalStackLayout>
        """, doc =>
    {
        (PropertyRow[] flexed, _) = PropertyGrid.List([doc.Model.ItemAt(doc.IndexOf("flexed"))], doc.Features, withEvents: false);
        Assert.Equal(("Layout", "1", "local"), (Row(flexed, "FlexLayout.Grow").Category, Row(flexed, "FlexLayout.Grow").DisplayValue, Row(flexed, "FlexLayout.Grow").ValueSource));
        foreach (string name in new[] { "FlexLayout.Order", "FlexLayout.Shrink", "FlexLayout.AlignSelf", "FlexLayout.Basis" })
        {
            Assert.Equal("Layout", Row(flexed, name).Category);
        }

        Assert.Contains("Center", Row(flexed, "FlexLayout.AlignSelf").StandardValues!);
        (PropertyRow[] stacked, _) = PropertyGrid.List([doc.Model.ItemAt(doc.IndexOf("stacked"))], doc.Features, withEvents: false);
        Assert.DoesNotContain(stacked, r => r.Name.StartsWith("FlexLayout.", StringComparison.Ordinal));

        (PropertyRow[] placed, _) = PropertyGrid.List([doc.Model.ItemAt(doc.IndexOf("placed"))], doc.Features, withEvents: false);
        PropertyRow flags = Row(placed, "AbsoluteLayout.LayoutFlags");
        Assert.NotNull(flags.FlagValues);
        Assert.Equal(flags.StandardValues!.Length, flags.FlagValues!.Length);
        Assert.Equal(1L, flags.FlagValues[Array.IndexOf(flags.StandardValues, "XProportional")]);
        Assert.Null(Row(placed, "HorizontalOptions").FlagValues);
        return true;
    });

    [Fact]
    public Task AStyledLabelShowsTheStylesValueAndItsBinding() => LiveDocument.RunAsync(Form, doc =>
    {
        (PropertyRow[] rows, _) = PropertyGrid.List([doc.Model.ItemAt(doc.IndexOf("title"))], doc.Features, withEvents: false);
        Assert.Equal(("18", "style"), (Row(rows, "FontSize").DisplayValue, Row(rows, "FontSize").ValueSource));
        Assert.Equal(("{Binding Title}", "expression"), (Row(rows, "Text").DisplayValue, Row(rows, "Text").ValueSource));
        return true;
    });

    [Fact]
    public Task AGradientBackgroundIsAnObjectWithItsMarkup() => LiveDocument.RunAsync(Form, doc =>
    {
        (PropertyRow[] rows, _) = PropertyGrid.List([doc.Model.ItemAt(doc.IndexOf("box"))], doc.Features, withEvents: false);
        PropertyRow background = Row(rows, "Background");
        Assert.Equal(("Brush", "LinearGradientBrush", "LinearGradientBrush", true), (background.Category, background.DisplayValue, background.ObjectType, background.IsSet));
        Assert.StartsWith("<LinearGradientBrush>", background.Markup, StringComparison.Ordinal);
        Assert.True(background.ObjectIndex > 0);
        return true;
    });

    [Fact]
    public Task SeveralElementsShareTheirCommonRowsAndBlankDifferingValues() => LiveDocument.RunAsync(Form, doc =>
    {
        (PropertyRow[] rows, _) = PropertyGrid.List([doc.Model.ItemAt(doc.IndexOf("ok")), doc.Model.ItemAt(doc.IndexOf("title"))], doc.Features, withEvents: false);
        Assert.Null(Row(rows, "Text").DisplayValue);
        Assert.Equal("1", Row(rows, "Opacity").DisplayValue);
        Assert.DoesNotContain(rows, r => r.Name == "Command"); // a Label has none
        return true;
    });

    [Fact]
    public Task AGradientCanBeWrittenAsAPropertyElementAndRemoved() => LiveDocument.RunAsync(Form, doc =>
    {
        XamlModelItem ok = doc.Model.ItemAt(doc.IndexOf("ok"));
        PropertyWriter.SetMarkup([ok], doc.Features, "Background", "<SolidColorBrush Color=\"Green\"/>");
        Assert.Contains("<Button.Background>", doc.Text, StringComparison.Ordinal);
        Assert.Contains("<SolidColorBrush Color=\"Green\"", doc.Text, StringComparison.Ordinal);
        PropertyWriter.SetMarkup([doc.Model.ItemAt(doc.IndexOf("ok"))], doc.Features, "Background", null);
        Assert.DoesNotContain("<Button.Background>", doc.Text, StringComparison.Ordinal);
        return true;
    });

    [Fact]
    public Task ConvertToLocalWritesTheStylesValue() => LiveDocument.RunAsync(Form, doc =>
    {
        PropertyCommands.ConvertToLocal([doc.Model.ItemAt(doc.IndexOf("title"))], doc.Features, "FontSize");
        Assert.Contains("<Label x:Name=\"title\" Text=\"{Binding Title}\" Grid.Column=\"1\" FontSize=\"18\"/>", doc.Text, StringComparison.Ordinal);
        Assert.Contains("no text form", Assert.Throws<ArgumentException>(() =>
            PropertyCommands.ConvertToLocal([doc.Model.ItemAt(doc.IndexOf("box"))], doc.Features, "Background")).Message, StringComparison.Ordinal);
        return true;
    });

    [Fact]
    public Task NewOffersShadowAndWritesItAsAPropertyElement() => LiveDocument.RunAsync(Form, doc =>
    {
        XamlModelItem ok = doc.Model.ItemAt(doc.IndexOf("ok"));
        (PropertyRow[] rows, _) = PropertyGrid.List([ok], doc.Features, withEvents: false);
        Assert.True(Row(rows, "Shadow").CanCreate);
        Assert.False(Row(rows, "Background").CanCreate); // the brush picker
        Assert.False(Row(rows, "TextColor").CanCreate); // the color picker
        NewType[] types = PropertyCommands.NewTypes(ok, doc.Features, "Shadow", []);
        Assert.Equal("Shadow", types[0].Name);
        NewType[] brushes = PropertyCommands.NewTypes(ok, doc.Features, "Background", []);
        Assert.Contains(brushes, t => t.Name == "LinearGradientBrush");
        Assert.DoesNotContain(brushes, t => t.Name == "Brush");

        PropertyCommands.New([ok], doc.Features, "Shadow", PropertyCommands.ResolveTypeId(types[0].TypeId, [])!);
        Assert.Contains("<Button.Shadow>", doc.Text, StringComparison.Ordinal);
        Assert.Contains("<Shadow/>", doc.Text, StringComparison.Ordinal);
        return true;
    });
}
