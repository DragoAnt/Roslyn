using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Testing;

namespace DragoAnt.Analyzers.Tests;

public sealed class SuppressionSaysWhyTests
{
    [Theory]
    [InlineData("{|DA0002:#pragma warning disable CA2000|}")]
    [InlineData("{|DA0002:#pragma warning disable CA2000, CS8602|}")]
    [InlineData("{|DA0002:#pragma warning disable|}")]
    [InlineData("{|DA0002:#pragma warning disable CA2000|} //")]
    [InlineData("{|DA0002:#pragma warning disable CA2000|} // ------")]
    [InlineData("{|DA0002:#pragma warning disable CA2000|} // CA2000")]
    [InlineData("{|DA0002:#pragma warning disable CA2000, CS8602|} // CA2000, CS8602")]
    [InlineData("{|DA0002:#pragma warning disable CA2000|} // WHY:")]
    [InlineData("// WHY: the factory owns it\n\n{|DA0002:#pragma warning disable CA2000|}")]
    [InlineData("/// <summary>The limit.</summary>\n{|DA0002:#pragma warning disable CA2000|}")]
    [InlineData("public int Size = 1; // WHY: one box\n{|DA0002:#pragma warning disable CA2000|}")]
    [InlineData("{|DA0002:#pragma warning disable CA2000|}\n{|DA0002:#pragma warning disable CS8602|}")]
    [InlineData("// WHY: the factory owns it\n#pragma warning restore CS8602\n{|DA0002:#pragma warning disable CA2000|}")]
    [InlineData("#pragma warning disable CA2000 // the factory owns it\n#pragma warning restore CA2000\n{|DA0002:#pragma warning disable CA2000|}")]
    [InlineData("#pragma warning disable CA2000 // the factory owns it\n{|DA0002:#pragma warning disable CS8602|}")]
    [InlineData("#pragma warning disable CA2000 // the factory owns it\n{|DA0002:#pragma warning disable|}")]
    public Task A_pragma_without_a_reason_is_reported(string pragma) => Verify(InClass(pragma));

    [Fact]
    public Task The_title_the_editor_writes_on_both_lines_is_not_a_reason() => Verify(InClass(
        """
        {|DA0002:#pragma warning disable CA2000|} // Dispose objects before losing scope
        public int Size = 1;
        #pragma warning restore CA2000 // Dispose objects before losing scope
        """));

    [Theory]
    [InlineData("#pragma warning disable CA2000 // the factory owns it")]
    [InlineData("#pragma warning disable CA2000 // WHY: the factory owns it")]
    [InlineData("#pragma warning disable CA2000 // the factory owns it\n#pragma warning restore CA2000 // Dispose objects before losing scope")]
    [InlineData("// WHY: the factory owns it\n#pragma warning disable CA2000")]
    [InlineData("// WHY: the factory owns it,\n// and disposes it\n#pragma warning disable CA2000")]
    [InlineData("/* WHY: the factory\n   owns it */\n#pragma warning disable CA2000")]
    [InlineData("// WHY: the factory owns it\n#pragma warning disable CA2000\n#pragma warning disable CS8602")]
    [InlineData("// WHY: the factory owns it\n#pragma warning disable CA2000 // and disposes it\n#pragma warning disable CS8602")]
    [InlineData("// WHY: the factory owns it\n    #pragma warning disable CA2000 // Dispose objects before losing scope\n#pragma warning restore CA2000 // Dispose objects before losing scope")]
    [InlineData("#pragma warning restore CA2000")]
    [InlineData("#pragma warning enable CA2000")]
    [InlineData("#if OLD\n#pragma warning disable CA2000\n#endif")]
    [InlineData("#pragma checksum \"a.cs\" \"{406EA660-64CF-4C82-B6F0-42D48172A799}\" \"00\"")]
    public Task A_reason_or_no_switch_off_is_fine(string pragma) => Verify(InClass(pragma));

