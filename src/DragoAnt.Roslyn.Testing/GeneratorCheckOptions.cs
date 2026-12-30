using Microsoft.CodeAnalysis;

namespace DragoAnt.Roslyn.Testing;

/// <summary>How <see cref="GeneratorCheck"/> runs the generator, and what it allows.</summary>
public sealed class GeneratorCheckOptions
{
    /// <summary>An edit that must not matter to the steps. Without it: a comment at the end of every file.</summary>
    public Func<Compilation, Compilation>? Edit { get; init; }

    /// <summary>Gives the driver additional files or options before the first run.</summary>
    public Func<GeneratorDriver, GeneratorDriver>? Configure { get; init; }

    /// <summary>The generator may report an error diagnostic. For a test of that error; the code must still compile.</summary>
    public bool AllowErrorDiagnostics { get; init; }
}
