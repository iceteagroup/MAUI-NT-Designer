// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using MauiNT.Designer.Core.Hosting;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;

namespace MauiNT.Designer.Model.Tests;

/// <summary>
/// Resources as MAUI has them: Convert to New Resource (XAML's language primitives, colours, MAUI's value types, objects),
/// Edit Style and Edit Template (copies of what is written in XAML, empty ones; refused where MAUI has no template), a
/// resource dropped on an element, and resources for another file.
/// </summary>
public sealed class ResourceTests
{
    private const string Form = """
        <ContentPage xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                     xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
                     BackgroundColor="Ivory">
            <VerticalStackLayout x:Name="stack" Padding="10,5" Spacing="6">
                <Label x:Name="title" Text="Orders" TextColor="Crimson" FontSize="24" FontAttributes="Bold"/>
                <Button x:Name="ok" Text="OK">
                    <Button.Background>
                        <LinearGradientBrush>
                            <GradientStop Color="Red" Offset="0"/>
                        </LinearGradientBrush>
                    </Button.Background>
                </Button>
                <BoxView x:Name="box" Color="Navy" HorizontalOptions="Center"/>
                <ContentView x:Name="card"/>
            </VerticalStackLayout>
        </ContentPage>
        """;

    private static HostEdit Convert(int target, string property, string? key = null, string[]? externalKeys = null) => new()
    {
        Kind = HostEditKind.Resource,
        Target = target,
        Resource = new HostResourceEdit("convert", key, property, ExternalKeys: externalKeys),
    };

    private static HostEdit Create(int target, string kind, string? key = null, bool applyToAll = false, string? property = null) => new()
    {
        Kind = HostEditKind.Resource,
        Target = target,
        Resource = new HostResourceEdit(kind, key, property, applyToAll),
    };

    [Fact]
    public Task ABrushWrittenAsAColourBecomesASolidBrushAndAGradientTextIsRefused() => LiveDocument.RunAsync(
        """
        <VerticalStackLayout xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                             xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml">
            <BoxView x:Name="solid" Background="Navy"/>
            <BoxView x:Name="gradient" Background="linear-gradient(90deg, red, blue)"/>
        </VerticalStackLayout>
        """,
        doc =>
        {
            Assert.Null(doc.Design.Run(1, Convert(doc.IndexOf("solid"), "Background")).Error);
            Assert.Matches("<SolidColorBrush [^>]*Color=\"Navy\"", doc.Text);
            string before = doc.Text;
            Assert.StartsWith("Only a brush written as a colour", doc.Design.Run(2, Convert(doc.IndexOf("gradient"), "Background")).Error, StringComparison.Ordinal);
            Assert.Equal(before, doc.Text);
            return true;
        });

