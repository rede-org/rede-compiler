using System.Text;
using System.Text.Json.Nodes;
using Rede.Compiler.Compilation;
using Rede.Compiler.Contracts.Bytecode;
using Rede.Compiler.Tests.Support;

namespace Rede.Compiler.Tests;

/// <summary>The .redebc encoding and load-time validation (Rede.Compiler.Contracts), as a runtime uses them.</summary>
public sealed class BytecodeFormatTests
{
    private static BytecodeModule HelloWorld() => RedeCompiler.Compile(Fixtures.HelloWorldIr()).Module!;

    [Fact]
    public void Reading_written_bytecode_gives_back_the_same_bytes()
    {
        var bytes = BytecodeSerializer.Write(HelloWorld());

        var read = BytecodeSerializer.Read(bytes);

        Assert.Null(read.Error);
        Assert.Equal(bytes, BytecodeSerializer.Write(read.Module!));
    }

    [Fact]
    public void The_hello_world_module_is_valid() => Assert.Empty(BytecodeValidator.Validate(HelloWorld()));

    [Fact]
    public void Output_uses_lf_line_endings_and_no_byte_order_mark()
    {
        var bytes = BytecodeSerializer.Write(HelloWorld());

        Assert.False(bytes.AsSpan().StartsWith(Encoding.UTF8.Preamble));
        Assert.DoesNotContain((byte)'\r', bytes);
        Assert.Equal((byte)'\n', bytes[^1]);
    }

