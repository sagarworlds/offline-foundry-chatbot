using System.Linq;
using FoundryChatBot.Utilities;
using Xunit;

namespace FoundryChatBot.Tests;

public class MarkdownAndHighlighterTests
{
    [Fact]
    public void Parse_ParsesHeadingsListsHorizontalRuleAndParagraphsWithInlines()
    {
        const string md = """
            # Main Title

            Here is **bold**, *italic*, `inline_code`, and [Docs](https://learn.microsoft.com).

            * First bullet
            - Second bullet
            1. Ordered item

            ---

            Trailing paragraph.
            """;

        var blocks = MarkdownParser.Parse(md);

        Assert.Collection(
            blocks,
            b =>
            {
                var h = Assert.IsType<HeadingBlock>(b);
                Assert.Equal(1, h.Level);
                Assert.Equal("Main Title", h.Inlines.Single().Text);
            },
            b =>
            {
                var p = Assert.IsType<ParagraphBlock>(b);
                Assert.Contains(p.Inlines, i => i.Kind == InlineSpanKind.Bold && i.Text == "bold");
                Assert.Contains(p.Inlines, i => i.Kind == InlineSpanKind.Italic && i.Text == "italic");
                Assert.Contains(p.Inlines, i => i.Kind == InlineSpanKind.Code && i.Text == "inline_code");
                Assert.Contains(p.Inlines, i => i.Kind == InlineSpanKind.Link && i.Text == "Docs" && i.Url == "https://learn.microsoft.com");
            },
            b =>
            {
                var list = Assert.IsType<ListBlock>(b);
                Assert.Equal(3, list.Items.Count);
                Assert.Equal("•", list.Items[0].Marker);
                Assert.Equal("1.", list.Items[2].Marker);
            },
            b => Assert.IsType<HorizontalRuleBlock>(b),
            b => Assert.IsType<ParagraphBlock>(b));
    }

    [Fact]
    public void Parse_HandlesClosedAndStreamingUnclosedCodeFences()
    {
        const string md = """
            Intro text.

            ```csharp
            public int Add(int a, int b) => a + b;
            ```

            ```python
            def greet():
                print("hi")
            """;

        var blocks = MarkdownParser.Parse(md);

        Assert.Equal(3, blocks.Count);
        var cs = Assert.IsType<CodeFenceBlock>(blocks[1]);
        Assert.Equal("csharp", cs.Language);
        Assert.Equal("public int Add(int a, int b) => a + b;", cs.Code);

        var py = Assert.IsType<CodeFenceBlock>(blocks[2]);
        Assert.Equal("python", py.Language);
        Assert.Contains("def greet():", py.Code);
    }

    [Fact]
    public void CodeHighlighter_TokenizesKeywordsTypesStringsCommentsAndNumbers()
    {
        const string code = """
            // Sample comment
            public int Count = 42;
            string name = "Foundry";
            """;

        var tokens = CodeHighlighter.Tokenize(code, "csharp");

        Assert.Contains(tokens, t => t.Kind == CodeTokenKind.Comment && t.Text.Contains("Sample comment"));
        Assert.Contains(tokens, t => t.Kind == CodeTokenKind.Keyword && t.Text == "public");
        Assert.Contains(tokens, t => t.Kind == CodeTokenKind.Type && t.Text == "int");
        Assert.Contains(tokens, t => t.Kind == CodeTokenKind.Number && t.Text == "42");
        Assert.Contains(tokens, t => t.Kind == CodeTokenKind.String && t.Text == "\"Foundry\"");
    }
}
