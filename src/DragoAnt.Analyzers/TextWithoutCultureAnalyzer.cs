using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using DragoAnt.Roslyn.Shared;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace DragoAnt.Analyzers;

/// <summary>DA0007: a number or a date that becomes text says in which language.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class TextWithoutCultureAnalyzer : DiagnosticAnalyzer
{
    /// <summary>The id of the rule.</summary>
    public const string Id = "DA0007";

    private static readonly DiagnosticDescriptor Rule = new(
        Id,
        title: "A number or a date becomes text in a language somebody chose",
        messageFormat: "The text of '{0}' depends on the language of the computer: {1}. Fix: format it with CultureInfo.InvariantCulture, or with CultureInfo.CurrentCulture if a person reads it.",
        category: "Culture",
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "A file, a key or SQL gets '1,5' on one computer and '1.5' on another.",
        helpLinkUri: "https://github.com/DragoAnt/Roslyn/blob/main/docs/rules/DA0007.md");

    private static readonly ImmutableHashSet<string> Methods = ImmutableHashSet.Create(
        StringComparer.Ordinal, "ToString", "Join", "Concat", "Append", "AppendJoin", "Insert");

    /// <inheritdoc />
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Rule);

    /// <inheritdoc />
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            if (Cultures.AreOff(start.Options))
            {
                return;
            }

            start.RegisterOperationAction(CheckInterpolation, OperationKind.InterpolatedString);
            start.RegisterOperationAction(CheckPlus, OperationKind.Binary, OperationKind.CompoundAssignment);
            start.RegisterOperationAction(CheckCall, OperationKind.Invocation);
        });
    }

    private static void CheckInterpolation(OperationAnalysisContext context)
    {
        if (context.Operation is not { Syntax: InterpolatedStringExpressionSyntax text, SemanticModel: { } model })
        {
            return;
        }

        foreach (var hole in text.Contents.OfType<InterpolationSyntax>())
        {
            var type = model.GetTypeInfo(hole.Expression, context.CancellationToken).Type;
            if (WhatDiffers(type, hole.FormatClause?.FormatStringToken.ValueText) is not null && !SaysCulture(context))
            {
                CheckValue(context, model.GetOperation(hole.Expression, context.CancellationToken), hole.FormatClause?.FormatStringToken.ValueText);
            }
        }
    }

    private static void CheckPlus(OperationAnalysisContext context)
    {
        if (context.Operation.Type?.SpecialType != SpecialType.System_String)
        {
            return;
        }

        switch (context.Operation)
        {
            case IBinaryOperation { OperatorKind: BinaryOperatorKind.Add, OperatorMethod: null } plus:
                CheckValue(context, plus.LeftOperand);
                CheckValue(context, plus.RightOperand);
                break;
            case ICompoundAssignmentOperation { OperatorKind: BinaryOperatorKind.Add, OperatorMethod: null } plus:
                CheckValue(context, plus.Value);
                break;
        }
    }

    private static void CheckCall(OperationAnalysisContext context)
    {
        var call = (IInvocationOperation)context.Operation;
        var method = call.TargetMethod;
        if (!Methods.Contains(method.Name) || method.Parameters.Any(IsCulture))
        {
            return;
        }

        if (method.Name == "ToString")
        {
            CheckToString(context, call);
        }
        else if (method.ContainingType is { SpecialType: SpecialType.System_String } or { Name: "StringBuilder", ContainingNamespace: { Name: "Text", ContainingNamespace.Name: "System" } })
        {
            // WHY: the place where Insert puts the text, and the text between the parts of Join, have types that say nothing here.
            var isList = method.Name is "Join" or "Concat" or "AppendJoin";
            foreach (var value in call.Arguments.SelectMany(argument => Values(argument.Value)))
            {
                CheckValue(context, value, isList: isList);
            }
        }
    }

    private static void CheckToString(OperationAnalysisContext context, IInvocationOperation call)
    {
        if (call.Instance is not { Type: { } type } instance || call.Arguments.Length > 1)
        {
            return;
        }

        var format = call.Arguments.FirstOrDefault()?.Value.ConstantValue.Value as string;
        if (WhatDiffers(type, format) is null)
        {
            return;
        }

        // WHY: CA1305 says the same about the types that have a ToString with a culture, but it is off by default.
        var isUnknown = type.SpecialType == SpecialType.System_Object || type is ITypeParameterSymbol;
        if (isUnknown ? BecomesText(call) : !Cultures.IsReportedBy("CA1305", context.Compilation, call.Syntax.SyntaxTree, context.CancellationToken))
        {
            CheckValue(context, instance, format);
        }
    }

    /// <summary>The single values of an argument: the parts of <c>params</c>, or the argument itself.</summary>
    private static IEnumerable<IOperation> Values(IOperation argument) => argument switch
    {
        IConversionOperation { Operand: IArrayCreationOperation or ICollectionExpressionOperation } conversion => Values(conversion.Operand),
        IArrayCreationOperation { Initializer: { } initializer } => initializer.ElementValues,
        ICollectionExpressionOperation collection => collection.Elements,
        _ => [argument],
    };

    private static void CheckValue(OperationAnalysisContext context, IOperation? value, string? format = null, bool isList = false)
    {
        // WHY: "x" + 1.5 hands an object to the text, and only the value behind it tells that it is a number.
        while (value is IConversionOperation { OperatorMethod: null, Operand: { Type: not null } operand } conversion && (conversion.IsImplicit || conversion.Type?.SpecialType == SpecialType.System_Object))
        {
            value = operand;
        }

        if (value?.Type is { } type
            && (WhatDiffers(type, format) ?? (isList ? WhatDiffersInside(type) : null)) is { } difference
            && !IsForAPerson(context)
            && !Cultures.IsInExpressionTree(context.Operation))
        {
            context.ReportDiagnostic(DiagnosticHelpers.Create(Rule, value.Syntax.GetLocation(), Short(value.Syntax), difference));
        }
    }

    /// <summary>What another language changes in the text of such a value; <see langword="null"/> for a value whose text is the same everywhere.</summary>
    private static string? WhatDiffers(ITypeSymbol? type, string? format)
    {
        if (type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable)
        {
            type = nullable.TypeArguments[0];
        }

        return type switch
        {
            null => null,
            { SpecialType: SpecialType.System_Double or SpecialType.System_Single or SpecialType.System_Decimal } => IsWhole(format) ? null : "1.5 is '1,5' on a German one",
            { SpecialType: SpecialType.System_Object } => "a number or a date in it looks different there",
            ITypeParameterSymbol parameter => CanBeNumber(parameter) ? "a number or a date in it looks different there" : null,
            { SpecialType: SpecialType.System_DateTime } or { Name: "DateTimeOffset" or "DateOnly" or "TimeOnly" } when Cultures.IsInSystem(type) =>
                format is "o" or "O" or "r" or "R" or "s" or "u" ? null : "the order of its parts, the signs between them and even the year can differ",
            { Name: "TimeSpan" } when Cultures.IsInSystem(type) && format is "g" or "G" => "1.5 seconds are '1,5' on a German one",
            _ => null,
        };
    }

    /// <summary>The same for a list of such values, as <c>string.Join</c> takes it.</summary>
    private static string? WhatDiffersInside(ITypeSymbol type) => type switch
    {
        IArrayTypeSymbol array => WhatDiffers(array.ElementType, format: null),
        INamedTypeSymbol { SpecialType: SpecialType.None, Arity: 1 } named when IsList(named) => WhatDiffers(named.TypeArguments[0], format: null),
        INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Collections_Generic_IEnumerable_T } items => WhatDiffers(items.TypeArguments[0], format: null),
        _ => null,
    };

    private static bool IsList(INamedTypeSymbol type) =>
        type.AllInterfaces.Any(parent => parent.OriginalDefinition.SpecialType == SpecialType.System_Collections_Generic_IEnumerable_T && SymbolEqualityComparer.Default.Equals(parent.TypeArguments[0], type.TypeArguments[0]));

    // WHY: without a decimal separator nothing but the minus sign is left, and whole numbers have that too.
    private static bool IsWhole(string? format) => format is "F0" or "f0" || (format is { Length: > 0 } && format.All(sign => sign is '0' or '#'));

    // WHY: a class or an enum is no number, and so is what derives from one.
    private static bool CanBeNumber(ITypeParameterSymbol parameter) =>
        !parameter.HasReferenceTypeConstraint
        && parameter.ConstraintTypes.All(constraint => constraint is ITypeParameterSymbol other ? CanBeNumber(other) : constraint.TypeKind == TypeKind.Interface);

    private static bool IsCulture(IParameterSymbol parameter) => parameter.Type is { Name: "IFormatProvider" or "CultureInfo" };

    /// <summary>Whether somebody else decides about the language of an interpolated string, or CA1305 reports it.</summary>
    private static bool SaysCulture(OperationAnalysisContext context)
    {
        var parent = context.Operation.Parent;
        while (parent is IInterpolatedStringAdditionOperation or IParenthesizedOperation)
        {
            parent = parent.Parent;
        }

        if (parent is IConversionOperation { Type: { } type })
        {
            return type.Name is "FormattableString" or "IFormattable";
        }

        if (parent is not IInterpolatedStringHandlerCreationOperation handler)
        {
            return false;
        }

        var method = (handler.Parent as IArgumentOperation)?.Parent switch
        {
            IInvocationOperation call => call.TargetMethod,
            IObjectCreationOperation creation => creation.Constructor,
            _ => null,
        };

        // WHY: a handler from outside .NET does with the value what it wants, for example a logger that keeps it as it is.
        return method is null
            || method.Parameters.Any(IsCulture)
            || handler.Type?.ContainingNamespace?.ToDisplayString().StartsWith("System", StringComparison.Ordinal) != true
            || Cultures.IsReportedBy("CA1305", context.Compilation, context.Operation.Syntax.SyntaxTree, context.CancellationToken);
    }

    /// <summary>Whether the text of an <c>object</c> goes on as a value: it is returned, or it is a part of a longer text.</summary>
    private static bool BecomesText(IOperation text)
    {
        for (var (child, parent) = (text, text.Parent); parent is not null; (child, parent) = (parent, parent.Parent))
        {
            switch (parent)
            {
                case IConversionOperation or IParenthesizedOperation or ICoalesceOperation or IConditionalAccessOperation or ISwitchExpressionArmOperation or ISwitchExpressionOperation:
                case IConditionalOperation conditional when conditional.Condition != child:
                    continue;
                case IReturnOperation or IInterpolationOperation or IInterpolatedStringAppendOperation:
                case IBinaryOperation { OperatorKind: BinaryOperatorKind.Add }:
                case ICompoundAssignmentOperation { OperatorKind: BinaryOperatorKind.Add }:
                    return true;
                case IArgumentOperation { Parent: IInvocationOperation { TargetMethod: { ContainingType.Name: "StringBuilder" or "String", Name: "Append" or "AppendLine" or "Insert" or "Join" or "Concat" } } }:
                    return true;
                default:
                    return false;
            }
        }

        return false;
    }

    /// <summary>Whether a person reads the text here, in the message of an exception, in a log or on the console.</summary>
    private static bool IsForAPerson(OperationAnalysisContext context)
    {
        if (IsException(context.ContainingSymbol.ContainingType))
        {
            return true;
        }

        for (var parent = context.Operation.Parent; parent is not null; parent = parent.Parent)
        {
            if (parent is IThrowOperation
                || (parent is IObjectCreationOperation creation && IsException(creation.Type))
                || (parent is IInvocationOperation call && IsForAPerson(call)))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsForAPerson(IInvocationOperation call)
    {
        var (method, type) = (call.TargetMethod, call.TargetMethod.ContainingType);
        return IsLog(method.Name)
            || type?.Name is "Console" or "Debug" or "Trace" or "Log" or "ILog"
            || type?.Name.EndsWith("Logger", StringComparison.Ordinal) == true
            || IsException(type)
            || (method.Name.StartsWith("Write", StringComparison.Ordinal) && call.Instance is IPropertyReferenceOperation { Property.ContainingType.Name: "Console" });
    }

    private static bool IsLog(string name) => name.StartsWith("Log", StringComparison.Ordinal) && (name.Length == 3 || char.IsUpper(name[3]));

    private static bool IsException(ITypeSymbol? type)
    {
        for (var parent = type; parent is not null; parent = parent.BaseType)
        {
            if (parent.Name == "Exception" && Cultures.IsInSystem(parent))
            {
                return true;
            }
        }

        return false;
    }

    private static string Short(SyntaxNode value)
    {
        const int Most = 60;
        var text = string.Join(" ", value.ToString().Split(default(char[]), StringSplitOptions.RemoveEmptyEntries));
        return text.Length > Most ? text.Substring(0, Most) + "..." : text;
    }
}
