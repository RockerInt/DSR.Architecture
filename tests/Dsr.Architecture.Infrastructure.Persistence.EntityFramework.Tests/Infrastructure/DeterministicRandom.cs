using Xunit.Abstractions;

namespace Dsr.Architecture.Infrastructure.Persistence.EntityFramework.Tests.Infrastructure;

/// <summary>
/// Seeded random source for deterministic test data generation (K.2.1).
///
/// All test randomness MUST originate from this class — <c>new Random()</c>,
/// <c>Guid.NewGuid()</c>, <c>DateTime.Now</c> are forbidden in test code.
///
/// On failure, the seed is in the test output. Reproduce the exact sequence:
/// <c>new DeterministicRandom(seed: &lt;logged_seed&gt;)</c>
///
/// Thread-safe: the underlying <see cref="Random"/> instance is guarded by a
/// lock, so a single instance can be shared across parallel test methods
/// within a fixture without corrupting the sequence.
/// </summary>
internal sealed class DeterministicRandom
{
    private readonly Random _random;
    private readonly object _lock = new();

    /// <summary>The seed used to initialize this instance.</summary>
    public int Seed { get; }

    /// <summary>
    /// Creates a new deterministic random source.
    /// </summary>
    /// <param name="seed">
    /// Explicit seed for reproduction. When <c>null</c>, uses
    /// <see cref="Environment.TickCount"/> for a unique-per-run sequence.
    /// </param>
    public DeterministicRandom(int? seed = null)
    {
        Seed = seed ?? Environment.TickCount;
        _random = new Random(Seed);
    }

    // ── Integer ────────────────────────────────────────────────────────

    /// <summary>Returns a non-negative random integer.</summary>
    public int Next()
    {
        lock (_lock) return _random.Next();
    }

    /// <summary>Returns a non-negative random integer less than <paramref name="max"/>.</summary>
    public int Next(int max)
    {
        lock (_lock) return _random.Next(max);
    }

    /// <summary>Returns a random integer in [<paramref name="min"/>, <paramref name="max"/>).</summary>
    public int Next(int min, int max)
    {
        lock (_lock) return _random.Next(min, max);
    }

    // ── Floating point / decimal ───────────────────────────────────────

    /// <summary>Returns a random double in [0.0, 1.0).</summary>
    public double NextDouble()
    {
        lock (_lock) return _random.NextDouble();
    }

    /// <summary>Returns a random decimal in [<paramref name="min"/>, <paramref name="max"/>).</summary>
    public decimal NextDecimal(decimal min, decimal max)
    {
        lock (_lock)
        {
            var range = (double)(max - min);
            return min + (decimal)(_random.NextDouble() * range);
        }
    }

    // ── Boolean ────────────────────────────────────────────────────────

    /// <summary>Returns a random boolean with equal probability.</summary>
    public bool NextBool()
    {
        lock (_lock) return _random.Next(2) == 1;
    }

    // ── String ─────────────────────────────────────────────────────────

    /// <summary>
    /// Returns a random lowercase alphanumeric string of the given length.
    /// Suitable for generating deterministic names, categories, and identifiers.
    /// </summary>
    public string NextString(int length)
    {
        const string chars = "abcdefghijklmnopqrstuvwxyz0123456789";
        lock (_lock)
        {
            var buffer = new char[length];
            for (var i = 0; i < length; i++)
                buffer[i] = chars[_random.Next(chars.Length)];
            return new string(buffer);
        }
    }

    // ── Collection ─────────────────────────────────────────────────────

    /// <summary>Picks a random element from the list.</summary>
    public T Pick<T>(IReadOnlyList<T> items)
    {
        lock (_lock) return items[_random.Next(items.Count)];
    }

    // ── xUnit integration ──────────────────────────────────────────────

    /// <summary>
    /// Logs the seed to xUnit output. Call at the start of every test
    /// method that uses this instance so failures can be reproduced.
    /// </summary>
    public void LogSeed(ITestOutputHelper output)
        => output.WriteLine(
            $"[DeterministicRandom] Seed: {Seed} — reproduce with: new DeterministicRandom(seed: {Seed})");
}