    [Fact]
    public void Non_ascii_text_is_kept_readable()
    {
        var module = HelloWorld();
        var body = Fixtures.AppOperation(module, "Output Hello World").Body;

        var text = Encoding.UTF8.GetString(BytecodeSerializer.Write(WithAppBody([Push("String", "Olá, Rede! \"quoted\""), .. body.Skip(1)])));

        Assert.Contains("Olá, Rede! \\\"quoted\\\"", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{ "bytecodeVersion": 0 }""", "not Rede bytecode")]
    [InlineData("""{ "format": "other", "bytecodeVersion": 0 }""", "not Rede bytecode")]
    [InlineData("""{ "format": "redebc" }""", "no valid \"bytecodeVersion\"")]
    [InlineData("""{ "format": "redebc", "bytecodeVersion": "0" }""", "no valid \"bytecodeVersion\"")]
    [InlineData("""{ "format": "redebc", "bytecodeVersion": 1 }""", "version 1 is not supported")]
    [InlineData("not json", "not valid Rede bytecode")]
    [InlineData("""{ "format": "\ud800", "bytecodeVersion": 0 }""", "not valid Rede bytecode")]
    [InlineData("""{ "format": "redebc", "bytecodeVersion": 0, "irVersion": 1, "languageVersion": "\ud800" }""", "not valid Rede bytecode")]
    public void Reading_refuses_files_that_are_not_supported_bytecode(string json, string expected)
    {
        var read = BytecodeSerializer.Read(Encoding.UTF8.GetBytes(json));

        Assert.Null(read.Module);
        Assert.Contains(expected, read.Error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("capabilities")]
    [InlineData("types")]
    [InlineData("operations")]
    public void Reading_refuses_a_null_list_or_item(string property)
    {
        AssertUnreadable(module => module[property] = null);
        AssertUnreadable(module => module[property] = new JsonArray((JsonNode?)null));
    }

    [Theory]
    [InlineData("parameters")]
    [InlineData("qualifications")]
    [InlineData("ordering")]
    [InlineData("body")]
    public void Reading_refuses_a_null_list_or_item_in_an_operation(string property)
    {
        AssertUnreadable(module => module["operations"]![0]![property] = null);
        AssertUnreadable(module => module["operations"]![0]![property] = new JsonArray((JsonNode?)null));
    }

    [Fact]
    public void Reading_refuses_null_where_a_value_is_needed()
    {
        AssertUnreadable(module => module["operations"]![0]!["id"] = null);
        AssertUnreadable(module => module["operations"]![0]!["body"]![0]!["value"] = null);
        AssertUnreadable(module => module["types"]![0]!["fields"] = new JsonArray((JsonNode?)null));
        AssertUnreadable(module => module["debug"]!["symbols"] = new JsonArray((JsonNode?)null));
    }

    [Fact]
    public void Reading_refuses_instructions_it_does_not_know()
    {
        AssertUnreadable(module => module["operations"]![0]!["body"]![0]!["op"] = "someFutureInstruction");
        AssertUnreadable(module => module["operations"]![0]!["body"]![0]!.AsObject().Remove("op"));
    }

    [Fact]
    public void An_instruction_without_a_location_is_readable()
    {
        var module = JsonNode.Parse(BytecodeSerializer.Write(HelloWorld()))!;
        module["debug"]!["symbols"]![1]!["instructions"]![0] = null;

        var read = BytecodeSerializer.Read(Encoding.UTF8.GetBytes(module.ToJsonString()));

        Assert.Null(read.Error);
        Assert.Empty(BytecodeValidator.Validate(read.Module!));
    }

    [Fact]
    public void Validation_catches_a_stack_underflow()
    {
        var module = WithAppBody([new EvaluateInstruction()]);

        Assert.Contains(BytecodeValidator.Validate(module), p => p.Contains("needs a context instance", StringComparison.Ordinal));
    }

    [Fact]
    public void Validation_catches_values_left_on_the_stack()
    {
        var module = WithAppBody([Push("String", "x")]);

        Assert.Contains(BytecodeValidator.Validate(module), p => p.Contains("leaves 1 value(s)", StringComparison.Ordinal));
    }

    [Fact]
    public void Validation_catches_evaluating_a_plain_value()
    {
        var module = WithAppBody([Push("String", "x"), new EvaluateInstruction()]);

        Assert.Contains(BytecodeValidator.Validate(module), p => p.Contains("is not a context", StringComparison.Ordinal));
    }

    [Fact]
    public void Validation_catches_as_with_the_wrong_value_type()
    {
        var module = WithAppBody([Push("Num", "1"), new AsInstruction { Context = "rede.console:Console Message" }, new EvaluateInstruction()]);

        Assert.Contains(BytecodeValidator.Validate(module), p => p.Contains("received Num", StringComparison.Ordinal));
    }

    [Fact]
    public void Evaluating_together_is_valid_with_as_many_contexts_as_its_count()
    {
        var module = WithAppBody([.. Message("x"), .. Message("y"), new EvaluateTogetherInstruction { Count = 2 }]) with { Debug = null };

        Assert.Empty(BytecodeValidator.Validate(module));
    }

    [Theory]
    [InlineData(1, "needs a count of at least 2, not 1")]
    [InlineData(3, "needs 3 context instances")]
    [InlineData(int.MaxValue, "context instances on the stack")]
    public void Validation_catches_evaluating_together_with_the_wrong_count(int count, string expected)
    {
        var module = WithAppBody([.. Message("x"), .. Message("y"), new EvaluateTogetherInstruction { Count = count }]);

        Assert.Contains(BytecodeValidator.Validate(module), p => p.Contains(expected, StringComparison.Ordinal));
    }

    [Fact]
    public void Validation_catches_evaluating_a_plain_value_together_with_a_context()
    {
        var module = WithAppBody([Push("String", "x"), .. Message("y"), new EvaluateTogetherInstruction { Count = 2 }]);

        Assert.Contains(BytecodeValidator.Validate(module), p => p.Contains("'evaluateTogether' received String", StringComparison.Ordinal));
    }

    [Fact]
    public void Validation_catches_an_input_that_is_not_a_parameter()
    {
        var module = WithAppBody([new InputInstruction { Name = "message" }, new EvaluateInstruction()]);

        Assert.Contains(BytecodeValidator.Validate(module), p => p.Contains("'input' names 'message', which is not a parameter", StringComparison.Ordinal));
    }

    [Fact]
    public void An_input_puts_a_context_of_its_parameters_type_on_the_stack()
    {
        var parameter = new BytecodeParameter { Name = "message", Type = "rede.console:Console Message" };
        var input = new InputInstruction { Name = "message" };

        Assert.Empty(BytecodeValidator.Validate(WithAppBody([input, new EvaluateInstruction()], parameter) with { Debug = null }));

        // Its type is the context, so it isn't a value 'as' can take.
        var asValue = WithAppBody([input, new AsInstruction { Context = "rede.console:Console Message" }, new EvaluateInstruction()], parameter);
        Assert.Contains(BytecodeValidator.Validate(asValue), p => p.Contains("'as' received rede.console:Console Message", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("$app:Say Hello", "$app")]
    [InlineData("npm:console:Write", "npm:console")]
    [InlineData("no origin", "")]
    public void The_last_colon_separates_a_symbols_origin_from_its_name(string id, string origin) =>
        Assert.Equal(origin, SymbolIds.OriginOf(id));

    [Fact]
    public void Validation_catches_an_unknown_context()
    {
        var module = WithAppBody([Push("String", "x"), new AsInstruction { Context = "$app:Missing" }, new EvaluateInstruction()]);

        Assert.Contains(BytecodeValidator.Validate(module), p => p.Contains("'$app:Missing', which is not a context", StringComparison.Ordinal));
    }

    [Fact]
    public void Validation_accepts_as_with_a_record_but_not_evaluating_it()
    {
        var points = new BytecodeDataType
        {
            Id = "$app:Points",
            Kind = BytecodeDataTypeKind.Record,
            Fields = [new BytecodeField { Name = "itself", Type = "Num", IsPrimary = true, Default = new BytecodeValue { Type = "Num", Value = "0" } }],
        };
        var module = WithAppBody([Push("Num", "2.5"), new AsInstruction { Context = points.Id }, new EvaluateInstruction()]);

        var problem = Assert.Single(BytecodeValidator.Validate(module with { Types = [.. module.Types, points] }));

        Assert.Contains("'evaluate' received $app:Points, which is not a context", problem, StringComparison.Ordinal);
    }

    [Fact]
    public void Validation_catches_records_that_contain_themselves()
    {
        var a = new BytecodeDataType { Id = "$app:A", Kind = BytecodeDataTypeKind.Record, Fields = [new BytecodeField { Name = "b", Type = "$app:B" }] };
        var b = new BytecodeDataType { Id = "$app:B", Kind = BytecodeDataTypeKind.Record, Fields = [new BytecodeField { Name = "a", Type = "$app:A" }] };
        var module = HelloWorld() with { Types = [.. HelloWorld().Types, a, b] };

        var problems = BytecodeValidator.Validate(module);

        Assert.Contains(problems, p => p.Contains("'$app:A' contains itself", StringComparison.Ordinal));
        Assert.Contains(problems, p => p.Contains("'$app:B' contains itself", StringComparison.Ordinal));
    }

    [Fact]
    public void Validation_catches_debug_information_out_of_step_with_the_code()
    {
        var module = WithAppBody([Push("String", "x"), new AsInstruction { Context = "rede.console:Console Message" }, new EvaluateInstruction(), Push("String", "y"), new AsInstruction { Context = "rede.console:Console Message" }, new EvaluateInstruction()]);

        Assert.Contains(BytecodeValidator.Validate(module), p => p.Contains("maps 3 instruction(s), but it has 6", StringComparison.Ordinal));
    }

    [Fact]
    public void Validation_catches_an_external_operation_without_its_capability()
    {
        var module = HelloWorld() with { Capabilities = [] };

        Assert.Contains(BytecodeValidator.Validate(module), p => p.Contains("origin is not a capability", StringComparison.Ordinal));
    }

    /// <summary>Hello world's bytecode, damaged by <paramref name="change"/>, is refused with an explanation.</summary>
    private static void AssertUnreadable(Action<JsonNode> change)
    {
        var module = JsonNode.Parse(BytecodeSerializer.Write(HelloWorld()))!;
        change(module);

        var read = BytecodeSerializer.Read(Encoding.UTF8.GetBytes(module.ToJsonString()));

        Assert.Null(read.Module);
        Assert.Contains("not valid Rede bytecode", read.Error, StringComparison.Ordinal);
    }

    private static BytecodeInstruction[] Message(string text) => [Push("String", text), new AsInstruction { Context = "rede.console:Console Message" }];

    private static PushInstruction Push(string type, string value) => new() { Value = new BytecodeValue { Type = type, Value = value } };

    private static BytecodeModule WithAppBody(IReadOnlyList<BytecodeInstruction> body, params BytecodeParameter[] parameters)
    {
        var module = HelloWorld();
        var changed = Fixtures.AppOperation(module, "Output Hello World");
        return module with { Operations = [.. module.Operations.Select(operation => operation == changed ? operation with { Body = body, Parameters = parameters } : operation)] };
    }
}
