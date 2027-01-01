using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using FoundryChatBot.Utilities;

namespace FoundryChatBot.Controls;

public partial class MarkdownMessageView : UserControl
{
    public static readonly DependencyProperty MarkdownTextProperty =
        DependencyProperty.Register(
            nameof(MarkdownText),
            typeof(string),
            typeof(MarkdownMessageView),
            new PropertyMetadata(string.Empty, OnMarkdownTextChanged));

    public static readonly DependencyProperty CopyCodeCommandProperty =
        DependencyProperty.Register(
            nameof(CopyCodeCommand),
            typeof(ICommand),
            typeof(MarkdownMessageView),
            new PropertyMetadata(null));

    private static readonly Brush BrushTextPrimary = new SolidColorBrush(Color.FromRgb(248, 250, 252));
    private static readonly Brush BrushTextSecondary = new SolidColorBrush(Color.FromRgb(148, 163, 184));
    private static readonly Brush BrushInlineCodeBg = new SolidColorBrush(Color.FromRgb(15, 23, 42));
    private static readonly Brush BrushInlineCodeFg = new SolidColorBrush(Color.FromRgb(165, 180, 252));
    private static readonly Brush BrushLink = new SolidColorBrush(Color.FromRgb(96, 165, 250));
    private static readonly Brush BrushCodeCardBg = new SolidColorBrush(Color.FromRgb(11, 17, 32));
    private static readonly Brush BrushCodeHeaderBg = new SolidColorBrush(Color.FromRgb(17, 24, 39));
    private static readonly Brush BrushCodeBorder = new SolidColorBrush(Color.FromRgb(51, 65, 85));
    private static readonly Brush BrushRule = new SolidColorBrush(Color.FromRgb(51, 65, 85));

    private static readonly Brush BrushKeyword = new SolidColorBrush(Color.FromRgb(192, 132, 252));
    private static readonly Brush BrushType = new SolidColorBrush(Color.FromRgb(56, 189, 248));
    private static readonly Brush BrushString = new SolidColorBrush(Color.FromRgb(134, 239, 172));
    private static readonly Brush BrushComment = new SolidColorBrush(Color.FromRgb(100, 116, 139));
    private static readonly Brush BrushNumber = new SolidColorBrush(Color.FromRgb(253, 186, 116));
    private static readonly Brush BrushCodePlain = new SolidColorBrush(Color.FromRgb(226, 232, 240));

    private static readonly FontFamily CodeFontFamily = new("Cascadia Code, Consolas, Courier New");

    static MarkdownMessageView()
    {
        BrushTextPrimary.Freeze();
        BrushTextSecondary.Freeze();
        BrushInlineCodeBg.Freeze();
        BrushInlineCodeFg.Freeze();
        BrushLink.Freeze();
        BrushCodeCardBg.Freeze();
        BrushCodeHeaderBg.Freeze();
        BrushCodeBorder.Freeze();
        BrushRule.Freeze();
        BrushKeyword.Freeze();
        BrushType.Freeze();
        BrushString.Freeze();
        BrushComment.Freeze();
        BrushNumber.Freeze();
        BrushCodePlain.Freeze();
    }

    public MarkdownMessageView()
    {
        InitializeComponent();
    }

    public string MarkdownText
    {
        get => (string)GetValue(MarkdownTextProperty);
        set => SetValue(MarkdownTextProperty, value);
    }

    public ICommand? CopyCodeCommand
    {
        get => (ICommand?)GetValue(CopyCodeCommandProperty);
        set => SetValue(CopyCodeCommandProperty, value);
    }

