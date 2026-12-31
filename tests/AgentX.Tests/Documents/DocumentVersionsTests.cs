using AgentX.Core.Data.Entities;
using AgentX.Core.Documents;
using FluentAssertions;
using Xunit;

namespace AgentX.Tests.Documents;

public sealed class DocumentVersionsTests
{
    [Fact]
    public void AChangedDocument_RemembersWhatItWas()
    {
        var document = new DocumentEntity { ContentHash = "A" };

        DocumentVersions.SetContentHash(document, "A");
        document.EarlierHashes.Should().BeNull("nothing changed");

        DocumentVersions.SetContentHash(document, "B");
        DocumentVersions.SetContentHash(document, "C");

        document.ContentHash.Should().Be("C");
        document.EarlierHashes.Should().Be("A,B");
    }

    [Fact]
    public void ADocumentChangedBack_DoesNotCallItsOwnContentEarlier()
    {
        var document = new DocumentEntity { ContentHash = "A" };

        DocumentVersions.SetContentHash(document, "B");
        DocumentVersions.SetContentHash(document, "A");

        document.ContentHash.Should().Be("A");
        document.EarlierHashes.Should().Be("B");
    }

    [Fact]
    public void AFileSavedVeryOften_KeepsTheFirstAndTheLatestVersions()
    {
        var document = new DocumentEntity { ContentHash = "0" };
        for (var i = 1; i <= 200; i++)
        {
            DocumentVersions.SetContentHash(document, i.ToString());
        }

        var earlier = DocumentVersions.EarlierHashesOf(document.EarlierHashes);
        earlier.Should().HaveCount(DocumentVersions.Limit);
        earlier.First().Should().Be("0", "the other computers most likely received that one");
        earlier.Last().Should().Be("199");
    }

    [Fact]
    public void ADocumentWithoutAContent_HasNoEarlierVersion()
    {
        var document = new DocumentEntity { ContentHash = "" };

        DocumentVersions.SetContentHash(document, "A");

        document.EarlierHashes.Should().BeNull();
    }
}
