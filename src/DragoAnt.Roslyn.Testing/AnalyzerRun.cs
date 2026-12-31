using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace DragoAnt.Roslyn.Testing;

/// <summary>
/// Runs analyzers over a project in memory with what a build gives them: properties, additional files and the assemblies of other projects.
/// For an analyzer that collects data, where the interesting part is in <see cref="Diagnostic.Properties"/>.
/// </summary>
/// <param name="analyzers">They run together, as in the compiler.</param>
public sealed class AnalyzerRun(params IEnumerable<DiagnosticAnalyzer> analyzers)
{
    /// <summary>The MSBuild properties that the build shows to the compiler, by their name in MSBuild.</summary>
    public IDictionary<string, string> BuildProperties { get; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>The settings of an <c>.editorconfig</c> that holds for every file. The severity of a single rule is set in <see cref="TestProject.Options"/>.</summary>
    public IDictionary<string, string> EditorConfig { get; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>The text of each additional file, by its path.</summary>
    public IDictionary<string, string> AdditionalFiles { get; } = new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>Compiles the project and runs the analyzers.</summary>
    /// <returns>What the analyzers report, with the severity a build would give it; nothing of the compiler itself.</returns>
    /// <exception cref="RoslynTestingException">The project or one it uses does not compile, or an analyzer threw an exception.</exception>
    public async Task<ImmutableArray<Diagnostic>> RunAsync(TestProject project, CancellationToken cancellationToken = default)
    {
        var editorConfig = new Options(EditorConfig.ToImmutableDictionary(StringComparer.OrdinalIgnoreCase));
        Exception? thrown = null;
        var options = new CompilationWithAnalyzersOptions(
            new AnalyzerOptions([.. AdditionalFiles.Select(file => new TextFile(file.Key, file.Value))], new AllOptions(new Options(BuildProperties.ToImmutableDictionary(
                property => "build_property." + property.Key, property => property.Value, StringComparer.OrdinalIgnoreCase)), editorConfig)),
            (exception, _, _) => thrown ??= exception,
            concurrentAnalysis: true,
            logAnalyzerExecutionTime: false);
        var found = await project.Compilation.WithAnalyzers([.. analyzers], options).GetAnalyzerDiagnosticsAsync(cancellationToken).ConfigureAwait(false);
        return thrown is null
            ? found
            : throw new RoslynTestingException($"An analyzer threw an exception, which a build shows as AD0001: {thrown.Message}", thrown);
    }

    private sealed class TextFile(string path, string text) : AdditionalText
    {
        public override string Path => path;

        public override SourceText GetText(CancellationToken cancellationToken = default) => SourceText.From(text);
    }

    private sealed class Options(ImmutableDictionary<string, string> values) : AnalyzerConfigOptions
    {
        public override IEnumerable<string> Keys => values.Keys;

        public override bool TryGetValue(string key, [NotNullWhen(true)] out string? value) => values.TryGetValue(key, out value);
    }

    private sealed class AllOptions(Options build, Options editorConfig) : AnalyzerConfigOptionsProvider
    {
        public override AnalyzerConfigOptions GlobalOptions => build;

        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => editorConfig;

        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => editorConfig;
    }
}
