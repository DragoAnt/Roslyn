using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using DragoAnt.Roslyn.Shared;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace DragoAnt.Analyzers;

/// <summary>DA0002: a warning that is switched off in the code says why.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class SuppressionSaysWhyAnalyzer : DiagnosticAnalyzer
{
    /// <summary>The id of the rule.</summary>
    public const string Id = "DA0002";

    private static readonly DiagnosticDescriptor Rule = new(
        Id,
        title: "A switched-off warning says why",
        messageFormat: "Switched off without a reason: {0}. The title of a rule is not a reason. Fix: correct the code and remove this line, or write the reason {1}.",
        category: "Suppressions",
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "Without the reason nobody can tell a warning that is wrong here from one that was in the way, so it stays off for good.",
        helpLinkUri: "https://github.com/DragoAnt/Roslyn/blob/main/docs/rules/DA0002.md");

    private const string MoreIds = Id + ".more_ids";

    // WHY: tried on real code, a reason was missed behind few warnings about style, unused fields and obsolete members, and behind most of these:
    // null, a task nobody awaits, trimming, and the Reliability and Security rules of .NET.
    private static readonly ImmutableArray<string> Risky = ImmutableArray.Create("nullable", "CS86", "CS87", "CS4014", "IL2", "IL3", "CA20", "CA21", "CA23", "CA3", "CA5");

    // WHY: it stands on nearly every constructor made for a serializer, and the reason is always the same.
    private const string NotSetInConstructor = "CS8618";

    private static readonly ImmutableArray<string> Attributes = ImmutableArray.Create(
        "System.Diagnostics.CodeAnalysis.SuppressMessageAttribute", "System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessageAttribute");

    /// <inheritdoc />
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Rule);

    /// <inheritdoc />
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterSyntaxTreeAction(CheckPragmas);
        context.RegisterCompilationStartAction(start =>
        {
            var attributes = Attributes.Select(start.Compilation.GetTypeByMetadataName).OfType<INamedTypeSymbol>().ToImmutableArray();
            start.RegisterSyntaxNodeAction(node => CheckAttribute(node, attributes), SyntaxKind.Attribute);
        });
    }

    private static void CheckPragmas(SyntaxTreeAnalysisContext context)
    {
        var root = context.Tree.GetRoot(context.CancellationToken);
        if (!root.ContainsDirectives)
        {
            return;
        }

        var more = More(context.Options.AnalyzerConfigOptionsProvider.GetOptions(context.Tree));
        var pragmas = root.DescendantTrivia().Where(trivia => trivia.IsKind(SyntaxKind.PragmaWarningDirectiveTrivia) && Pragma(trivia).IsActive).ToList();

        // WHY: "Suppress in source" of the editor writes the title of the rule behind both lines.
        var titles = new HashSet<string>(pragmas.Select(Pragma).Where(pragma => !IsDisable(pragma)).Select(Behind), StringComparer.Ordinal);
        foreach (var trivia in pragmas)
        {
            var pragma = Pragma(trivia);
            if (IsDisable(pragma) && IsRisky(pragma, more) && !HasReason(trivia, titles))
            {
                var ids = pragma.ErrorCodes.Count == 0 ? "every warning" : pragma.ErrorCodes.ToString();
                var end = pragma.ErrorCodes.Count == 0 ? pragma.DisableOrRestoreKeyword.Span.End : pragma.ErrorCodes.Span.End;
                context.ReportDiagnostic(DiagnosticHelpers.Create(
                    Rule, Location.Create(context.Tree, TextSpan.FromBounds(pragma.SpanStart, end)), ids, "in a comment behind it"));
            }
        }
    }

    private static PragmaWarningDirectiveTriviaSyntax Pragma(SyntaxTrivia trivia) => (PragmaWarningDirectiveTriviaSyntax)trivia.GetStructure()!;

    private static bool IsDisable(PragmaWarningDirectiveTriviaSyntax pragma) => pragma.DisableOrRestoreKeyword is { IsMissing: false } keyword && keyword.IsKind(SyntaxKind.DisableKeyword);

    private static bool IsRisky(PragmaWarningDirectiveTriviaSyntax pragma, ImmutableArray<string> more) =>
        pragma.ErrorCodes.Count == 0 || pragma.ErrorCodes.Any(code => IsRisky(FullId(code.ToString()), more));

    private static ImmutableArray<string> More(AnalyzerConfigOptions options) =>
        options.TryGetValue(MoreIds, out var ids)
            ? ids.Split(',').Select(id => FullId(id.Trim())).Where(id => id.Length > 0).ToImmutableArray()
            : ImmutableArray<string>.Empty;

    private static bool IsRisky(string id, ImmutableArray<string> more) =>
        (StartsWithAny(id, Risky) && id != NotSetInConstructor) || more.Contains("*") || StartsWithAny(id, more);

    private static bool StartsWithAny(string id, ImmutableArray<string> starts) =>
        starts.Any(start => id.StartsWith(start, StringComparison.OrdinalIgnoreCase));

    // WHY: the compiler takes 8602 and CS8602 for the same warning.
    private static string FullId(string id) => int.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? FormattableString.Invariant($"CS{number:0000}") : id;

    private static string Behind(PragmaWarningDirectiveTriviaSyntax pragma) =>
        string.Concat(pragma.DescendantTrivia().Where(Reasons.IsComment).Select(comment => comment.ToString())).Trim();

    private static bool HasReason(SyntaxTrivia trivia, HashSet<string> titles) =>
        Behind(Pragma(trivia)) is var behind && Reasons.IsReason(behind) && !titles.Contains(behind)
        || HasReasonAbove(trivia, titles);

    // WHY: one reason above a group of pragmas is about all of them.
    private static bool HasReasonAbove(SyntaxTrivia trivia, HashSet<string> titles)
    {
        var lineBreaks = 0;
        foreach (var above in trivia.Token.LeadingTrivia.TakeWhile(other => other != trivia).Reverse())
        {
            if (above.IsKind(SyntaxKind.PragmaWarningDirectiveTrivia))
            {
                return lineBreaks == 0 && IsDisable(Pragma(above)) && HasReason(above, titles);
            }

            if (Reasons.IsComment(above) && Reasons.IsReason(above.ToString()))
            {
                return true;
            }

            lineBreaks = above.IsKind(SyntaxKind.EndOfLineTrivia) ? lineBreaks + 1 : Reasons.IsComment(above) ? 0 : lineBreaks;
            if (lineBreaks > 1 || !(Reasons.IsComment(above) || above.IsKind(SyntaxKind.WhitespaceTrivia) || above.IsKind(SyntaxKind.EndOfLineTrivia)))
            {
                return false;
            }
        }

        return false;
    }

    private static void CheckAttribute(SyntaxNodeAnalysisContext context, ImmutableArray<INamedTypeSymbol> attributes)
    {
        var attribute = (AttributeSyntax)context.Node;
        if (context.SemanticModel.GetSymbolInfo(attribute, context.CancellationToken).Symbol?.ContainingType is not { } type
            || !attributes.Contains(type, SymbolEqualityComparer.Default))
        {
            return;
        }

        var arguments = attribute.ArgumentList?.Arguments ?? default;
        var id = arguments.Count > 1 && SyntaxHelpers.TryGetConstantString(context.SemanticModel, arguments[1].Expression, out var check) && check is not null
            ? check.Split(':')[0].Trim()
            : string.Empty;
        var justification = arguments.FirstOrDefault(argument => argument.NameEquals?.Name.Identifier.ValueText == "Justification")?.Expression;
        var reason = justification is null ? default : context.SemanticModel.GetConstantValue(justification, context.CancellationToken);
        var isMissing = justification is null
            ? IsRisky(id, More(context.Options.AnalyzerConfigOptionsProvider.GetOptions(attribute.SyntaxTree))) && !HasCommentAbove(attribute)
            : reason.HasValue && !IsJustified(reason.Value as string);
        if (isMissing)
        {
            context.ReportDiagnostic(DiagnosticHelpers.Create(Rule, attribute.GetLocation(), id.Length > 0 ? id : "a warning", "as Justification = \"...\""));
        }
    }

    // WHY: with several attributes one comment above them is often about all.
    private static bool HasCommentAbove(AttributeSyntax attribute) =>
        attribute.Parent?.Parent?.GetFirstToken().LeadingTrivia.Any(above => Reasons.IsComment(above) && Reasons.IsReason(above.ToString())) == true;

    // WHY: the editor writes <Pending>, and it means that somebody still has to write the reason.
    private static bool IsJustified(string? reason) => reason is not null && reason.Trim() != "<Pending>" && Reasons.IsReason(reason);
}