    [Fact]
    public async Task ValuesBecomeResourcesOfTheirMauiType()
    {
        string text = await LiveDocument.RunAsync(Form, doc =>
        {
            // (Indexes move as the resources go in: each edit names the element afresh.)
            foreach ((string property, string key) in new[] { ("Text", "String1"), ("TextColor", "Color1"), ("FontSize", "Double1"), ("FontAttributes", "FontAttributes1") })
            {
                HostResponse r = doc.Design.Run(1, Convert(doc.IndexOf("title"), property));
                Assert.Null(r.Error);
                Assert.Equal(key, r.ResourceKey);
                Assert.Null(r.ResourceMarkup);
                Assert.Equal($"Convert {property} to a resource", r.Description);
            }

            Assert.Equal("Thickness1", doc.Design.Run(2, Convert(doc.IndexOf("stack"), "Padding")).ResourceKey);
            Assert.Equal("LayoutOptions1", doc.Design.Run(3, Convert(doc.IndexOf("box"), "HorizontalOptions")).ResourceKey);
            Assert.Equal("accent", doc.Design.Run(4, Convert(doc.IndexOf("box"), "Color", key: "accent")).ResourceKey);

            // The root's own attribute refers to its resources dynamically: MAUI reads it before they exist.
            Assert.Equal("Color2", doc.Design.Run(5, Convert(0, "BackgroundColor")).ResourceKey);
            return doc.Text;
        });

        Assert.Equal(
            """
            <ContentPage xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                         xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
                         BackgroundColor="{DynamicResource Color2}">
                <ContentPage.Resources>
                    <x:String x:Key="String1">Orders</x:String>
                    <Color x:Key="Color1">Crimson</Color>
                    <x:Double x:Key="Double1">24</x:Double>
                    <FontAttributes x:Key="FontAttributes1">Bold</FontAttributes>
                    <Thickness x:Key="Thickness1">10,5</Thickness>
                    <LayoutOptions x:Key="LayoutOptions1">Center</LayoutOptions>
                    <Color x:Key="accent">Navy</Color>
                    <Color x:Key="Color2">Ivory</Color>
                </ContentPage.Resources>
                <VerticalStackLayout x:Name="stack" Padding="{StaticResource Thickness1}" Spacing="6">
                    <Label x:Name="title" Text="{StaticResource String1}" TextColor="{StaticResource Color1}" FontSize="{StaticResource Double1}" FontAttributes="{StaticResource FontAttributes1}"/>
                    <Button x:Name="ok" Text="OK">
                        <Button.Background>
                            <LinearGradientBrush>
                                <GradientStop Color="Red" Offset="0"/>
                            </LinearGradientBrush>
                        </Button.Background>
                    </Button>
                    <BoxView x:Name="box" Color="{StaticResource accent}" HorizontalOptions="{StaticResource LayoutOptions1}"/>
                    <ContentView x:Name="card"/>
                </VerticalStackLayout>
            </ContentPage>
            """,
            text);

        // MAUI loads every one of them and the elements show the same values.
        (string Text, Color TextColor, double FontSize, FontAttributes Attributes, Thickness Padding, LayoutAlignment Options, Color Page) live = await LiveDocument.RunAsync(text, doc =>
        {
            var label = (Label)PropertyGrid.LiveObject(doc.Model.ItemAt(doc.IndexOf("title")))!;
            var stack = (VerticalStackLayout)PropertyGrid.LiveObject(doc.Model.ItemAt(doc.IndexOf("stack")))!;
            var box = (BoxView)PropertyGrid.LiveObject(doc.Model.ItemAt(doc.IndexOf("box")))!;
            var page = (ContentPage)PropertyGrid.LiveObject(doc.Model.ItemAt(0))!;
            return (label.Text, label.TextColor, label.FontSize, label.FontAttributes, stack.Padding, box.HorizontalOptions.Alignment, page.BackgroundColor);
        });
        Assert.Equal(("Orders", Colors.Crimson, 24d, FontAttributes.Bold, new Thickness(10, 5), LayoutAlignment.Center, Colors.Ivory), live);
    }

    [Fact]
    public Task AnObjectMovesAsItIsAndKeysStayUnique() => LiveDocument.RunAsync(Form, doc =>
    {
        HostResponse r = doc.Design.Run(1, Convert(doc.IndexOf("ok"), "Background", key: "LinearGradientBrush1"));
        Assert.Equal("LinearGradientBrush1", r.ResourceKey);
        Assert.Contains(
            """
                <ContentPage.Resources>
                    <LinearGradientBrush x:Key="LinearGradientBrush1">
                        <GradientStop Color="Red" Offset="0"/>
                    </LinearGradientBrush>
                </ContentPage.Resources>
            """,
            doc.Text,
            StringComparison.Ordinal);
        Assert.Contains("<Button x:Name=\"ok\" Text=\"OK\" Background=\"{StaticResource LinearGradientBrush1}\"/>", doc.Text, StringComparison.Ordinal);

        // The same key again is numbered on.
        Assert.Equal("LinearGradientBrush2", doc.Design.Run(2, Convert(doc.IndexOf("box"), "HorizontalOptions", key: "LinearGradientBrush1")).ResourceKey);
        return true;
    });

