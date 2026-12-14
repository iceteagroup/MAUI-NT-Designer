// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using MauiNT.Designer.Extensibility;
using MauiNT.Designer.Extensibility.Model;
using MauiNT.Designer.Serialization.Xaml;
using MauiNT.Designer.SurfaceHost;
using Microsoft.Maui.Controls;

namespace MauiNT.Designer.Model.Tests;

/// <summary>
/// Documents that rely on MAUI's implicit namespaces (.NET 10: no default xmlns, x/d/maui undeclared), and names: only
/// the x:Name directive (or a runtime name property) names an element.
/// </summary>
public sealed class ImplicitNamespaceTests
{
    private const string Implicit = """
        <Grid WidthRequest="600" HeightRequest="400">
            <Grid.Resources>
                <Color x:Key="Accent">Red</Color>
            </Grid.Resources>
            <Button x:Name="ok" Grid.Row="1" Text="OK"/>
            <Label Text="Hello"/>
        </Grid>
        """;

    private static XamlModelService Create(string text) =>
        new(XamlDocument.Parse(text.ReplaceLineEndings("\n")), new EditingContext(), localAssembly: typeof(ImplicitNamespaceTests).Assembly);

    [Fact]
    public void ElementsAndDirectivesResolveThroughTheImplicitNamespaces()
    {
        XamlModelService model = Create(Implicit);
        Assert.Equal(XamlNamespaces.MauiGlobal, model.Document.Root.NamespaceUri);
        Assert.Equal(typeof(Grid), model.Root.ItemType);
        ModelItem ok = Assert.IsType<ModelItem>(model.FromName("ok"), exactMatch: false);
        Assert.Equal(typeof(Button), ok.ItemType);
        Assert.Equal(["Accent"], model.Keys());
        Assert.Equal("x", model.XamlPrefix);
        Assert.Equal(string.Empty, model.MauiPrefix);
        Assert.Equal(typeof(Grid), ok.Properties.Single(p => p.Name == "Grid.Row").Identifier.DeclaringType);
    }

