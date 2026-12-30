using Rede.Compiler.Compilation;
using Rede.Compiler.Tests.Support;

namespace Rede.Compiler.Tests;

/// <summary>Whole programs of a language version, with several of its features together, and the version itself.</summary>
public sealed class LanguageVersionTests
{
    /// <summary>The program that language 0.2.0 was planned around. A runtime prints <c>3 items cost 15.</c></summary>
    [Fact]
    public void The_program_that_0_2_0_was_planned_around_matches_its_golden_files() => Fixtures.AssertConformance("order-total");

    [Fact]
    public void The_bytecode_has_the_language_version_of_the_ir()
    {
        var result = RedeCompiler.Compile(Fixtures.ConformanceIr("order-total"));

        Assert.Empty(result.Diagnostics);
        Assert.Equal("0.2.0", result.Module!.LanguageVersion);
    }
}
