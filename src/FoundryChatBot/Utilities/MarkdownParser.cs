using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace FoundryChatBot.Utilities;

public enum InlineSpanKind
{
    Plain,
    Bold,
    Italic,
    Code,
    Link
}

public sealed record InlineSpan(InlineSpanKind Kind, string Text, string? Url = null);

public sealed record ListItemEntry(string Marker, IReadOnlyList<InlineSpan> Inlines);

public abstract record MarkdownBlock;
public sealed record HeadingBlock(int Level, IReadOnlyList<InlineSpan> Inlines) : MarkdownBlock;
public sealed record ParagraphBlock(IReadOnlyList<InlineSpan> Inlines) : MarkdownBlock;
public sealed record ListBlock(IReadOnlyList<ListItemEntry> Items) : MarkdownBlock;
public sealed record CodeFenceBlock(string Language, string Code) : MarkdownBlock;
public sealed record HorizontalRuleBlock : MarkdownBlock;

public static partial class MarkdownParser
{
    private static readonly Regex OrderedListRegex = MyOrderedListRegex();
    private static readonly Regex InlineTokenRegex = MyInlineTokenRegex();

    [GeneratedRegex(@"^(\d+\.)\s+(.+)$", RegexOptions.Compiled)]
    private static partial Regex MyOrderedListRegex();

    [GeneratedRegex(@"(\*\*[^*\n]+\*\*|`[^`\n]+`|\[[^\]\n]+\]\(https?://[^\s)]+\)|\*[^*\n]+\*)", RegexOptions.Compiled)]
    private static partial Regex MyInlineTokenRegex();

    public static IReadOnlyList<MarkdownBlock> Parse(string? markdown)
    {
        if (string.IsNullOrEmpty(markdown))
            return Array.Empty<MarkdownBlock>();

        string normalized = markdown.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        string[] lines = normalized.Split('\n');
        var blocks = new List<MarkdownBlock>();

        var paragraphLines = new List<string>();
        var listItems = new List<ListItemEntry>();
        bool inFence = false;
        string fenceLanguage = string.Empty;
        var fenceCode = new StringBuilder();

        void FlushParagraph()
        {
            if (paragraphLines.Count == 0)
                return;

            string joined = string.Join("\n", paragraphLines);
            blocks.Add(new ParagraphBlock(ParseInlines(joined)));
            paragraphLines.Clear();
        }

        void FlushList()
        {
            if (listItems.Count == 0)
                return;

            blocks.Add(new ListBlock(listItems.ToArray()));
            listItems.Clear();
        }

        foreach (string rawLine in lines)
        {
            string trimmed = rawLine.Trim();

            if (inFence)
            {
                if (trimmed.StartsWith("```", StringComparison.Ordinal))
                {
                    blocks.Add(new CodeFenceBlock(fenceLanguage, fenceCode.ToString()));
                    inFence = false;
                    fenceLanguage = string.Empty;
                    fenceCode.Clear();
                }
                else
                {
                    if (fenceCode.Length > 0)
                        fenceCode.Append('\n');
                    fenceCode.Append(rawLine);
                }
                continue;
            }

            if (trimmed.StartsWith("```", StringComparison.Ordinal))
            {
                FlushParagraph();
                FlushList();
                inFence = true;
                fenceLanguage = trimmed[3..].Trim();
                fenceCode.Clear();
                continue;
            }

            if (string.IsNullOrWhiteSpace(rawLine))
            {
                FlushParagraph();
                FlushList();
                continue;
            }

            if (trimmed is "---" or "***" or "___")
            {
                FlushParagraph();
                FlushList();
                blocks.Add(new HorizontalRuleBlock());
                continue;
            }

            int headingLevel = CountHeadingPrefix(trimmed);
            if (headingLevel > 0)
            {
                FlushParagraph();
                FlushList();
                string headingText = trimmed[(headingLevel + 1)..].Trim();
                blocks.Add(new HeadingBlock(headingLevel, ParseInlines(headingText)));
                continue;
            }

            if (TryParseListItem(trimmed, out string marker, out string itemBody))
            {
                FlushParagraph();
                listItems.Add(new ListItemEntry(marker, ParseInlines(itemBody)));
                continue;
            }

            FlushList();
            paragraphLines.Add(rawLine);
        }

        if (inFence)
        {
            // Render unclosed fences cleanly while streaming tokens
            blocks.Add(new CodeFenceBlock(fenceLanguage, fenceCode.ToString()));
        }

        FlushParagraph();
        FlushList();

        return blocks;
    }

    private static int CountHeadingPrefix(string trimmed)
    {
        int count = 0;
        while (count < trimmed.Length && count < 4 && trimmed[count] == '#')
        {
            count++;
        }

        if (count > 0 && count <= 4 && trimmed.Length > count + 1 && trimmed[count] == ' ')
        {
            return count;
        }

        return 0;
    }

    private static bool TryParseListItem(string trimmed, out string marker, out string body)
    {
        if ((trimmed.StartsWith("* ", StringComparison.Ordinal) ||
             trimmed.StartsWith("- ", StringComparison.Ordinal) ||
             trimmed.StartsWith("+ ", StringComparison.Ordinal)) &&
            trimmed.Length > 2)
        {
            marker = "•";
            body = trimmed[2..].TrimStart();
            return true;
        }

        var match = OrderedListRegex.Match(trimmed);
        if (match.Success)
        {
            marker = match.Groups[1].Value;
            body = match.Groups[2].Value;
            return true;
        }

        marker = string.Empty;
        body = string.Empty;
        return false;
    }

    public static IReadOnlyList<InlineSpan> ParseInlines(string text)
    {
        if (string.IsNullOrEmpty(text))
            return Array.Empty<InlineSpan>();

        var spans = new List<InlineSpan>();
        int pos = 0;

        foreach (Match match in InlineTokenRegex.Matches(text))
        {
            if (match.Index > pos)
            {
                spans.Add(new InlineSpan(InlineSpanKind.Plain, text[pos..match.Index]));
            }

            string token = match.Value;
            if (token.StartsWith("**", StringComparison.Ordinal) && token.EndsWith("**", StringComparison.Ordinal) && token.Length > 4)
            {
                spans.Add(new InlineSpan(InlineSpanKind.Bold, token[2..^2]));
            }
            else if (token.StartsWith('`') && token.EndsWith('`') && token.Length > 2)
            {
                spans.Add(new InlineSpan(InlineSpanKind.Code, token[1..^1]));
            }
            else if (token.StartsWith('[') && token.EndsWith(')'))
            {
                int split = token.IndexOf("](", StringComparison.Ordinal);
                if (split > 1)
                {
                    string label = token[1..split];
                    string url = token[(split + 2)..^1];
                    spans.Add(new InlineSpan(InlineSpanKind.Link, label, url));
                }
                else
                {
                    spans.Add(new InlineSpan(InlineSpanKind.Plain, token));
                }
            }
            else if (token.StartsWith('*') && token.EndsWith('*') && token.Length > 2)
            {
                spans.Add(new InlineSpan(InlineSpanKind.Italic, token[1..^1]));
            }
            else
            {
                spans.Add(new InlineSpan(InlineSpanKind.Plain, token));
            }

            pos = match.Index + match.Length;
        }

        if (pos < text.Length)
        {
            spans.Add(new InlineSpan(InlineSpanKind.Plain, text[pos..]));
        }

        return spans;
    }
}
