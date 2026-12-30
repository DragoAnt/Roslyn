using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

namespace DragoAnt.Roslyn.Testing;

/// <summary>Runs an analyzer and its fix over real code and checks what must always hold, without an expected result per file.</summary>
public static class RuleHunt
{
    /// <summary>The C# files of a folder and its subfolders without <c>bin</c> and <c>obj</c>: relative, with <c>/</c>, sorted.</summary>
    /// <exception cref="RoslynTestingException">There is no C# file: the hunt would pass without a check.</exception>
    public static IReadOnlyList<string> Files(string folder)
    {
        var files = Directory.EnumerateFiles(folder, "*.cs", SearchOption.AllDirectories)
            .Select(file => Path.GetRelativePath(folder, file).Replace(Path.DirectorySeparatorChar, '/'))
            .Where(file => !file.Split('/').Any(part => part is "bin" or "obj"))
            .Order(StringComparer.Ordinal)
            .ToList();
        return files.Count > 0 ? files : throw new RoslynTestingException($"There is no C# file in '{folder}', so there is nothing to check.");
    }

    /// <summary>
    /// Runs the rule and its fix over one source, once with LF and once with CRLF. The rule and the fix must not throw or hang,
    /// both line ends must give the same findings, the fix must change something, and a second fix must change nothing more. The options add checks.
    /// </summary>
    /// <returns>How many findings the rule had before the fix. Zero over a whole folder means that nothing was tested.</returns>
    /// <exception cref="RoslynTestingException">Something does not hold.</exception>
    /// <exception cref="ArgumentException">The fix is for no diagnostic of the rule, or an option looks at the code after the fix and there is no fix.</exception>
    public static async Task<int> RunAsync(
        DiagnosticAnalyzer analyzer, CodeFixProvider? fix, string source, RuleHuntOptions? options = null, CancellationToken cancellationToken = default)
    {
        options ??= new RuleHuntOptions();
        if (fix is null && (options.SameTokens || options.NoNewErrors || options.NothingLeft || options.Check is not null))
        {
            throw new ArgumentException("SameTokens, NoNewErrors, NothingLeft and Check look at the code after the fix, and there is no fix.", nameof(options));
        }

        FixIsForRule(analyzer, fix);
        var run = new RuleRun(analyzer, fix, options, cancellationToken);
        var random = Start(options);
        var changed = options.Change?.Invoke(source, random) ?? source;
        try
        {
            return await run.CheckAsync(changed).ConfigureAwait(false);
        }
        catch (Failure failure)
        {
            throw await ExplainAsync(failure, changed, options, damage: null, run.CheckAsync).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Damages the source and runs the rule and its fix over it: cut in the middle, tokens dropped, tokens doubled. An editor runs them over such code
    /// all the time. They must not throw or hang; the checks in the options are for code that is whole, and are not used here.
    /// </summary>
    /// <exception cref="RoslynTestingException">The rule or the fix threw or did not end.</exception>
    /// <exception cref="ArgumentException">The fix is for no diagnostic of the rule.</exception>
    public static async Task RunBrokenAsync(
        DiagnosticAnalyzer analyzer, CodeFixProvider? fix, string source, RuleHuntOptions? options = null, CancellationToken cancellationToken = default)
    {
        options ??= new RuleHuntOptions();
        FixIsForRule(analyzer, fix);
        var run = new RuleRun(analyzer, fix, options, cancellationToken);
        var random = Start(options);
        var changed = options.Change?.Invoke(source, random) ?? source;
        foreach (var (damage, broken) in Damage(changed, random))
        {
            try
            {
                await run.OnlyRunAsync(broken).ConfigureAwait(false);
            }
            catch (Failure failure)
            {
                throw await ExplainAsync(failure, broken, options, damage, run.OnlyRunAsync).ConfigureAwait(false);
            }
        }
    }

    /// <summary>Puts the pieces, comments or spaces, between tokens of the source: up to 20 random places. A place where a piece would change the tokens stays as it is.</summary>
    /// <exception cref="ArgumentException">There is no piece.</exception>
    public static string Salt(string source, Random random, IReadOnlyList<string> pieces)
    {
        if (pieces.Count == 0)
        {
            throw new ArgumentException("Give at least one piece, or the source stays as it is.", nameof(pieces));
        }

        var root = Code.Parse(source).GetRoot();
        var tokens = Code.Tokens(root);
        List<(int At, string Piece)> places = [.. root.DescendantTokens()
            .Where(token => token.Span.Length > 0 && !InText(token))
            .Select(token => token.SpanStart).OrderBy(_ => random.Next()).Take(20).OrderDescending()
            .Select(place => (place, pieces[random.Next(pieces.Count)]))];

        // WHY: nearly always all places are good, and one look at the tokens is twenty times faster than one for each place.
        var all = places.Aggregate(source, Insert);
        return KeepsTokens(all) ? all : places.Aggregate(source, (text, place) => Insert(text, place) is var with && KeepsTokens(with) ? with : text);

        static string Insert(string text, (int At, string Piece) place) => text.Insert(place.At, place.Piece);

        bool KeepsTokens(string text) => Code.Tokens(Code.Parse(text).GetRoot()).SequenceEqual(tokens, StringComparer.Ordinal);
    }

    private static void FixIsForRule(DiagnosticAnalyzer analyzer, CodeFixProvider? fix)
    {
        var ids = analyzer.SupportedDiagnostics.Select(rule => rule.Id).Distinct(StringComparer.Ordinal).ToList();
        if (fix is not null && !fix.FixableDiagnosticIds.Intersect(ids, StringComparer.Ordinal).Any())
        {
            throw new ArgumentException(
                $"The fix is for {string.Join(", ", fix.FixableDiagnosticIds)} and the rule reports {string.Join(", ", ids)}, so the fix would never run.", nameof(fix));
        }
    }

    private static bool InText(SyntaxToken token) =>
        token.Kind() is SyntaxKind.InterpolatedStringTextToken or SyntaxKind.InterpolatedStringEndToken or SyntaxKind.InterpolatedRawStringEndToken;

    // WHY: string.GetHashCode is another number in every process, and a failure must come back with the same file.
    private static Random Start(RuleHuntOptions options) =>
        new((options.File ?? string.Empty).Aggregate(options.Seed + 17, (sum, character) => unchecked((sum * 31) + character)));

    private static IEnumerable<(string Damage, string Source)> Damage(string source, Random random)
    {
        yield return ("cut in the middle", source.Length < 2 ? source : source[..random.Next(1, source.Length)]);

        var tokens = Code.Parse(source).GetRoot().DescendantTokens().Where(token => token.Span.Length > 0).ToList();
        if (tokens.Count == 0)
        {
            yield break;
        }

        yield return ("tokens dropped", Some().Aggregate(source, (text, token) => text.Remove(token.SpanStart, token.Span.Length)));
        yield return ("tokens doubled", Some().Aggregate(source, (text, token) => text.Insert(token.SpanStart, token.Text)));

        List<SyntaxToken> Some() => [.. tokens.OrderBy(_ => random.Next()).Take(3).OrderByDescending(token => token.SpanStart)];
    }

    private static async Task<RoslynTestingException> ExplainAsync(
        Failure failure, string source, RuleHuntOptions options, string? damage, Func<string, Task> check)
    {
        var (smallest, shown) = await Smallest.FindAsync(source, failure, keepWhole: damage is null, check).ConfigureAwait(false);
        var message = new StringBuilder(shown.Message).AppendLine().AppendLine();
        message.Append(FormattableString.Invariant($"File: {options.File ?? "(no name)"}, seed: {options.Seed}"));
        message.AppendLine(damage is null ? "." : $", {damage}.");
        message.AppendLine("The smallest code that shows it. To repeat it, give this code to RuleHunt.RunAsync without Change:");
        AppendCode(message, smallest);
        if (shown.After is { } after)
        {
            message.AppendLine("After the fix:");
            AppendCode(message, after);
        }

        if (smallest.Length <= 1000)
        {
            message.Append("The code as a C# string: ").AppendLine(SymbolDisplay.FormatLiteral(smallest, quote: true));
        }

        return new RoslynTestingException(message.ToString(), shown.InnerException);
    }

    private static void AppendCode(StringBuilder message, string code)
    {
        const int Most = 40;
        var lines = code.ReplaceLineEndings("\n").TrimEnd('\n').Split('\n');
        foreach (var line in lines.Take(Most))
        {
            message.Append("    ").AppendLine(line);
        }

        if (lines.Length > Most)
        {
            message.AppendLine(FormattableString.Invariant($"    ... and {lines.Length - Most} more lines"));
        }
    }
}
