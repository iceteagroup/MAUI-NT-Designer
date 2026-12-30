// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using MauiNT.Designer.Serialization.Xaml;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Internals;
using Microsoft.Maui.Controls.Xaml.Design;

namespace MauiNT.Designer.SurfaceHost.Tests;

/// <summary>
/// What the XAML compilers make of a class with XAML: InitializeComponent loads named content.
/// <code>
/// &lt;Grid&gt;
///   &lt;VerticalStackLayout x:Name="panel"&gt;&lt;Label x:Name="title" Text="Base"/&gt;&lt;Button x:Name="ok" Text="OK" WidthRequest="80"/&gt;&lt;/VerticalStackLayout&gt;
///   &lt;Entry x:Name="secret" x:FieldModifier="private" Text="hidden"/&gt;
/// &lt;/Grid&gt;
/// </code>
/// </summary>
public class InheritedBaseView : ContentView
{
#pragma warning disable IDE0044, IDE0051, IDE0052, CS0414, CS0169
    internal VerticalStackLayout panel = null!;
    internal Label title = null!;
    internal Button ok = null!;
    private Entry secret = null!;
#pragma warning restore IDE0044, IDE0051, IDE0052, CS0414, CS0169

    public InheritedBaseView() => InitializeComponent();

    private void InitializeComponent()
    {
        title = new Label { Text = "Base" };
        ok = new Button { Text = "OK", WidthRequest = 80 };
        panel = new VerticalStackLayout { title, ok };
        secret = new Entry { Text = "hidden" };
        Content = new Grid { panel, secret };
        var names = new NameScope();
        NameScope.SetNameScope(this, names);
        foreach ((string name, Element element) in new (string, Element)[] { ("ok", ok), ("panel", panel), ("secret", secret), ("title", title) })
        {
            ((INameScope)names).RegisterName(name, element);
        }
    }
}

/// <summary>A document whose root is a class with XAML shows the inherited elements and changes them by name.</summary>
public sealed class InheritanceTests
{
    // The MAUI-NT package may be older than visual inheritance.
    private static readonly bool Supported =
        typeof(DesignXamlLoader).Assembly.GetType("Microsoft.Maui.Controls.Xaml.Internals.VisualInheritance") is not null;

    static InheritanceTests() => Environment.SetEnvironmentVariable("MAUINT_PLATFORM", "headless");

    private static string View(string content) => $$"""
        <t:InheritedBaseView x:Class="App.DerivedView"
            xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
            xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
            xmlns:t="clr-namespace:MauiNT.Designer.SurfaceHost.Tests;assembly=MauiNT.Designer.SurfaceHost.Tests"{{(content.Length == 0 ? " />" : $">\n{content}\n</t:InheritedBaseView>")}}
        """.ReplaceLineEndings("\n");

    private static async Task<T> Load<T>(string content, Func<XamlDocument, LoadedDocument, T> inspect)
    {
        MauiUi ui = await MauiUi.StartAsync();
        return await ui.InvokeAsync(() =>
        {
            LoadedDocument load = MauiXamlLoader.Load(View(content), null);
            return inspect(load.Document!, load);
        });
    }

    [SkippableFact]
    public async Task InheritedElementsAreInTheDocumentAndOnTheSurface()
    {
        if (!Supported)
        {
            throw new SkipException("The MAUI-NT package is older than visual inheritance.");
        }

        (string[] names, string[] written, string text, int problems) = await Load(string.Empty, (d, r) => (
            d.Elements.Skip(1).Select(e => $"{e.Name} {InheritedElements.NameOf(e)} {r.Objects[e.Index].GetType().Name}").ToArray(),
            d.Inherited.Select(i => $"{i.Name} {i.IsReadOnly} {i.DeclaringClass}").ToArray(), d.Text, r.Diagnostics.Length));
        Assert.Equal(["VerticalStackLayout panel VerticalStackLayout", "Label title Label", "Button ok Button", "Entry secret Entry"], names);
        Assert.Equal(["panel False InheritedBaseView", "title False InheritedBaseView", "ok False InheritedBaseView", "secret True InheritedBaseView"], written);
        Assert.EndsWith("Tests\">\n    <VerticalStackLayout x:Name=\"panel\" />\n    <Label x:Name=\"title\" />\n    <Button x:Name=\"ok\" />\n    <Entry x:Name=\"secret\" />\n</t:InheritedBaseView>", text, StringComparison.Ordinal);
        Assert.Equal(0, problems);
    }

