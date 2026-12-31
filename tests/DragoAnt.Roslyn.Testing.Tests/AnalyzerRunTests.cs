using System.Collections.Immutable;
using System.Globalization;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace DragoAnt.Roslyn.Testing.Tests;

public sealed class AnalyzerRunTests
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_analyzer_sees_other_projects_properties_and_additional_files()
    {
        var goods = new TestProject("Northwind.Goods") { Files = { ["Goods.cs"] = "public class Goods { public void Pack() { } }" } };
        var orders = new TestProject("Northwind.Orders") { Files = { ["Orders.cs"] = "public class Orders { public Goods Goods = new(); }" }, Projects = { goods } };
        var shop = new TestProject("Northwind.Shop") { Files = { ["/repo/Shop.cs"] = "class Shop { void Sell(Orders orders) => orders.Goods.Pack(); }" }, Projects = { orders, goods } };
        var run = new AnalyzerRun(new Calls()) { BuildProperties = { ["PackageId"] = "Shop" }, AdditionalFiles = { ["/repo/note.txt"] = "hello" }, EditorConfig = { ["calls.sign"] = "!" } };

        var found = await run.RunAsync(shop, Cancel);

        var call = found.Should().ContainSingle().Subject;
        call.Location.GetLineSpan().Path.Should().Be("/repo/Shop.cs");
        call.Properties.Should().BeEquivalentTo(new Dictionary<string, string?>
        {
            ["from"] = "Northwind.Goods", ["metadata"] = "True", ["PackageId"] = "Shop", ["/repo/note.txt"] = "hello", ["sign"] = "!",
        });
    }

    [Fact]
    public async Task Without_anything_from_the_build_the_analyzer_gets_nothing()
    {
        var found = await new AnalyzerRun(new Calls()).RunAsync(new TestProject("Shop") { Files = { ["A.cs"] = "class A { void M() => M(); }" } }, Cancel);

        found.Should().ContainSingle().Which.Properties.Should().BeEquivalentTo(new Dictionary<string, string?> { ["from"] = "Shop", ["metadata"] = "False" });
    }

    [Fact]
    public async Task The_severity_is_the_one_of_a_build()
    {
        var project = new TestProject("Shop")
        {
            Files = { ["A.cs"] = "class A { void M() => M(); }" },
            Options = new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, generalDiagnosticOption: ReportDiagnostic.Error),
        };

        (await new AnalyzerRun(new Calls()).RunAsync(project, Cancel)).Should().ContainSingle().Which.Severity.Should().Be(DiagnosticSeverity.Error);

        var off = new AnalyzerRun(new Calls()) { EditorConfig = { ["dotnet_analyzer_diagnostic.severity"] = "none" } };
        (await off.RunAsync(new TestProject("Shop") { Files = { ["A.cs"] = "class A { void M() => M(); }" } }, Cancel)).Should().BeEmpty();
    }

    [Fact]
    public async Task A_project_that_does_not_compile_fails_and_shows_the_error()
    {
        var broken = new TestProject("Northwind.Goods") { Files = { ["Goods.cs"] = "class Goods : Missing { }" } };

        (await FluentActions.Awaiting(() => new AnalyzerRun(new Calls()).RunAsync(new TestProject("Shop") { Projects = { broken } }, Cancel))
            .Should().ThrowAsync<RoslynTestingException>()).Which.Message.Should().StartWith("The project 'Northwind.Goods' does not compile:").And.Contain("Goods.cs(1,15): error CS0246");
    }

    [Fact]
    public async Task An_exception_of_the_analyzer_fails()
    {
        var project = new TestProject("Shop") { Files = { ["A.cs"] = "class A { void Boom() => Boom(); }" } };

        (await FluentActions.Awaiting(() => new AnalyzerRun(new Calls()).RunAsync(project, Cancel))
            .Should().ThrowAsync<RoslynTestingException>().WithMessage("*AD0001: no Boom")).WithInnerException<InvalidOperationException>();
    }

    private sealed class Calls : DiagnosticAnalyzer
    {
        private static readonly DiagnosticDescriptor Rule = new("NWD001", "Call", "Call of '{0}'", "Tests", DiagnosticSeverity.Warning, isEnabledByDefault: true);

        public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Rule];

        public override void Initialize(AnalysisContext context)
        {
            context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
            context.EnableConcurrentExecution();
            context.RegisterOperationAction(Report, OperationKind.Invocation);
        }

        private static void Report(OperationAnalysisContext context)
        {
            var target = ((IInvocationOperation)context.Operation).TargetMethod;
            if (target.Name == "Boom")
            {
                throw new InvalidOperationException("no Boom");
            }

            var properties = ImmutableDictionary<string, string?>.Empty.Add("from", target.ContainingAssembly.Name)
                .Add("metadata", target.Locations[0].IsInMetadata.ToString(CultureInfo.InvariantCulture));
            if (context.Options.AnalyzerConfigOptionsProvider.GlobalOptions.TryGetValue("build_property.PackageId", out var id))
            {
                properties = properties.Add("PackageId", id);
            }

            if (context.Options.AnalyzerConfigOptionsProvider.GetOptions(context.Operation.Syntax.SyntaxTree).TryGetValue("calls.sign", out var sign))
            {
                properties = properties.Add("sign", sign);
            }

            foreach (var file in context.Options.AdditionalFiles)
            {
                properties = properties.Add(file.Path, file.GetText(context.CancellationToken)!.ToString());
            }

            context.ReportDiagnostic(Diagnostic.Create(Rule, context.Operation.Syntax.GetLocation(), properties, target.Name));
        }
    }
}
