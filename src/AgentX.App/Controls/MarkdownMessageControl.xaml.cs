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
using Windows.UI.Text;

namespace AgentX.App.Controls;

/// <summary>
/// A UserControl that renders a list of <see cref="MarkdownSegment"/> instances
/// into rich visual elements: code blocks with copy buttons, headings, list items,
/// and text with strong, emphasized and code stretches.
///
/// It is drawn inside a display, so every ink here is a display ink.
/// </summary>
public sealed partial class MarkdownMessageControl : UserControl
{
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

    // -- Property change callback --

    private static void OnSegmentsChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is MarkdownMessageControl control)
        {
            control.RenderSegments();
        }
    }

    // -- Segment rendering --

    /// <summary>The segments that stand in the panel, one element each.</summary>
    private List<MarkdownSegment> _drawn = [];

    /// <summary>
    /// Draws the segments from the first one that changed. An answer that is being written changes
    /// with every token, but only at its end: the blocks above stay, with what is selected in them.
    /// </summary>
    private void RenderSegments()
    {
        var segments = Segments ?? [];
        var kept = MarkdownParser.CountUnchanged(_drawn, segments);
        while (ContentPanel.Children.Count > kept)
        {
            ContentPanel.Children.RemoveAt(ContentPanel.Children.Count - 1);
        }

        var previous = kept > 0 ? segments[kept - 1] : null;
        foreach (var segment in segments.Skip(kept))
        {
            FrameworkElement element = segment.Type switch
            {
                SegmentType.CodeBlock => CreateCodeBlock(segment),
                SegmentType.Heading => CreateHeading(segment),
                SegmentType.ListItem => CreateListItem(segment),
                _ => CreateTextBlock(segment)
            };

            element.Margin = new Thickness(element.Margin.Left, SpaceBetween(previous, segment), 0, 0);
            ContentPanel.Children.Add(element);
            previous = segment;
        }

        _drawn = segments;
    }

    /// <summary>
    /// The space above a block. Lines of one list stand close together, a list belongs to the
    /// paragraph before it, and a heading keeps its distance from what came before, except from
    /// the heading it stands under.
    /// </summary>
    private static double SpaceBetween(MarkdownSegment? previous, MarkdownSegment current) => (previous?.Type, current.Type) switch
    {
        (null, _) => 0,
        (SegmentType.Heading, SegmentType.Heading) => 12,
        (_, SegmentType.Heading) => IsMainHeading(current) ? 28 : 20,
        (SegmentType.ListItem, SegmentType.ListItem) => 4,
        (SegmentType.Heading, _) or (_, SegmentType.ListItem) => 8,
        _ => 12
    };

    // -- Code block rendering --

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

        var copyButton = new CopyButton
        {
            Content = App.GetService<ILocalizationService>().GetString("Chat_CodeCopy"),
            Text = segment.Content,
            Style = (Style)Application.Current.Resources["MessageActionButtonStyle"],
            VerticalAlignment = VerticalAlignment.Center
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

        if (CodeTokenizer.IsSupported(segment.Language))
        {
            var richBlock = new RichTextBlock
            {
                FontFamily = (FontFamily)Application.Current.Resources["FontMono"],
                FontSize = 13,
                TextWrapping = TextWrapping.NoWrap,
                IsTextSelectionEnabled = true,
                LineHeight = 20
            };

            var paragraph = new Paragraph();
            foreach (var token in CodeTokenizer.Split(segment.Content, segment.Language))
            {
                paragraph.Inlines.Add(new Run
                {
                    Text = token.Text,
                    Foreground = ThemeResources.Brush(InkOf(token.Part))
                });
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
    /// Four inks for code: the language's own words are bright, values amber, notes and signs dim,
    /// and everything else is the ordinary cyan of a display.
    /// </summary>
    private static string InkOf(CodePart part) => part switch
    {
        CodePart.Keyword => "LcdBrightBrush",
        CodePart.String or CodePart.Number => "LcdAmberBrush",
        CodePart.Comment or CodePart.Operator => "WellTextSecondaryBrush",
        _ => "WellTextBrush",
    };

    // -- Heading rendering --

    /// <summary>Two sizes are enough inside a reply: the headings of its parts, and those below them.</summary>
    private static bool IsMainHeading(MarkdownSegment heading) => heading.Level <= 2;

    private static FrameworkElement CreateHeading(MarkdownSegment segment)
    {
        return new TextBlock
        {
            Text = segment.Content,
            Style = (Style)Application.Current.Resources["StreamStyle"],
            FontSize = IsMainHeading(segment) ? 18 : 15,
            FontWeight = FontWeights.SemiBold,
            Foreground = ThemeResources.Brush("LcdPhosphorBrush"),
            TextWrapping = TextWrapping.Wrap
        };
    }

    // -- List item rendering --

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

    // -- Plain text rendering --

    private static FrameworkElement CreateTextBlock(MarkdownSegment segment)
    {
        return CreateInlineFormattedText(segment.Content);
    }

    /// <summary>A line of text with its strong, emphasized and code stretches set apart.</summary>
    private static TextBlock CreateInlineFormattedText(string text)
    {
        var textBlock = new TextBlock
        {
            Style = (Style)Application.Current.Resources["StreamStyle"],
            TextWrapping = TextWrapping.Wrap,
            IsTextSelectionEnabled = true,
        };

        foreach (var (stretch, style) in InlineMarkdown.Parse(text))
        {
            var run = new Run { Text = stretch };
            switch (style)
            {
                case InlineStyle.Strong:
                    run.FontWeight = FontWeights.Bold;
                    break;
                case InlineStyle.Emphasis:
                    run.FontStyle = FontStyle.Italic;
                    break;
                case InlineStyle.Code:
                    // A Run has no background of its own, so the brightest ink sets it apart
                    run.Foreground = ThemeResources.Brush("LcdHotBrush");
                    break;
            }

            textBlock.Inlines.Add(run);
        }

        return textBlock;
    }
}
