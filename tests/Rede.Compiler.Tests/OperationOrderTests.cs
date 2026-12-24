using System.Text.Json.Nodes;
using Rede.Compiler.Compilation;
using Rede.Compiler.Contracts.Bytecode;
using Rede.Compiler.Tests.Support;

namespace Rede.Compiler.Tests;

/// <summary>The order operations have in a module, which runtimes perform them in (S-ORD-1).</summary>
public sealed class OperationOrderTests
{
    [Fact]
    public void Operations_are_ordered_by_the_sha256_hash_of_their_ids()
    {
        // The hashes begin with 1be7…, 6a12… and 8659…. A change here changes the order in which programs run.
        string[] ids = ["rede.console:Write Console Message", "$app:Say Hello", "$app:Say More"];

        Assert.Equal(["$app:Say More", "$app:Say Hello", "rede.console:Write Console Message"], OperationOrder.Sort(ids, id => id));
    }

    [Fact]
    public void The_order_of_operations_in_the_ir_does_not_affect_the_bytes()
    {
        var reversed = JsonNode.Parse(Fixtures.SeveralContextsIr())!.AsObject();
        reversed["operations"] = new JsonArray([.. reversed["operations"]!.AsArray().Reverse().Select(operation => operation!.DeepClone())]);

        Assert.Equal(
            RedeCompiler.Compile(Fixtures.SeveralContextsIr()).Bytecode.ToArray(),
            RedeCompiler.Compile(reversed.ToJsonString()).Bytecode.ToArray());
    }

    [Fact]
    public void Compiled_modules_have_their_operations_in_order()
    {
        var operations = RedeCompiler.Compile(Fixtures.SeveralContextsIr()).Module!.Operations;

        Assert.Equal(OperationOrder.Sort(operations, operation => operation.Id), operations);
    }
}
