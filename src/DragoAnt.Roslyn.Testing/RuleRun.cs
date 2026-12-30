using System.Collections.Immutable;
using System.Diagnostics;
using System.Globalization;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace DragoAnt.Roslyn.Testing;

/// <summary>One rule with its fix. Every method throws <see cref="Failure"/> for the first thing that does not hold.</summary>
internal sealed class RuleRun(DiagnosticAnalyzer analyzer, CodeFixProvider? fix, RuleHuntOptions options, CancellationToken cancellationToken)
{
    private static readonly Lazy<IReadOnlyList<MetadataReference>> OfThisProcess = new(() =>
        [.. ((string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") ?? string.Empty)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(path => MetadataReference.CreateFromFile(path))]);

    // WHY: a fix with an own key for each finding would run once per finding, and each run looks at the whole file.
    private const int MostFixes = 20;

    // WHY: a workspace takes longer to make than a small file to check, and its solution never changes.
    private static readonly Solution Empty = new AdhocWorkspace().CurrentSolution;

    public async Task<int> CheckAsync(string source)
    {
        var lf = Create(Code.WithLineEnd(source, "\n"));
        var crlf = Create(Code.WithLineEnd(source, "\r\n"));
        var found = await FindAsync(lf).ConfigureAwait(false);
        var foundCrlf = await FindAsync(crlf).ConfigureAwait(false);
        SameFindings(found, foundCrlf);
        if (fix is not null)
        {
            await CheckFixAsync(lf, found).ConfigureAwait(false);
            await CheckFixAsync(crlf, foundCrlf).ConfigureAwait(false);
        }

        return found.Length;
    }

    public async Task OnlyRunAsync(string source)
    {
        var document = Create(source);
        var found = await FindAsync(document).ConfigureAwait(false);
        foreach (var key in Keys(await OffersAsync(document, found).ConfigureAwait(false)))
        {
            await FixAsync(document, found, key).ConfigureAwait(false);
        }
    }

    private static void SameFindings(ImmutableArray<Diagnostic> lf, ImmutableArray<Diagnostic> crlf)
    {
        List<string> left = [.. lf.Select(Show)];
        List<string> right = [.. crlf.Select(Show)];
        if (!left.SequenceEqual(right, StringComparer.Ordinal))
        {
            throw new Failure("line ends", $"The findings depend on the line ends.{Difference("Only with LF", left, right)}{Difference("Only with CRLF", right, left)}");
        }

        static string Difference(string title, List<string> all, List<string> others)
        {
            var only = all.Except(others, StringComparer.Ordinal).ToList();
            return only.Count == 0 ? string.Empty : $"\n{title}: {string.Join("; ", only)}";
        }
    }

    private static string Show(Diagnostic diagnostic)
    {
        var span = diagnostic.Location.GetLineSpan().Span;
        return FormattableString.Invariant($"{diagnostic.Id} at {span.Start}-{span.End} '{Message(diagnostic).ReplaceLineEndings("\n")}'");
    }

    private static string Message(Diagnostic diagnostic) => diagnostic.GetMessage(CultureInfo.InvariantCulture);

    private Document Create(string source)
    {
        var compilation = new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true, nullableContextOptions: NullableContextOptions.Enable)
            .WithSpecificDiagnosticOptions(analyzer.SupportedDiagnostics
                .Where(rule => !rule.IsEnabledByDefault).Select(rule => rule.Id).Distinct(StringComparer.Ordinal)
                .ToImmutableDictionary(id => id, _ => ReportDiagnostic.Warn, StringComparer.Ordinal));
        return Empty.AddProject("Hunt", "Hunt", LanguageNames.CSharp)
            .WithParseOptions(Code.Options)
            .WithCompilationOptions(compilation)
            .WithMetadataReferences(options.References ?? OfThisProcess.Value)
            .AddDocument("Hunt.cs", SourceText.From(source));
    }

    private Task<ImmutableArray<Diagnostic>> FindAsync(Document document) => InTimeAsync<ImmutableArray<Diagnostic>>("rule", async token =>
    {
        var compilation = (await document.Project.GetCompilationAsync(token).ConfigureAwait(false))!;
        Exception? thrown = null;
        var run = new CompilationWithAnalyzersOptions(
            new AnalyzerOptions([]), (exception, _, _) => thrown ??= exception, concurrentAnalysis: false, logAnalyzerExecutionTime: false);
        var found = await compilation.WithAnalyzers([analyzer], run).GetAnalyzerDiagnosticsAsync(token).ConfigureAwait(false);
        return thrown is null
            ? [.. found.OrderBy(diagnostic => diagnostic.Location.SourceSpan).ThenBy(diagnostic => diagnostic.Id, StringComparer.Ordinal).ThenBy(Message, StringComparer.Ordinal)]
            : throw Threw("rule", thrown);
    });

    private async Task CheckFixAsync(Document document, ImmutableArray<Diagnostic> found)
    {
        var before = (await document.GetTextAsync(cancellationToken).ConfigureAwait(false)).ToString();
        var offers = await OffersAsync(document, found).ConfigureAwait(false);
        if (!options.AllowFindingsWithoutFix && offers.Where(offer => IsFixable(offer.Finding)).GroupBy(offer => offer.Finding.Id, StringComparer.Ordinal)
            .FirstOrDefault(sameId => sameId.All(offer => offer.Keys.Count == 0)) is { } never)
        {
            throw new Failure("fix missing", $"The fix says that it fixes {never.Key} and is offered for none of its findings. If that is right for this code, set AllowFindingsWithoutFix.");
        }

        var keys = Keys(offers);
        if (keys.Count == 0)
        {
            await CheckAfterAsync(document, before, document, before, found).ConfigureAwait(false);
        }

        foreach (var key in keys)
        {
            var (repaired, after) = await FixAsync(document, found, key).ConfigureAwait(false);
            if (string.Equals(before, after, StringComparison.Ordinal) && Around(document) == Around(repaired))
            {
                throw new Failure("fix nothing", "The fix is offered and changes nothing when it runs for all findings of the file.");
            }

            var left = await FindAsync(repaired).ConfigureAwait(false);
            await CheckAfterAsync(document, before, repaired, after, NotFixed(left, offers, key)).ConfigureAwait(false);

            if ((await OffersAsync(repaired, left).ConfigureAwait(false)).Any(offer => offer.Keys.Contains(key)))
            {
                var (_, again) = await FixAsync(repaired, left, key).ConfigureAwait(false);
                if (!string.Equals(after, again, StringComparison.Ordinal))
                {
                    throw new Failure("fix twice", $"The fix changed the code again when it ran a second time. After the second fix:\n{again}\n", after);
                }
            }
        }
    }

    /// <summary>What is left without the findings that wait for another fix. A finding has another place after the fix, so they are counted by id.</summary>
    private static ImmutableArray<Diagnostic> NotFixed(ImmutableArray<Diagnostic> left, List<Offer> offers, string? key)
    {
        var others = offers.Where(offer => offer.Keys.Count > 0 && !offer.Keys.Contains(key)).ToLookup(offer => offer.Finding.Id, StringComparer.Ordinal);
        return [.. left.GroupBy(finding => finding.Id, StringComparer.Ordinal).Where(sameId => sameId.Count() > others[sameId.Key].Count()).SelectMany(sameId => sameId)];
    }

    /// <summary>What a fix can change without a change in the text: another file, the file name, the options of the project.</summary>
    private static (string Name, int Projects, int Files, int References, CompilationOptions? Compilation, ParseOptions? Parse) Around(Document document)
    {
        var project = document.Project;
        return (document.Name, project.Solution.ProjectIds.Count,
            project.DocumentIds.Count + project.AdditionalDocumentIds.Count + project.AnalyzerConfigDocuments.Count(),
            project.MetadataReferences.Count, project.CompilationOptions, project.ParseOptions);
    }

    private async Task CheckAfterAsync(Document document, string before, Document repaired, string after, ImmutableArray<Diagnostic> left)
    {
        if (options.SameTokens && Changed(await TokensAsync(document).ConfigureAwait(false), await TokensAsync(repaired).ConfigureAwait(false)) is { } change)
        {
            throw new Failure("tokens", $"The fix changed the code itself: {change}.", after);
        }

        if (options.NothingLeft && left.Length > 0)
        {
            throw new Failure("left", $"The rule still reports after the fix: {string.Join("; ", left.Select(Show))}.", after);
        }

        if (options.NoNewErrors && !string.Equals(before, after, StringComparison.Ordinal))
        {
            var known = (await ErrorsAsync(document).ConfigureAwait(false)).ToLookup(IdAndText);
            var more = (await ErrorsAsync(repaired).ConfigureAwait(false)).GroupBy(IdAndText).FirstOrDefault(errors => errors.Count() > known[errors.Key].Count());
            if (more is not null)
            {
                throw new Failure("errors " + more.Key.Id, $"The fix brought a compiler error: {Show(more.Last())}.", after);
            }
        }

        try
        {
            options.Check?.Invoke(before, after);
        }
        catch (Exception exception)
        {
            throw new Failure("check " + exception.GetType(), $"The own check failed: {exception.Message}", after, exception);
        }
    }

    private static (string Id, string Text) IdAndText(Diagnostic error) => (error.Id, Message(error));

    private async Task<List<string>> TokensAsync(Document document) =>
        Code.Tokens((await document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false))!);

    private static string? Changed(List<string> before, List<string> after)
    {
        var same = before.Zip(after).TakeWhile(pair => string.Equals(pair.First, pair.Second, StringComparison.Ordinal)).Count();
        return same == before.Count && same == after.Count ? null : $"{At(before)} is now {At(after)}";

        // WHY: the last token is always the end of the file, and it has no text.
        string At(List<string> tokens) => same < tokens.Count - 1
            ? $"'{tokens[same].Replace("\r", "\\r", StringComparison.Ordinal).Replace("\n", "\\n", StringComparison.Ordinal)}'"
            : "the end";
    }

    private async Task<IEnumerable<Diagnostic>> ErrorsAsync(Document document) =>
        (await document.Project.GetCompilationAsync(cancellationToken).ConfigureAwait(false))!
            .GetDiagnostics(cancellationToken).Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);

    /// <summary>The different fixes, by equivalence key: what an editor lists under the light bulb.</summary>
    private static List<string?> Keys(List<Offer> offers) => [.. offers.SelectMany(offer => offer.Keys).Distinct(StringComparer.Ordinal).Take(MostFixes)];

    private bool IsFixable(Diagnostic diagnostic) => fix is not null && diagnostic.Location.IsInSource && fix.FixableDiagnosticIds.Contains(diagnostic.Id);

    private Task<List<Offer>> OffersAsync(Document document, ImmutableArray<Diagnostic> found) => InTimeAsync("fix", async token =>
    {
        List<Offer> offers = [];
        foreach (var diagnostic in found)
        {
            offers.Add(new Offer(diagnostic, [.. (await OfferedAsync(document, diagnostic, token).ConfigureAwait(false)).Select(action => action.EquivalenceKey)]));
        }

        return offers;
    });

    private async Task<List<CodeAction>> OfferedAsync(Document document, Diagnostic diagnostic, CancellationToken token)
    {
        List<CodeAction> actions = [];
        if (IsFixable(diagnostic))
        {
            await fix!.RegisterCodeFixesAsync(new CodeFixContext(document, diagnostic, (action, _) => actions.Add(action), token)).ConfigureAwait(false);
        }

        return [.. actions.SelectMany(Leaves)];
    }

    private static IEnumerable<CodeAction> Leaves(CodeAction action) =>
        action.NestedActions.IsEmpty ? [action] : action.NestedActions.SelectMany(Leaves);

    private async Task<(Document Document, string Text)> FixAsync(Document document, ImmutableArray<Diagnostic> found, string? key)
    {
        var all = fix!.GetFixAllProvider();
        var repaired = all is not null && all.GetSupportedFixAllScopes().Contains(FixAllScope.Document)
            ? await InTimeAsync("fix", token => FixAllAsync(all, document, found, key, token)).ConfigureAwait(false)
            : await FixOneByOneAsync(document, found, key).ConfigureAwait(false);

        // WHY: a fix can build a tree that its own text does not parse to. The next compiler reads the text.
        var text = (await repaired.GetTextAsync(cancellationToken).ConfigureAwait(false)).ToString();
        return (repaired.WithText(SourceText.From(text)), text);
    }

    private async Task<Document> FixAllAsync(FixAllProvider all, Document document, ImmutableArray<Diagnostic> found, string? key, CancellationToken token)
    {
        var ids = found.Select(diagnostic => diagnostic.Id).Intersect(fix!.FixableDiagnosticIds, StringComparer.Ordinal);
        var context = new FixAllContext(document, fix, FixAllScope.Document, key, ids, new Found(found), token);
        return await all.GetFixAsync(context).ConfigureAwait(false) is { } action ? await ApplyAsync(document, action, token).ConfigureAwait(false) : document;
    }

    private async Task<Document> FixOneByOneAsync(Document document, ImmutableArray<Diagnostic> found, string? key)
    {
        var next = 0;
        var most = (found.Length * 2) + 10;
        while (next < found.Length)
        {
            if (most-- == 0)
            {
                throw new Failure("fix again and again", "The fix does not come to an end: each fix leaves a new finding.", (await document.GetTextAsync(cancellationToken).ConfigureAwait(false)).ToString());
            }

            var (current, diagnostic) = (document, found[next]);
            var repaired = await InTimeAsync("fix", async token =>
                (await OfferedAsync(current, diagnostic, token).ConfigureAwait(false)).Find(action => string.Equals(action.EquivalenceKey, key, StringComparison.Ordinal)) is { } action
                    ? await ApplyAsync(current, action, token).ConfigureAwait(false)
                    : current).ConfigureAwait(false);
            var text = await repaired.GetTextAsync(cancellationToken).ConfigureAwait(false);
            var same = text.ContentEquals(await document.GetTextAsync(cancellationToken).ConfigureAwait(false));
            document = repaired.WithText(SourceText.From(text.ToString()));
            if (same)
            {
                next++;
                continue;
            }

            found = await FindAsync(document).ConfigureAwait(false);
        }

        return document;
    }

    private static async Task<Document> ApplyAsync(Document document, CodeAction action, CancellationToken token)
    {
        var operations = await action.GetOperationsAsync(token).ConfigureAwait(false);
        return operations.OfType<ApplyChangesOperation>().FirstOrDefault() is not { } change ? document
            : change.ChangedSolution.GetDocument(document.Id)
                ?? throw new Failure("file gone", "The fix deleted the file, so there is nothing left to check.");
    }

    private async Task<T> InTimeAsync<T>(string who, Func<CancellationToken, Task<T>> work)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var token = stop.Token;
        var running = Task.Run(() => work(token), token);
        try
        {
            return await running.WaitAsync(Debugger.IsAttached ? Timeout.InfiniteTimeSpan : options.Timeout, cancellationToken).ConfigureAwait(false);
        }
        catch (TimeoutException) when (!running.IsCompleted)
        {
            await stop.CancelAsync().ConfigureAwait(false);
            throw new Failure(Failure.Hangs, FormattableString.Invariant($"The {who} did not end in {options.Timeout.TotalSeconds} seconds."));
        }
        catch (Exception exception) when (exception is not Failure && !cancellationToken.IsCancellationRequested)
        {
            throw Threw(who, exception);
        }
    }

    private static Failure Threw(string who, Exception exception) =>
        new($"{who} threw {exception.GetType()}", $"The {who} threw {exception.GetType()}: {exception.Message}\n{exception.StackTrace?.Split('\n')[0].Trim()}", inner: exception);

    private sealed record Offer(Diagnostic Finding, List<string?> Keys);

    private sealed class Found(ImmutableArray<Diagnostic> found) : FixAllContext.DiagnosticProvider
    {
        public override Task<IEnumerable<Diagnostic>> GetAllDiagnosticsAsync(Project project, CancellationToken cancellationToken) => Task.FromResult<IEnumerable<Diagnostic>>(found);

        public override Task<IEnumerable<Diagnostic>> GetDocumentDiagnosticsAsync(Document document, CancellationToken cancellationToken) => Task.FromResult<IEnumerable<Diagnostic>>(found);

        public override Task<IEnumerable<Diagnostic>> GetProjectDiagnosticsAsync(Project project, CancellationToken cancellationToken) => Task.FromResult(Enumerable.Empty<Diagnostic>());
    }
}
