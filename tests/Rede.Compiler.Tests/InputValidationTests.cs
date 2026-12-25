using System.Text.Json.Nodes;
using Rede.Compiler.Compilation;
using Rede.Compiler.Contracts.Bytecode;
using Rede.Compiler.Diagnostics;
using Rede.Compiler.Tests.Support;

namespace Rede.Compiler.Tests;

/// <summary>IR the compiler must refuse, each with exactly the diagnostic named.</summary>
public sealed class InputValidationTests
{
    [Fact]
    public void Incomplete_ir_is_refused()
    {
        var ir = Fixtures.HelloWorldIrNode();
        ir["isComplete"] = false;

        AssertRefused(ir, DiagnosticCodes.IncompleteProgram);
    }

    [Fact]
    public void Missing_completeness_counts_as_incomplete()
    {
        var ir = Fixtures.HelloWorldIrNode();
        ir.Remove("isComplete");

        AssertRefused(ir, DiagnosticCodes.IncompleteProgram);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public void Unknown_ir_versions_are_refused(int version)
    {
        var ir = Fixtures.HelloWorldIrNode();
        ir["irVersion"] = version;

        var diagnostic = AssertRefused(ir, DiagnosticCodes.UnsupportedIrVersion);
        Assert.Contains($"IR version {version}", diagnostic.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_newer_ir_version_is_refused_before_its_shape_is_read()
    {
        // A future version may change shapes entirely; the version must be checked first.
        AssertRefused("""{ "irVersion": 2, "isComplete": true, "operations": "a different shape" }""", DiagnosticCodes.UnsupportedIrVersion);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("""{ "isComplete": true }""")]
    [InlineData("""{ "irVersion": "1", "isComplete": true }""")]
    [InlineData("""{ "irVersion": 1, "isComplete": true, "operations": 5 }""")]
    public void Malformed_input_is_refused(string json) => AssertRefused(json, DiagnosticCodes.MalformedInput);

    [Fact]
    public void Comments_trailing_commas_and_unknown_properties_are_accepted()
    {
        var json = Fixtures.HelloWorldIr().Replace(
            "\"irVersion\": 1,",
            "// a comment\n\"irVersion\": 1, \"someFutureField\": { \"x\": [1, 2,], },",
            StringComparison.Ordinal);

        Assert.True(RedeCompiler.Compile(json).Succeeded);
    }

    [Fact]
    public void Duplicate_symbol_ids_are_refused()
    {
        var ir = Fixtures.HelloWorldIrNode();
        var operations = ir["operations"]!.AsArray();
        operations.Add(operations[1]!.DeepClone());

        AssertRefused(ir, DiagnosticCodes.DuplicateSymbol);
    }

    [Fact]
    public void An_unknown_context_in_as_is_refused()
    {
        var ir = Fixtures.HelloWorldIrNode();
        Fixtures.EvaluateTarget(ir)["context"] = "rede.console:Console Mesage";

        var diagnostic = AssertRefused(ir, DiagnosticCodes.UnresolvedReference);
        Assert.Equal("$app:Output Hello World", diagnostic.Symbol);
        Assert.Equal((5, 18), (diagnostic.Location!.StartLine, diagnostic.Location.StartColumn));
    }

    [Fact]
    public void A_parameter_that_is_not_a_context_is_refused()
    {
        var ir = Fixtures.HelloWorldIrNode();
        ir["operations"]![0]!["parameters"]![0]!["type"] = "String";

        AssertRefused(ir, DiagnosticCodes.UnresolvedReference);
    }

    [Fact]
    public void Ordering_against_an_unknown_operation_is_refused()
    {
        var ir = Fixtures.HelloWorldIrNode();
        Fixtures.OutputHelloWorld(ir)["ordering"] = new JsonArray(new JsonObject { ["relation"] = "before", ["operation"] = "$app:Nothing" });

        AssertRefused(ir, DiagnosticCodes.UnresolvedReference);
    }

    [Fact]
    public void An_unknown_ordering_relation_is_refused()
    {
        var ir = Fixtures.HelloWorldIrNode();
        Fixtures.OutputHelloWorld(ir)["ordering"] = new JsonArray(new JsonObject { ["relation"] = "during", ["operation"] = "rede.console:Write Console Message" });

        AssertRefused(ir, DiagnosticCodes.InvalidProgram);
    }

    [Fact]
    public void Ordering_is_carried_into_the_bytecode()
    {
        var ir = Fixtures.HelloWorldIrNode();
        Fixtures.OutputHelloWorld(ir)["ordering"] = new JsonArray(new JsonObject { ["relation"] = "before", ["operation"] = "rede.console:Write Console Message" });

        var operation = Fixtures.AppOperation(RedeCompiler.Compile(ir.ToJsonString()).Module!, "Output Hello World");

        var ordering = Assert.Single(operation.Ordering);
        Assert.Equal(("before", "rede.console:Write Console Message"), (ordering.Relation, ordering.Operation));
    }

    [Fact]
    public void Evaluating_a_value_that_is_not_a_context_is_refused()
    {
        var ir = Fixtures.HelloWorldIrNode();
        var body = Fixtures.OutputHelloWorld(ir)["body"]![0]!.AsObject();
        body["target"] = Fixtures.EvaluateTarget(ir)["value"]!.DeepClone();

        AssertRefused(ir, DiagnosticCodes.InvalidProgram);
    }

    [Fact]
    public void As_with_a_value_unsuited_to_the_primary_value_is_refused()
    {
        var ir = Fixtures.HelloWorldIrNode();
        var literal = Fixtures.EvaluateTarget(ir)["value"]!;
        literal["type"] = "Int";
        literal["value"] = "5";

        AssertRefused(ir, DiagnosticCodes.InvalidProgram);
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("")]
    [InlineData("-")]
    [InlineData("1.5")]
    [InlineData("+1")]
    public void Non_canonical_int_defaults_are_refused(string value)
    {
        var ir = Fixtures.HelloWorldIrNode();
        var field = ir["contexts"]![0]!["fields"]![0]!;
        field["type"] = "Int";
        field["default"] = new JsonObject { ["type"] = "Int", ["value"] = value };

        // The 'as' now also mismatches (a String into an Int); only the default is under test here.
        var result = RedeCompiler.Compile(ir.ToJsonString());
        Assert.Contains(result.Diagnostics, d => d.Code == DiagnosticCodes.InvalidProgram && d.Message.Contains("is not an Int", StringComparison.Ordinal));
    }

    [Fact]
    public void A_built_in_field_without_a_default_is_refused()
    {
        var ir = Fixtures.HelloWorldIrNode();
        ir["contexts"]![0]!["fields"]![0]!.AsObject().Remove("default");

        AssertRefused(ir, DiagnosticCodes.InvalidProgram);
    }

    [Fact]
    public void A_context_inside_a_context_is_refused()
    {
        var ir = Fixtures.HelloWorldIrNode();
        var fields = ir["contexts"]![0]!["fields"]!.AsArray();
        fields.Add(new JsonObject { ["name"] = "inner", ["type"] = "rede.console:Console Message", ["isPrimary"] = false, ["isDefaultExplicit"] = false });

        AssertRefused(ir, DiagnosticCodes.InvalidProgram);
    }

    [Fact]
    public void An_unknown_field_type_is_refused()
    {
        var ir = Fixtures.HelloWorldIrNode();
        ir["contexts"]![0]!["fields"]![0]!["type"] = "?error";

        Assert.Contains(RedeCompiler.Compile(ir.ToJsonString()).Diagnostics, d => d.Code == DiagnosticCodes.UnresolvedReference);
    }

    [Fact]
    public void Records_compile_with_default_instances()
    {
        var ir = Fixtures.HelloWorldIrNode();
        ir["records"] = new JsonArray(new JsonObject
        {
            ["id"] = "$app:Point",
            ["name"] = "Point",
            ["fields"] = new JsonArray(
                new JsonObject { ["name"] = "x", ["type"] = "Int", ["isPrimary"] = false, ["default"] = new JsonObject { ["type"] = "Int", ["value"] = "-1" } }),
        });
        ir["contexts"]![0]!["fields"]!.AsArray().Add(new JsonObject { ["name"] = "at", ["type"] = "$app:Point", ["isPrimary"] = false });

        var module = RedeCompiler.Compile(ir.ToJsonString()).Module!;

        Assert.Null(module.Types[0].Fields[1].Default);
        Assert.Equal("-1", module.Types[1].Fields[0].Default!.Value);
    }

    [Fact]
    public void An_external_operation_with_a_body_is_refused()
    {
        var ir = Fixtures.HelloWorldIrNode();
        ir["operations"]![0]!["body"] = Fixtures.OutputHelloWorld(ir)["body"]!.DeepClone();

        AssertRefused(ir, DiagnosticCodes.InvalidProgram);
    }

    [Fact]
    public void An_external_operation_outside_a_capability_is_refused()
    {
        var ir = Fixtures.HelloWorldIrNode();
        ir["capabilities"] = new JsonArray();

        AssertRefused(ir, DiagnosticCodes.InvalidProgram);
    }

    [Fact]
    public void A_repeated_field_name_is_refused()
    {
        var ir = Fixtures.HelloWorldIrNode();
        var fields = ir["contexts"]![0]!["fields"]!.AsArray();
        var copy = fields[0]!.DeepClone();
        copy["isPrimary"] = false;
        fields.Add(copy);

        var diagnostic = AssertRefused(ir, DiagnosticCodes.InvalidProgram);
        Assert.Contains("'itself'", diagnostic.Message, StringComparison.Ordinal);
        Assert.Equal("rede.console:Console Message", diagnostic.Symbol);
        Assert.NotNull(diagnostic.Location);
    }

    [Fact]
    public void A_second_primary_value_is_refused()
    {
        var ir = Fixtures.HelloWorldIrNode();
        var fields = ir["contexts"]![0]!["fields"]!.AsArray();
        var copy = fields[0]!.DeepClone();
        copy["name"] = "other";
        fields.Add(copy);

        var diagnostic = AssertRefused(ir, DiagnosticCodes.InvalidProgram);
        Assert.Contains("second primary value", diagnostic.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_repeated_parameter_name_is_refused()
    {
        var ir = Fixtures.HelloWorldIrNode();
        var parameters = ir["operations"]![0]!["parameters"]!.AsArray();
        parameters.Add(parameters[0]!.DeepClone());

        var diagnostic = AssertRefused(ir, DiagnosticCodes.InvalidProgram);
        Assert.Contains("'message'", diagnostic.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_record_that_contains_itself_is_refused()
    {
        var ir = Fixtures.HelloWorldIrNode();
        ir["records"] = new JsonArray(Record("$app:Node", "$app:Node"));

        var diagnostic = AssertRefused(ir, DiagnosticCodes.InvalidProgram);
        Assert.Equal("$app:Node", diagnostic.Symbol);
    }

    [Fact]
    public void Records_that_contain_each_other_are_refused_but_not_records_that_contain_them()
    {
        var ir = Fixtures.HelloWorldIrNode();
        ir["records"] = new JsonArray(Record("$app:Outer", "$app:A"), Record("$app:A", "$app:B"), Record("$app:B", "$app:A"));

        var result = RedeCompiler.Compile(ir.ToJsonString());

        Assert.False(result.Succeeded);
        Assert.All(result.Diagnostics, diagnostic => Assert.Equal(DiagnosticCodes.InvalidProgram, diagnostic.Code));
        Assert.Equal(["$app:A", "$app:B"], result.Diagnostics.Select(diagnostic => diagnostic.Symbol));
    }

    [Fact]
    public void A_record_used_by_two_fields_does_not_contain_itself()
    {
        var ir = Fixtures.HelloWorldIrNode();
        ir["records"] = new JsonArray(Record("$app:Segment", "$app:Point", "$app:Point"), Record("$app:Point"));

        Assert.True(RedeCompiler.Compile(ir.ToJsonString()).Succeeded);
    }

    [Theory]
    [InlineData("capabilities")]
    [InlineData("documents")]
    [InlineData("contexts")]
    [InlineData("records")]
    [InlineData("operations")]
    [InlineData("behaviors")]
    [InlineData("compositions")]
    public void A_null_list_or_item_is_refused(string property)
    {
        var ir = Fixtures.HelloWorldIrNode();
        ir[property] = null;
        AssertRefused(ir, DiagnosticCodes.MalformedInput);

        ir[property] = new JsonArray((JsonNode?)null);
        AssertRefused(ir, DiagnosticCodes.MalformedInput);
    }

    [Theory]
    [InlineData("parameters")]
    [InlineData("qualifications")]
    [InlineData("ordering")]
    [InlineData("body")]
    public void A_null_item_in_an_operation_is_refused(string property)
    {
        var ir = Fixtures.HelloWorldIrNode();
        Fixtures.OutputHelloWorld(ir)[property] = new JsonArray((JsonNode?)null);

        AssertRefused(ir, DiagnosticCodes.MalformedInput);
    }

    [Fact]
    public void A_null_field_id_or_value_is_refused()
    {
        var field = Fixtures.HelloWorldIrNode();
        field["contexts"]![0]!["fields"] = new JsonArray((JsonNode?)null);
        AssertRefused(field, DiagnosticCodes.MalformedInput);

        var id = Fixtures.HelloWorldIrNode();
        Fixtures.OutputHelloWorld(id)["id"] = null;
        AssertRefused(id, DiagnosticCodes.MalformedInput);

        var value = Fixtures.HelloWorldIrNode();
        Fixtures.EvaluateTarget(value)["value"] = null;
        AssertRefused(value, DiagnosticCodes.MalformedInput);
    }

    [Fact]
    public void An_operation_at_startup_that_requires_contexts_is_not_supported_yet()
    {
        var ir = Fixtures.HelloWorldIrNode();
        Fixtures.OutputHelloWorld(ir)["parameters"] = ir["operations"]![0]!["parameters"]!.DeepClone();

        var diagnostic = AssertRefused(ir, DiagnosticCodes.UnsupportedConstruct);
        Assert.Contains("can't be started with contexts yet", diagnostic.Message, StringComparison.Ordinal);
        Assert.Equal("$app:Output Hello World", diagnostic.Symbol);
    }

    [Fact]
    public void An_int_literal_compiles()
    {
        var ir = Fixtures.HelloWorldIrNode();
        var field = ir["contexts"]![0]!["fields"]![0]!;
        field["type"] = "Int";
        field["default"] = new JsonObject { ["type"] = "Int", ["value"] = "0" };
        var literal = Fixtures.EvaluateTarget(ir)["value"]!;
        literal["type"] = "Int";
        literal["value"] = "-7";

        var body = Fixtures.AppOperation(RedeCompiler.Compile(ir.ToJsonString()).Module!, "Output Hello World").Body;

        Assert.Equal(new BytecodeValue { Type = "Int", Value = "-7" }, Assert.IsType<PushInstruction>(body[0]).Value);
    }

    [Fact]
    public void As_on_a_context_without_a_primary_value_is_refused()
    {
        var ir = Fixtures.HelloWorldIrNode();
        ir["contexts"]![0]!["fields"]![0]!["isPrimary"] = false;

        var diagnostic = AssertRefused(ir, DiagnosticCodes.InvalidProgram);
        Assert.Contains("has no primary value", diagnostic.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Separate_problems_are_all_reported()
    {
        var ir = Fixtures.HelloWorldIrNode();
        ir["contexts"]![0]!["fields"]![0]!.AsObject().Remove("default");
        ir["operations"]![0]!["parameters"]![0]!["type"] = "$app:Missing";
        Fixtures.EvaluateTarget(ir)["value"]!["kind"] = "someFutureKind";

        Assert.Equal(
            [DiagnosticCodes.InvalidProgram, DiagnosticCodes.UnresolvedReference, DiagnosticCodes.UnsupportedConstruct],
            RedeCompiler.Compile(ir.ToJsonString()).Diagnostics.Select(diagnostic => diagnostic.Code));
    }

    [Fact]
    public void Missing_locations_and_unlisted_documents_are_accepted()
    {
        var ir = Fixtures.HelloWorldIrNode();
        ir["documents"] = new JsonArray();
        Fixtures.EvaluateTarget(ir).Remove("location");

        var debug = RedeCompiler.Compile(ir.ToJsonString()).Module!.Debug!;

        var instructions = debug.Symbols.Single(symbol => symbol.Id == "$app:Output Hello World").Instructions;
        Assert.Null(instructions[1]);
        Assert.Equal("tests/conformance/hello-world/main.rede", debug.Documents[instructions[2]!.Document].Path);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void Evaluating_fewer_than_two_contexts_together_is_refused(int count)
    {
        var ir = Fixtures.HelloWorldIrNode();
        SetTarget(ir, Operable([.. Enumerable.Range(0, count).Select(_ => Fixtures.EvaluateTarget(ir).DeepClone())]));

        AssertRefused(ir, DiagnosticCodes.InvalidProgram);
    }

    [Fact]
    public void Evaluating_a_plain_value_together_with_a_context_is_refused()
    {
        var ir = Fixtures.HelloWorldIrNode();
        var target = Fixtures.EvaluateTarget(ir);
        SetTarget(ir, Operable(target.DeepClone(), target["value"]!.DeepClone()));

        var diagnostic = AssertRefused(ir, DiagnosticCodes.InvalidProgram);
        Assert.Contains("this is String", diagnostic.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Contexts_grouped_anywhere_but_after_evaluate_are_refused()
    {
        var inGroup = Fixtures.HelloWorldIrNode();
        var target = Fixtures.EvaluateTarget(inGroup);
        SetTarget(inGroup, Operable(target.DeepClone(), Operable(target.DeepClone(), target.DeepClone())));
        AssertRefused(inGroup, DiagnosticCodes.InvalidProgram);

        var asValue = Fixtures.HelloWorldIrNode();
        target = Fixtures.EvaluateTarget(asValue);
        target["value"] = Operable(target.DeepClone(), target.DeepClone());
        AssertRefused(asValue, DiagnosticCodes.InvalidProgram);
    }

    [Fact]
    public void A_null_context_in_a_group_is_refused()
    {
        var ir = Fixtures.HelloWorldIrNode();
        SetTarget(ir, Operable(Fixtures.EvaluateTarget(ir).DeepClone(), null));

        AssertRefused(ir, DiagnosticCodes.MalformedInput);
    }

    [Theory]
    [InlineData("behaviors")]
    [InlineData("compositions")]
    public void Behaviors_and_compositions_are_not_supported_yet(string property)
    {
        var ir = Fixtures.HelloWorldIrNode();
        ir[property] = new JsonArray(new JsonObject { ["id"] = "$app:Thing", ["name"] = "Thing", ["origin"] = "$app" });

        AssertRefused(ir, DiagnosticCodes.UnsupportedConstruct);
    }

    [Theory]
    [InlineData("contextInstance")]
    [InlineData("contextType")]
    [InlineData("fieldAccess")]
    [InlineData("someFutureKind")]
    public void Expressions_of_other_kinds_are_not_supported_yet(string kind)
    {
        var ir = Fixtures.HelloWorldIrNode();
        Fixtures.EvaluateTarget(ir)["value"] = new JsonObject { ["kind"] = kind, ["type"] = "String", ["context"] = "rede.console:Console Message" };

        AssertRefused(ir, DiagnosticCodes.UnsupportedConstruct);
    }

    [Theory]
    [InlineData("expression")]
    [InlineData("someFutureStatement")]
    public void Statements_other_than_evaluate_are_not_supported_yet(string kind)
    {
        var ir = Fixtures.HelloWorldIrNode();
        Fixtures.OutputHelloWorld(ir)["body"]![0]!["kind"] = kind;

        AssertRefused(ir, DiagnosticCodes.UnsupportedConstruct);
    }

    [Fact]
    public void Unknown_qualifications_are_not_supported_yet()
    {
        var ir = Fixtures.HelloWorldIrNode();
        Fixtures.OutputHelloWorld(ir)["qualifications"]![0]!["kind"] = "whenSomethingElse";

        AssertRefused(ir, DiagnosticCodes.UnsupportedConstruct);
    }

    private static void SetTarget(JsonObject ir, JsonNode target) => Fixtures.OutputHelloWorld(ir)["body"]![0]!["target"] = target;

    private static JsonObject Operable(params JsonNode?[] contexts) =>
        new() { ["kind"] = "operable", ["type"] = "Operable", ["contexts"] = new JsonArray(contexts) };

    /// <summary>A record with one field of each record type given.</summary>
    private static JsonObject Record(string id, params string[] fieldTypes) => new()
    {
        ["id"] = id,
        ["name"] = id,
        ["fields"] = new JsonArray([.. fieldTypes.Select((type, index) => new JsonObject { ["name"] = $"field{index}", ["type"] = type, ["isPrimary"] = false })]),
    };

    private static CompilerDiagnostic AssertRefused(JsonObject ir, string code) => AssertRefused(ir.ToJsonString(), code);

    private static CompilerDiagnostic AssertRefused(string json, string code)
    {
        var result = RedeCompiler.Compile(json);

        Assert.False(result.Succeeded);
        Assert.True(result.Bytecode.IsEmpty);
        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(code, diagnostic.Code);
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        return diagnostic;
    }
}
