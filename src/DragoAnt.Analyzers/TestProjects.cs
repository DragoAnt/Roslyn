using System;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace DragoAnt.Analyzers;

/// <summary>Whether a compilation is a test project: it references a test framework.</summary>
internal static class TestProjects
{
    private static readonly ImmutableArray<string> Frameworks = ImmutableArray.Create("xunit.", "nunit.framework", "Microsoft.VisualStudio.TestPlatform.TestFramework", "MSTest.", "TUnit.");

    public static bool Contain(Compilation compilation) =>
        compilation.ReferencedAssemblyNames.Any(assembly => Frameworks.Any(start => assembly.Name.StartsWith(start, StringComparison.OrdinalIgnoreCase)));
}
