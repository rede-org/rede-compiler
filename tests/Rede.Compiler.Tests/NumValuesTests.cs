using System.Text.Json.Nodes;
using Rede.Compiler.Compilation;
using Rede.Compiler.Contracts.Bytecode;
using Rede.Compiler.Diagnostics;
using Rede.Compiler.Tests.Support;

namespace Rede.Compiler.Tests;

/// <summary>Numbers of any size as values, and <c>as</c> with a record (L008), from Rede.Language's <c>num-values</c> case.</summary>
public sealed class NumValuesTests
{
    [Fact]
    public void The_conformance_case_matches_its_golden_files() => Fixtures.AssertConformance("num-values");

    [Fact]
    public void Numbers_keep_every_digit()
    {
        var module = RedeCompiler.Compile(Fixtures.ConformanceIr("num-values")).Module!;

        var pushed = Fixtures.AppOperation(module, "Start").Body.OfType<PushInstruction>().Select(push => push.Value.Value);

        Assert.Equal(["7", "-1", "0.1", "1", "123456789012345678901234567890.5"], pushed);
        Assert.Equal("2.5", module.Types.Single(type => type.Id == "$app:Price").Fields[0].Default!.Value);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-7")]
    [InlineData("10")]
    [InlineData("0.5")]
    [InlineData("-0.05")]
    [InlineData("100.001")]
    public void The_shortest_form_of_a_number_is_canonical(string text) => Assert.True(BuiltInTypes.IsCanonicalNum(text));

    [Theory]
    [InlineData("")]
    [InlineData("-")]
    [InlineData("+1")]
    [InlineData("--1")]
    [InlineData("abc")]
    [InlineData("1.0")]
    [InlineData("2.50")]
    [InlineData("01")]
    [InlineData("00")]
    [InlineData("00.5")]
    [InlineData("-0")]
    [InlineData("-0.0")]
    [InlineData(".5")]
    [InlineData("-.5")]
    [InlineData("5.")]
    [InlineData(".")]
    [InlineData("1.2.3")]
    [InlineData("1,5")]
    [InlineData("1e5")]
    [InlineData(" 1")]
    [InlineData("١")] // A digit, but not one of 0 to 9.
    public void Any_other_form_is_not(string text) => Assert.False(BuiltInTypes.IsCanonicalNum(text));

    [Fact]
    public void As_makes_a_record_that_can_be_the_value_of_a_context()
    {
        // evaluate 7 as Points as Total
        var result = RedeCompiler.Compile(RecordsInsideEachOther(1).ToJsonString());

        Assert.Empty(result.Diagnostics);
        Assert.Equal(
            [
                new PushInstruction { Value = new BytecodeValue { Type = "Num", Value = "7" } },
                new AsInstruction { Context = "$app:R1" },
                new AsInstruction { Context = "$app:Total" },
                new EvaluateInstruction(),
            ],
            Fixtures.AppOperation(result.Module!, "Start").Body);
    }

    [Fact]
    public void A_record_is_not_evaluated()
    {
        var ir = RecordsInsideEachOther(1);
        var statement = ir["operations"]![0]!["body"]![0]!;
        statement["target"] = statement["target"]!["value"]!.DeepClone();

        AssertRefused(ir, DiagnosticCodes.InvalidProgram, "Only contexts can be evaluated, but this is $app:R1.");
    }

    [Fact]
    public void As_with_a_record_without_a_primary_value_is_refused()
    {
        var ir = RecordsInsideEachOther(1);
        ir["records"]![0]!["fields"]![0]!["isPrimary"] = false;

        AssertRefused(ir, DiagnosticCodes.InvalidProgram, "'$app:R1' has no primary value, so 'as' can't create it.");
    }

    [Fact]
    public void A_number_does_not_stand_for_a_record_that_holds_one()
    {
        var ir = RecordsInsideEachOther(1);
        var target = ir["operations"]![0]!["body"]![0]!["target"]!;
        target["value"] = target["value"]!["value"]!.DeepClone();

        AssertRefused(ir, DiagnosticCodes.InvalidProgram, "'as' gives Num, but the primary value of '$app:Total' is $app:R1.");
    }

    [Fact]
    public void Values_as_deep_as_the_language_allows_compile()
    {
        // Rede.Language allows values 100 deep, and JSON readers stop at 64 levels unless told otherwise.
        var result = RedeCompiler.Compile(ToDeepJson(RecordsInsideEachOther(100)));

        Assert.Empty(result.Diagnostics);
        Assert.Equal(103, Fixtures.AppOperation(result.Module!, "Start").Body.Count);
        Assert.Null(BytecodeSerializer.Read(result.Bytecode.Span).Error);
    }

    [Fact]
    public void Values_too_deep_to_read_are_refused()
    {
        var result = RedeCompiler.Compile(ToDeepJson(RecordsInsideEachOther(1000)));

        Assert.Equal(DiagnosticCodes.MalformedInput, Assert.Single(result.Diagnostics).Code);
    }

    private static void AssertRefused(JsonObject ir, string code, string message)
    {
        var diagnostic = Assert.Single(RedeCompiler.Compile(ir.ToJsonString()).Diagnostics);
        Assert.Equal((code, message), (diagnostic.Code, diagnostic.Message));
    }

    private static string ToDeepJson(JsonObject ir) => ir.ToJsonString(new() { MaxDepth = 5000 });

    /// <summary>
    /// A program that evaluates <c>7 as R1 as R2 … as Total</c>: R1 is a record that holds a Num, each record after it
    /// holds the one before, and the context Total holds the last.
    /// </summary>
    private static JsonObject RecordsInsideEachOther(int count)
    {
        var records = new JsonArray();
        var value = new JsonObject { ["kind"] = "literal", ["type"] = "Num", ["value"] = "7" };
        var type = "Num";
        for (var number = 1; number <= count; number++)
        {
            var id = $"$app:R{number}";
            records.Add(Holding(id, type));
            value = As(value, id);
            type = id;
        }

        return new JsonObject
        {
            ["irVersion"] = 1,
            ["languageVersion"] = "0.2.0",
            ["isComplete"] = true,
            ["contexts"] = new JsonArray(Holding("$app:Total", type)),
            ["records"] = records,
            ["operations"] = new JsonArray(new JsonObject
            {
                ["id"] = "$app:Start",
                ["name"] = "Start",
                ["qualifications"] = new JsonArray(new JsonObject { ["kind"] = "whenInitialized" }),
                ["body"] = new JsonArray(new JsonObject { ["kind"] = "evaluate", ["target"] = As(value, "$app:Total") }),
            }),
        };
    }

    private static JsonObject As(JsonObject value, string id) =>
        new() { ["kind"] = "as", ["type"] = id, ["context"] = id, ["value"] = value };

    /// <summary>A type whose primary value has the type given.</summary>
    private static JsonObject Holding(string id, string type)
    {
        var field = new JsonObject { ["name"] = "itself", ["type"] = type, ["isPrimary"] = true };
        if (type == "Num")
        {
            field["default"] = new JsonObject { ["type"] = "Num", ["value"] = "0" };
        }

        return new JsonObject { ["id"] = id, ["name"] = id["$app:".Length..], ["fields"] = new JsonArray(field) };
    }
}
