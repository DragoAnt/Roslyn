using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace DragoAnt.Roslyn.Testing;

internal static class Code
{
    public static readonly CSharpParseOptions Options = new(LanguageVersion.Preview);

    public static SyntaxTree Parse(string source) => CSharpSyntaxTree.ParseText(source, Options);

    public static string WithLineEnd(string source, string lineEnd) =>
        source.Replace("\r\n", "\n", StringComparison.Ordinal).Replace("\n", lineEnd, StringComparison.Ordinal);

    /// <summary>The tokens and directives in source order: what the compiler sees of a file. The line ends in a string are a part of its value.</summary>
    public static List<string> Tokens(SyntaxNode root)
    {
        return [.. root.DescendantTokens().SelectMany(token => Seen(token.LeadingTrivia).Append(token.Text).Concat(Seen(token.TrailingTrivia)))];

        static IEnumerable<string> Seen(SyntaxTriviaList all) => all
            .Where(trivia => trivia.IsDirective || trivia.IsKind(SyntaxKind.DisabledTextTrivia) || trivia.IsKind(SyntaxKind.SkippedTokensTrivia))
            .Select(trivia => trivia.ToFullString().ReplaceLineEndings("\n").Trim());
    }
}