    [Theory]
    [InlineData("[{|DA0002:SuppressMessage(\"Reliability\", \"CA2000\")|}]")]
    [InlineData("[{|DA0002:SuppressMessage(\"Reliability\", \"CA2000:Dispose objects\", Scope = \"member\")|}]")]
    [InlineData("[{|DA0002:SuppressMessage(\"Reliability\", \"CA2000\", Justification = \"<Pending>\")|}]")]
    [InlineData("[{|DA0002:SuppressMessage(\"Reliability\", \"CA2000\", Justification = \" \")|}]")]
    [InlineData("[{|DA0002:SuppressMessage(\"Reliability\", \"CA2000\", Justification = null)|}]")]
    [InlineData("[{|DA0002:SuppressMessage(\"Reliability\", \"CA2000\", Justification = Cart.Pending)|}]")]
    [InlineData("[{|DA0002:SuppressMessage(\"Style\", \"IDE0051\", Justification = \"<Pending>\")|}]")]
    [InlineData("[Serializable, {|DA0002:Off(\"Reliability\", \"CA2000\")|}]")]
    [InlineData("[{|DA0002:UnconditionalSuppressMessage(\"Trimming\", \"IL2026\")|}]")]
    public Task An_attribute_without_a_justification_is_reported(string attribute) => Verify(WithAttribute(attribute));

    [Theory]
    [InlineData("[SuppressMessage(\"Reliability\", \"CA2000\", Justification = \"The factory owns it\")]")]
    [InlineData("[SuppressMessage(\"Reliability\", \"CA2000\", Justification = Cart.Reason + \".\")]")]
    [InlineData("[UnconditionalSuppressMessage(\"Trimming\", \"IL2026\", Justification = \"The type is kept\")]")]
    [InlineData("[SuppressMessage(\"Style\", \"IDE0051\")]")]
    [InlineData("// WHY: the factory owns it\n[Serializable]\n[SuppressMessage(\"Reliability\", \"CA2000\")]")]
    [InlineData("[Serializable]\n// the factory owns it\n[SuppressMessage(\"Reliability\", \"CA2000\")]")]
    [InlineData("[SuppressMessage(\"Reliability\", \"CA2000\")] // the factory owns it")]
    [InlineData("[Contoso.SuppressMessage]")]
    public Task Other_attributes_are_fine(string attribute) => Verify(WithAttribute(attribute));

    [Theory]
    [InlineData("// Suppressions of this project.\n\n[assembly: {|DA0002:SuppressMessage(\"Reliability\", \"CA2000\")|}]\n[assembly: {|DA0002:SuppressMessage(\"Reliability\", \"CA2000\")|}]")]
    [InlineData("// Suppressions of this project.\nusing System;\n\n[assembly: {|DA0002:SuppressMessage(\"Reliability\", \"CA2000\")|}]")]
    [InlineData("[assembly: {|DA0002:SuppressMessage(\"Reliability\", \"CA2000\")|}]\n// the factory owns it\n[assembly: SuppressMessage(\"Reliability\", \"CA2000\")]")]
    [InlineData("// The factory owns it\n[assembly: SuppressMessage(\"Reliability\", \"CA2000\")]\n[assembly: SuppressMessage(\"Reliability\", \"CA2000\")]")]
    [InlineData("using System;\n\n// The factory owns it and disposes it\n[assembly: SuppressMessage(\"Reliability\", \"CA2000\")]")]
    [InlineData("[assembly: SuppressMessage(\"Reliability\", \"CA2000\")] // the factory owns it")]
    public Task A_file_header_is_not_the_reason_of_an_assembly_attribute(string lines) =>
        Verify(lines.Replace("SuppressMessage(", "System.Diagnostics.CodeAnalysis.SuppressMessage(", StringComparison.Ordinal) + "\n");

    [Fact(Timeout = 60_000)]
    public async Task A_block_of_2000_pragmas_ends_soon()
    {
        var lines = string.Concat(Enumerable.Repeat("#pragma warning disable CA2000\n", 2000));
        Assert.Equal(2000, await CountAsync(lines, TestContext.Current.CancellationToken));
        Assert.Equal(0, await CountAsync("// the factory owns it\n" + lines, TestContext.Current.CancellationToken));
    }

    private static async Task<int> CountAsync(string lines, CancellationToken token) =>
        (await CSharpCompilation.Create("test", [CSharpSyntaxTree.ParseText(InClass(lines), cancellationToken: token)])
            .WithAnalyzers([new SuppressionSaysWhyAnalyzer()])
            .GetAnalyzerDiagnosticsAsync(token)).Length;

