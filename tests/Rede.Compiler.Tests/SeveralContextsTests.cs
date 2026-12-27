using Rede.Compiler.Bytecode;
using Rede.Compiler.Compilation;
using Rede.Compiler.Contracts.Bytecode;
using Rede.Compiler.Tests.Support;

namespace Rede.Compiler.Tests;

/// <summary>Evaluating several contexts together (S-EVAL-2), from Rede.Language's <c>several-contexts</c> case.</summary>
public sealed class SeveralContextsTests
{
    private static BytecodeModule Module() => RedeCompiler.Compile(Fixtures.SeveralContextsIr()).Module!;

    [Fact]
    public void The_listing_matches_the_golden_file() =>
        Fixtures.AssertGolden("several-contexts/several-contexts.listing.txt", BytecodeListing.Format(Module()));

    [Fact]
    public void Contexts_are_created_in_the_order_written_and_then_evaluated_together()
    {
        var body = Fixtures.AppOperation(Module(), "Start").Body;

        Assert.Equal(["Welcome!", "Ada", "Done."], body.OfType<PushInstruction>().Select(push => push.Value.Value));
        Assert.Equal(2, Assert.IsType<EvaluateTogetherInstruction>(body[4]).Count);
        Assert.IsType<EvaluateInstruction>(body[^1]);
    }

    [Fact]
    public void Written_bytecode_reads_back_with_its_count()
    {
        var read = BytecodeSerializer.Read(BytecodeSerializer.Write(Module()));

        Assert.Null(read.Error);
        Assert.Equal(2, Assert.IsType<EvaluateTogetherInstruction>(Fixtures.AppOperation(read.Module!, "Start").Body[4]).Count);
    }
}