    [SkippableFact]
    public async Task AnElementWithAnInheritedNameChangesTheInheritedOne()
    {
        if (!Supported)
        {
            throw new SkipException("The MAUI-NT package is older than visual inheritance.");
        }

        string seen = await Load("""
              <Label x:Name="title" Text="Derived" x:ChildIndex="1"/>
              <VerticalStackLayout x:Name="panel" Margin="3"><CheckBox x:Name="extra"/></VerticalStackLayout>
            """, (_, r) =>
        {
            var view = (InheritedBaseView)r.Root!;
            return $"{string.Join(",", r.Diagnostics)}{view.title.Text} {view.ok.Text} {view.panel.Margin.Left} {string.Join(",", view.panel.Children.Select(c => c.GetType().Name))} {view.FindByName("extra") is CheckBox} {ReferenceEquals(view.FindByName("ok"), view.ok)}";
        });
        Assert.Equal("Derived OK 3 Button,Label,CheckBox True True", seen);
    }

    [SkippableFact]
    public async Task AnInheritedElementInANewContainerMovesThere()
    {
        if (!Supported)
        {
            throw new SkipException("The MAUI-NT package is older than visual inheritance.");
        }

        string seen = await Load("""<VerticalStackLayout x:Name="panel"><Border><Button x:Name="ok" HeightRequest="30"/></Border></VerticalStackLayout>""", (_, r) =>
        {
            var view = (InheritedBaseView)r.Root!;
            return $"{view.ok.Parent.GetType().Name} {view.ok.HeightRequest} {view.ok.WidthRequest} {view.panel.Children.Count}";
        });
        Assert.Equal("Border 30 80 2", seen);
    }

    [SkippableTheory]
    [InlineData("""<Entry x:Name="secret" Text="changed"/>""", "'secret' is a private element of the base class InheritedBaseView", "OK 80 changed")]
    [InlineData("""<CheckBox x:Name="ok" Content="changed"/>""", "The inherited element 'ok' is a Button. A derived class can't change it to CheckBox", "OK 80 hidden")]
    [InlineData("""<Button x:Name="ok" WidthRequest="wide"/>""", "wide", "OK 80 hidden")]
    public async Task ProblemsWithInheritedElementsAreReported(string content, string message, string after)
    {
        if (!Supported)
        {
            throw new SkipException("The MAUI-NT package is older than visual inheritance.");
        }

        (string problems, string shown) = await Load(content, (_, r) =>
        {
            var view = (InheritedBaseView)r.Root!;
            return (string.Join("\n", r.Diagnostics.Select(d => d.Message)), $"{view.ok.Text} {view.ok.WidthRequest} {((Entry)view.FindByName("secret")).Text}");
        });
        Assert.Contains(message, problems, StringComparison.Ordinal);
        Assert.Equal(after, shown);
    }

    [SkippableTheory]
    [InlineData("")]
    [InlineData("  <Button x:Name=\"ok\"/>")]
    [InlineData("  <Button x:Name=\"ok\" WidthRequest=\"90\"/>")]
    [InlineData("  <!-- nothing yet -->")]
    public async Task ReducingAnUneditedDocumentGivesItsText(string content)
    {
        if (!Supported)
        {
            throw new SkipException("The MAUI-NT package is older than visual inheritance.");
        }

        string text = View(content);
        string reduced = await Load(content, (d, _) => InheritedElements.Reduce(XamlDocument.Parse(text).WithInherited(d.Inherited), d.Text).Document.Text);
        Assert.Equal(text, reduced);
    }

    [SkippableFact]
    public async Task ReducingKeepsWhatAnEditSetAndFollowsTheElements()
    {
        if (!Supported)
        {
            throw new SkipException("The MAUI-NT package is older than visual inheritance.");
        }

        (string text, int[] indexes, string[] elements) = await Load("  <Button x:Name=\"ok\" WidthRequest=\"90\"/>", (d, _) =>
        {
            XamlDocument saved = XamlDocument.Parse(View("  <Button x:Name=\"ok\" WidthRequest=\"90\"/>")).WithInherited(d.Inherited);
            string edited = d.Text.Replace("<Label x:Name=\"title\"", "<Label x:Name=\"title\" Text=\"New\"", StringComparison.Ordinal)
                .Replace(" WidthRequest=\"90\"", string.Empty, StringComparison.Ordinal);
            (XamlDocument result, int[] at) = InheritedElements.Reduce(saved, edited);
            return (result.Text, at, result.Elements.Select(e => InheritedElements.NameOf(e) ?? "root").ToArray());
        });
        Assert.EndsWith("Tests\">\n  <Label x:Name=\"title\" Text=\"New\" />\n</t:InheritedBaseView>", text, StringComparison.Ordinal);
        Assert.Equal(["root", "title", "panel", "ok", "secret"], elements);
        Assert.Equal([0, 3, 2, 1, 4], indexes); // was: root, ok, panel, title, secret
    }
}
