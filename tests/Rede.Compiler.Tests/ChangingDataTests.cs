using System.Text;
using System.Text.Json.Nodes;
using Rede.Compiler.Compilation;
using Rede.Compiler.Contracts.Bytecode;
using Rede.Compiler.Diagnostics;
using Rede.Compiler.Tests.Support;
using static Rede.Compiler.Tests.Support.TestProgram;

namespace Rede.Compiler.Tests;

/// <summary>Changing the data of contexts with <c>is</c> (L015, S-DATA-2, S-DATA-3).</summary>
public sealed class ChangingDataTests
{
    private const string Point = "$app:Point";

    [Fact]
    public void The_conformance_case_matches_its_golden_files() => Fixtures.AssertConformance("changing-data");

    [Fact]
    public void A_place_is_named_from_the_context_to_the_data()
    {
        // segment(start)(x) is 5
        var body = Instructions(Change((Read(Read(Given("segment"), "start", Point), "x", "Num"), Num("5"))));

        Assert.Equal(2, body.Count);
        Assert.Equal(["segment(start,x)"], Places(body[1]));
    }

    [Fact]
    public void Every_value_is_worked_out_before_anything_is_set()
    {
        // segment(start, finish) is {segment(finish), segment(start)}
        var body = Instructions(Change((Start(), Finish()), (Finish(), Start())));

        Assert.Equal(["input segment", "read finish", "input segment", "read start"], body.Take(4).Select(Describe));
        Assert.Equal(["segment(start)", "segment(finish)"], Places(Assert.Single(body.Skip(4))));
    }

    [Fact]
    public void Only_data_of_something_with_a_name_can_be_changed()
    {
        const string Message = "Only the data of a context that the operation has, or a number, text or record that it has named, can be changed.";

        // A name for a context never moves to another. The others are a value, and the data of a new context that nobody has.
        AssertRefused(DiagnosticCodes.InvalidProgram, Message, Change((Given("score"), Given("score"))));
        AssertRefused(DiagnosticCodes.InvalidProgram, Message, Change((Num("1"), Num("2"))));
        AssertRefused(DiagnosticCodes.InvalidProgram, Message, Change((Read(As(Num("1"), "$app:Score"), "itself", "Num"), Num("2"))));
    }

    [Fact]
    public void A_value_of_another_type_is_refused()
    {
        AssertRefused(DiagnosticCodes.InvalidProgram, "Data of type Num can't be changed to a value of type String.",
            Change((Read(Given("score"), "itself", "Num"), Text("1"))));
        AssertRefused(DiagnosticCodes.InvalidProgram, "Data of type $app:Point can't be changed to a value of type Num.", Change((Start(), Num("1"))));
    }

    [Fact]
    public void A_change_of_nothing_is_refused() =>
        AssertRefused(DiagnosticCodes.InvalidProgram, "A change must have something to change.", Change());

    [Fact]
    public void A_null_change_is_refused()
    {
        var change = Change();
        change["changes"] = new JsonArray((JsonNode?)null);

        Assert.Equal(DiagnosticCodes.MalformedInput, Assert.Single(Compile(change).Diagnostics).Code);
    }

    [Fact]
    public void The_final_check_catches_changes_that_can_not_be_made()
    {
        PushInstruction one = new() { Value = new BytecodeValue { Type = "Num", Value = "1" } };

        Assert.Empty(Problems(one, To("segment", "start", "x")));
        AssertProblem("'change' needs at least one place", new ChangeInstruction { Places = [] });
        AssertProblem("'change' names a place in 'score' that doesn't exist", one, To("score"));
        AssertProblem("'change' names a place in 'score' that doesn't exist", one, To("score", "itself", "x"));
        AssertProblem("'change' names a place in 'other' that doesn't exist", one, To("other", "x"));
        AssertProblem("'change' needs 1 value(s)", To("score", "itself"));
        AssertProblem("'change' received Num for data of type String", one, To("score", "reason"));
    }

    [Theory]
    [InlineData("places")]
    [InlineData("path")]
    public void Null_places_and_names_are_unreadable(string property)
    {
        var module = JsonNode.Parse(RedeCompiler.Compile(Program(Change((Read(Given("score"), "itself", "Num"), Num("1")))).ToJsonString()).Bytecode.Span)!;
        var change = module["operations"]![0]!["body"]![1]!;
        (property == "places" ? change : change["places"]![0]!)[property] = new JsonArray((JsonNode?)null);

        Assert.Contains("a list contains null", BytecodeSerializer.Read(Encoding.UTF8.GetBytes(module.ToJsonString())).Error, StringComparison.Ordinal);
    }

    private static JsonObject Start() => Read(Given("segment"), "start", Point);

    private static JsonObject Finish() => Read(Given("segment"), "finish", Point);

    private static ChangeInstruction To(string name, params string[] path) => new() { Places = [new BytecodePlace { Name = name, Path = path }] };

    private static IEnumerable<string> Places(BytecodeInstruction instruction) =>
        Assert.IsType<ChangeInstruction>(instruction).Places.Select(place => $"{place.Name}({string.Join(",", place.Path)})");

    private static string Describe(BytecodeInstruction instruction) => instruction switch
    {
        InputInstruction input => $"input {input.Name}",
        ReadInstruction read => $"read {read.Name}",
        _ => instruction.GetType().Name,
    };

    private static void AssertProblem(string expected, params BytecodeInstruction[] body) =>
        Assert.Contains(expected, Assert.Single(Problems(body)), StringComparison.Ordinal);
}
