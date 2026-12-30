using Rede.Compiler.Contracts.Bytecode;
using Rede.Compiler.Diagnostics;
using Rede.Compiler.Tests.Support;
using static Rede.Compiler.Tests.Support.TestProgram;

namespace Rede.Compiler.Tests;

/// <summary>Turning a number into text with <c>to</c> (L018, S-TO-1).</summary>
public sealed class ConvertingTests
{
    [Fact]
    public void The_conformance_case_matches_its_golden_files() => Fixtures.AssertConformance("converting");

    [Fact]
    public void A_number_is_converted_before_it_is_used()
    {
        // evaluate 7 to Message
        var body = Instructions(Evaluate(As(Convert(Num("7")), "$app:Message")));

        Assert.Equal([typeof(PushInstruction), typeof(ConvertInstruction), typeof(AsInstruction), typeof(EvaluateInstruction)], body.Select(instruction => instruction.GetType()));
        Assert.Equal(new ConvertInstruction { Type = "String" }, body[1]);
    }

    [Fact]
    public void Any_other_conversion_is_not_supported()
    {
        AssertRefused(DiagnosticCodes.UnsupportedConstruct, "Converting String to Num can't be compiled yet; only a Num can be converted, to a String.",
            Evaluate(As(Convert(Text("7"), "Num"), "$app:Score")));
        AssertRefused(DiagnosticCodes.UnsupportedConstruct, "Converting $app:Score to String can't be compiled yet; only a Num can be converted, to a String.",
            Evaluate(As(Convert(Given("score")), "$app:Message")));
    }

    [Fact]
    public void The_final_check_catches_conversions_that_can_not_work()
    {
        var text = new PushInstruction { Value = new BytecodeValue { Type = "String", Value = "7" } };

        Assert.Contains("'convert' needs a value", Assert.Single(Problems(new ConvertInstruction { Type = "String" })), StringComparison.Ordinal);
        Assert.Contains("'convert' can't convert to 'Num'", Assert.Single(Problems(text, new ConvertInstruction { Type = "Num" })), StringComparison.Ordinal);
        Assert.Contains(
            "'convert' received String",
            Assert.Single(Problems(text, new ConvertInstruction { Type = "String" }, new AsInstruction { Context = "$app:Message" }, new EvaluateInstruction())),
            StringComparison.Ordinal);
    }
}
