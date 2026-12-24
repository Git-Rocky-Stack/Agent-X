using AgentX.Core.Services.Collections;
using FluentAssertions;
using Xunit;

namespace AgentX.Tests.Services.Collections;

public sealed class CollectionSetTests
{
    [Fact]
    public void Sets_of_the_same_collections_are_equal_whatever_the_order()
    {
        CollectionSet.Of(12, 4, 4).Should().Be(CollectionSet.Of(4, 12));
        CollectionSet.Of(12, 4)!.GetHashCode().Should().Be(CollectionSet.Of(4, 12)!.GetHashCode());
        CollectionSet.Of(4).Should().NotBe(CollectionSet.Of(4, 12));
        CollectionSet.Of(12, 4, 4)!.Ids.Should().Equal(4, 12);
    }

    [Fact]
    public void There_is_no_empty_set()
    {
        CollectionSet.Of().Should().BeNull();
        CollectionSet.Parse(null).Should().BeNull();
        CollectionSet.Parse(" , ,x,-3,0").Should().BeNull();
    }

    [Theory]
    [InlineData("42", "42")]
    [InlineData("12, 4,4,nonsense", "4,12")]
    public void What_is_stored_is_read_back(string stored, string expected)
    {
        var set = CollectionSet.Parse(stored);

        set!.ToString().Should().Be(expected);
        CollectionSet.Parse(set.ToString()).Should().Be(set);
    }
}
