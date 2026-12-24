using System.Runtime.CompilerServices;

namespace AgentX.Core.Mathematics;

/// <summary>
/// Utility class for vector mathematics operations used throughout the AI component.
/// Provides high-performance, SIMD-friendly implementations of common operations.
/// All methods are static and thread-safe.
/// </summary>
public static class VectorMath
{
    /// <summary>
    /// Computes the cosine similarity between two vectors.
    /// Returns 1.0 for identical vectors, 0.0 for orthogonal vectors, -1.0 for opposite vectors.
    /// Throws if vectors have different dimensions.
    /// </summary>
    /// <param name="a">First vector (read-only span for zero-allocation).</param>
    /// <param name="b">Second vector (read-only span for zero-allocation).</param>
    /// <returns>Cosine similarity in range [-1.0, 1.0]. Returns 0.0 if either vector has zero magnitude.</returns>
    /// <exception cref="ArgumentException">Thrown when vectors have different lengths.</exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    public static float CosineSimilarity(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
    {
        if (a.Length != b.Length)
        {
            throw new ArgumentException(
                $"Vector dimension mismatch: left has {a.Length} dimensions, right has {b.Length} dimensions.",
                nameof(b));
        }

        if (a.Length == 0)
            return 0f;

        double dot = 0;
        double magA = 0;
        double magB = 0;

        // Unrolled loop for better performance (process 4 elements at a time)
        int i = 0;
        int simdLimit = a.Length & ~3; // Round down to nearest multiple of 4

        for (; i < simdLimit; i += 4)
        {
            dot += a[i] * b[i] + a[i + 1] * b[i + 1] + a[i + 2] * b[i + 2] + a[i + 3] * b[i + 3];
            magA += a[i] * a[i] + a[i + 1] * a[i + 1] + a[i + 2] * a[i + 2] + a[i + 3] * a[i + 3];
            magB += b[i] * b[i] + b[i + 1] * b[i + 1] + b[i + 2] * b[i + 2] + b[i + 3] * b[i + 3];
        }

        // Process remaining elements
        for (; i < a.Length; i++)
        {
            dot += a[i] * b[i];
            magA += a[i] * a[i];
            magB += b[i] * b[i];
        }

        double denominator = Math.Sqrt(magA) * Math.Sqrt(magB);
        return denominator > 0f ? (float)(dot / denominator) : 0f;
    }

    /// <summary>
    /// Computes cosine similarity between two float arrays.
    /// Overload for convenience when working with arrays rather than spans.
    /// </summary>
    /// <param name="a">First vector as array.</param>
    /// <param name="b">Second vector as array.</param>
    /// <returns>Cosine similarity in range [-1.0, 1.0]. Returns 0.0 if either vector has zero magnitude.</returns>
    /// <exception cref="ArgumentException">Thrown when vectors have different lengths or are null.</exception>
    public static float CosineSimilarity(float[] a, float[] b)
    {
        if (a is null)
            throw new ArgumentNullException(nameof(a));
        if (b is null)
            throw new ArgumentNullException(nameof(b));

        return CosineSimilarity(new ReadOnlySpan<float>(a), new ReadOnlySpan<float>(b));
    }

    /// <summary>
    /// Clamps a value to the range [0, 1].
    /// Useful for ensuring similarity scores are valid probabilities.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float Clamp01(float value) => Math.Max(0f, Math.Min(1f, value));

    /// <summary>
    /// Clamps a value to the range [0, 1].
    /// Useful for ensuring similarity scores are valid probabilities.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static double Clamp01(double value) => Math.Max(0.0, Math.Min(1.0, value));
}
