using Rede.Compiler.Contracts.Bytecode;
using Rede.Compiler.Diagnostics;
using Rede.Compiler.Tests.Support;
using static Rede.Compiler.Tests.Support.TestProgram;

namespace Rede.Compiler.Tests;

/// <summary>Reading the data inside contexts and records (L014, S-DATA-1).</summary>
public sealed class ReadingDataTests
{
    [Fact]
    public void The_conformance_case_matches_its_golden_files() => Fixtures.AssertConformance("reading-data");

    [Fact]
    public void Each_step_is_a_read_of_what_is_on_the_stack()
    {
        // evaluate segment(start)(x) as Score
        var body = Instructions(Evaluate(As(Read(Read(Given("segment"), "start", "$app:Point"), "x", "Num"), "$app:Score")));

        Assert.Equal(
            [
                new InputInstruction { Name = "segment" },
                new ReadInstruction { Name = "start" },
                new ReadInstruction { Name = "x" },
                new AsInstruction { Context = "$app:Score" },
                new EvaluateInstruction(),
            ],
            body);
    }

    [Fact]
    public void A_record_that_is_read_can_be_the_value_of_as() =>
        Assert.Equal(4, Instructions(Evaluate(As(Read(Given("total"), "itself", "$app:Points"), "$app:Total"))).Count);

    [Fact]
    public void Data_the_type_does_not_have_is_refused() =>
        AssertRefused(DiagnosticCodes.UnresolvedReference, "'$app:Segment' has no data named 'middle'.",
            Evaluate(As(Read(Given("segment"), "middle", "Num"), "$app:Score")));

    [Fact]
    public void Reading_from_a_plain_value_is_refused() =>
        AssertRefused(DiagnosticCodes.InvalidProgram, "Only contexts and records have data to read, but this is Num.",
            Evaluate(As(Read(Num("5"), "itself", "Num"), "$app:Score")));

    [Fact]
    public void A_stated_type_that_is_not_the_fields_is_refused() =>
        AssertRefused(DiagnosticCodes.InvalidProgram, "The IR gives this value the type 'Num', but its type is String.",
            Evaluate(As(Read(Given("message"), "itself", "Num"), "$app:Score")));

    [Fact]
    public void Data_that_is_read_is_not_evaluated() =>
        AssertRefused(DiagnosticCodes.InvalidProgram, "Only contexts can be evaluated, but this is $app:Point.",
            Evaluate(Read(Given("segment"), "start", "$app:Point")));

    [Fact]
    public void The_final_check_catches_reads_that_can_not_work()
    {
        Assert.Contains("'read' needs a context or record", Assert.Single(Problems(new ReadInstruction { Name = "x" })), StringComparison.Ordinal);
        Assert.Contains("'read' names 'x', which '$app:Score' doesn't have", Assert.Single(Problems(new InputInstruction { Name = "score" }, new ReadInstruction { Name = "x" })), StringComparison.Ordinal);
        Assert.Contains(
            "'read' received Num, which has no data",
            Assert.Single(Problems(new InputInstruction { Name = "score" }, new ReadInstruction { Name = "itself" }, new ReadInstruction { Name = "itself" })),
            StringComparison.Ordinal);
    }
}
