using System.Diagnostics;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace DragoAnt.Roslyn.Testing;

/// <summary>Makes failing code smaller as long as it fails in the same way: first a part alone, then without its parts, then without its lines.</summary>
internal sealed class Smallest
{
    private readonly bool _keepWhole;
    private readonly Func<string, Task> _check;
    private readonly long _start = Stopwatch.GetTimestamp();
    private string _source;
    private Failure _failure;
    private int _left = 500;

    private Smallest(string source, Failure failure, bool keepWhole, Func<string, Task> check)
    {
        _source = keepWhole ? Code.WithLineEnd(source, "\n") : source;
        _failure = failure;
        _keepWhole = keepWhole;
        _check = check;
    }

    private bool GivesUp => _left <= 0 || Stopwatch.GetElapsedTime(_start) > TimeSpan.FromSeconds(5);

    /// <summary>With <paramref name="keepWhole"/> the code gets no new syntax errors: the reader should see normal code, unless it was broken from the start.</summary>
    public static async Task<(string Source, Failure Failure)> FindAsync(string source, Failure failure, bool keepWhole, Func<string, Task> check)
    {
        // WHY: each try with a rule that hangs takes the whole time limit and leaves a busy thread behind.
        if (failure.Kind == Failure.Hangs)
        {
            return (source, failure);
        }

        var search = new Smallest(source, failure, keepWhole, check);
        await search.ShrinkAsync(search.PartsAlone, fromTheStart: true).ConfigureAwait(false);
        await search.ShrinkAsync(search.WithoutAPart, fromTheStart: false).ConfigureAwait(false);
        await search.ShrinkAsync(search.WithoutALine, fromTheStart: false).ConfigureAwait(false);
        return (search._source, search._failure);
    }

    /// <summary>Takes the first smaller code that still fails, and goes on with that: from the start again, or where it was.</summary>
    private async Task ShrinkAsync(Func<IEnumerable<string>> smaller, bool fromTheStart)
    {
        var done = 0;
        while (await FirstThatFailsAsync(smaller().Skip(done)).ConfigureAwait(false) is { } at)
        {
            done = fromTheStart ? 0 : done + at;
        }
    }

    private async Task<int?> FirstThatFailsAsync(IEnumerable<string> smaller)
    {
        var errors = Errors(_source);
        var at = -1;
        foreach (var source in smaller)
        {
            at++;
            if (GivesUp)
            {
                return null;
            }

            if (source.Length >= _source.Length || string.IsNullOrWhiteSpace(source) || (_keepWhole && Errors(source) > errors))
            {
                continue;
            }

            _left--;
            try
            {
                await _check(source).ConfigureAwait(false);
            }
            catch (Failure failure) when (failure.Kind == _failure.Kind)
            {
                _source = source;
                _failure = failure;
                return at;
            }
            catch (Failure failure)
            {
                _left = failure.Kind == Failure.Hangs ? 0 : _left;
            }
        }

        return null;
    }

    private IEnumerable<string> PartsAlone()
    {
        var root = Code.Parse(_source).GetRoot();
        var parts = Parts(root, inside: false);
        while (parts.Count == 1)
        {
            parts = Parts(parts[0], inside: false);
        }

        return parts.OrderBy(part => part.FullSpan.Length).Select(part => part.ToFullString());
    }

    private IEnumerable<string> WithoutAPart() =>
        Parts(Code.Parse(_source).GetRoot(), inside: true)
            .OrderByDescending(part => part.FullSpan.Length)
            .Select(part => _source.Remove(part.FullSpan.Start, part.FullSpan.Length));

    private IEnumerable<string> WithoutALine()
    {
        var lines = _source.Split('\n');
        return Enumerable.Range(0, lines.Length).Select(line => string.Join('\n', lines.Where((_, number) => number != line)));
    }

    private static List<SyntaxNode> Parts(SyntaxNode node, bool inside) =>
        [.. node.DescendantNodes(child => inside || child == node || !IsPart(child)).Where(IsPart)];

    private static bool IsPart(SyntaxNode node) =>
        node is (MemberDeclarationSyntax and not GlobalStatementSyntax) or StatementSyntax or UsingDirectiveSyntax or AttributeListSyntax;

    private static int Errors(string source) =>
        Code.Parse(source).GetDiagnostics().Count(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
}
