using Rede.Compiler.Contracts.Bytecode;
using Rede.Compiler.Diagnostics;
using Rede.Compiler.Tests.Support;
using static Rede.Compiler.Tests.Support.TestProgram;

namespace Rede.Compiler.Tests;

/// <summary>Arithmetic on numbers, and on contexts and records that hold one (L013, S-NUM-2, S-NUM-3).</summary>
public sealed class ArithmeticTests
{
    [Fact]
    public void The_conformance_case_matches_its_golden_files() => Fixtures.AssertConformance("arithmetic");

    [Fact]
    public void The_left_side_is_worked_out_first_and_decides_the_type()
    {
        // evaluate score - 1
        var body = Instructions(Evaluate(Operator("subtract", Given("score"), Num("1"))));

        Assert.Equal(
            [
                new InputInstruction { Name = "score" },
                new PushInstruction { Value = new BytecodeValue { Type = "Num", Value = "1" } },
                new OperatorInstruction { Operator = "subtract", Type = "$app:Score" },
                new EvaluateInstruction(),
            ],
            body);
    }

    [Theory]
    [InlineData("add")]
    [InlineData("subtract")]
    [InlineData("multiply")]
    [InlineData("divide")]
    [InlineData("remainder")]
    public void Every_operator_works_on_numbers(string name) =>
        Assert.Equal(new OperatorInstruction { Operator = name, Type = "Num" }, Instructions(Evaluate(As(Operator(name, Num("7"), Num("2")), "$app:Score")))[2]);

    [Fact]
    public void A_record_that_holds_a_number_has_the_operators_too() =>
        Assert.Equal(
            new NegativeInstruction { Type = "$app:Points" },
            Instructions(Evaluate(As(Negative(Read(Given("total"), "itself", "$app:Points")), "$app:Total")))[2]);

    [Theory]
    [InlineData("message")] // Its primary value is text.
    [InlineData("segment")] // It has no primary value.
    [InlineData("total")] // Its primary value is a record. That the record holds a number isn't enough.
    public void A_context_that_is_not_itself_a_number_has_no_arithmetic(string input)
    {
        var type = (string)Given(input)["type"]!;

        AssertRefused(DiagnosticCodes.InvalidProgram, $"'add' needs a Num, or a context or record whose primary value is one, on its left side, but this is {type}.",
            Evaluate(Operator("add", Given(input), Num("1"))));
        AssertRefused(DiagnosticCodes.InvalidProgram, $"Only a Num, or a context or record whose primary value is one, has a negative, but this is {type}.",
            Evaluate(Negative(Given(input))));
    }

    [Fact]
    public void The_right_side_is_always_a_number() =>
        AssertRefused(DiagnosticCodes.InvalidProgram, "'multiply' needs a Num on its right side, but this is $app:Score.",
            Evaluate(Operator("multiply", Given("score"), Given("score"))));

    [Fact]
    public void A_stated_type_other_than_the_left_sides_is_refused()
    {
        var sum = Operator("add", Given("score"), Num("1"));
        sum["type"] = "Num";

        AssertRefused(DiagnosticCodes.InvalidProgram, "The IR gives this value the type 'Num', but its type is $app:Score.", Evaluate(As(sum, "$app:Score")));
    }

    [Fact]
    public void An_unknown_operator_is_not_supported() =>
        AssertRefused(DiagnosticCodes.UnsupportedConstruct, "The operator 'power' can't be compiled yet.", Evaluate(Operator("power", Given("score"), Num("2"))));

    [Fact]
    public void The_final_check_catches_operators_that_can_not_work()
    {
        var score = new InputInstruction { Name = "score" };
        var number = new PushInstruction { Value = new BytecodeValue { Type = "Num", Value = "1" } };
        var evaluate = new EvaluateInstruction();

        Assert.Empty(Problems(score, number, new OperatorInstruction { Operator = "add", Type = "$app:Score" }, new NegativeInstruction { Type = "$app:Score" }, evaluate));
        AssertProblem("'power' is not an operator", score, number, new OperatorInstruction { Operator = "power", Type = "$app:Score" });
        AssertProblem("'add' needs two values", score, new OperatorInstruction { Operator = "add", Type = "$app:Score" });
        AssertProblem("'add' for $app:Score received Num and $app:Score", number, score, new OperatorInstruction { Operator = "add", Type = "$app:Score" }, evaluate);
        AssertProblem("'negative' needs a value", new NegativeInstruction { Type = "Num" });
        AssertProblem("'negative' for $app:Message received $app:Message", new InputInstruction { Name = "message" }, new NegativeInstruction { Type = "$app:Message" }, evaluate);
    }

    private static void AssertProblem(string expected, params BytecodeInstruction[] body) =>
        Assert.Contains(expected, Assert.Single(Problems(body)), StringComparison.Ordinal);
}
