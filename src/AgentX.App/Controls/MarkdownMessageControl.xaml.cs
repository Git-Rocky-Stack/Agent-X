using System.Text.RegularExpressions;
using AgentX.App.Helpers;
using AgentX.Core.Services.Localization;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace AgentX.App.Controls;

/// <summary>
/// A UserControl that renders a list of <see cref="MarkdownSegment"/> instances
/// into rich visual elements: code blocks with copy buttons, headings, list items,
/// and text with inline bold/code formatting.
///
/// It is drawn inside a display, so every ink here is a display ink.
/// </summary>
public sealed partial class MarkdownMessageControl : UserControl
{
    // -- Inline formatting regex --------------------------------------
    // Matches **bold** and `inline code` patterns for rich text rendering.
    private static readonly Regex InlineFormattingRegex = new(
        @"(\*\*(.+?)\*\*)|(`([^`]+)`)",
        RegexOptions.Compiled);

    // -- Dependency Property ------------------------------------------

    public static readonly DependencyProperty SegmentsProperty =
        DependencyProperty.Register(
            nameof(Segments),
            typeof(List<MarkdownSegment>),
            typeof(MarkdownMessageControl),
            new PropertyMetadata(null, OnSegmentsChanged));

    public List<MarkdownSegment>? Segments
    {
        get => (List<MarkdownSegment>?)GetValue(SegmentsProperty);
        set => SetValue(SegmentsProperty, value);
    }

    public MarkdownMessageControl()
    {
        InitializeComponent();
    }

    // ===================================================================
    // PROPERTY CHANGE CALLBACK
    // ===================================================================

