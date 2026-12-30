using System.Text;
using Rede.Compiler.Bytecode;
using Rede.Compiler.Compilation;
using Rede.Compiler.Contracts.Bytecode;
using Rede.Compiler.Tests.Support;

namespace Rede.Compiler.Tests;

/// <summary>Hello world, from its IR to its bytecode and listing.</summary>
public sealed class HelloWorldTests
{
    [Fact]
    public void Hello_world_compiles_without_diagnostics()
    {
        var result = RedeCompiler.Compile(Fixtures.HelloWorldIr());

        Assert.True(result.Succeeded);
        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void Bytecode_matches_the_golden_file()
    {
        var result = RedeCompiler.Compile(Fixtures.HelloWorldIr());

        Fixtures.AssertGolden("hello-world/hello.redebc", result.Bytecode.ToArray());
    }

    [Fact]
    public void Listing_matches_the_golden_file()
    {
        var result = RedeCompiler.Compile(Fixtures.HelloWorldIr());

        Fixtures.AssertGolden("hello-world/hello.listing.txt", BytecodeListing.Format(result.Module!));
    }

    [Fact]
    public void Console_message_context_has_one_primary_string_defaulting_to_empty()
    {
        var module = RedeCompiler.Compile(Fixtures.HelloWorldIr()).Module!;

        var type = Assert.Single(module.Types);
        Assert.Equal("rede.console:Console Message", type.Id);
        Assert.Equal(BytecodeDataTypeKind.Context, type.Kind);
        var field = Assert.Single(type.Fields);
        Assert.Equal(("itself", "String", true), (field.Name, field.Type, field.IsPrimary));
        Assert.Equal(new BytecodeValue { Type = "String", Value = "" }, field.Default);
    }

    [Fact]
    public void Write_console_message_is_external_with_one_context_parameter_and_no_body()
    {
        var module = RedeCompiler.Compile(Fixtures.HelloWorldIr()).Module!;

        var operation = module.Operations.Single(op => op.Id == "rede.console:Write Console Message");
        Assert.True(operation.IsExternal);
        Assert.Empty(operation.Body);
        var parameter = Assert.Single(operation.Parameters);
        Assert.Equal(("message", "rede.console:Console Message"), (parameter.Name, parameter.Type));
    }

    [Fact]
    public void Output_hello_world_runs_when_initialized_and_evaluates_the_message()
    {
        var module = RedeCompiler.Compile(Fixtures.HelloWorldIr()).Module!;

        var operation = module.Operations.Single(op => op.Id == "$app:Output Hello World");
        Assert.False(operation.IsExternal);
        Assert.IsType<WhenInitializedQualification>(Assert.Single(operation.Qualifications));
        Assert.Collection(
            operation.Body,
            instruction => Assert.Equal(new BytecodeValue { Type = "String", Value = "Hello World!" }, Assert.IsType<PushInstruction>(instruction).Value),
            instruction => Assert.Equal("rede.console:Console Message", Assert.IsType<AsInstruction>(instruction).Context),
            instruction => Assert.IsType<EvaluateInstruction>(instruction));
    }

    [Fact]
    public void Debug_information_maps_the_evaluate_to_its_source()
    {
        var module = RedeCompiler.Compile(Fixtures.HelloWorldIr()).Module!;

        var debug = module.Debug!;
        var symbol = debug.Symbols.Single(s => s.Id == "$app:Output Hello World");
        Assert.Equal("Output Hello World", symbol.Name);
        Assert.Equal(3, symbol.Instructions.Count);
        var evaluate = symbol.Instructions[2]!;
        Assert.Equal("tests/conformance/hello-world/main.rede", debug.Documents[evaluate.Document].Path);
        Assert.Equal((5, 9), (evaluate.StartLine, evaluate.StartColumn));
        Assert.Equal(debug.Symbols.Select(s => s.Id), module.Types.Select(t => t.Id).Concat(module.Operations.Select(o => o.Id)));
    }

    [Fact]
    public void Compiling_the_same_ir_twice_gives_identical_bytes()
    {
        var first = RedeCompiler.Compile(Fixtures.HelloWorldIr()).Bytecode.ToArray();
        var second = RedeCompiler.Compile(Fixtures.HelloWorldIr()).Bytecode.ToArray();

        Assert.Equal(first, second);
    }

    [Fact]
    public void Formatting_of_the_ir_does_not_affect_the_bytes()
    {
        var original = Fixtures.HelloWorldIr();
        var compact = Fixtures.HelloWorldIrNode().ToJsonString();
        var crlf = original.Replace("\r\n", "\n", StringComparison.Ordinal).Replace("\n", "\r\n", StringComparison.Ordinal);

        var expected = RedeCompiler.Compile(original).Bytecode.ToArray();
        Assert.Equal(expected, RedeCompiler.Compile(compact).Bytecode.ToArray());
        Assert.Equal(expected, RedeCompiler.Compile(crlf).Bytecode.ToArray());
    }

    [Fact]
    public void A_utf8_byte_order_mark_is_accepted()
    {
        var bytes = Encoding.UTF8.Preamble.ToArray().Concat(Encoding.UTF8.GetBytes(Fixtures.HelloWorldIr())).ToArray();

        Assert.True(RedeCompiler.Compile(bytes).Succeeded);
    }

    [Fact]
    public void Without_debug_information_only_the_debug_section_is_missing()
    {
        var withDebug = RedeCompiler.Compile(Fixtures.HelloWorldIr()).Module!;
        var withoutDebug = RedeCompiler.Compile(Fixtures.HelloWorldIr(), new CompilationOptions { IncludeDebugInfo = false }).Module!;

        Assert.Null(withoutDebug.Debug);
        Assert.Equal(
            BytecodeSerializer.Write(withDebug with { Debug = null }),
            BytecodeSerializer.Write(withoutDebug));
    }

    [Fact]
    public void Changing_the_greeting_changes_only_the_application_operation()
    {
        var changed = Fixtures.HelloWorldIrNode();
        Fixtures.EvaluateTarget(changed)["value"]!["value"] = "Hello, Rede!";

        var before = RedeCompiler.Compile(Fixtures.HelloWorldIr()).Module!;
        var after = RedeCompiler.Compile(changed.ToJsonString()).Module!;

        Assert.Equal(before.Types, after.Types, SerializedEquality<BytecodeDataType>());
        Assert.Equal(["$app:Output Hello World", "rede.console:Write Console Message"], after.Operations.Select(operation => operation.Id));
        Assert.NotEqual(Describe(before.Operations[0]), Describe(after.Operations[0]));
        Assert.Equal(before.Operations[1], after.Operations[1], SerializedEquality<BytecodeOperation>());
        Assert.Contains("Hello, Rede!", BytecodeListing.Format(after), StringComparison.Ordinal);
    }

    // Records holding lists compare lists by reference; compare declarations by their encoding instead.
    private static string Describe<T>(T declaration) => BytecodeListing.Format(Wrap(declaration));

    private static EqualityComparer<T> SerializedEquality<T>() =>
        EqualityComparer<T>.Create((x, y) => Describe(x) == Describe(y), value => Describe(value).GetHashCode(StringComparison.Ordinal));

    private static BytecodeModule Wrap<T>(T declaration) => declaration switch
    {
        BytecodeDataType type => new BytecodeModule { IrVersion = 1, LanguageVersion = "0.1.0", Types = [type] },
        BytecodeOperation operation => new BytecodeModule { IrVersion = 1, LanguageVersion = "0.1.0", Operations = [operation] },
        _ => throw new ArgumentException("Not a declaration.", nameof(declaration)),
    };
}
