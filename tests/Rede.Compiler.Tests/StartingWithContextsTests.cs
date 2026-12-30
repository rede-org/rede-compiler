using System.Text.Json.Nodes;
using Rede.Compiler.Compilation;
using Rede.Compiler.Contracts.Bytecode;
using Rede.Compiler.Diagnostics;
using Rede.Compiler.Tests.Support;
using static Rede.Compiler.Tests.Support.TestProgram;

namespace Rede.Compiler.Tests;

/// <summary>Operations that require contexts the application is started with (L009, S-INIT-2).</summary>
public sealed class StartingWithContextsTests
{
    [Fact]
    public void The_conformance_case_matches_its_golden_files() => Fixtures.AssertConformance("starting-with-contexts");

    [Fact]
    public void An_operation_at_startup_keeps_its_parameters()
    {
        var result = RedeCompiler.Compile(AtStartup("Score", "Message").ToJsonString());

        Assert.Empty(result.Diagnostics);
        var operation = Fixtures.AppOperation(result.Module!, "Test");
        Assert.IsType<WhenInitializedQualification>(Assert.Single(operation.Qualifications));
        Assert.Equal(["$app:Score", "$app:Message"], operation.Parameters.Select(parameter => parameter.Type));
    }

    [Fact]
    public void An_operation_at_startup_requires_at_most_one_context_of_a_type()
    {
        var diagnostic = Assert.Single(RedeCompiler.Compile(AtStartup("Score", "Message", "Score").ToJsonString()).Diagnostics);

        Assert.Equal(DiagnosticCodes.InvalidProgram, diagnostic.Code);
        Assert.Equal("'$app:Test' can't occur 'when initialized', because it requires more than one '$app:Score' and an application starts with at most one context of each type.", diagnostic.Message);
        Assert.Equal("$app:Test", diagnostic.Symbol);
    }

    [Fact]
    public void An_operation_that_is_evaluated_can_require_two_contexts_of_a_type()
    {
        var ir = AtStartup("Score", "Score");
        ir["operations"]![0]!["qualifications"] = new JsonArray();

        Assert.Empty(RedeCompiler.Compile(ir.ToJsonString()).Diagnostics);
    }

    [Fact]
    public void The_final_check_refuses_two_contexts_of_a_type_at_startup()
    {
        var module = RedeCompiler.Compile(AtStartup("Score", "Message").ToJsonString()).Module!;
        var operation = module.Operations[0];
        var parameters = operation.Parameters.Select(parameter => parameter with { Type = "$app:Score" }).ToArray();

        var problems = BytecodeValidator.Validate(module with { Operations = [operation with { Parameters = parameters }] });

        Assert.Equal(["Operation '$app:Test' occurs when initialized, so it can't require more than one context of a type."], problems);
    }

    /// <summary>The program with an operation at startup that requires these contexts, and no logic.</summary>
    private static JsonObject AtStartup(params string[] contexts)
    {
        var program = Program();
        var operation = program["operations"]![0]!;
        operation["qualifications"] = new JsonArray(new JsonObject { ["kind"] = "whenInitialized" });
        operation["parameters"] = new JsonArray([.. contexts.Select((context, index) => new JsonObject { ["name"] = $"given{index}", ["type"] = $"$app:{context}" })]);
        return program;
    }
}
