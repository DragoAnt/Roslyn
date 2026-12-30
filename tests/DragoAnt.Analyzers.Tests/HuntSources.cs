using System.Globalization;

namespace DragoAnt.Analyzers.Tests;

/// <summary>What the hunts run over. The nightly hunt sets both variables: other people's code, and other random places every night.</summary>
internal static class HuntSources
{
    /// <summary>This repository, or the folder HUNT_SOURCES names.</summary>
    public static string Root => Environment.GetEnvironmentVariable("HUNT_SOURCES") is { Length: > 0 } named ? named : Repository.Root;

    /// <summary>Zero, or the number in HUNT_SEED: the same number gives the same places again.</summary>
    public static int Seed { get; } = Environment.GetEnvironmentVariable("HUNT_SEED") is { Length: > 0 } seed ? int.Parse(seed, CultureInfo.InvariantCulture) : 0;
}
