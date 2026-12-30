using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace DragoAnt.Roslyn.Testing.Tests;

public sealed partial class DocSnippetTests
{
    /// <summary>What a reader has: the usings of a test project, and an own rule, fix and generator.</summary>
    private const string Reader = """
        global using System; global using System.IO; global using System.Linq; global using System.Threading.Tasks; global using Xunit;
        global using DragoAnt.Roslyn.Testing; global using Microsoft.CodeAnalysis; global using Microsoft.CodeAnalysis.CSharp;
        class MyAnalyzer : Microsoft.CodeAnalysis.Diagnostics.DiagnosticAnalyzer
        {
            public override System.Collections.Immutable.ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [];
            public override void Initialize(Microsoft.CodeAnalysis.Diagnostics.AnalysisContext context) { }
        }
        class MyFix : Microsoft.CodeAnalysis.CodeFixes.CodeFixProvider
        {
            public override System.Collections.Immutable.ImmutableArray<string> FixableDiagnosticIds => [];
            public override Task RegisterCodeFixesAsync(Microsoft.CodeAnalysis.CodeFixes.CodeFixContext context) => Task.CompletedTask;
        }
        class MyGenerator : IIncrementalGenerator { public void Initialize(IncrementalGeneratorInitializationContext context) { } }
        """;

    [Theory]
    [InlineData("docs/testing.md", 2)]
    [InlineData("src/DragoAnt.Roslyn.Testing/package.readme.md", 3)]
    public void Every_example_compiles(string document, int examples)
    {
        var blocks = Fence().Matches(File.ReadAllText(Path.Combine(Root(), document))).Select(match => match.Groups[1].Value).ToList();
        blocks.Should().HaveCount(examples);

        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator).Select(path => MetadataReference.CreateFromFile(path));
        CSharpCompilation.Create("Reader", blocks.Prepend(Reader).Select(code => CSharpSyntaxTree.ParseText(code)), references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary))
            .GetDiagnostics().Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).Should().BeEmpty();
    }

    private static string Root()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(folder.FullName, "DragoAnt.Roslyn.slnx")))
        {
            folder = folder.Parent ?? throw new InvalidOperationException("The tests run outside the repository.");
        }

        return folder.FullName;
    }

    [GeneratedRegex(@"```csharp\r?\n(.*?)```", RegexOptions.Singleline)]
    private static partial Regex Fence();
}
