// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using MauiNT.Designer.Serialization.Xaml;

namespace MauiNT.Designer.Serialization.Tests;

/// <summary>Phase 4 done-when: load-then-save without changes is byte-identical for every corpus file.</summary>
public sealed class CorpusTests
{
    public static TheoryData<string> Files()
    {
        var data = new TheoryData<string>();
        foreach (string file in TestFiles.CorpusFiles())
        {
            data.Add(TestFiles.Relative(file));
        }

        return data;
    }

    [Fact]
    public void CorpusHasAtLeastTwentyFiles() => Assert.True(TestFiles.CorpusFiles().Count() >= 20);

    // M3: real MAUI pages (the MAUI NT gallery's and pages written for the corpus) with the variety of MAUI's XAML.
    [Fact]
    public void TheMauiCorpusCoversMauisXaml()
    {
        string[] files = [.. TestFiles.CorpusFiles().Where(f => TestFiles.Relative(f).StartsWith("maui/", StringComparison.Ordinal))];
        Assert.InRange(files.Length, 15, 25);
        XamlDocument[] documents = [.. files.Select(f => XamlDocument.Load(File.ReadAllBytes(f)))];
        Assert.All(documents, d => Assert.Equal("http://schemas.microsoft.com/dotnet/2021/maui", d.Root.NamespaceUri));
        string[] roots = [.. documents.Select(d => d.Root.Name).Distinct()];
        Assert.Superset(new HashSet<string>(["ContentPage", "ContentView", "ResourceDictionary", "Application", "Shell", "TabbedPage", "FlyoutPage"]), new HashSet<string>(roots));

        string all = string.Join("\n", documents.Select(d => d.Text));
        string[] constructs =
        [
            "<Style.Triggers>", "<DataTrigger", "<MultiTrigger", "VisualStateManager.VisualStateGroups", "<OnPlatform", "{OnPlatform", "<OnIdiom",
            "{OnIdiom", "<DataTemplate", "<ControlTemplate", "TemplateSelector", "x:DataType=", "{x:Reference", "{RelativeSource",
            "RowDefinitions=\"", "<Grid.RowDefinitions>", "<FlexLayout", "<AbsoluteLayout", "Data=\"M ", "EmptyView", "<x:Arguments>",
            "x:FactoryMethod=", "<![CDATA[", "<!--", "&amp;", "&#", "mg:MgSemanticProperties.", "\t",
        ];
        Assert.All(constructs, c => Assert.Contains(c, all, StringComparison.Ordinal));
        Assert.Contains(documents, d => d.HasByteOrderMark && d.LineEnding == "\r\n");
    }

    [Theory]
    [MemberData(nameof(Files))]
    public void LoadThenSaveIsByteIdentical(string file)
    {
        byte[] bytes = TestFiles.Read(file);
        XamlDocument document = XamlDocument.Load(bytes);
        Assert.Equal(bytes, document.Save());

        // Applying no edits changes nothing either.
        Assert.Equal(bytes, document.Apply([]).Save());
    }

    [Theory]
    [MemberData(nameof(Files))]
    public void SpansPointAtTheirSource(string file)
    {
        XamlDocument document = XamlDocument.Load(TestFiles.Read(file));
        string text = document.Text;
        Assert.Equal(0, document.Root.Index);
        for (int i = 0; i < document.Elements.Count; i++)
        {
            XamlElement element = document.Elements[i];
            Assert.Equal(i, element.Index);
            Assert.Equal('<', text[element.Span.Start]);
            Assert.Equal(element.Name, text.Substring(element.NameSpan.Start, element.NameSpan.Length));
            Assert.Equal('>', text[element.StartTag.End - 1]);
            Assert.Equal(element.Span.End, (element.EndTag ?? element.StartTag).End);
            foreach (XamlAttribute attribute in element.Attributes)
            {
                Assert.Equal(attribute.Name, text.Substring(attribute.NameSpan.Start, attribute.NameSpan.Length));
                Assert.Equal(attribute.Quote, text[attribute.ValueSpan.Start - 1]);
                Assert.Equal(attribute.Quote, text[attribute.ValueSpan.End]);
                Assert.True(string.IsNullOrWhiteSpace(text.Substring(attribute.LeadingWhitespace.Start, attribute.LeadingWhitespace.Length)));
            }

            // Children tile the content exactly.
            int position = element.StartTag.End;
            foreach (XamlNode child in element.Children)
            {
                Assert.Equal(position, child.Span.Start);
                position = child.Span.End;
            }

            if (element.EndTag is { } end)
            {
                Assert.Equal(position, end.Start);
            }
        }
    }

