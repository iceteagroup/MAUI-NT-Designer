// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using MauiNT.Designer.Serialization.Xaml;

namespace MauiNT.Designer.Serialization.Tests;

/// <summary>An inserted element's empty tags are written as the document writes its own: <c>"/&gt;</c> or <c>" /&gt;</c>.</summary>
public sealed class EmptyTagStyleTests
{
    private const string Spaced = """
        <VerticalStackLayout xmlns="http://schemas.microsoft.com/dotnet/2021/maui">
            <Label Text="One" />
            <Label Text="Two" />
        </VerticalStackLayout>
        """;

    [Fact]
    public void AnInsertedElementTakesTheDocumentsSpaceBeforeTheSlash()
    {
        XamlDocument document = XamlDocument.Parse(Spaced);
        Assert.True(XamlEditor.SpaceBeforeEmptyTagEnd(document));
        string text = document.Apply(XamlEditor.InsertElement(document, document.Root, 2, "<Button Text=\"a/>b\"/>")).Text;
        Assert.Contains("<Button Text=\"a/>b\" />", text, StringComparison.Ordinal);
    }

    [Fact]
    public void ADocumentWithoutTheSpaceGetsNone()
    {
        XamlDocument document = XamlDocument.Parse(Spaced.Replace(" />", "/>", StringComparison.Ordinal));
        Assert.False(XamlEditor.SpaceBeforeEmptyTagEnd(document));
        Assert.Equal("<Grid><BoxView/></Grid>", XamlEditor.WithEmptyTagStyle(document, "<Grid><BoxView /></Grid>"));
    }
}
