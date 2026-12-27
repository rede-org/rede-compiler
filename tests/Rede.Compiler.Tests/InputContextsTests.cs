using System.Text.Json.Nodes;
using Rede.Compiler.Bytecode;
using Rede.Compiler.Compilation;
using Rede.Compiler.Contracts.Bytecode;
using Rede.Compiler.Diagnostics;
using Rede.Compiler.Tests.Support;

namespace Rede.Compiler.Tests;

/// <summary>Evaluating an operation's input contexts by name (S-INPUT-1), from Rede.Language's <c>input-contexts</c> case.</summary>
public sealed class InputContextsTests
{
    private const string ConsoleMessage = "rede.console:Console Message";

    [Fact]
    public void Bytecode_matches_the_golden_file() =>
        Fixtures.AssertGolden("input-contexts/input-contexts.redebc", RedeCompiler.Compile(Fixtures.InputContextsIr()).Bytecode.ToArray());

    [Fact]
    public void The_listing_matches_the_golden_file() =>
        Fixtures.AssertGolden("input-contexts/input-contexts.listing.txt", BytecodeListing.Format(RedeCompiler.Compile(Fixtures.InputContextsIr()).Module!));

    [Fact]
    public void Each_input_is_pushed_by_name_and_evaluated_alone() =>
        AssertBody(Compile(Evaluate(Input("a")), Evaluate(Input("b"))), "input a", "evaluate", "input b", "evaluate");

    [Fact]
    public void Written_bytecode_reads_back_with_its_names()
    {
        var read = BytecodeSerializer.Read(RedeCompiler.Compile(Fixtures.InputContextsIr()).Bytecode.Span);

        Assert.Null(read.Error);
        AssertBody(read.Module!, "input a", "evaluate", "input b", "evaluate");
    }

    [Fact]
    public void Inputs_evaluated_together_keep_the_order_written() =>
        AssertBody(Compile(Evaluate(Together(Input("b"), Input("a")))), "input b", "input a", "evaluate 2 together");

    [Fact]
    public void One_input_can_be_used_more_than_once()
    {
        AssertBody(Compile(Evaluate(Input("a")), Evaluate(Input("a"))), "input a", "evaluate", "input a", "evaluate");
        AssertBody(Compile(Evaluate(Together(Input("a"), Input("a")))), "input a", "input a", "evaluate 2 together");
    }

    [Fact]
    public void An_operation_that_evaluates_its_only_input_compiles()
    {
        // It causes itself without end. Stopping that is the runtime's part (S-TERM-1).
        var ir = Ir(Evaluate(Input("a")));
        SayTogether(ir)["parameters"]!.AsArray().RemoveAt(1);

        AssertBody(RedeCompiler.Compile(ir.ToJsonString()).Module!, "input a", "evaluate");
    }

    [Theory]
    [InlineData("c")]
    [InlineData("A")]
    [InlineData("")]
    public void A_name_that_is_not_a_parameter_is_refused(string name)
    {
        var diagnostic = AssertRefused(Ir(Evaluate(Input(name))), DiagnosticCodes.UnresolvedReference);

        Assert.Contains($"'{name}' is not a parameter", diagnostic.Message, StringComparison.Ordinal);
        Assert.Equal("$app:Say Together", diagnostic.Symbol);
    }

    [Fact]
    public void An_unknown_name_is_reported_where_it_is_used()
    {
        var ir = JsonNode.Parse(Fixtures.InputContextsIr())!.AsObject();
        SayTogether(ir)["body"]![0]!["target"]!["name"] = "c";

        var location = AssertRefused(ir, DiagnosticCodes.UnresolvedReference).Location!;

        Assert.Equal((10, 18), (location.StartLine, location.StartColumn));
    }

    [Fact]
    public void Another_operations_parameter_is_refused() =>
        AssertRefused(Ir(Evaluate(Input("message"))), DiagnosticCodes.UnresolvedReference);

    [Fact]
    public void An_unknown_name_among_contexts_evaluated_together_is_refused() =>
        AssertRefused(Ir(Evaluate(Together(Input("a"), Input("c")))), DiagnosticCodes.UnresolvedReference);

    [Theory]
    [InlineData("String")]
    [InlineData("$app:Missing")]
    public void A_type_other_than_the_parameters_is_refused(string type)
    {
        var diagnostic = AssertRefused(Ir(Evaluate(Input("a", type))), DiagnosticCodes.InvalidProgram);

        Assert.Contains($"has type '{type}'", diagnostic.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void An_input_as_the_value_of_as_is_refused()
    {
        var target = new JsonObject { ["kind"] = "as", ["type"] = ConsoleMessage, ["context"] = ConsoleMessage, ["value"] = Input("a") };

        AssertRefused(Ir(Evaluate(target)), DiagnosticCodes.InvalidProgram);
    }

    [Fact]
    public void An_input_without_a_name_is_refused()
    {
        var missing = Input("a");
        missing.Remove("name");
        AssertRefused(Ir(Evaluate(missing)), DiagnosticCodes.MalformedInput);

        var empty = Input("a");
        empty["name"] = null;
        AssertRefused(Ir(Evaluate(empty)), DiagnosticCodes.MalformedInput);
    }

    [Fact]
    public void A_parameter_that_is_not_a_context_is_reported_once()
    {
        var ir = Ir(Evaluate(Input("a", "String")));
        SayTogether(ir)["parameters"]![0]!["type"] = "String";

        AssertRefused(ir, DiagnosticCodes.UnresolvedReference);
    }

    private static BytecodeModule Compile(params JsonObject[] body)
    {
        var result = RedeCompiler.Compile(Ir(body).ToJsonString());
        Assert.Empty(result.Diagnostics);
        return result.Module!;
    }

    /// <summary>The conformance case's IR, with another body for <c>Say Together</c>, which has the parameters a and b.</summary>
    private static JsonObject Ir(params JsonObject[] body)
    {
        var ir = JsonNode.Parse(Fixtures.InputContextsIr())!.AsObject();
        SayTogether(ir)["body"] = new JsonArray([.. body]);
        return ir;
    }

    private static JsonObject SayTogether(JsonObject ir) =>
        ir["operations"]!.AsArray().Select(node => node!.AsObject()).Single(operation => (string?)operation["id"] == "$app:Say Together");

    private static JsonObject Evaluate(JsonObject target) => new() { ["kind"] = "evaluate", ["target"] = target };

    private static JsonObject Input(string name, string type = ConsoleMessage) => new() { ["kind"] = "input", ["name"] = name, ["type"] = type };

    private static JsonObject Together(params JsonObject[] contexts) =>
        new() { ["kind"] = "operable", ["type"] = "Operable", ["contexts"] = new JsonArray([.. contexts]) };

    /// <summary>Compares the body of <c>Say Together</c> with instructions written as in the listing.</summary>
    private static void AssertBody(BytecodeModule module, params string[] expected)
    {
        var body = Fixtures.AppOperation(module, "Say Together").Body;

        Assert.Equal(expected, body.Select(instruction => instruction switch
        {
            InputInstruction input => $"input {input.Name}",
            EvaluateInstruction => "evaluate",
            EvaluateTogetherInstruction together => $"evaluate {together.Count} together",
            _ => instruction.ToString(),
        }));
    }

    private static CompilerDiagnostic AssertRefused(JsonObject ir, string code)
    {
        var result = RedeCompiler.Compile(ir.ToJsonString());

        Assert.False(result.Succeeded);
        Assert.True(result.Bytecode.IsEmpty);
        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(code, diagnostic.Code);
        return diagnostic;
    }
}
