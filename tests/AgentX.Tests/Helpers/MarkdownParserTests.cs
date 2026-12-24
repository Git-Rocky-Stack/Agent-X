using AgentX.App.Helpers;
using FluentAssertions;
using Xunit;

namespace AgentX.Tests.Helpers;

public sealed class MarkdownParserTests
{
    [Fact]
    public void Blank_lines_part_the_blocks_and_are_not_kept()
    {
        var segments = MarkdownParser.Parse("First.\n\nSecond,\nsame paragraph.\n\n- One\n- Two\n\nLast.\n");

        segments.Select(segment => (segment.Type, segment.Content.ReplaceLineEndings("\n"))).Should().Equal(
            (SegmentType.Text, "First."),
            (SegmentType.Text, "Second,\nsame paragraph."),
            (SegmentType.ListItem, "One"),
            (SegmentType.ListItem, "Two"),
            (SegmentType.Text, "Last."));
    }

    [Fact]
    public void While_an_answer_grows_only_its_last_block_is_drawn_again()
    {
        const string answer = "# Report\n\nFirst paragraph.\n\n- One\n- Two\n\n```cs\nvar a = 1;\n```\n\nLast paragraph.";
        var drawn = MarkdownParser.Parse(answer);

        MarkdownParser.CountUnchanged(drawn, MarkdownParser.Parse(answer + " It goes on.")).Should().Be(drawn.Count - 1);
        MarkdownParser.CountUnchanged(drawn, MarkdownParser.Parse(answer + "\n\nAnother.")).Should().Be(drawn.Count);
        MarkdownParser.CountUnchanged(drawn, MarkdownParser.Parse("# Report\n\nAnother answer.")).Should().Be(1);
        MarkdownParser.CountUnchanged(drawn, []).Should().Be(0);
        MarkdownParser.CountUnchanged([], drawn).Should().Be(0);
    }

    [Fact]
    public void A_block_of_another_kind_with_the_same_words_is_drawn_again()
    {
        MarkdownParser.CountUnchanged(MarkdownParser.Parse("# Plan"), MarkdownParser.Parse("## Plan")).Should().Be(0);
        MarkdownParser.CountUnchanged(MarkdownParser.Parse("- Plan"), MarkdownParser.Parse("1. Plan")).Should().Be(0);
    }

    [Fact]
    public void A_numbered_list_keeps_its_numbers()
    {
        MarkdownParser.Parse("1. Open\n2. Save\n10. Close").Select(segment => (segment.Number, segment.Content))
            .Should().Equal(("1.", "Open"), ("2.", "Save"), ("10.", "Close"));
    }

    [Fact]
    public void A_heading_keeps_its_level()
    {
        MarkdownParser.Parse("# Report\n## Round 1\n### Facts\n#### Detail\n#5 is not a heading")
            .Select(segment => (segment.Type, segment.Level, segment.Content))
            .Should().Equal(
                (SegmentType.Heading, 1, "Report"),
                (SegmentType.Heading, 2, "Round 1"),
                (SegmentType.Heading, 3, "Facts"),
                (SegmentType.Heading, 4, "Detail"),
                (SegmentType.Text, 0, "#5 is not a heading"));
    }

    [Fact]
    public void A_nested_list_keeps_its_levels()
    {
        MarkdownParser.Parse("- Outer\n  - Inner\n    1. Innermost\n          - Deeper still")
            .Select(segment => (segment.Number, segment.Level))
            .Should().Equal((null, 0), (null, 1), ("1.", 2), (null, 2));
    }

    [Fact]
    public void Code_is_left_as_it_was_written()
    {
        var segments = MarkdownParser.Parse("Run:\n\n```csharp\nvar a = 1;\n\n- not a list\n```\n\nDone.");

        segments.Select(segment => segment.Type).Should()
            .Equal(SegmentType.Text, SegmentType.CodeBlock, SegmentType.Text);
        segments[1].Language.Should().Be("csharp");
        segments[1].Content.Should().Be("var a = 1;\n\n- not a list");
    }
}