    [Fact]
    public void ANameIsWrittenWithTheImplicitXPrefixWithoutDeclaringIt()
    {
        XamlModelService model = Create(Implicit);
        XamlModelItem label = (XamlModelItem)model.Root.Content.Single(i => i.ItemType == typeof(Label));
        PropertyWriter.Set([label], HostDesign.BuiltInFeatures(), "x:Name", "hello");
        Assert.Contains("<Label x:Name=\"hello\" Text=\"Hello\"/>", model.Document.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("xmlns:x", model.Document.Text, StringComparison.Ordinal);
        Assert.Equal("hello", model.FromName("hello")?.Name);
    }

    [Fact]
    public void TheDesignNamespaceIsImplicitButStaysIgnorable()
    {
        XamlModelService model = Create(Implicit);
        string d = model.EnsureDesignNamespace();
        Assert.Equal("d", d);
        Assert.DoesNotContain("xmlns:d=", model.Document.Text, StringComparison.Ordinal);
        Assert.Contains("mc:Ignorable=\"d\"", model.Document.Text, StringComparison.Ordinal);
        Assert.Equal(320, Serialization.Xaml.DesignSize.Get(XamlDocument.Parse("<Grid d:DesignWidth=\"320\"/>")).Width);
    }

    [Fact]
    public void AProjectTypeMappedToTheGlobalNamespaceIsTheImplicitDefaults()
    {
        XamlModelService model = Create(Implicit);
        Assert.Equal("x:DataType=\"GlobalItem\"", model.DataTypeAttribute(typeof(Global.GlobalItem)));
        Assert.DoesNotContain("xmlns", model.Document.Text, StringComparison.Ordinal);

        // A type XAML cannot name turns compiled bindings off rather than leave an outer x:DataType in force.
        Assert.Equal("x:DataType=\"{x:Null}\"", model.DataTypeAttribute(typeof(List<Global.GlobalItem>)));
        Assert.Equal("x:DataType=\"{x:Null}\"", model.DataTypeAttribute(typeof(Nested)));
    }

    private sealed class Nested;

    [Fact]
    public void ADocumentWithAnotherDefaultNamespaceStillHasMauisImplicitPrefix()
    {
        XamlModelService model = Create("""<TestBadge xmlns="clr-namespace:MauiNT.Designer.Model.Tests;assembly=MauiNT.Designer.Model.Tests"/>""");
        Assert.Equal("maui", model.MauiPrefix);
    }

    [Fact]
    public void AControlsOwnNamePropertyIsNoName()
    {
        XamlModelService model = Create("""
            <Grid xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                  xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
                  xmlns:local="clr-namespace:MauiNT.Designer.Model.Tests;assembly=MauiNT.Designer.Model.Tests">
                <local:NamedBadge Name="Ada Lovelace"/>
                <VisualStateManager.VisualStateGroups>
                    <VisualStateGroupList>
                        <VisualStateGroup Name="CommonStates">
                            <VisualState Name="Normal"/>
                        </VisualStateGroup>
                    </VisualStateGroupList>
                </VisualStateManager.VisualStateGroups>
            </Grid>
            """);
        XamlModelItem badge = (XamlModelItem)model.Root.Content.Single();
        Assert.Null(badge.Name);
        Assert.Null(model.FromName("Ada Lovelace"));
        XamlModelItem state = model.Document.Elements.Where(e => e.LocalName == "VisualState").Select(model.ItemFor).Single();
        Assert.Equal("Normal", state.Name);

        // Its name (the header's Name box) rewrites the Name it names itself by, not a second x:Name.
        PropertyWriter.Set([state], HostDesign.BuiltInFeatures(), "x:Name", "Idle");
        Assert.Contains("<VisualState Name=\"Idle\"/>", model.Document.Text, StringComparison.Ordinal);
        Assert.Equal("Idle", state.Name);

        // Set through its name, Name is the control's property; x:Name is the name.
        PropertyWriter.Set([badge], HostDesign.BuiltInFeatures(), "Name", "Grace Hopper");
        Assert.Contains("<local:NamedBadge Name=\"Grace Hopper\"/>", model.Document.Text, StringComparison.Ordinal);
        PropertyWriter.Set([badge], HostDesign.BuiltInFeatures(), "x:Name", "badge");
        Assert.Contains("<local:NamedBadge x:Name=\"badge\" Name=\"Grace Hopper\"/>", model.Document.Text, StringComparison.Ordinal);
        Assert.Equal("badge", badge.Name);
    }

    [Fact]
    public void ANameMustBeFreeAndNoKeyword()
    {
        XamlModelService model = Create(Implicit);
        XamlModelItem label = (XamlModelItem)model.Root.Content.Single(i => i.ItemType == typeof(Label));
        Assert.Throws<ArgumentException>(() => PropertyWriter.Set([label], HostDesign.BuiltInFeatures(), "x:Name", "ok"));
        Assert.Throws<ArgumentException>(() => PropertyWriter.Set([label], HostDesign.BuiltInFeatures(), "x:Name", "class"));
        XamlModelItem ok = (XamlModelItem)model.FromName("ok")!;

        // An element keeps its own name.
        PropertyWriter.Set([ok], HostDesign.BuiltInFeatures(), "x:Name", "ok");
        Assert.Equal("ok", ok.Name);
    }

    [Fact]
    public void ANameIsUniqueInItsNameScope()
    {
        XamlModelService model = Create("""
            <VerticalStackLayout>
                <VerticalStackLayout.Resources>
                    <DataTemplate x:Key="one">
                        <Label x:Name="title"/>
                    </DataTemplate>
                    <DataTemplate x:Key="two">
                        <Grid>
                            <Label/>
                            <Label x:Name="subtitle"/>
                        </Grid>
                    </DataTemplate>
                    <ControlTemplate x:Key="three">
                        <Label/>
                    </ControlTemplate>
                </VerticalStackLayout.Resources>
                <Label/>
            </VerticalStackLayout>
            """);
        XamlModelItem[] labels = [.. model.Document.Elements.Where(e => e.LocalName == "Label").Select(model.ItemFor)];

        // Each template's content is a scope of its own, and the page's another: the same name in each is fine.
        PropertyWriter.Set([labels[1]], HostDesign.BuiltInFeatures(), "x:Name", "title");
        PropertyWriter.Set([labels[3]], HostDesign.BuiltInFeatures(), "x:Name", "title");
        PropertyWriter.Set([labels[4]], HostDesign.BuiltInFeatures(), "x:Name", "title");
        Assert.Equal(4, model.Document.Elements.Count(e => XamlNamespaces.Directive(e, "Name") == "title"));

        // Within one scope it is not.
        ArgumentException e = Assert.Throws<ArgumentException>(() => PropertyWriter.Set([labels[2]], HostDesign.BuiltInFeatures(), "x:Name", "title"));
        Assert.StartsWith("The name 'title' is already used in this template.", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ADesignTimeAttachedPropertyIsNotTheProperty()
    {
        XamlModelService model = Create("""
            <Grid RowDefinitions="*,*,*">
                <Label d:Grid.Row="1"/>
            </Grid>
            """);
        XamlModelItem label = (XamlModelItem)model.Root.Content.Single();
        ModelProperty row = label.Properties[typeof(Grid), "Row"];
        Assert.False(row.IsSet);
        Assert.Null(row.SourceText);
        row.SetValue("2");
        Assert.Contains("<Label d:Grid.Row=\"1\" Grid.Row=\"2\"/>", model.Document.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void AStyleOfAnImplicitAppFileIsFoundAndCopied()
    {
        XamlDocument app = XamlDocument.Parse("""
            <Application>
                <Application.Resources>
                    <Style x:Key="big" TargetType="Button">
                        <Setter Property="FontSize" Value="20"/>
                    </Style>
                </Application.Resources>
            </Application>
            """.ReplaceLineEndings("\n"));
        (string? markup, string? problem) = MarkupText.ExternalTemplateMarkup(app, "big", XamlDocument.Parse(Implicit.ReplaceLineEndings("\n")));
        Assert.Null(problem);
        Assert.StartsWith("<Style TargetType=\"Button\">", markup, StringComparison.Ordinal);

        // The global namespace holds more than MAUI's own: its unprefixed names may not read the same there.
        XamlDocument own = XamlDocument.Parse("<Grid xmlns=\"http://schemas.microsoft.com/dotnet/2021/maui\"/>");
        Assert.NotNull(MarkupText.ExternalTemplateMarkup(app, "big", own).Problem);
    }
}

/// <summary>A control with a Name property of its own (as MAUI NT's Avatar has).</summary>
public sealed class NamedBadge : ContentView
{
    /// <summary>Gets or sets the person's name.</summary>
    public string? Name { get; set; }
}
