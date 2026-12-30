using System.Text;
using System.Text.Json.Nodes;
using Rede.Compiler.Compilation;
using Rede.Compiler.Contracts.Bytecode;
using Rede.Compiler.Diagnostics;
using Rede.Compiler.Tests.Support;
using static Rede.Compiler.Tests.Support.TestProgram;

namespace Rede.Compiler.Tests;

/// <summary>Operations that occur only for some values of the contexts they require (L010, S-WHEN-1).</summary>
public sealed class ConditionsTests
{
    private static BytecodeModule Conditions() => RedeCompiler.Compile(Fixtures.ConformanceIr("conditions")).Module!;

    [Fact]
    public void The_conformance_case_matches_its_golden_files() => Fixtures.AssertConformance("conditions");

    [Fact]
    public void A_condition_works_out_its_left_value_and_then_its_right()
    {
        // when count > 0
        var condition = Assert.IsType<ConditionQualification>(Assert.Single(Fixtures.AppOperation(Conditions(), "Count Down").Qualifications));

        Assert.Equal(("greater", false), (condition.Comparison, condition.Negated));
        Assert.Equal(
            [
                new InputInstruction { Name = "count" },
                new ReadInstruction { Name = "itself" },
                new PushInstruction { Value = new BytecodeValue { Type = "Num", Value = "0" } },
            ],
            condition.Values);
    }

    [Fact]
    public void Qualifications_keep_their_order_and_not()
    {
        Assert.Collection(
            Fixtures.AppOperation(Conditions(), "Start").Qualifications,
            first => Assert.IsType<WhenInitializedQualification>(first),
            second => Assert.IsType<ConditionQualification>(second));
        Assert.Equal([false, true], Fixtures.AppOperation(Conditions(), "Fizz").Qualifications.Cast<ConditionQualification>().Select(condition => condition.Negated));
    }

    [Fact]
    public void Debug_information_maps_each_condition()
    {
        var module = Conditions();
        var debug = module.Debug!.Symbols.Single(symbol => symbol.Id == "$app:In Range").Conditions!;

        // The two conditions are on lines of their own.
        Assert.Equal([16, 17], debug.Select(condition => condition.Location!.StartLine));
        Assert.All(debug, condition => Assert.Equal(3, condition.Instructions.Count));
        Assert.Null(module.Debug.Symbols.Single(symbol => symbol.Id == "rede.console:Write Console Message").Conditions);
    }

    [Fact]
    public void A_condition_can_qualify_an_external_operation()
    {
        var ir = JsonNode.Parse(Fixtures.ConformanceIr("conditions"))!;
        var external = ir["operations"]!.AsArray().Single(operation => (bool)operation!["isExternal"]!)!;
        var message = (string)external["parameters"]![0]!["type"]!;
        external["qualifications"] = new JsonArray(Condition(
            "equal", Read(Expression("input", message, ("name", "message")), "itself", "String"), Text(""), negated: true));

        Assert.Empty(RedeCompiler.Compile(ir.ToJsonString()).Diagnostics);
    }

    [Theory]
    [InlineData("equal", true)]
    [InlineData("less", false)]
    [InlineData("greater", false)]
    [InlineData("lessOrEqual", false)]
    [InlineData("greaterOrEqual", false)]
    public void Text_can_only_be_equal(string comparison, bool isSupported)
    {
        Assert.True(Compile(Condition(comparison, Num("1"), Num("2"))).Succeeded);

        var text = Compile(Condition(comparison, Text("a"), Text("b")));
        Assert.Equal(isSupported, text.Succeeded);
        if (!isSupported)
        {
            AssertRefused(DiagnosticCodes.InvalidProgram, $"A condition can't compare String with String by '{comparison}'.", text);
        }
    }

    [Fact]
    public void Values_that_can_not_be_compared_are_refused()
    {
        AssertRefused(DiagnosticCodes.InvalidProgram, "A condition can't compare Num with String by 'equal'.", Compile(Condition("equal", Num("1"), Text("1"))));
        AssertRefused(DiagnosticCodes.InvalidProgram, "A condition can't compare $app:Score with $app:Score by 'equal'.", Compile(Condition("equal", Given("score"), Given("score"))));
    }

    [Fact]
    public void An_unknown_comparison_is_not_supported() =>
        AssertRefused(DiagnosticCodes.UnsupportedConstruct, "The comparison 'almost' can't be compiled yet.", Compile(Condition("almost", Num("1"), Num("2"))));

    [Fact]
    public void The_final_check_catches_conditions_that_can_not_be_checked()
    {
        PushInstruction one = new() { Value = new BytecodeValue { Type = "Num", Value = "1" } };
        PushInstruction text = new() { Value = new BytecodeValue { Type = "String", Value = "1" } };

        AssertProblem("'almost' is not a comparison", "almost", one, one);
        AssertProblem("leaves 1 value(s) on the stack instead of 2", "equal", one);
        AssertProblem("leaves 3 value(s) on the stack instead of 2", "equal", one, one, one);
        AssertProblem("'less' can't compare String with String", "less", text, text);
        AssertProblem("only a body can evaluate, change or name anything", "equal", new InputInstruction { Name = "score" }, new EvaluateInstruction(), one, one);
    }

    [Fact]
    public void The_final_check_catches_debug_information_out_of_step_with_the_conditions()
    {
        var module = Conditions();
        var symbols = module.Debug!.Symbols.Select(symbol => symbol with { Conditions = symbol.Conditions?.Skip(1).ToList() });

        Assert.Contains(
            BytecodeValidator.Validate(module with { Debug = module.Debug with { Symbols = [.. symbols] } }),
            problem => problem.Contains("'$app:Fizz' doesn't map the instructions of its conditions", StringComparison.Ordinal));
    }

    [Fact]
    public void Null_instructions_in_a_condition_are_unreadable()
    {
        var module = JsonNode.Parse(BytecodeSerializer.Write(Conditions()))!;
        var operation = module["operations"]!.AsArray().First(operation => (string?)operation!["id"] == "$app:Count Down")!;
        operation["qualifications"]![0]!["values"]![0] = null;

        Assert.Contains("a list contains null", BytecodeSerializer.Read(Encoding.UTF8.GetBytes(module.ToJsonString())).Error, StringComparison.Ordinal);
    }

    private static CompilationResult Compile(JsonObject condition) => RedeCompiler.Compile(WithCondition(condition).ToJsonString());

    private static void AssertRefused(string code, string message, CompilationResult result)
    {
        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal((code, message), (diagnostic.Code, diagnostic.Message));
    }

    private static void AssertProblem(string expected, string comparison, params BytecodeInstruction[] values)
    {
        var module = RedeCompiler.Compile(Program().ToJsonString()).Module!;
        var operation = module.Operations[0] with { Qualifications = [new ConditionQualification { Comparison = comparison, Values = values }] };

        Assert.Contains(expected, Assert.Single(BytecodeValidator.Validate(module with { Operations = [operation], Debug = null })), StringComparison.Ordinal);
    }
}
