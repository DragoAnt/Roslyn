using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace DragoAnt.Roslyn.Testing;

internal static class Code
{
    public static readonly CSharpParseOptions Options = new(LanguageVersion.Preview);

    public static SyntaxTree Parse(string source) => CSharpSyntaxTree.ParseText(source, Options);

    public static string WithLineEnd(string source, string lineEnd) =>
        source.Replace("\r\n", "\n", StringComparison.Ordinal).Replace("\n", lineEnd, StringComparison.Ordinal);

    /// <summary>The tokens and directives, in order: what the compiler sees of a file.</summary>
    public static List<string> Tokens(SyntaxNode root)
    {
        List<string> tokens = [.. root.DescendantTokens().Select(token => token.Text.ReplaceLineEndings("\n"))];
        tokens.AddRange(root.DescendantTrivia()
            .Where(trivia => trivia.IsDirective || trivia.IsKind(SyntaxKind.DisabledTextTrivia) || trivia.IsKind(SyntaxKind.SkippedTokensTrivia))
            .Select(trivia => trivia.ToFullString().ReplaceLineEndings("\n").Trim()));
        return tokens;
    }
}
