using AgentX.App.Helpers;
using FluentAssertions;
using Xunit;

namespace AgentX.Tests.Helpers;

public class CodeTokenizerTests
{
    public static TheoryData<string> LanguageNames() =>
    [
        "csharp", "cs", "c#", "python", "py", "javascript", "js", "jsx", "typescript", "ts", "tsx", "sql", "json",
        "html", "xml", "xaml", "svg", "rust", "rs", "go", "golang", "java", "kotlin", "bash", "sh", "shell", "zsh",
        "powershell", "yaml", "yml", "css", "scss", "cpp", "c", "c++",
    ];

    [Theory]
    [MemberData(nameof(LanguageNames))]
    public void The_parts_put_together_are_the_code_again(string language)
    {
        const string code = """
            // note 1
            # note 2
            <a href="x">y</a> { "key": 'value', n: -1.5e3 }
            SELECT f(x) FROM t WHERE a = 'b' -- c
            /* open
               ended */ "never closed
            """;

        CodeTokenizer.IsSupported(language).Should().BeTrue();
        string.Concat(CodeTokenizer.Split(code, language).Select(token => token.Text)).Should().Be(code);
    }

    [Fact]
    public void Code_is_split_into_words_of_the_language_values_and_signs()
    {
        var tokens = CodeTokenizer.Split("return Limit(\"a\", 4);", "csharp");

        tokens.Should().ContainInOrder(
            new CodeToken("return", CodePart.Keyword),
            new CodeToken("\"a\"", CodePart.String),
            new CodeToken("4", CodePart.Number));
    }

    [Fact]
    public void What_stands_in_a_comment_or_a_text_is_not_split_further()
    {
        CodeTokenizer.Split("// return 4", "csharp").Should().Equal(new CodeToken("// return 4", CodePart.Comment));
        CodeTokenizer.Split("\"return 4\"", "csharp").Should().Equal(new CodeToken("\"return 4\"", CodePart.String));
    }

    [Theory]
    [InlineData("brainfuck")]
    [InlineData("")]
    [InlineData(null)]
    public void Code_in_an_unknown_language_is_one_plain_part(string? language)
    {
        CodeTokenizer.IsSupported(language).Should().BeFalse();
        CodeTokenizer.Split("return 4", language).Should().Equal(new CodeToken("return 4", CodePart.Text));
    }

    [Fact]
    public void Nothing_has_no_parts() => CodeTokenizer.Split(string.Empty, "csharp").Should().BeEmpty();
}
