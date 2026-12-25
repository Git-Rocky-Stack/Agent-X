using AgentX.Core.Search.Models;
using AgentX.Core.Services.Search;
using FluentAssertions;
using Xunit;

namespace AgentX.Tests.Services.Search;

public class WebCitationTests
{
    [Fact]
    public void WebCitation_DefaultValues_AreEmptyStrings()
    {
        var citation = new WebCitation();

        citation.Title.Should().BeEmpty();
        citation.Url.Should().BeEmpty();
        citation.Snippet.Should().BeEmpty();
        citation.Source.Should().Be(WebCitationSource.Vault); // default enum value
        citation.DocumentName.Should().BeNull();
    }

    [Fact]
    public void WebCitation_InitValues_AreSetCorrectly()
    {
        var citation = new WebCitation
        {
            Title = "Research Paper",
            Url = "https://arxiv.org/abs/1234",
            Snippet = "Key finding about...",
            Source = WebCitationSource.Web,
            DocumentName = null
        };

        citation.Title.Should().Be("Research Paper");
        citation.Url.Should().Be("https://arxiv.org/abs/1234");
        citation.Snippet.Should().Be("Key finding about...");
        citation.Source.Should().Be(WebCitationSource.Web);
        citation.DocumentName.Should().BeNull();
    }

    [Fact]
    public void WebCitation_VaultSource_CanReferenceDocument()
    {
        var citation = new WebCitation
        {
            Title = "Internal Document",
            Url = @"C:\Users\Docs\report.pdf",
            Snippet = "Summary of findings...",
            Source = WebCitationSource.Vault,
            DocumentName = "report.pdf"
        };

        citation.Source.Should().Be(WebCitationSource.Vault);
        citation.DocumentName.Should().Be("report.pdf");
    }

    [Fact]
    public void WebCitationSource_Enum_HasExpectedValues()
    {
        Enum.GetNames<WebCitationSource>().Should().Contain(["Vault", "Web"]);
    }
}
