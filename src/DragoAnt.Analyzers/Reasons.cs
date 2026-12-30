using System;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace DragoAnt.Analyzers;

/// <summary>Whether a text can be a reason: it has words, and not only <c>WHY:</c> or the id of a rule.</summary>
internal static class Reasons
{
    private static readonly char[] Between = [' ', '\t', '\r', '\n', '/', '*', ',', ':', ';', '.', '-', '=', '<', '>', '(', ')', '[', ']'];

    public static bool IsReason(string text) =>
        text.Split(Between, StringSplitOptions.RemoveEmptyEntries).Any(word => word.Any(char.IsLetter) && !IsRuleId(word) && word != "WHY");

    public static bool IsComment(SyntaxTrivia trivia) =>
        (trivia.IsKind(SyntaxKind.SingleLineCommentTrivia) || trivia.IsKind(SyntaxKind.MultiLineCommentTrivia)) && !IsDocumentation(trivia.ToString());

    // WHY: a project without a documentation file gets /// as an ordinary comment, and the finding must not depend on that.
    private static bool IsDocumentation(string text) =>
        (text.StartsWith("///", StringComparison.Ordinal) && !text.StartsWith("////", StringComparison.Ordinal))
        || (text.StartsWith("/**", StringComparison.Ordinal) && text.Length > 4 && text[3] != '*');

    private static bool IsRuleId(string word) => word.Length > 3 && char.IsLetter(word[0]) && word.Skip(word.Length - 3).All(char.IsDigit);
}
