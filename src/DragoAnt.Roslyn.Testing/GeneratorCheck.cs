using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;

namespace DragoAnt.Roslyn.Testing;

/// <summary>Checks that an incremental generator does its work once, and not after every key the user presses.</summary>
public static class GeneratorCheck
{
    /// <summary>
    /// Runs the generator, edits the code, and runs it again. The generator must report no error; the generated code must compile; each named step must come from the cache in the
    /// second run, and without an own edit the output of the generator too; and no output of a named step may hold a compilation, symbol, syntax node, syntax tree, operation or semantic model.
    /// </summary>
    /// <param name="generator">The generator.</param>
    /// <param name="compilation">Code that gives every named step something to do.</param>
    /// <param name="steps">The names the generator gives its steps with <c>WithTrackingName</c>.</param>
    /// <param name="options">An own edit, additional files, and what is allowed.</param>
    /// <param name="cancellationToken">Stops the check.</param>
    /// <returns>The second run, for a look at the generated sources.</returns>
    /// <exception cref="RoslynTestingException">Something does not hold, or a step did not run, so that nothing was checked.</exception>
    public static GeneratorDriverRunResult Run(
        IIncrementalGenerator generator,
        Compilation compilation,
        IReadOnlyList<string> steps,
        GeneratorCheckOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        if (steps.Count == 0)
        {
            throw new ArgumentException("Name at least one step, or nothing is checked. The generator names a step with WithTrackingName.", nameof(steps));
        }

        options ??= new GeneratorCheckOptions();
        var edited = (options.Edit ?? CommentEveryFile)(compilation);
        if (ReferenceEquals(edited, compilation))
        {
            throw new ArgumentException("The edit changed nothing, so the second run would always come from the cache.", nameof(options));
        }

        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            [generator.AsSourceGenerator()],
            parseOptions: compilation.SyntaxTrees.FirstOrDefault()?.Options as CSharpParseOptions,
            driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: true));
        driver = options.Configure?.Invoke(driver) ?? driver;

        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out var output, out _, cancellationToken);
        var first = Result(driver, "first", options, cancellationToken);
        HasNoErrors("The code does not compile together with the generated code:", output.GetDiagnostics(cancellationToken), cancellationToken);
        foreach (var step in steps)
        {
            HoldsValuesOnly(step, Outputs(first, step));
        }

        driver = driver.RunGenerators(edited, cancellationToken);
        var second = Result(driver, "second", options, cancellationToken);
        foreach (var step in steps)
        {
            IsCached(step, Outputs(second, step));
        }

        // WHY: an own edit may matter to the steps that are not named, and so to the output.
        if (options.Edit is null)
        {
            OutputsAreCached(second);
        }

        return driver.GetRunResult();
    }

    // WHY: it makes every tree new and moves nothing. A step that keeps a node or a location is caught, one that keeps values is not.
    private static Compilation CommentEveryFile(Compilation compilation) =>
        compilation.SyntaxTrees.Aggregate(compilation, (all, tree) =>
        {
            var text = tree.GetText();
            return all.ReplaceSyntaxTree(tree, tree.WithChangedText(text.WithChanges(new TextChange(new TextSpan(text.Length, 0), "\n// edited"))));
        });

    private static GeneratorRunResult Result(GeneratorDriver driver, string run, GeneratorCheckOptions options, CancellationToken cancellationToken)
    {
        var result = driver.GetRunResult().Results.Single();
        if (result.Exception is { } exception)
        {
            throw new RoslynTestingException($"The generator threw in the {run} run. {exception.GetType()}: {exception.Message}", exception);
        }

        if (!options.AllowErrorDiagnostics)
        {
            HasNoErrors($"The generator reported an error in the {run} run:", result.Diagnostics, cancellationToken);
        }

        return result;
    }

    private static void HasNoErrors(string title, IEnumerable<Diagnostic> diagnostics, CancellationToken cancellationToken)
    {
        var errors = diagnostics.Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).ToList();
        if (errors.Count == 0)
        {
            return;
        }

        var message = new StringBuilder(title).AppendLine();
        foreach (var error in errors.Take(5))
        {
            var line = error.Location.SourceTree?.GetText(cancellationToken).Lines[error.Location.GetLineSpan().StartLinePosition.Line];
            message.Append("    ").AppendLine(CSharpDiagnosticFormatter.Instance.Format(error, System.Globalization.CultureInfo.InvariantCulture));
            message.Append("        ").AppendLine(line?.ToString().Trim());
        }

        throw new RoslynTestingException(message.ToString());
    }

    private static List<(object Value, IncrementalStepRunReason Reason)> Outputs(GeneratorRunResult result, string step)
    {
        List<(object, IncrementalStepRunReason)> outputs = result.TrackedSteps.TryGetValue(step, out var runs) ? [.. runs.SelectMany(run => run.Outputs)] : [];
        return outputs.Count > 0 ? outputs : throw new RoslynTestingException(
            $"The step '{step}' gave no output, so nothing was checked. The generator names it with WithTrackingName, and the code must give it something to do. " +
            $"Steps that ran: {string.Join(", ", result.TrackedSteps.Keys.Order(StringComparer.Ordinal))}.");
    }

    private static void IsCached(string step, List<(object Value, IncrementalStepRunReason Reason)> outputs)
    {
        var again = outputs.Where(output => output.Reason is not (IncrementalStepRunReason.Cached or IncrementalStepRunReason.Unchanged)).ToList();
        if (again.Count > 0)
        {
            throw new RoslynTestingException(
                $"The step '{step}' is not cached: {again.Count} of {outputs.Count} outputs are not the same after an edit that does not matter. " +
                $"The first is {again[0].Reason}: {again[0].Value}. Does the type of the output compare by value, its lists too?");
        }
    }

    private static void OutputsAreCached(GeneratorRunResult result)
    {
        foreach (var (name, runs) in result.TrackedOutputSteps)
        {
            foreach (var (_, reason) in runs.SelectMany(run => run.Outputs))
            {
                if (reason is not (IncrementalStepRunReason.Cached or IncrementalStepRunReason.Unchanged))
                {
                    throw new RoslynTestingException(
                        $"An output of the generator is made again after an edit that does not matter: {name} is {reason}. " +
                        "The named steps are cached, so another step before the output is not. Does it use the whole compilation?");
                }
            }
        }
    }

    private static void HoldsValuesOnly(string step, List<(object Value, IncrementalStepRunReason Reason)> outputs)
    {
        if (HeldObjects.Find(outputs.Select(output => output.Value)) is var (path, type))
        {
            throw new RoslynTestingException(
                $"The step '{step}' keeps a {type.Name}: {path}. It keeps the whole compilation in memory, and is never the same after an edit. Take the values you need out of it.");
        }
    }
}