    [Fact]
    public Task WhatCannotBeConvertedIsRefused() => LiveDocument.RunAsync("""
        <VerticalStackLayout xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                             xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml">
            <Label x:Name="title" Text="{Binding Title}"/>
        </VerticalStackLayout>
        """, doc =>
    {
        int title = doc.IndexOf("title");
        Assert.Equal("Text is set by a markup extension ({Binding Title}); only a value can become a resource.", doc.Design.Run(1, Convert(title, "Text")).Error);
        Assert.Equal("TextColor has no local value to convert.", doc.Design.Run(2, Convert(title, "TextColor")).Error);
        Assert.Equal("Label has no property 'Nope'.", doc.Design.Run(3, Convert(title, "Nope")).Error);
        return true;
    });

    [Fact]
    public Task ForAnotherFileOnlyTheReferenceIsWrittenAndTheMarkupReturned() => LiveDocument.RunAsync(Form, doc =>
    {
        string before = doc.Text;
        HostResponse r = doc.Design.Run(1, Convert(doc.IndexOf("title"), "FontSize", externalKeys: ["Double1"]));
        Assert.Equal(("Double2", "<x:Double x:Key=\"Double2\">24</x:Double>"), (r.ResourceKey, r.ResourceMarkup));
        Assert.Equal(before.Replace("FontSize=\"24\"", "FontSize=\"{StaticResource Double2}\"", StringComparison.Ordinal), doc.Text);

        // The root's reference to the application's resource is static: it exists before the page loads.
        Assert.Equal("{StaticResource Color1}", doc.Design.Run(2, Convert(0, "BackgroundColor", externalKeys: [])) is { ResourceMarkup: "<Color x:Key=\"Color1\">Ivory</Color>" } ? doc.Model.Document.Root.Attribute("BackgroundColor")!.Value : null);
        return true;
    });

    [Fact]
    public async Task AnEmptyStyleAndAnImplicitOne()
    {
        string text = await LiveDocument.RunAsync(Form, doc =>
        {
            HostResponse keyed = doc.Design.Run(1, Create(doc.IndexOf("title"), "styleEmpty"));
            Assert.Equal(("LabelStyle1", "Edit style of Label"), (keyed.ResourceKey, keyed.Description));
            HostResponse all = doc.Design.Run(2, Create(doc.IndexOf("ok"), "styleEmpty", applyToAll: true));
            Assert.Null(all.Error);
            Assert.Null(all.ResourceKey);
            return doc.Text;
        });

        Assert.Contains("    <ContentPage.Resources>\n        <Style x:Key=\"LabelStyle1\" TargetType=\"Label\"/>\n        <Style TargetType=\"Button\"/>\n    </ContentPage.Resources>", text, StringComparison.Ordinal);
        Assert.Contains("<Label x:Name=\"title\" Text=\"Orders\" TextColor=\"Crimson\" FontSize=\"24\" FontAttributes=\"Bold\" Style=\"{StaticResource LabelStyle1}\"/>", text, StringComparison.Ordinal);
        Assert.Contains("<Button x:Name=\"ok\" Text=\"OK\">", text, StringComparison.Ordinal);
        await LiveDocument.RunAsync(text, doc => true);
    }

    private const string Styled = """
        <ContentPage xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                     xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml">
            <ContentPage.Resources>
                <Style x:Key="Heading" TargetType="Label">
                    <Setter Property="FontSize" Value="24"/>
                </Style>
                <Style TargetType="Button">
                    <Setter Property="TextColor" Value="White"/>
                </Style>
                <ControlTemplate x:Key="CardTemplate">
                    <Border Padding="8">
                        <ContentPresenter/>
                    </Border>
                </ControlTemplate>
            </ContentPage.Resources>
            <VerticalStackLayout>
                <Label x:Name="title" Text="Orders" Style="{StaticResource Heading}"/>
                <Button x:Name="ok" Text="OK"/>
                <ContentView x:Name="card" ControlTemplate="{StaticResource CardTemplate}"/>
                <ContentView x:Name="plain"/>
                <Entry x:Name="field"/>
            </VerticalStackLayout>
        </ContentPage>
        """;