    private static void OnSegmentsChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is MarkdownMessageControl control)
        {
            control.RenderSegments();
        }
    }

    // ===================================================================
    // SEGMENT RENDERING
    // ===================================================================

    private void RenderSegments()
    {
        ContentPanel.Children.Clear();

        var segments = Segments;
        if (segments is null || segments.Count == 0) return;

        SegmentType? previous = null;
        foreach (var segment in segments)
        {
            FrameworkElement element = segment.Type switch
            {
                SegmentType.CodeBlock => CreateCodeBlock(segment),
                SegmentType.Heading => CreateHeading(segment),
                SegmentType.ListItem => CreateListItem(segment),
                _ => CreateTextBlock(segment)
            };

            element.Margin = new Thickness(element.Margin.Left, SpaceBetween(previous, segment.Type), 0, 0);
            ContentPanel.Children.Add(element);
            previous = segment.Type;
        }
    }

    /// <summary>
    /// The space above a block. Lines of one list stand close together, a list belongs to the
    /// paragraph before it, and a heading keeps its distance from what came before.
    /// </summary>
    private static double SpaceBetween(SegmentType? previous, SegmentType current) => (previous, current) switch
    {
        (null, _) => 0,
        (_, SegmentType.Heading) => 20,
        (SegmentType.ListItem, SegmentType.ListItem) => 4,
        (SegmentType.Heading, _) or (_, SegmentType.ListItem) => 8,
        _ => 12
    };

    // ===================================================================
    // CODE BLOCK RENDERING
    // ===================================================================

    /// <summary>
    /// Creates a complete code block element with:
    /// - A dark header bar showing the language label and a copy button
    /// - A scrollable monospace code content area
    /// </summary>
    private static FrameworkElement CreateCodeBlock(MarkdownSegment segment)
    {
        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        // -- Header: language label + copy button ------------------
        var headerBorder = new Border
        {
            Background = ThemeResources.Brush("WellBrush"),
            CornerRadius = new CornerRadius(2, 2, 0, 0),
            Padding = new Thickness(12, 4, 8, 4)
        };

        var headerGrid = new Grid();
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        // Language label
        var languageLabel = new TextBlock
        {
            Text = (segment.Language ?? "code").ToUpperInvariant(),
            FontFamily = (FontFamily)Application.Current.Resources["FontMono"],
            FontSize = 10,
            Foreground = ThemeResources.Brush("WellTextSecondaryBrush"),
            VerticalAlignment = VerticalAlignment.Center,
            CharacterSpacing = 40,
            FontWeight = FontWeights.SemiBold
        };
        Grid.SetColumn(languageLabel, 0);
        headerGrid.Children.Add(languageLabel);

        // Copy button, in the user's language
        var (copyText, copiedText) = CopyButtonTexts();
        var copyButtonLabel = new TextBlock
        {
            Text = copyText,
            FontSize = 11,
            Foreground = ThemeResources.Brush("WellTextSecondaryBrush")
        };

        var copyButton = new Button
        {
            Content = copyButtonLabel,
            Background = new SolidColorBrush(Colors.Transparent),
            BorderThickness = new Thickness(0),
            Padding = new Thickness(8, 4, 8, 4),
            VerticalAlignment = VerticalAlignment.Center
        };

        // Named explicitly so the name stays "Copy" while the label briefly reads "Copied".
        AutomationProperties.SetName(copyButton, copyText);

        // Capture content for the closure to avoid capturing the segment reference
        var codeContent = segment.Content;
        copyButton.Click += async (s, e) =>
        {
            try
            {
                var dataPackage = new Windows.ApplicationModel.DataTransfer.DataPackage();
                dataPackage.SetText(codeContent);
                Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(dataPackage);

                // Provide visual feedback: briefly change the button text to say it was copied
                if (s is Button { Content: TextBlock label })
                {
                    label.Text = copiedText;
                    await System.Threading.Tasks.Task.Delay(1500);
                    label.Text = copyText;
                }
            }
            catch
            {
                // Clipboard operations can fail in some edge cases; non-critical.
            }
        };

        Grid.SetColumn(copyButton, 1);
        headerGrid.Children.Add(copyButton);
        headerBorder.Child = headerGrid;
        Grid.SetRow(headerBorder, 0);
        grid.Children.Add(headerBorder);

        // -- Code content area (with syntax highlighting) ----------
        var codeBorder = new Border
        {
            Background = ThemeResources.Brush("VoidBrush"),
            CornerRadius = new CornerRadius(0, 0, 2, 2),
            Padding = new Thickness(16, 12, 16, 12)
        };

        var codeScroll = new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled
        };

        if (SyntaxHighlighter.IsSupported(segment.Language))
        {
            // Syntax-highlighted code via RichTextBlock with colored Runs
            var richBlock = new RichTextBlock
            {
                FontFamily = (FontFamily)Application.Current.Resources["FontMono"],
                FontSize = 13,
                TextWrapping = TextWrapping.NoWrap,
                IsTextSelectionEnabled = true,
                LineHeight = 20
            };

            var paragraph = new Paragraph();
            var runs = SyntaxHighlighter.Highlight(segment.Content, segment.Language);
            foreach (var run in runs)
            {
                paragraph.Inlines.Add(run);
            }
            richBlock.Blocks.Add(paragraph);

            codeScroll.Content = richBlock;
        }
        else
        {
            // Fallback: plain stream text (no highlighting). StreamStyle is the
            // Typography.xaml recipe for token streams and code inside wells:
            // the display face at 13 on WellTextBrush. Only wrapping differs here.
            var codeText = new TextBlock
            {
                Text = segment.Content,
                Style = (Style)Application.Current.Resources["StreamStyle"],
                TextWrapping = TextWrapping.NoWrap,
                IsTextSelectionEnabled = true,
            };
            codeScroll.Content = codeText;
        }

        codeBorder.Child = codeScroll;
        Grid.SetRow(codeBorder, 1);
        grid.Children.Add(codeBorder);

        return grid;
    }

    /// <summary>
    /// The copy button's label and the feedback shown after a copy, from the app's localization
    /// service. English when the service is not available (the designer, before startup).
    /// </summary>
    private static (string Copy, string Copied) CopyButtonTexts()
    {
        try
        {
            var localization = App.GetService<ILocalizationService>();
            return (localization.GetString("Chat_CodeCopy"), localization.GetString("Chat_CodeCopied"));
        }
        catch (InvalidOperationException)
        {
            return ("Copy", "Copied!");
        }
    }

    // ===================================================================
    // HEADING RENDERING
    // ===================================================================

    private static FrameworkElement CreateHeading(MarkdownSegment segment)
    {
        return new TextBlock
        {
            Text = segment.Content,
            Style = (Style)Application.Current.Resources["StreamStyle"],
            FontSize = 15,
            FontWeight = FontWeights.SemiBold,
            Foreground = ThemeResources.Brush("LcdPhosphorBrush"),
            TextWrapping = TextWrapping.Wrap
        };
    }

    // ===================================================================
    // LIST ITEM RENDERING
    // ===================================================================

    private static FrameworkElement CreateListItem(MarkdownSegment segment)
    {
        // A grid, not a horizontal panel: the panel measured the text with unlimited width,
        // so a long list item ran off the edge of the message instead of wrapping.
        var row = new Grid
        {
            ColumnSpacing = 8,
            Margin = new Thickness(8 + 16 * segment.Level, 0, 0, 0),
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = GridLength.Auto },
                new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
            },
        };

        // A plain hyphen or the item's number, as the markdown source writes it
        row.Children.Add(new TextBlock
        {
            Text = segment.Number ?? "-",
            Style = (Style)Application.Current.Resources["StreamStyle"],
            Foreground = ThemeResources.Brush("WellTextSecondaryBrush"),
            VerticalAlignment = VerticalAlignment.Top,
        });

        // List item content with inline formatting support
        var content = CreateInlineFormattedText(segment.Content);
        Grid.SetColumn((FrameworkElement)content, 1);
        row.Children.Add(content);
        return row;
    }

    // ===================================================================
    // PLAIN TEXT RENDERING
    // ===================================================================

    private static FrameworkElement CreateTextBlock(MarkdownSegment segment)
    {
        return CreateInlineFormattedText(segment.Content);
    }

    // ===================================================================
    // INLINE FORMATTING (bold + inline code)
    // ===================================================================

    /// <summary>
    /// Creates a TextBlock that renders inline formatting:
    /// - **bold text** becomes a Bold inline
    /// - `inline code` becomes a brighter Run
    /// - All other text is rendered as normal Runs
    /// </summary>
    private static TextBlock CreateInlineFormattedText(string text)
    {
        var textBlock = new TextBlock
        {
            Style = (Style)Application.Current.Resources["StreamStyle"],
            TextWrapping = TextWrapping.Wrap,
            IsTextSelectionEnabled = true,
        };

        var lastIndex = 0;
        var hasInlineFormatting = false;

        foreach (Match match in InlineFormattingRegex.Matches(text))
        {
            hasInlineFormatting = true;

            // Add plain text before this match
            if (match.Index > lastIndex)
            {
                textBlock.Inlines.Add(new Run
                {
                    Text = text[lastIndex..match.Index]
                });
            }

            if (match.Groups[2].Success)
            {
                // Bold text: **content**
                var bold = new Bold();
                bold.Inlines.Add(new Run
                {
                    Text = match.Groups[2].Value
                });
                textBlock.Inlines.Add(bold);
            }
            else if (match.Groups[4].Success)
            {
                // Inline code: `content`
                // Note: WinUI 3 does not support Background on Run, so we use
                // the brightest ink to set it apart.
                var codeRun = new Run
                {
                    Text = match.Groups[4].Value,
                    Foreground = ThemeResources.Brush("LcdHotBrush")
                };
                textBlock.Inlines.Add(codeRun);
            }

            lastIndex = match.Index + match.Length;
        }

        // Add remaining text after the last match
        if (lastIndex < text.Length && hasInlineFormatting)
        {
            textBlock.Inlines.Add(new Run
            {
                Text = text[lastIndex..]
            });
        }

        // If no inline formatting was found, set Text directly for simplicity
        if (!hasInlineFormatting)
        {
            textBlock.Text = text;
        }

        return textBlock;
    }
}
