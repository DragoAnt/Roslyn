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

    private const string InNumber = "1.5 is '1,5' on a German one";
    private const string InDate = "the order of its parts, the signs between them and even the year can differ";
    private const string InAny = "a number or a date in it looks different there";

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

    // WHY: they stand for the others too. What a float, a Half or a DateOnly implements, one of these does as well.
    private static readonly ImmutableArray<SpecialType> Numbers =
        ImmutableArray.Create(SpecialType.System_Double, SpecialType.System_Decimal, SpecialType.System_DateTime);

    /// <inheritdoc />
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Rule);

    /// <inheritdoc />
    public override void Initialize(AnalysisContext context)
    {
        // WHY: what a person writes in a Razor file is compiled as a part of a generated file. And without the second flag Roslyn
        // searches each file with a finding for [GeneratedCode], which takes longer than all the rest of this rule.
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.Analyze | GeneratedCodeAnalysisFlags.ReportDiagnostics);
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
        if (IsOfAGenerator(context))
        {
            return;
        }

        foreach (var part in ((IInterpolatedStringOperation)context.Operation).Parts)
        {
            // WHY: the operation knows the types already. The semantic model takes ten times longer to say them.
            if (part.Syntax is InterpolationSyntax hole)
            {
                CheckValue(context, ValueOf(part), hole.FormatClause?.FormatStringToken.ValueText, isHole: true);
            }
        }
    }

    private static IOperation? ValueOf(IInterpolatedStringContentOperation part) => part switch
    {
        IInterpolationOperation hole => hole.Expression,
        IInterpolatedStringAppendOperation { AppendCall: IInvocationOperation { Arguments: { IsEmpty: false } arguments } } => arguments[0].Value,
        _ => null,
    };

    private static void CheckPlus(OperationAnalysisContext context)
    {
        if (context.Operation.Type?.SpecialType != SpecialType.System_String || IsOfAGenerator(context))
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
        if (!Methods.Contains(method.Name) || IsOfAGenerator(context) || SaysCulture(call.Arguments))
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
            foreach (var argument in call.Arguments)
            {
                foreach (var value in Values(argument.Value))
                {
                    CheckValue(context, value, isList: isList);
                }
            }
        }
    }

    private static void CheckToString(OperationAnalysisContext context, IInvocationOperation call)
    {
        // WHY: base.ToString() of an object is the name of its type.
        if (call.Instance is not { Type: { } type } instance || instance.Syntax is BaseExpressionSyntax)
        {
            return;
        }

        string? format = null;
        foreach (var argument in call.Arguments)
        {
            if (argument.Parameter is not { } parameter)
            {
                return;
            }

            if (parameter.Type.SpecialType == SpecialType.System_String)
            {
                format = argument.Value.ConstantValue.Value as string;
            }
            else if (!IsCulture(parameter))
            {
                return;
            }
        }

        // WHY: CA1305 says the same about the types that have a ToString with a culture, but it is off by default, and nothing here tells whether it runs.
        var isUnknown = type.SpecialType == SpecialType.System_Object || type is ITypeParameterSymbol;
        if (!isUnknown || BecomesText(call))
        {
            CheckValue(context, instance, format);
        }
    }

    /// <summary>The single values of an argument: the parts of <c>params</c>, or the argument itself.</summary>
    private static ImmutableArray<IOperation> Values(IOperation argument) => argument switch
    {
        IConversionOperation { Operand: IArrayCreationOperation or ICollectionExpressionOperation } conversion => Values(conversion.Operand),
        IArrayCreationOperation { Initializer: { } initializer } => initializer.ElementValues,
        ICollectionExpressionOperation collection => collection.Elements,
        _ => ImmutableArray.Create(argument),
    };

    private static void CheckValue(OperationAnalysisContext context, IOperation? value, string? format = null, bool isList = false, bool isHole = false)
    {
        // WHY: "x" + 1.5 hands an object to the text, and only the value behind it tells that it is a number.
        while (value is IConversionOperation { OperatorMethod: null, Operand: { Type: not null } operand } conversion && (conversion.IsImplicit || conversion.Type?.SpecialType == SpecialType.System_Object))
        {
            value = operand;
        }

        if (value?.Type is { } type
            && (WhatDiffers(type, format, context.Compilation) ?? (isList ? WhatDiffersInside(type, context.Compilation) : null)) is { } difference
            && !(isHole && SaysCulture(context.Operation))
            && !IsForAPerson(context)
            && !Cultures.IsInExpressionTree(context.Operation)
            && (!context.IsGeneratedCode || GeneratorOutput.IsFromRazor(value.Syntax.SyntaxTree, value.Syntax.Span)))
        {
            context.ReportDiagnostic(DiagnosticHelpers.Create(Rule, value.Syntax.GetLocation(), Short(value.Syntax), difference));
        }
    }

    /// <summary>What another language changes in the text of such a value; <see langword="null"/> for a value whose text is the same everywhere.</summary>
    private static string? WhatDiffers(ITypeSymbol type, string? format, Compilation compilation)
    {
        if (type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable)
        {
            type = nullable.TypeArguments[0];
        }

        return type switch
        {
            { SpecialType: SpecialType.System_Double or SpecialType.System_Single or SpecialType.System_Decimal } => IsWhole(format) ? null : InNumber,
            { SpecialType: SpecialType.System_Object } => InAny,
            { SpecialType: SpecialType.System_DateTime } => IsSameDate(format) ? null : InDate,
            { SpecialType: not SpecialType.None } or { TypeKind: TypeKind.Class or TypeKind.Enum } => null,
            ITypeParameterSymbol parameter => CanBeNumber(parameter, compilation) ? InAny : null,
            { Name: "Half" } when Cultures.IsInSystem(type) => IsWhole(format) ? null : InNumber,
            { Name: "DateTimeOffset" or "DateOnly" or "TimeOnly" } when Cultures.IsInSystem(type) => IsSameDate(format) ? null : InDate,
            { Name: "TimeSpan" } when Cultures.IsInSystem(type) && format is "g" or "G" => "1.5 seconds are '1,5' on a German one",
            _ => null,
        };
    }

    /// <summary>The same for a list of such values, as <c>string.Join</c> takes it.</summary>
    private static string? WhatDiffersInside(ITypeSymbol type, Compilation compilation) => type switch
    {
        IArrayTypeSymbol array => WhatDiffers(array.ElementType, format: null, compilation),
        INamedTypeSymbol { SpecialType: SpecialType.None, Arity: 1 } named when IsList(named) => WhatDiffers(named.TypeArguments[0], format: null, compilation),
        INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Collections_Generic_IEnumerable_T } items => WhatDiffers(items.TypeArguments[0], format: null, compilation),
        _ => null,
    };

    private static bool IsList(INamedTypeSymbol type) =>
        type.AllInterfaces.Any(parent => parent.OriginalDefinition.SpecialType == SpecialType.System_Collections_Generic_IEnumerable_T && SymbolEqualityComparer.Default.Equals(parent.TypeArguments[0], type.TypeArguments[0]));

    // WHY: without a decimal separator nothing but the minus sign is left, and whole numbers have that too.
    private static bool IsWhole(string? format) => format is "F0" or "f0" || (format is { Length: > 0 } && format.All(sign => sign is '0' or '#'));

    /// <summary>Whether every language writes a date in this format the same: a format for machines, or only the time of the day with signs of its own.</summary>
    private static bool IsSameDate(string? format)
    {
        if (format is null || format.Length < 2)
        {
            return format is "o" or "O" or "r" or "R" or "s" or "u";
        }

        for (var index = 0; index < format.Length; index++)
        {
            switch (format[index])
            {
                // WHY: the calendar decides about year, month and day, and the language about the words and these two signs.
                case 'd' or 'g' or 'M' or 't' or 'y' or ':' or '/':
                    return false;
                case '\\':
                    index++;
                    break;
                case '\'' or '"':
                    index = format.IndexOf(format[index], index + 1);
                    if (index < 0)
                    {
                        return false;
                    }

                    break;
            }
        }

        return true;
    }

    /// <summary>Whether a number with a fraction or a date fits here. None is a class or an enum, and none implements <c>IBinaryInteger</c>.</summary>
    private static bool CanBeNumber(ITypeParameterSymbol parameter, Compilation compilation)
    {
        var parameters = new List<ITypeParameterSymbol> { parameter };
        var constraints = new List<ITypeSymbol>();
        for (var index = 0; index < parameters.Count; index++)
        {
            if (parameters[index].HasReferenceTypeConstraint)
            {
                return false;
            }

            foreach (var constraint in parameters[index].ConstraintTypes)
            {
                if (constraint is not ITypeParameterSymbol other)
                {
                    constraints.Add(constraint);
                }
                else if (!parameters.Contains(other, SymbolEqualityComparer.Default))
                {
                    parameters.Add(other);
                }
            }
        }

        return constraints.Count == 0
            || Numbers.Any(number => constraints.All(constraint => compilation.GetSpecialType(number).AllInterfaces.Any(own => IsSame(own, constraint))));
    }

    private static bool IsSame(INamedTypeSymbol own, ITypeSymbol constraint) =>
        SymbolEqualityComparer.Default.Equals(own, constraint)
        || (constraint is INamedTypeSymbol { Arity: > 0 } named && named.TypeArguments.Any(argument => argument is ITypeParameterSymbol)
            && SymbolEqualityComparer.Default.Equals(own.OriginalDefinition, named.OriginalDefinition));

    private static bool IsCulture(IParameterSymbol parameter) => parameter.Type is { Name: "IFormatProvider" or "CultureInfo" };

    // WHY: a null means the language of the computer, as if nothing was passed.
    private static bool SaysCulture(ImmutableArray<IArgumentOperation> arguments)
    {
        foreach (var argument in arguments)
        {
            if (argument.Parameter is { } parameter && IsCulture(parameter) && !Cultures.IsNull(argument.Value))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Whether somebody else decides about the language of an interpolated string.</summary>
    private static bool SaysCulture(IOperation text)
    {
        var parent = text.Parent;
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

        var arguments = (handler.Parent as IArgumentOperation)?.Parent switch
        {
            IInvocationOperation call => call.Arguments,
            IObjectCreationOperation creation => creation.Arguments,
            _ => default,
        };

        // WHY: a handler from outside .NET does with the value what it wants, for example a logger that keeps it as it is.
        return arguments.IsDefault
            || SaysCulture(arguments)
            || handler.Type?.ContainingNamespace?.ToDisplayString().StartsWith("System", StringComparison.Ordinal) != true;
    }

    // WHY: it is asked for every operation, and a project can have many generated files.
    private static bool IsOfAGenerator(OperationAnalysisContext context) => context.IsGeneratedCode && !GeneratorOutput.IsRazor(context.Operation.Syntax.SyntaxTree);

    /// <summary>Whether the text of an <c>object</c> goes on as a value: it is returned, or it is a part of a longer text.</summary>
    private static bool BecomesText(IOperation text)
    {
        // WHY: a text in an array is a part of a longer one only when Join or Concat takes the array.
        var isInArray = false;
        for (var (child, parent) = (text, text.Parent); parent is not null; (child, parent) = (parent, parent.Parent))
        {
            switch (parent)
            {
                case IConversionOperation or IParenthesizedOperation or ICoalesceOperation or IConditionalAccessOperation or ISwitchExpressionArmOperation or ISwitchExpressionOperation:
                case IConditionalOperation conditional when conditional.Condition != child:
                    continue;
                case IArrayInitializerOperation or IArrayCreationOperation or ICollectionExpressionOperation:
                    isInArray = true;
                    continue;
                case IReturnOperation or IInterpolationOperation or IInterpolatedStringAppendOperation:
                case IBinaryOperation { OperatorKind: BinaryOperatorKind.Add }:
                case ICompoundAssignmentOperation { OperatorKind: BinaryOperatorKind.Add }:
                    return !isInArray;
                case IArgumentOperation { Parent: IInvocationOperation { TargetMethod: { ContainingType.Name: "StringBuilder" or "String", Name: "Append" or "AppendLine" or "AppendJoin" or "Insert" or "Join" or "Concat" } } }:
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

    private static bool IsLog(string name) =>
        name.StartsWith("Log", StringComparison.Ordinal) && (name.Length == 3 || char.IsUpper(name[3])) && name is not ("LogIn" or "LogOn" or "LogOut" or "LogOff");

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