    [Fact]
    public async Task ACopyOfAStyleOrTemplateIsOfItsXaml()
    {
        string text = await LiveDocument.RunAsync(Styled, doc =>
        {
            Assert.Equal("LabelStyle1", doc.Design.Run(1, Create(doc.IndexOf("title"), "styleCopy")).ResourceKey);
            Assert.Equal("Primary", doc.Design.Run(2, Create(doc.IndexOf("ok"), "styleCopy", key: "Primary")).ResourceKey);
            Assert.Equal("ContentViewTemplate1", doc.Design.Run(3, Create(doc.IndexOf("card"), "templateCopy")).ResourceKey);
            return doc.Text;
        });

        Assert.Contains(
            """
                    <Style x:Key="LabelStyle1" TargetType="Label">
                        <Setter Property="FontSize" Value="24"/>
                    </Style>
                    <Style x:Key="Primary" TargetType="Button">
                        <Setter Property="TextColor" Value="White"/>
                    </Style>
                    <ControlTemplate x:Key="ContentViewTemplate1">
                        <Border Padding="8">
                            <ContentPresenter/>
                        </Border>
                    </ControlTemplate>
                </ContentPage.Resources>
            """,
            text,
            StringComparison.Ordinal);
        Assert.Contains("<Label x:Name=\"title\" Text=\"Orders\" Style=\"{StaticResource LabelStyle1}\"/>", text, StringComparison.Ordinal);
        Assert.Contains("<Button x:Name=\"ok\" Text=\"OK\" Style=\"{StaticResource Primary}\"/>", text, StringComparison.Ordinal);
        Assert.Contains("<ContentView x:Name=\"card\" ControlTemplate=\"{StaticResource ContentViewTemplate1}\"/>", text, StringComparison.Ordinal);
        await LiveDocument.RunAsync(text, doc => true);
    }

    [Fact]
    public Task WhereMauiHasNoTemplateOrStyleToCopyItSaysSo() => LiveDocument.RunAsync(Styled, doc =>
    {
        int field = doc.IndexOf("field");
        Assert.Equal("Entry has no ControlTemplate: MAUI draws it with its platform handler, not a template. Only templated views (ContentView, ContentPage, TemplatedView, RadioButton) take one.", doc.Design.Run(1, Create(field, "templateCopy")).Error);
        Assert.Equal("Entry has no ControlTemplate: MAUI draws it with its platform handler, not a template. Only templated views (ContentView, ContentPage, TemplatedView, RadioButton) take one.", doc.Design.Run(2, Create(field, "templateEmpty")).Error);
        Assert.Equal("ContentView has no ControlTemplate to copy: MAUI controls have no default template written in XAML. Use Create Empty.", doc.Design.Run(3, Create(doc.IndexOf("plain"), "templateCopy")).Error);
        Assert.Equal("Entry has no style to copy: MAUI controls have no theme style unless the application's resources define one. Use Create Empty.", doc.Design.Run(4, Create(field, "styleCopy")).Error);
        Assert.Equal("'bogus' is not a style or template resource.", doc.Design.Run(5, Create(field, "bogus")).Error);

        // Create Empty makes a template that shows the content.
        HostResponse empty = doc.Design.Run(6, Create(doc.IndexOf("plain"), "templateEmpty"));
        Assert.Equal("ContentViewTemplate1", empty.ResourceKey);
        Assert.Contains("        <ControlTemplate x:Key=\"ContentViewTemplate1\">\n            <ContentPresenter/>\n        </ControlTemplate>\n    </ContentPage.Resources>", doc.Text, StringComparison.Ordinal);
        Assert.Contains("<ContentView x:Name=\"plain\" ControlTemplate=\"{StaticResource ContentViewTemplate1}\"/>", doc.Text, StringComparison.Ordinal);
        return true;
    });

