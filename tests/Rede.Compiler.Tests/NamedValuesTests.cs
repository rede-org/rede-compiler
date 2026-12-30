using System.Text.Json.Nodes;
using Rede.Compiler.Contracts.Bytecode;
using Rede.Compiler.Diagnostics;
using Rede.Compiler.Tests.Support;
using static Rede.Compiler.Tests.Support.TestProgram;

namespace Rede.Compiler.Tests;

/// <summary>New instances with some of their data given, and values with a name (L016, S-NEW-1).</summary>
public sealed class NamedValuesTests
{
    private const string Score = "$app:Score";

    [Fact]
    public void The_conformance_case_matches_its_golden_files() => Fixtures.AssertConformance("named-values");

    [Fact]
    public void Given_data_is_worked_out_in_the_order_written()
    {
        // evaluate Score ["Won", itself[1]], if the primary value were written last
        var body = Instructions(Evaluate(New(Score, ("reason", Text("Won")), ("itself", Num("1")))));

        Assert.Equal(["Won", "1"], body.OfType<PushInstruction>().Select(push => push.Value.Value));
        var instance = Assert.IsType<NewInstruction>(body[2]);
        Assert.Equal(Score, instance.Type);
        Assert.Equal(["reason", "itself"], instance.Data);
    }

    [Fact]
    public void A_named_context_can_be_evaluated_read_and_changed()
    {
        // given is Score, given is 5, evaluate given
        var body = Instructions(
            Name("given", New(Score)),
            Change((Read(Named("given", Score), "itself", "Num"), Num("5"))),
            Evaluate(Named("given", Score)));

        Assert.Equal(new NameInstruction { Name = "given" }, body[1]);
        Assert.Equal(["itself"], Assert.Single(Assert.IsType<ChangeInstruction>(body[3]).Places).Path);
        Assert.Equal(new NamedInstruction { Name = "given" }, body[4]);
    }

    [Fact]
    public void A_named_number_text_or_record_is_replaced_as_a_whole()
    {
        var body = Instructions(
            Name("count", Num("0")),
            Name("point", New("$app:Point")),
            Change((Named("count", "Num"), Operator("add", Named("count", "Num"), Num("1"))), (Named("point", "$app:Point"), Read(Given("segment"), "start", "$app:Point"))));

        var places = Assert.IsType<ChangeInstruction>(body[^1]).Places;
        Assert.Equal(["count", "point"], places.Select(place => place.Name));
        Assert.All(places, place => Assert.Empty(place.Path));
    }

    [Fact]
    public void A_name_does_not_move_to_another_context() =>
        AssertRefused(DiagnosticCodes.InvalidProgram, "Only the data of a context that the operation has, or a number, text or record that it has named, can be changed.",
            Name("given", New(Score)), Change((Named("given", Score), Given("score"))));

    [Fact]
    public void A_name_is_given_before_it_is_used()
    {
        AssertRefused(DiagnosticCodes.UnresolvedReference, "'$app:Test' uses 'count' before naming it.", Evaluate(As(Named("count", "Num"), Score)));
        AssertRefused(DiagnosticCodes.UnresolvedReference, "'$app:Test' uses 'count' before naming it.", Name("count", Operator("add", Named("count", "Num"), Num("1"))));
    }

    [Fact]
    public void A_name_is_given_once()
    {
        AssertRefused(DiagnosticCodes.InvalidProgram, "'$app:Test' already has something named 'count'.", Name("count", Num("1")), Name("count", Num("2")));
        AssertRefused(DiagnosticCodes.InvalidProgram, "'$app:Test' already has something named 'score'.", Name("score", Num("1")));
    }

    [Fact]
    public void Names_belong_to_one_operation()
    {
        var program = Program(Name("count", Num("1")));
        var second = program["operations"]![0]!.DeepClone();
        second["id"] = "$app:Second";
        program["operations"]!.AsArray().Add(second);
        Assert.Empty(Compilation.RedeCompiler.Compile(program.ToJsonString()).Diagnostics);

        second["body"] = new JsonArray(Evaluate(As(Named("count", "Num"), Score)));
        Assert.Contains("'$app:Second' uses 'count' before naming it", Assert.Single(Compilation.RedeCompiler.Compile(program.ToJsonString()).Diagnostics).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_mistake_in_a_named_value_is_reported_once() =>
        AssertRefused(DiagnosticCodes.UnresolvedReference, "'$app:Score' has no data named 'x'.",
            Name("count", Read(Given("score"), "x", "Num")), Evaluate(As(Named("count", "Num"), Score)));

    [Fact]
    public void Instances_that_can_not_be_made_are_refused()
    {
        AssertRefused(DiagnosticCodes.UnresolvedReference, "A new instance needs a context or record, but 'Num' is neither.", Evaluate(New("Num")));
        AssertRefused(DiagnosticCodes.UnresolvedReference, "'$app:Score' has no data named 'x'.", Evaluate(New(Score, ("x", Num("1")))));
        AssertRefused(DiagnosticCodes.InvalidProgram, "'itself' of a new '$app:Score' is given more than once.", Evaluate(New(Score, ("itself", Num("1")), ("itself", Num("2")))));
        AssertRefused(DiagnosticCodes.InvalidProgram, "'reason' of a new '$app:Score' needs a value of type String, but this is Num.", Evaluate(New(Score, ("reason", Num("1")))));
    }

    [Fact]
    public void A_null_in_the_given_data_is_refused()
    {
        var instance = New(Score);
        instance["data"] = new JsonArray((JsonNode?)null);

        Assert.Equal(DiagnosticCodes.MalformedInput, Assert.Single(Compile(Evaluate(instance)).Diagnostics).Code);
    }

    [Fact]
    public void The_final_check_catches_names_and_instances_that_can_not_work()
    {
        PushInstruction one = new() { Value = new BytecodeValue { Type = "Num", Value = "1" } };
        NameInstruction name = new() { Name = "count" };
        NamedInstruction named = new() { Name = "count" };

        Assert.Empty(Problems(one, name, named, new ChangeInstruction { Places = [new BytecodePlace { Name = "count", Path = [] }] }));
        AssertProblem("'named' uses 'count', which has not been named", named);
        AssertProblem("'name' needs a value", name);
        AssertProblem("which the operation already has", one, name, one, name);
        AssertProblem("which the operation already has", one, new NameInstruction { Name = "score" });
        AssertProblem("'new' names 'Num', which is not a context or record", new NewInstruction { Type = "Num", Data = [] });
        AssertProblem("'new' gives 'x', which '$app:Score' doesn't have", one, new NewInstruction { Type = Score, Data = ["x"] });
        AssertProblem("'new' needs 1 value(s)", new NewInstruction { Type = Score, Data = ["itself"] });
        AssertProblem("'new' received Num for 'reason'", one, new NewInstruction { Type = Score, Data = ["reason"] }, new EvaluateInstruction());
        AssertProblem("the same data more than once", one, one, new NewInstruction { Type = Score, Data = ["itself", "itself"] }, new EvaluateInstruction());
    }

    private static void AssertProblem(string expected, params BytecodeInstruction[] body) =>
        Assert.Contains(expected, Assert.Single(Problems(body)), StringComparison.Ordinal);
}
