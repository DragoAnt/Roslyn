using System.Globalization;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Testing;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Testing;

namespace DragoAnt.Analyzers.Tests;

/// <summary>Runs a rule without a fix over a source with <c>{|DA0000:marks|}</c>.</summary>
internal static class RuleTest<TAnalyzer>
    where TAnalyzer : DiagnosticAnalyzer, new()
{
    public static Task VerifyAsync(string source, params (string Path, string Content)[] settings)
    {
        var test = new CSharpCodeFixTest<TAnalyzer, EmptyCodeFixProvider, DefaultVerifier> 
        {
            TestCode = source,
            ReferenceAssemblies = ReferenceAssemblies.Net.Net90,

            // WHY: that check puts a pragma without a reason above the code, and DA0002 reports it.
            TestBehaviors = TestBehaviors.SkipSuppressionCheck,
        };
        test.SolutionTransforms.Add((solution, project) =>
            solution.WithProjectParseOptions(project, ((CSharpParseOptions)solution.GetProject(project)!.ParseOptions!).WithLanguageVersion(LanguageVersion.Latest)));
        foreach (var (path, content) in settings)
        {
            test.TestState.AnalyzerConfigFiles.Add((path, content));
        }

        return test.RunAsync(TestContext.Current.CancellationToken);
    }

    /// <summary>The message of the only finding.</summary>
    public static async Task<string> MessageAsync(string source)
    {
        var references = await ReferenceAssemblies.Net.Net90.ResolveAsync(LanguageNames.CSharp, TestContext.Current.CancellationToken);
        var found = await CSharpCompilation.Create("test", [CSharpSyntaxTree.ParseText(source)], references)
            .WithAnalyzers([new TAnalyzer()])
            .GetAnalyzerDiagnosticsAsync(TestContext.Current.CancellationToken);
        return Assert.Single(found).GetMessage(CultureInfo.InvariantCulture);
    }
}
