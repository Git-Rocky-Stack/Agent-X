using AgentX.Core.Mathematics;
using FluentAssertions;
using Xunit;

namespace AgentX.Tests.Mathematics;

public sealed class VectorMathTests
{
    [Fact]
    public void CosineSimilarity_IdenticalVectors_ReturnsOne()
    {
        // Arrange
        var a = new float[] { 1.0f, 2.0f, 3.0f };
        var b = new float[] { 1.0f, 2.0f, 3.0f };

        // Act
        var result = VectorMath.CosineSimilarity(a, b);

        // Assert
        result.Should().BeApproximately(1.0f, 0.0001f);
    }

    [Fact]
    public void CosineSimilarity_OrthogonalVectors_ReturnsZero()
    {
        // Arrange
        var a = new float[] { 1.0f, 0.0f, 0.0f };
        var b = new float[] { 0.0f, 1.0f, 0.0f };

        // Act
        var result = VectorMath.CosineSimilarity(a, b);

        // Assert
        result.Should().BeApproximately(0.0f, 0.0001f);
    }

    [Fact]
    public void CosineSimilarity_OppositeVectors_ReturnsNegativeOne()
    {
        // Arrange
        var a = new float[] { 1.0f, 2.0f, 3.0f };
        var b = new float[] { -1.0f, -2.0f, -3.0f };

        // Act
        var result = VectorMath.CosineSimilarity(a, b);

        // Assert
        result.Should().BeApproximately(-1.0f, 0.0001f);
    }

    [Fact]
    public void CosineSimilarity_DifferentDimensions_ThrowsArgumentException()
    {
        // Arrange
        var a = new float[] { 1.0f, 2.0f };
        var b = new float[] { 1.0f, 2.0f, 3.0f };

        // Act & Assert
        Assert.Throws<ArgumentException>(() => VectorMath.CosineSimilarity(a, b));
    }

    [Fact]
    public void CosineSimilarity_EmptyVectors_ReturnsZero()
    {
        // Arrange
        var a = Array.Empty<float>();
        var b = Array.Empty<float>();

        // Act
        var result = VectorMath.CosineSimilarity(a, b);

        // Assert
        result.Should().Be(0.0f);
    }

    [Fact]
    public void Clamp01_ValueAboveRange_ReturnsOne()
    {
        // Act
        var result = VectorMath.Clamp01(1.5f);

        // Assert
        result.Should().Be(1.0f);
    }

    [Fact]
    public void Clamp01_ValueBelowRange_ReturnsZero()
    {
        // Act
        var result = VectorMath.Clamp01(-0.5f);

        // Assert
        result.Should().Be(0.0f);
    }

    [Fact]
    public void Clamp01_ValueInRange_ReturnsSame()
    {
        // Act
        var result = VectorMath.Clamp01(0.5f);

        // Assert
        result.Should().Be(0.5f);
    }
}