    private static void OnMarkdownTextChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is MarkdownMessageView view)
        {
            view.RenderMarkdown(e.NewValue as string ?? string.Empty);
        }
    }

    private void RenderMarkdown(string markdown)
    {
        BlocksPanel.Children.Clear();

        if (string.IsNullOrEmpty(markdown))
            return;

        IReadOnlyList<MarkdownBlock> blocks = MarkdownParser.Parse(markdown);
        FlowDocument? currentTextDoc = null;

        void FlushTextDoc()
        {
            if (currentTextDoc == null)
                return;

            var rtb = CreateReadOnlyRichTextBox(currentTextDoc, allowHorizontalScroll: false);
            rtb.Margin = new Thickness(0, 0, 0, 6);
            BlocksPanel.Children.Add(rtb);
            currentTextDoc = null;
        }

        FlowDocument EnsureTextDoc()
        {
            return currentTextDoc ??= new FlowDocument
            {
                PagePadding = new Thickness(0),
                TextAlignment = TextAlignment.Left
            };
        }

        foreach (var block in blocks)
        {
            switch (block)
            {
                case HeadingBlock heading:
                {
                    var doc = EnsureTextDoc();
                    var para = new Paragraph
                    {
                        FontSize = heading.Level switch
                        {
                            1 => 18,
                            2 => 16,
                            _ => 14.5
                        },
                        FontWeight = FontWeights.SemiBold,
                        Foreground = BrushTextPrimary,
                        Margin = new Thickness(0, 6, 0, 4)
                    };
                    AppendInlines(para.Inlines, heading.Inlines);
                    doc.Blocks.Add(para);
                    break;
                }

                case ParagraphBlock paragraph:
                {
                    var doc = EnsureTextDoc();
                    var para = new Paragraph
                    {
                        FontSize = 14,
                        LineHeight = 21,
                        Foreground = BrushTextPrimary,
                        Margin = new Thickness(0, 0, 0, 6)
                    };
                    AppendInlines(para.Inlines, paragraph.Inlines);
                    doc.Blocks.Add(para);
                    break;
                }

                case ListBlock list:
                {
                    var doc = EnsureTextDoc();
                    foreach (var item in list.Items)
                    {
                        var para = new Paragraph
                        {
                            FontSize = 14,
                            LineHeight = 21,
                            Foreground = BrushTextPrimary,
                            Margin = new Thickness(12, 0, 0, 3),
                            TextIndent = -12
                        };
                        para.Inlines.Add(new Run($"{item.Marker} ") { FontWeight = FontWeights.SemiBold, Foreground = BrushInlineCodeFg });
                        AppendInlines(para.Inlines, item.Inlines);
                        doc.Blocks.Add(para);
                    }
                    break;
                }

                case HorizontalRuleBlock:
                {
                    FlushTextDoc();
                    BlocksPanel.Children.Add(new Border
                    {
                        Height = 1,
                        Background = BrushRule,
                        Margin = new Thickness(0, 6, 0, 8)
                    });
                    break;
                }

                case CodeFenceBlock codeBlock:
                {
                    FlushTextDoc();
                    BlocksPanel.Children.Add(BuildCodeCard(codeBlock));
                    break;
                }
            }
        }

        FlushTextDoc();
    }

    private UIElement BuildCodeCard(CodeFenceBlock codeBlock)
    {
        var card = new Border
        {
            Background = BrushCodeCardBg,
            BorderBrush = BrushCodeBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Margin = new Thickness(0, 4, 0, 8)
        };

        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var header = new Border
        {
            Background = BrushCodeHeaderBg,
            BorderBrush = BrushCodeBorder,
            BorderThickness = new Thickness(0, 0, 0, 1),
            CornerRadius = new CornerRadius(7, 7, 0, 0),
            Padding = new Thickness(10, 5, 10, 5)
        };

        var headerGrid = new Grid();
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        string langLabel = string.IsNullOrWhiteSpace(codeBlock.Language)
            ? "CODE"
            : codeBlock.Language.ToUpperInvariant();

        var langText = new TextBlock
        {
            Text = langLabel,
            Foreground = BrushTextSecondary,
            FontSize = 10,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(langText, 0);
        headerGrid.Children.Add(langText);

        var copyBtn = new Button
        {
            Content = "Copy code",
            FontSize = 10,
            Padding = new Thickness(8, 3, 8, 3),
            Cursor = Cursors.Hand,
            ToolTip = "Copy code block"
        };
        if (TryFindResource("IconButton") is Style iconBtnStyle)
        {
            copyBtn.Style = iconBtnStyle;
        }
        copyBtn.Click += (_, _) =>
        {
            if (CopyCodeCommand != null && CopyCodeCommand.CanExecute(codeBlock.Code))
            {
                CopyCodeCommand.Execute(codeBlock.Code);
            }
            else
            {
                try
                {
                    Clipboard.SetText(codeBlock.Code);
                }
                catch
                {
                    // Ignore busy clipboard
                }
            }
        };
        Grid.SetColumn(copyBtn, 1);
        headerGrid.Children.Add(copyBtn);

        header.Child = headerGrid;
        Grid.SetRow(header, 0);
        root.Children.Add(header);

        var doc = new FlowDocument
        {
            PagePadding = new Thickness(10, 8, 10, 10),
            PageWidth = 2400
        };
        var para = new Paragraph
        {
            FontFamily = CodeFontFamily,
            FontSize = 12.5,
            LineHeight = 18,
            Margin = new Thickness(0)
        };

        foreach (var token in CodeHighlighter.Tokenize(codeBlock.Code, codeBlock.Language))
        {
            para.Inlines.Add(new Run(token.Text)
            {
                Foreground = token.Kind switch
                {
                    CodeTokenKind.Keyword => BrushKeyword,
                    CodeTokenKind.Type => BrushType,
                    CodeTokenKind.String => BrushString,
                    CodeTokenKind.Comment => BrushComment,
                    CodeTokenKind.Number => BrushNumber,
                    _ => BrushCodePlain
                }
            });
        }
        doc.Blocks.Add(para);

        var codeBox = CreateReadOnlyRichTextBox(doc, allowHorizontalScroll: true);
        Grid.SetRow(codeBox, 1);
        root.Children.Add(codeBox);

        card.Child = root;
        return card;
    }

    private RichTextBox CreateReadOnlyRichTextBox(FlowDocument doc, bool allowHorizontalScroll)
    {
        var rtb = new RichTextBox(doc)
        {
            IsReadOnly = true,
            IsReadOnlyCaretVisible = false,
            IsDocumentEnabled = true,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0),
            Cursor = Cursors.IBeam,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            HorizontalScrollBarVisibility = allowHorizontalScroll ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled
        };
        rtb.PreviewMouseWheel += RichTextBox_PreviewMouseWheel;
        return rtb;
    }

    private void RichTextBox_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (e.Handled)
            return;

        e.Handled = true;
        var forwarded = new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta)
        {
            RoutedEvent = MouseWheelEvent,
            Source = sender
        };
        RaiseEvent(forwarded);
    }

    private static void AppendInlines(InlineCollection target, IReadOnlyList<InlineSpan> inlines)
    {
        foreach (var span in inlines)
        {
            switch (span.Kind)
            {
                case InlineSpanKind.Bold:
                    target.Add(new Run(span.Text) { FontWeight = FontWeights.Bold });
                    break;
                case InlineSpanKind.Italic:
                    target.Add(new Run(span.Text) { FontStyle = FontStyles.Italic });
                    break;
                case InlineSpanKind.Code:
                    target.Add(new Run($" {span.Text} ")
                    {
                        FontFamily = CodeFontFamily,
                        FontSize = 12.5,
                        Background = BrushInlineCodeBg,
                        Foreground = BrushInlineCodeFg
                    });
                    break;
                case InlineSpanKind.Link when !string.IsNullOrWhiteSpace(span.Url):
                {
                    var link = new Hyperlink(new Run(span.Text))
                    {
                        NavigateUri = Uri.TryCreate(span.Url, UriKind.Absolute, out var uri) ? uri : null,
                        Foreground = BrushLink,
                        TextDecorations = TextDecorations.Underline
                    };
                    link.RequestNavigate += (_, e) =>
                    {
                        try
                        {
                            Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true });
                        }
                        catch
                        {
                            // Ignore browser launch failures
                        }
                        e.Handled = true;
                    };
                    target.Add(link);
                    break;
                }
                default:
                    target.Add(new Run(span.Text));
                    break;
            }
        }
    }
}
