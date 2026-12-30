using Microsoft.CodeAnalysis;

namespace DragoAnt.Roslyn.Testing;

internal static class ProcessReferences
{
    /// <summary>The assemblies that the running test was started with: .NET itself and what the test project references.</summary>
    public static IEnumerable<MetadataReference> Read() =>
        ((string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") ?? string.Empty)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(path => MetadataReference.CreateFromFile(path));
}