    [Fact]
    public void EncodingsAndByteOrderMarksArePreserved()
    {
        XamlDocument crlf = XamlDocument.Load(TestFiles.Read("handwritten/crlf-bom.xaml"));
        Assert.True(crlf.HasByteOrderMark);
        Assert.Equal("\r\n", crlf.LineEnding);

        XamlDocument utf16 = XamlDocument.Load(TestFiles.Read("handwritten/utf16.xaml"));
        Assert.True(utf16.HasByteOrderMark);
        Assert.Equal(System.Text.Encoding.Unicode.WebName, utf16.Encoding.WebName);
        Assert.Contains("UTF-16 éè", utf16.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void ValuesAreDecoded()
    {
        XamlDocument document = XamlDocument.Load(TestFiles.Read("handwritten/entities.xaml"));
        string[] texts = document.Elements.Where(e => e.Name == "TextBlock").Select(e => e.Attribute("Text")?.Value ?? ((XamlText)e.Children[0]).Value).ToArray();
        Assert.Equal(["Fish & chips <tasty>", "☺ smile © 2026", "Quote: \"yes\"", "Inline & text content"], texts);
    }

    [Fact]
    public void AttributeValuesNormalizeLiteralLineBreaksAndTabsAsXmlDoes()
    {
        XamlDocument document = XamlDocument.Parse("<Label xmlns=\"http://schemas.microsoft.com/dotnet/2021/maui\" Text=\"a\r\nb\tc\nd&#10;e\">x\r\ny</Label>");
        Assert.Equal("a b c d\ne", document.Root.Attribute("Text")!.Value);
        Assert.Equal("x\r\ny", ((XamlText)document.Root.Children[0]).Value);
    }

    [Fact]
    public void NamespacesResolve()
    {
        XamlDocument document = XamlDocument.Load(TestFiles.Read("handwritten/markup-extensions.xaml"));
        Assert.Equal("http://schemas.microsoft.com/winfx/2006/xaml/presentation", document.Root.NamespaceUri);
        Assert.Equal("clr-namespace:System;assembly=System.Runtime", document.Elements.Single(e => e.Name == "sys:Double").NamespaceUri);
        Assert.True(document.Elements.Single(e => e.Name == "Grid.Resources").IsPropertyElement);
    }

    [Theory]
    [InlineData("<Grid>", "is not closed")]
    [InlineData("<Grid></Canvas>", "does not match")]
    [InlineData("<Grid Width=\"1\" Width=\"2\"/>", "Duplicate attribute")]
    [InlineData("<Grid Text=\"&nope;\"/>", "Unknown entity")]
    [InlineData("<Grid/><Canvas/>", "exactly one root")]
    [InlineData("text <Grid/>", "Text outside")]
    [InlineData("<Grid Width=1/>", "quoted attribute value")]
    [InlineData("<!-- only a comment -->", "no root element")]
    [InlineData("<Grid><!-- open</Grid>", "is not closed")]
    public void MalformedDocumentsReportWhereAndWhy(string text, string message)
    {
        XamlSyntaxException e = Assert.Throws<XamlSyntaxException>(() => XamlDocument.Parse(text));
        Assert.Contains(message, e.Message, StringComparison.Ordinal);
        Assert.True(e.Line >= 1 && e.Column >= 1);
    }

    [Fact]
    public void InvalidUtf8IsRejectedInsteadOfLost() =>
        Assert.ThrowsAny<System.Text.DecoderFallbackException>(() => XamlDocument.Load([0x3C, 0x61, 0xFF, 0x2F, 0x3E]));
}
