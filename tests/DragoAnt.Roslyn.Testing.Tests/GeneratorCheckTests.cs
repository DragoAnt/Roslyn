using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace DragoAnt.Roslyn.Testing.Tests;

public sealed class GeneratorCheckTests
{
    private const string Step = "Names";

    private static readonly CSharpCompilation Shop = CSharpCompilation.Create(
        "Shop",
        [CSharpSyntaxTree.ParseText("class Cart { }", new CSharpParseOptions(LanguageVersion.CSharp12), "Cart.cs"), CSharpSyntaxTree.ParseText("class Item { }", new CSharpParseOptions(LanguageVersion.CSharp12), "Item.cs")],
        [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
        new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

    [Fact]
    public void A_generator_that_keeps_values_passes_and_shows_its_sources()
    {
        var result = GeneratorCheck.Run(new Classes<string>((node, _) => node.Identifier.ValueText), Shop, [Step]);

        result.GeneratedTrees.Should().HaveCount(2);
    }

    [Fact]
    public void A_step_that_never_ran_fails_and_names_the_steps_that_did()
    {
        var generator = new Classes<string>((node, _) => node.Identifier.ValueText);

        Fails(generator, Shop, ["Typo"]).Message.Should().StartWith("The step 'Typo' gave no output, so nothing was checked.").And.Contain("Steps that ran: ").And.Contain(Step);
        Fails(generator, Shop.RemoveAllSyntaxTrees().AddSyntaxTrees(CSharpSyntaxTree.ParseText("enum E { }")), [Step]).Message.Should().Contain("gave no output");
        FluentActions.Invoking(() => GeneratorCheck.Run(generator, Shop, [])).Should().Throw<ArgumentException>();
        FluentActions.Invoking(() => GeneratorCheck.Run(generator, Shop, [Step], new GeneratorCheckOptions { Edit = same => same })).Should().Throw<ArgumentException>();
    }

    [Fact]
    public void An_output_that_does_not_compare_by_value_fails() =>
        Fails(new Classes<ImmutableArray<string>>((node, _) => [node.Identifier.ValueText]), Shop, [Step]).Message
            .Should().StartWith("The step 'Names' is not cached: 2 of 2 outputs are not the same");

    [Fact]
    public void An_output_that_is_made_again_after_every_edit_fails()
    {
        Fails(new Joined(), Shop, [Step]).Message.Should().StartWith("An output of the generator is made again after an edit that does not matter: SourceOutput is Modified.");

        var edit = new GeneratorCheckOptions { Edit = all => all.AddSyntaxTrees(CSharpSyntaxTree.ParseText("enum E { }", new CSharpParseOptions(LanguageVersion.CSharp12))) };
        GeneratorCheck.Run(new Joined(), Shop, [Step], edit).GeneratedTrees.Should().ContainSingle();
    }

    [Fact]
    public void An_own_edit_replaces_the_comment()
    {
        var generator = new Classes<string>((node, _) => node.ToString());
        GeneratorCheck.Run(generator, Shop, [Step]);

        FluentActions.Invoking(() => GeneratorCheck.Run(generator, Shop, [Step], new GeneratorCheckOptions
            {
                Edit = all => all.ReplaceSyntaxTree(all.SyntaxTrees.Last(), all.SyntaxTrees.Last().WithChangedText(SourceText.From("class Item { int F; }"))),
            }))
            .Should().Throw<RoslynTestingException>().WithMessage("*1 of 2 outputs*");
    }

    [Fact]
    public void A_node_symbol_compilation_or_location_in_an_output_fails()
    {
        Fails(new Classes<Model>((node, _) => new Model("x", [new Part(node)])), Shop, [Step]).Message
            .Should().StartWith("The step 'Names' keeps a ClassDeclarationSyntax: Model.Parts[0].Held.");
        Held((_, model) => model.Compilation).Should().Contain("keeps a CSharpCompilation");
        Held((_, model) => model).Should().Contain("SemanticModel: ");
        Held((node, model) => model.GetDeclaredSymbol(node)!).Should().Contain("Symbol: ");
        Held((node, _) => node.GetLocation()).Should().Contain("keeps a ");
        Held((node, _) => new Func<string>(() => node.ToString())).Should().Contain("keeps a ClassDeclarationSyntax");
        Held((node, _) => new List<object> { node.Identifier }).Should().Contain("keeps a ClassDeclarationSyntax");

        static string Held(Func<ClassDeclarationSyntax, SemanticModel, object> hold) => Fails(new Classes<object>(hold), Shop, [Step]).Message;
    }

    [Fact]
    public void Plain_objects_are_allowed_even_when_they_are_empty_or_point_to_themselves()
    {
        var loop = new object[1];
        loop[0] = loop;

        HeldObjectsIn(default(ImmutableArray<string>), loop, typeof(string), new Dictionary<string, int[]> { ["a"] = [1] }, null).Should().BeTrue();

        static bool HeldObjectsIn(params object?[] values)
        {
            GeneratorCheck.Run(new Classes<Always>((_, _) => new Always(values)), Shop, [Step]);
            return true;
        }
    }

    [Fact]
    public void Generated_code_that_does_not_compile_fails_with_its_line() =>
        Fails(new Classes<string>((node, _) => node.Identifier.ValueText, name => $"class {name}Names : Missing {{ }}"), Shop, [Step]).Message
            .Should().StartWith("The code does not compile together with the generated code:").And.Contain("CS0246").And.Contain("class CartNames : Missing { }");

    [Fact]
    public void A_generator_that_throws_fails() =>
        Fails(new Classes<string>((_, _) => throw new InvalidOperationException("boom")), Shop, [Step]).InnerException.Should().BeOfType<InvalidOperationException>();

    [Fact]
    public void A_generator_that_reports_an_error_fails() =>
        Fails(new Reports(DiagnosticSeverity.Error), Shop, [Step]).Message.Should().StartWith("The generator reported an error in the first run:").And.Contain("G1: No good name");

    [Fact]
    public void An_error_diagnostic_can_be_allowed() =>
        GeneratorCheck.Run(new Reports(DiagnosticSeverity.Error), Shop, [Step], new GeneratorCheckOptions { AllowErrorDiagnostics = true })
            .Diagnostics.Should().ContainSingle().Which.Id.Should().Be("G1");

    [Fact]
    public void A_generator_may_report_a_warning() =>
        GeneratorCheck.Run(new Reports(DiagnosticSeverity.Warning), Shop, [Step]).Diagnostics.Should().ContainSingle();

    [Fact]
    public void Additional_files_reach_the_generator()
    {
        var result = GeneratorCheck.Run(new FileNames(), Shop, [Step], new GeneratorCheckOptions { Configure = driver => driver.AddAdditionalTexts([new TextFile("menu.txt")]) });

        result.GeneratedTrees.Single().ToString().Should().Contain("menu.txt");
    }

    private static RoslynTestingException Fails(IIncrementalGenerator generator, Compilation compilation, string[] steps) =>
        FluentActions.Invoking(() => GeneratorCheck.Run(generator, compilation, steps)).Should().Throw<RoslynTestingException>().Which;

    private sealed record Model(string Name, ImmutableArray<Part> Parts);

    private readonly record struct Part(object Held);

    private sealed record Always(object?[] Values)
    {
        public bool Equals(Always? other) => other is not null;

        public override int GetHashCode() => 0;
    }

    private sealed class Classes<T>(Func<ClassDeclarationSyntax, SemanticModel, T> model, Func<T, string>? write = null) : IIncrementalGenerator
    {
        public void Initialize(IncrementalGeneratorInitializationContext context)
        {
            var models = context.SyntaxProvider
                .CreateSyntaxProvider((node, _) => node is ClassDeclarationSyntax, (found, _) => model((ClassDeclarationSyntax)found.Node, found.SemanticModel))
                .WithTrackingName(Step);
            context.RegisterSourceOutput(models.Collect(), (output, all) =>
            {
                for (var i = 0; i < all.Length; i++)
                {
                    output.AddSource($"Class{i}.g.cs", write?.Invoke(all[i]) ?? "// nothing");
                }
            });
        }
    }

    private sealed class Reports(DiagnosticSeverity severity) : IIncrementalGenerator
    {
        private readonly DiagnosticDescriptor _descriptor = new("G1", "Title", "No good name", "Tests", severity, isEnabledByDefault: true);

        public void Initialize(IncrementalGeneratorInitializationContext context) =>
            context.RegisterSourceOutput(
                context.CompilationProvider.Select((all, _) => all.AssemblyName).WithTrackingName(Step),
                (output, _) => output.ReportDiagnostic(Diagnostic.Create(_descriptor, Location.None)));
    }

    private sealed class Joined : IIncrementalGenerator
    {
        public void Initialize(IncrementalGeneratorInitializationContext context) =>
            context.RegisterSourceOutput(
                context.CompilationProvider.Select((all, _) => all.AssemblyName).WithTrackingName(Step).Combine(context.CompilationProvider),
                (output, both) => output.AddSource("Name.g.cs", $"// {both.Left}"));
    }

    private sealed class FileNames : IIncrementalGenerator
    {
        public void Initialize(IncrementalGeneratorInitializationContext context) =>
            context.RegisterSourceOutput(
                context.AdditionalTextsProvider.Select((file, _) => file.Path).WithTrackingName(Step),
                (output, path) => output.AddSource("File.g.cs", $"// {path}"));
    }

    private sealed class TextFile(string path) : AdditionalText
    {
        public override string Path => path;

        public override SourceText GetText(CancellationToken cancellationToken = default) => SourceText.From(string.Empty);
    }
}
