using System.Text;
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
        var operation = module.Operations[1] with { Body = [new PushInstruction { Value = new BytecodeValue { Type = "String", Value = "Olá, Rede! \"quoted\"" } }, .. module.Operations[1].Body.Skip(1)] };

        var text = Encoding.UTF8.GetString(BytecodeSerializer.Write(module with { Operations = [module.Operations[0], operation] }));

        Assert.Contains("Olá, Rede! \\\"quoted\\\"", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{ "bytecodeVersion": 0 }""", "not Rede bytecode")]
    [InlineData("""{ "format": "other", "bytecodeVersion": 0 }""", "not Rede bytecode")]
    [InlineData("""{ "format": "redebc" }""", "no valid \"bytecodeVersion\"")]
    [InlineData("""{ "format": "redebc", "bytecodeVersion": "0" }""", "no valid \"bytecodeVersion\"")]
    [InlineData("""{ "format": "redebc", "bytecodeVersion": 1 }""", "version 1 is not supported")]
    [InlineData("not json", "not valid Rede bytecode")]
    public void Reading_refuses_files_that_are_not_supported_bytecode(string json, string expected)
    {
        var read = BytecodeSerializer.Read(Encoding.UTF8.GetBytes(json));

        Assert.Null(read.Module);
        Assert.Contains(expected, read.Error, StringComparison.Ordinal);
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
        var module = WithAppBody([Push("Int", "1"), new AsInstruction { Context = "rede.console:Console Message" }, new EvaluateInstruction()]);

        Assert.Contains(BytecodeValidator.Validate(module), p => p.Contains("received Int", StringComparison.Ordinal));
    }

    [Fact]
    public void Validation_catches_an_unknown_context()
    {
        var module = WithAppBody([Push("String", "x"), new AsInstruction { Context = "$app:Missing" }, new EvaluateInstruction()]);

        Assert.Contains(BytecodeValidator.Validate(module), p => p.Contains("'$app:Missing', which is not a context", StringComparison.Ordinal));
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

    private static PushInstruction Push(string type, string value) => new() { Value = new BytecodeValue { Type = type, Value = value } };

    private static BytecodeModule WithAppBody(IReadOnlyList<BytecodeInstruction> body)
    {
        var module = HelloWorld();
        return module with { Operations = [module.Operations[0], module.Operations[1] with { Body = body }] };
    }
}
