using Microsoft.CodeAnalysis;

namespace DragoAnt.Roslyn.Testing;

/// <summary>What <see cref="RuleHunt"/> does to the source before the run, and what must hold after the fix.</summary>
public sealed class RuleHuntOptions
{
    /// <summary>The name of the source in a failure message. The random numbers start from it, so every run finds the same places again.</summary>
    public string? File { get; init; }

    /// <summary>Another number gives the same file other random places.</summary>
    public int Seed { get; init; }

    /// <summary>Changes the source before the run, for example with <see cref="RuleHunt.Salt"/>.</summary>
    public Func<string, Random, string>? Change { get; init; }

    /// <summary>What the source is compiled against. Without it: the assemblies of the running test.</summary>
    public IReadOnlyList<MetadataReference>? References { get; init; }

    /// <summary>The fix leaves every token and every directive as it was, in the same order. For rules about comments and layout.</summary>
    public bool SameTokens { get; init; }

    /// <summary>The fix brings no compiler error: no error id is there more often than before.</summary>
    public bool NoNewErrors { get; init; }

    /// <summary>After the fix the rule reports nothing.</summary>
    public bool NothingLeft { get; init; }

    /// <summary>An own check of the source before and after the fix. It fails by throwing, so every assertion library works.</summary>
    public Action<string, string>? Check { get; init; }

    /// <summary>How long one pass of the rule or of the fix may take before it counts as hanging. One minute without it.</summary>
    public TimeSpan Timeout { get; init; } = TimeSpan.FromMinutes(1);
}