    [Fact]
    public Task AnItemTemplateWrittenInPlaceBecomesAResource() => LiveDocument.RunAsync("""
        <VerticalStackLayout xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                             xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml">
            <CollectionView x:Name="list">
                <CollectionView.ItemTemplate>
                    <DataTemplate>
                        <Label Text="{Binding .}"/>
                    </DataTemplate>
                </CollectionView.ItemTemplate>
            </CollectionView>
        </VerticalStackLayout>
        """, doc =>
    {
        HostResponse r = doc.Design.Run(1, Create(doc.IndexOf("list"), "templateCopy", property: "ItemTemplate"));
        Assert.Equal("CollectionViewItemTemplate1", r.ResourceKey);
        Assert.Equal(
            """
            <VerticalStackLayout xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                                 xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml">
                <VerticalStackLayout.Resources>
                    <DataTemplate x:Key="CollectionViewItemTemplate1">
                        <Label Text="{Binding .}"/>
                    </DataTemplate>
                </VerticalStackLayout.Resources>
                <CollectionView x:Name="list" ItemTemplate="{StaticResource CollectionViewItemTemplate1}"/>
            </VerticalStackLayout>
            """,
            doc.Text);
        return true;
    });

    [Fact]
    public Task AnEmptyListViewItemTemplateIsAViewCell() => LiveDocument.RunAsync("""
        <VerticalStackLayout xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                             xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml">
            <ListView x:Name="list"/>
        </VerticalStackLayout>
        """, doc =>
    {
        HostResponse r = doc.Design.Run(1, Create(doc.IndexOf("list"), "templateEmpty", property: "ItemTemplate"));
        Assert.Null(r.Error);
        Assert.Equal("ListViewItemTemplate1", r.ResourceKey);
        Assert.Equal(
            """
            <VerticalStackLayout xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                                 xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml">
                <VerticalStackLayout.Resources>
                    <DataTemplate x:Key="ListViewItemTemplate1">
                        <ViewCell>
                            <Grid/>
                        </ViewCell>
                    </DataTemplate>
                </VerticalStackLayout.Resources>
                <ListView x:Name="list" ItemTemplate="{StaticResource ListViewItemTemplate1}"/>
            </VerticalStackLayout>
            """,
            doc.Text);
        return true;
    });

    [Fact]
    public Task ADroppedResourceSetsThePropertyItFits() => LiveDocument.RunAsync("""
        <VerticalStackLayout xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                             xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml">
            <VerticalStackLayout.Resources>
                <SolidColorBrush x:Key="paper" Color="Ivory"/>
                <Color x:Key="ink">Navy</Color>
                <Style x:Key="Heading" TargetType="Label"/>
                <x:Double x:Key="size">12</x:Double>
            </VerticalStackLayout.Resources>
            <Label x:Name="title" Text="Orders"/>
            <Ellipse x:Name="dot" WidthRequest="10" HeightRequest="10"/>
            <Button x:Name="ok" Text="OK"/>
        </VerticalStackLayout>
        """, doc =>
    {
        HostEdit Apply(string name, string key) => new() { Kind = HostEditKind.ApplyResource, Target = doc.IndexOf(name), Name = key };
        Assert.Equal("Background", doc.Design.Run(1, Apply("title", "paper")).ResourceKey);
        Assert.Equal("Style", doc.Design.Run(2, Apply("title", "Heading")).ResourceKey);
        Assert.Equal("Fill", doc.Design.Run(3, Apply("dot", "ink")).ResourceKey);
        Assert.Equal("BackgroundColor", doc.Design.Run(4, Apply("ok", "ink")).ResourceKey);
        Assert.Contains("<Label x:Name=\"title\" Text=\"Orders\" Background=\"{StaticResource paper}\" Style=\"{StaticResource Heading}\"/>", doc.Text, StringComparison.Ordinal);
        Assert.Contains("<Ellipse x:Name=\"dot\" WidthRequest=\"10\" HeightRequest=\"10\" Fill=\"{StaticResource ink}\"/>", doc.Text, StringComparison.Ordinal);
        Assert.Contains("<Button x:Name=\"ok\" Text=\"OK\" BackgroundColor=\"{StaticResource ink}\"/>", doc.Text, StringComparison.Ordinal);

        Assert.Equal("The style 'Heading' is for Label, not Button.", doc.Design.Run(5, Apply("ok", "Heading")).Error);
        Assert.Equal("'size' is a Double: only brushes, colours and styles can be dropped on an element.", doc.Design.Run(6, Apply("ok", "size")).Error);
        Assert.Equal("'missing' is not a resource in scope of Button.", doc.Design.Run(7, Apply("ok", "missing")).Error);
        Assert.Equal("'two words' cannot be written as a StaticResource key.", doc.Design.Run(8, Apply("ok", "two words")).Error);
        return true;
    });

