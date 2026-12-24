using AgentX.Core.Search;
using FluentAssertions;
using Xunit;

namespace AgentX.Tests.Search;

/// <summary>
/// A small model finds the right passage and then writes the wrong number behind the sentence. The
/// sentences here are what the built-in model wrote about a lease with numbered clauses.
/// </summary>
public sealed class CitationCheckTests
{
    private static readonly IReadOnlyList<RagContextChunk> Passages =
    [
        Passage("Ines asked whether we can leave Harbour Street early. Tomas will read the lease before the next meeting and find out what it would cost."),
        Passage("8. Deposit\nThe Tenant has paid a deposit of 12,600 euros. The Landlord returns it within thirty days of the end of the term."),
        Passage("24. Break option\nThe Tenant may end this Lease on 30 June 2027 by giving the Landlord at least six\nmonths written notice. "
            + "When it does so, the Tenant pays the Landlord a sum equal\nto three months rent, which is 12,600 euros."),
    ];

    [Theory]
    // The number of the clause, not of the passage.
    [InlineData("The Tenant may end the Lease on 30 June 2027 by giving the Landlord at least six months written notice [24].",
                "The Tenant may end the Lease on 30 June 2027 by giving the Landlord at least six months written notice [3].")]
    // The first passage, whatever it says.
    [InlineData("According to the lease agreement [1], if the Tenant gives the Landlord at least six months' written notice, they can end the Lease on 30 June 2027.",
                "According to the lease agreement [3], if the Tenant gives the Landlord at least six months' written notice, they can end the Lease on 30 June 2027.")]
    // Behind the full stop.
    [InlineData("They pay the Landlord a sum equal to three months rent, which is 12,600 euros. [1]",
                "They pay the Landlord a sum equal to three months rent, which is 12,600 euros. [3]")]
    // Two numbers that turn out to be one passage.
    [InlineData("The Tenant pays the Landlord a sum equal to three months rent, which is 12,600 euros [24][3].",
                "The Tenant pays the Landlord a sum equal to three months rent, which is 12,600 euros [3].")]
    public void WrongNumber_BecomesThePassageThatSaysIt(string written, string expected) =>
        CitationCheck.Correct(written, Passages).Should().Be(expected);

    [Theory]
    [InlineData("The Tenant may end this Lease on 30 June 2027 with six months written notice [3].")]
    [InlineData("Ines asked whether we can leave Harbour Street early [1], and the Landlord returns the deposit within thirty days of the end of the term [2].")]
    // Nothing in the passages speaks for another number.
    [InlineData("The studio should talk to a lawyer before anybody signs anything [1].")]
    [InlineData("Der Mieter kann den Mietvertrag am Ende des Halbjahres vorzeitig beenden [3].")]
    // Too short to tell, and not citations.
    [InlineData("Yes [1].")]
    [InlineData("Read the Tenant's Landlord notice from months[7] of the written lease.")]
    [InlineData("The answer has no citations.\n\nNone at all.")]
    [InlineData("")]
    public void EverythingElse_StaysAsWritten(string written) =>
        CitationCheck.Correct(written, Passages).Should().Be(written);

    [Fact]
    public void EverySentence_IsCheckedOnItsOwn()
    {
        const string written = "The Tenant has paid a deposit of 12,600 euros [3].\n\n"
            + "- The Tenant may end this Lease on 30 June 2027 [2]. The Tenant gives six months written notice to the Landlord [3].";

        CitationCheck.Correct(written, Passages).Should().Be(
            "The Tenant has paid a deposit of 12,600 euros [2].\n\n"
            + "- The Tenant may end this Lease on 30 June 2027 [3]. The Tenant gives six months written notice to the Landlord [3].");
    }

    [Fact]
    public void WithoutPassages_NothingChanges() =>
        CitationCheck.Correct("It says so [1].", []).Should().Be("It says so [1].");

    private static RagContextChunk Passage(string text) => new() { ChunkText = text };
}
