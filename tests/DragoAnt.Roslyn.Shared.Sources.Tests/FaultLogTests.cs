using System.Collections.Immutable;
using System.Globalization;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace DragoAnt.Roslyn.Shared.Tests;

public sealed class FaultLogTests
{
    [Fact]
    public async Task ManyFaults_AreOneDiagnostic_ThatNamesTheFirstInTheOrderOfTheFiles()
    {
        var (diagnostics, _) = await RunAsync(
            ("/repo/src/Orders.cs", "class Orders { void M(int bad) { M(1); M(2); } }"),
            ("/repo/src/Cart.cs", "class Cart {\n  void M() { }\n  void N() { M(); } }"));

        var fault = diagnostics.Should().ContainSingle().Subject;
        fault.Id.Should().Be("NWD900");
        fault.Location.Should().Be(Location.None);
        fault.GetMessage(CultureInfo.InvariantCulture).Should()
            .Be("4 faults, the first: src/Cart.cs(3): InvalidOperationException while reading a call: no M in line one, line two");
    }

    [Fact]
    public async Task WithoutAFault_NothingIsReported()
    {
        var (diagnostics, log) = await RunAsync(("/repo/Cart.cs", "class Cart { }"));

        diagnostics.Should().BeEmpty();
        log.Count.Should().Be(0);
        log.GetFaults().Should().BeEmpty();
    }

    [Fact]
    public async Task AFaultOutsideTheRoot_NamesOnlyTheFile()
    {
        var (_, log) = await RunAsync(("/packages/Shared.cs", "class Shared { void bad() { } }"));

        var fault = log.GetFaults().Should().ContainSingle().Subject;
        fault.File.Should().Be("Shared.cs");
        fault.Line.Should().Be(1);
        fault.Message.Should().Be("FormatException while reading a member: bad");
    }

    [Fact]
    public async Task OnlyTheFirstHundredAreKept_AndAllAreCounted()
    {
        var calls = string.Concat(Enumerable.Range(0, 250).Select(_ => "M();\n"));

        var (diagnostics, log) = await RunAsync(("/repo/Cart.cs", $"class Cart {{ void M() {{\n{calls} }} }}"));

        log.Count.Should().Be(250);
        log.GetFaults().Select(f => f.Line).Should().Equal(Enumerable.Range(2, 100));
        diagnostics.Should().ContainSingle().Which.GetMessage(CultureInfo.InvariantCulture).Should().StartWith("250 faults, the first: Cart.cs(2)");
    }

    [Fact]
    public void Try_SaysWhetherTheActionWorked()
    {
        var log = new FaultLog();

        log.Try("the document", () => { }).Should().BeTrue();
        log.Try("the document", () => throw new FormatException("half")).Should().BeFalse();

        log.GetFaults().Should().ContainSingle().Which.ToString().Should().Be("FormatException while reading the document: half");
    }

    [Fact]
    public void Cancellation_IsNoFault()
    {
        var log = new FaultLog();

        FluentActions.Invoking(() => log.Try("the document", () => throw new OperationCanceledException())).Should().Throw<OperationCanceledException>();
        FluentActions.Invoking(() => log.Guard<int>("a number", _ => null, _ => throw new TaskCanceledException())(1)).Should().Throw<OperationCanceledException>();

        log.Count.Should().Be(0);
    }

    private static async Task<(ImmutableArray<Diagnostic> Diagnostics, FaultLog Log)> RunAsync(params (string Path, string Source)[] files)
    {
        var compilation = TestCompilation.Create(files.Select(file => CSharpSyntaxTree.ParseText(file.Source, path: file.Path)));
        var analyzer = new FailingCollector();
        var diagnostics = await compilation.WithAnalyzers([analyzer]).GetAnalyzerDiagnosticsAsync(TestContext.Current.CancellationToken);
        return (diagnostics, analyzer.Log);
    }

    [DiagnosticAnalyzer(LanguageNames.CSharp)]
    private sealed class FailingCollector : DiagnosticAnalyzer
    {
        private static readonly DiagnosticDescriptor Rule = new(
            "NWD900", "The collector failed", "{0} faults, the first: {1}", "Tests", DiagnosticSeverity.Warning, isEnabledByDefault: true, customTags: WellKnownDiagnosticTags.CompilationEnd);

        public FaultLog Log { get; } = new("/repo");

        public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Rule];

        public override void Initialize(AnalysisContext context)
        {
            context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
            context.EnableConcurrentExecution();
            context.RegisterCompilationStartAction(start =>
            {
                start.RegisterOperationAction(Log.GuardOperation("a call", c => throw new InvalidOperationException($"no {((IInvocationOperation)c.Operation).TargetMethod.Name} in line one,\r\n line two")), OperationKind.Invocation);
                start.RegisterSymbolAction(Log.GuardSymbol("a member", c => ThrowWhenBad(c.Symbol)), SymbolKind.Method, SymbolKind.Parameter);
                start.RegisterCompilationEndAction(end => Log.Report(end, Rule));
            });
        }

        private static void ThrowWhenBad(ISymbol symbol)
        {
            if (symbol.Name == "bad")
            {
                throw new FormatException(symbol.Name);
            }
        }
    }
}