    [Fact]
    public async Task AStyleWithoutXamlIsCopiedFromItsSettersWhenEachHasATextForm()
    {
        // Two styles the application has without XAML (made in code): the setters are written, or the copy is refused.
        MauiNT.Designer.SurfaceHost.MauiUi ui = await MauiNT.Designer.SurfaceHost.MauiUi.StartAsync();
        await ui.InvokeAsync(() =>
        {
            var code = new Style(typeof(Label));
            code.Setters.Add(new Setter { Property = Label.FontSizeProperty, Value = 20d });
            code.Setters.Add(new Setter { Property = Label.TextColorProperty, Value = Colors.Teal });
            code.Setters.Add(new Setter { Property = Grid.RowProperty, Value = 1 });
            var bound = new Style(typeof(Label));
            bound.Setters.Add(new Setter { Property = Label.TextProperty, Value = new Binding("Name") });
            Application.Current!.Resources["Code"] = code;
            Application.Current.Resources["Bound"] = bound;
            return true;
        });
        try
        {
            await LiveDocument.RunAsync("""
                <VerticalStackLayout xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                                     xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml">
                    <Label x:Name="title" Text="Orders" Style="{StaticResource Code}"/>
                    <Label x:Name="other" Text="Lines" Style="{StaticResource Bound}"/>
                </VerticalStackLayout>
                """, doc =>
            {
                Assert.Equal("LabelStyle1", doc.Design.Run(1, Create(doc.IndexOf("title"), "styleCopy")).ResourceKey);
                Assert.Contains(
                    """
                        <VerticalStackLayout.Resources>
                            <Style x:Key="LabelStyle1" TargetType="Label">
                                <Setter Property="FontSize" Value="20"/>
                                <Setter Property="TextColor" Value="#FF008080"/>
                                <Setter Property="Grid.Row" Value="1"/>
                            </Style>
                        </VerticalStackLayout.Resources>
                    """,
                    doc.Text,
                    StringComparison.Ordinal);
                Assert.Equal(
                    "The style of Label sets Text to a Binding, which has no text form, and its XAML is not in this document or the application's resources; copy it by hand.",
                    doc.Design.Run(2, Create(doc.IndexOf("other"), "styleCopy")).Error);
                return true;
            });
        }
        finally
        {
            await ui.InvokeAsync(() => Application.Current!.Resources.Remove("Code") && Application.Current.Resources.Remove("Bound"));
        }
    }

