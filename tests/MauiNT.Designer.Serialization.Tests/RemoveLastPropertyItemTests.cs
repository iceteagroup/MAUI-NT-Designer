// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using MauiNT.Designer.Serialization.Xaml;

namespace MauiNT.Designer.Serialization.Tests;

/// <summary>M7: removing the last item of a property element removes the property element, not leaving it empty.</summary>
public sealed class RemoveLastPropertyItemTests
{
    private const string Page = """
        <ContentPage xmlns="http://schemas.microsoft.com/dotnet/2021/maui">
            <ContentPage.ToolbarItems>
                <ToolbarItem Text="One" />
                <ToolbarItem Text="Two" />
            </ContentPage.ToolbarItems>
            <Label Text="Body" />
        </ContentPage>
        """;

    private static XamlElement Item(XamlDocument d, int skip) => d.Elements.Where(e => e.Name == "ToolbarItem").Skip(skip).First();

    [Fact]
    public void TheLastItemTakesItsPropertyElementWithIt()
    {
        XamlDocument document = XamlDocument.Parse(Page);
        document = document.Apply(XamlEditor.RemoveElement(document, Item(document, 0)));
        Assert.Contains("<ContentPage.ToolbarItems>", document.Text, StringComparison.Ordinal);

        document = document.Apply(XamlEditor.RemoveElement(document, Item(document, 0)));
        Assert.Equal("""
            <ContentPage xmlns="http://schemas.microsoft.com/dotnet/2021/maui">
                <Label Text="Body" />
            </ContentPage>
            """, document.Text);
    }

    [Fact]
    public void AnItemNextToACommentLeavesThePropertyElement()
    {
        XamlDocument document = XamlDocument.Parse(Page.Replace("<ToolbarItem Text=\"Two\" />", "<!-- more -->", StringComparison.Ordinal));
        document = document.Apply(XamlEditor.RemoveElement(document, Item(document, 0)));
        Assert.Contains("<!-- more -->", document.Text, StringComparison.Ordinal);
    }
}
