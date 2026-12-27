using Rede.Compiler.Contracts.Bytecode;
using Rede.Compiler.Diagnostics;
using Rede.Compiler.Tests.Support;
using static Rede.Compiler.Tests.Support.TestProgram;

namespace Rede.Compiler.Tests;

/// <summary>Values inside text, and joining text with <c>+</c> (L017, S-TEXT-1).</summary>
public sealed class TextWithValuesTests
{
    [Fact]
    public void The_conformance_case_matches_its_golden_files() => Fixtures.AssertConformance("text-with-values");

    [Fact]
    public void Parts_are_worked_out_in_order_and_then_joined()
    {
        // evaluate "Points: \(score)!" as Message
        var body = Instructions(Evaluate(As(Parts(Text("Points: "), Convert(Read(Given("score"), "itself", "Num")), Text("!")), "$app:Message")));

        Assert.Equal(["Points: ", "!"], body.OfType<PushInstruction>().Select(push => push.Value.Value));
        Assert.Equal(new TextInstruction { Count = 3 }, body[5]);
    }

    [Fact]
    public void A_context_that_is_itself_text_can_be_joined() =>
        Assert.Equal(new OperatorInstruction { Operator = "join", Type = "$app:Message" }, Instructions(Evaluate(Operator("join", Given("message"), Text("!"))))[2]);

    [Fact]
    public void Text_and_numbers_do_not_mix()
    {
        AssertRefused(DiagnosticCodes.InvalidProgram, "Every part of a text must be a String, but this is Num.", Evaluate(As(Parts(Text("a"), Num("1")), "$app:Message")));
        AssertRefused(DiagnosticCodes.InvalidProgram, "'join' needs a String on its right side, but this is Num.", Evaluate(Operator("join", Given("message"), Num("1"))));
        AssertRefused(DiagnosticCodes.InvalidProgram, "'join' needs a String, or a context or record whose primary value is one, on its left side, but this is $app:Score.",
            Evaluate(Operator("join", Given("score"), Text("1"))));
        AssertRefused(DiagnosticCodes.InvalidProgram, "'add' needs a Num, or a context or record whose primary value is one, on its left side, but this is $app:Message.",
            Evaluate(Operator("add", Given("message"), Num("1"))));
    }

    [Fact]
    public void Text_without_parts_is_refused() =>
        AssertRefused(DiagnosticCodes.InvalidProgram, "Text made of parts needs at least one.", Evaluate(As(Parts(), "$app:Message")));

    [Fact]
    public void A_null_part_is_refused() =>
        Assert.Equal(DiagnosticCodes.MalformedInput, Assert.Single(Compile(Evaluate(As(Parts(Text("a"), null), "$app:Message"))).Diagnostics).Code);

    [Fact]
    public void The_final_check_catches_text_that_can_not_be_made()
    {
        Assert.Contains("'text' needs a count of at least 1, not 0", Assert.Single(Problems(new TextInstruction { Count = 0 })), StringComparison.Ordinal);
        Assert.Contains("'text' needs 1 values", Assert.Single(Problems(new TextInstruction { Count = 1 })), StringComparison.Ordinal);
        Assert.Contains(
            "'text' received $app:Score",
            Assert.Single(Problems(new InputInstruction { Name = "score" }, new TextInstruction { Count = 1 }, new AsInstruction { Context = "$app:Message" }, new EvaluateInstruction())),
            StringComparison.Ordinal);
    }
}