    [Theory]
    [InlineData("#pragma warning disable 618")]
    [InlineData("#pragma warning disable CS8618, 8618")]
    [InlineData("#pragma warning disable CA2227")]
    [InlineData("#pragma warning disable IDE0051, CS1591 // Missing XML comment")]
    [InlineData("{|DA0002:#pragma warning disable IDE0051, CA2000|}")]
    [InlineData("{|DA0002:#pragma warning disable 8602|}")]
    [InlineData("{|DA0002:#pragma warning disable nullable|}")]
    public Task Warnings_that_are_no_risk_need_no_reason(string pragma) => Verify(InClass(pragma));

    [Theory]
    [InlineData("618, VSTHRD", "{|DA0002:#pragma warning disable CS0618|}\n{|DA0002:#pragma warning disable vsthrd110|}\n#pragma warning disable IDE0051")]
    [InlineData("CS8618", "{|DA0002:#pragma warning disable 8618|}")]
    [InlineData("*", "{|DA0002:#pragma warning disable IDE0051|}")]
    [InlineData(" , ", "#pragma warning disable IDE0051\n{|DA0002:#pragma warning disable CA2000|}")]
    public Task The_settings_name_more_ids(string ids, string pragma) =>
        RuleTest<SuppressionSaysWhyAnalyzer>.VerifyAsync(InClass(pragma), ("/.editorconfig", $"root = true\n[*.cs]\nDA0002.more_ids = {ids}\n"));

    [Fact]
    public async Task The_message_says_what_to_do()
    {
        Assert.Equal(
            "Switched off without a reason: CA2000. The title of a rule is not a reason. Fix: correct the code and remove this line, or write the reason in a comment behind it.",
            await RuleTest<SuppressionSaysWhyAnalyzer>.MessageAsync(InClass("#pragma warning disable CA2000")));
        Assert.Equal(
            "Switched off without a reason: every warning. The title of a rule is not a reason. Fix: correct the code and remove this line, or write the reason in a comment behind it.",
            await RuleTest<SuppressionSaysWhyAnalyzer>.MessageAsync(InClass("#pragma warning disable")));
        Assert.Equal(
            "Switched off without a reason: CA2000. The title of a rule is not a reason. Fix: correct the code and remove this line, or write the reason as Justification = \"...\".",
            await RuleTest<SuppressionSaysWhyAnalyzer>.MessageAsync(WithAttribute("[SuppressMessage(\"Reliability\", \"CA2000:Dispose objects\")]")));
    }

    private static string InClass(string lines) => $"public class Cart\n{{\n{lines}\n    public int Limit = 5;\n}}\n";

    private static string WithAttribute(string attribute) =>
        $$"""
        using System;
        using System.Diagnostics.CodeAnalysis;
        using Off = System.Diagnostics.CodeAnalysis.SuppressMessageAttribute;

        {{attribute}}
        public class Cart
        {
            public const string Pending = "<Pending>";
            public const string Reason = "The factory owns it";
        }

        namespace Contoso
        {
            public class SuppressMessageAttribute : Attribute { }
        }
        """;

    private static Task Verify(string source) => RuleTest<SuppressionSaysWhyAnalyzer>.VerifyAsync(source);

    [Theory]
    [InlineData(DocumentationMode.None)]
    [InlineData(DocumentationMode.Parse)]
    public async Task Documentation_is_no_reason(DocumentationMode mode)
    {
        const string Source = """
            using System.Diagnostics.CodeAnalysis;
            class Cart
            {
                /// <summary>Loads the cart.</summary>
                [SuppressMessage("Reliability", "CA2000")]
                void Load() { }

                /** <summary>Saves the cart.</summary> */
                [SuppressMessage("Reliability", "CA2000")]
                void Save() { }

                // the factory owns it
                /// <summary>Clears the cart.</summary>
                [SuppressMessage("Reliability", "CA2000")]
                void Clear() { }
            }
            """;
        var references = await ReferenceAssemblies.Net.Net90.ResolveAsync(LanguageNames.CSharp, TestContext.Current.CancellationToken);
        var found = await CSharpCompilation.Create("test", [CSharpSyntaxTree.ParseText(Source, new CSharpParseOptions(documentationMode: mode))], references)
            .WithAnalyzers([new SuppressionSaysWhyAnalyzer()])
            .GetAnalyzerDiagnosticsAsync(TestContext.Current.CancellationToken);

        Assert.Equal([4, 8], found.Select(one => one.Location.GetLineSpan().StartLinePosition.Line).Order());
    }
}
