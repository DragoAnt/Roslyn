using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace DragoAnt.Roslyn.Testing;

/// <summary>A C# project in memory for <see cref="AnalyzerRun"/>. It is compiled once, when a run needs it first; later changes don't count.</summary>
public sealed class TestProject
{
    private static readonly Lazy<IReadOnlyList<MetadataReference>> OfThisProcess = new(() => [.. ProcessReferences.Read()]);

    private readonly Lazy<CSharpCompilation> _compilation;
    private readonly Lazy<MetadataReference> _assembly;

    /// <summary>A project whose assembly is called <paramref name="name"/>.</summary>
    public TestProject(string name)
    {
        Name = name;
        _compilation = new Lazy<CSharpCompilation>(Compile);
        _assembly = new Lazy<MetadataReference>(Emit);
    }

    /// <summary>The name of the assembly.</summary>
    public string Name { get; }

    /// <summary>The source of each file, by its path. An analyzer sees the path as it stands here.</summary>
    public IDictionary<string, string> Files { get; } = new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>The projects this one uses. It gets their finished assemblies, and those of the projects behind them, as in a build.</summary>
    public IList<TestProject> Projects { get; } = [];

    /// <summary>The other assemblies this project uses. Without it: the assemblies of the running test.</summary>
    public IReadOnlyList<MetadataReference>? References { get; init; }

    /// <summary>Without it: a library with nullable reference types.</summary>
    public CSharpCompilationOptions Options { get; init; } = new(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable);

    internal CSharpCompilation Compilation => _compilation.Value;

    private CSharpCompilation Compile()
    {
        var compilation = CSharpCompilation.Create(
            Name,
            Files.Select(file => CSharpSyntaxTree.ParseText(file.Value, Code.Options, file.Key)),
            [.. References ?? OfThisProcess.Value, .. All(this).Skip(1).Select(project => project._assembly.Value)],
            Options);
        var errors = compilation.GetDiagnostics().Where(diagnostic => diagnostic.DefaultSeverity == DiagnosticSeverity.Error).ToList();
        return errors.Count == 0
            ? compilation
            : throw new RoslynTestingException($"The project '{Name}' does not compile:\n{string.Join('\n', errors)}");

        static IEnumerable<TestProject> All(TestProject project) => project.Projects.SelectMany(All).Prepend(project).Distinct();
    }

    private PortableExecutableReference Emit()
    {
        using var assembly = new MemoryStream();
        var result = Compilation.Emit(assembly);
        return result.Success
            ? MetadataReference.CreateFromImage(assembly.ToArray())
            : throw new RoslynTestingException($"The project '{Name}' gives no assembly:\n{string.Join('\n', result.Diagnostics)}");
    }
}