    [Fact]
    public async Task ACopyOfAnApplicationStyleIsOfItsTextInAppXamlOrItsDictionaries()
    {
        // A project folder whose App.xaml merges colours and then styles, with an implicit Button style, as MAUI's template does.
        string folder = Directory.CreateTempSubdirectory("maui-app-styles-").FullName;
        await File.WriteAllTextAsync(Path.Combine(folder, "App.csproj"), "<Project/>");
        await File.WriteAllTextAsync(Path.Combine(folder, "App.xaml"), """
            <Application xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                         xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml">
                <Application.Resources>
                    <ResourceDictionary>
                        <ResourceDictionary.MergedDictionaries>
                            <ResourceDictionary Source="Colors.xaml"/>
                            <ResourceDictionary Source="Styles.xaml"/>
                        </ResourceDictionary.MergedDictionaries>
                    </ResourceDictionary>
                </Application.Resources>
            </Application>
            """);
        await File.WriteAllTextAsync(Path.Combine(folder, "Colors.xaml"), """
            <ResourceDictionary xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                                xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml">
                <Color x:Key="Primary">#512BD4</Color>
            </ResourceDictionary>
            """);
        await File.WriteAllTextAsync(Path.Combine(folder, "Styles.xaml"), """
            <ResourceDictionary xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                                xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml">
                <Style TargetType="Button">
                    <Setter Property="TextColor" Value="{AppThemeBinding Light=White, Dark=Black}"/>
                    <Setter Property="BackgroundColor" Value="{StaticResource Primary}"/>
                </Style>
            </ResourceDictionary>
            """);
        MauiNT.Designer.SurfaceHost.MauiUi ui = await MauiNT.Designer.SurfaceHost.MauiUi.StartAsync();
        ResourceDictionary theme = await ui.InvokeAsync(() =>
        {
            ResourceDictionary old = Application.Current!.Resources;
            Assert.Empty(MauiNT.Designer.SurfaceHost.AppResources.For(Path.Combine(folder, "Page.xaml")));
            return old;
        });
        try
        {
            string text = await LiveDocument.RunAsync("""
                <VerticalStackLayout xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                                     xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml">
                    <Button x:Name="ok" Text="OK"/>
                </VerticalStackLayout>
                """, doc =>
            {
                Assert.Equal("ButtonStyle1", doc.Design.Run(1, Create(doc.IndexOf("ok"), "styleCopy")).ResourceKey);
                return doc.Text;
            });
            Assert.Equal(
                """
                <VerticalStackLayout xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                                     xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml">
                    <VerticalStackLayout.Resources>
                        <Style x:Key="ButtonStyle1" TargetType="Button">
                            <Setter Property="TextColor" Value="{AppThemeBinding Light=White, Dark=Black}"/>
                            <Setter Property="BackgroundColor" Value="{StaticResource Primary}"/>
                        </Style>
                    </VerticalStackLayout.Resources>
                    <Button x:Name="ok" Text="OK" Style="{StaticResource ButtonStyle1}"/>
                </VerticalStackLayout>
                """,
                text);

            // An IDE's unsaved App.xaml replaces the file's resources (until the host restarts).
            bool replaced = await ui.InvokeAsync(() =>
            {
                MauiNT.Designer.SurfaceHost.AppResources.ApplicationDefinition = Path.Combine(folder, "App.xaml");
                Assert.Empty(MauiNT.Designer.SurfaceHost.AppResources.ReplaceText("""
                    <Application xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                                 xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml">
                        <Application.Resources>
                            <Color x:Key="Unsaved">Teal</Color>
                        </Application.Resources>
                    </Application>
                    """));
                return Application.Current!.Resources.TryGetValue("Unsaved", out object? unsaved) && Equals(unsaved, Colors.Teal)
                    && !Application.Current.Resources.ContainsKey("Primary");
            });
            Assert.True(replaced);
        }
        finally
        {
            await ui.InvokeAsync(() =>
            {
                MauiNT.Designer.SurfaceHost.AppResources.ApplicationDefinition = null;
                MauiNT.Designer.SurfaceHost.AppResources.For(null);
                Application.Current!.Resources = theme;
                return true;
            });
            Directory.Delete(folder, recursive: true);
        }
    }
}
