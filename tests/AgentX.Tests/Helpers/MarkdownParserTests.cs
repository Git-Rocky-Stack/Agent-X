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
    public void A_numbered_list_keeps_its_numbers()
    {
        MarkdownParser.Parse("1. Open\n2. Save\n10. Close").Select(segment => (segment.Number, segment.Content))
            .Should().Equal(("1.", "Open"), ("2.", "Save"), ("10.", "Close"));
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
