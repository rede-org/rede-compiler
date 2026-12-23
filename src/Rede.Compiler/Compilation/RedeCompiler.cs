using System.Text;
using Rede.Compiler.Contracts.Bytecode;
using Rede.Compiler.Diagnostics;
using Rede.Compiler.Input;
using Rede.Compiler.Lowering;

namespace Rede.Compiler.Compilation;

/// <summary>Options for one compilation.</summary>
public sealed record CompilationOptions
{
    public static CompilationOptions Default { get; } = new();

    /// <summary>Include the debug section (symbol names and source locations). On by default.</summary>
    public bool IncludeDebugInfo { get; init; } = true;
}

/// <summary>The outcome of a compilation: bytecode when it succeeded, and diagnostics either way.</summary>
public sealed record CompilationResult
{
    public required IReadOnlyList<CompilerDiagnostic> Diagnostics { get; init; }

    /// <summary>The compiled module; null when compilation failed.</summary>
    public BytecodeModule? Module { get; init; }

    /// <summary>The module encoded as <c>.redebc</c>; empty when compilation failed.</summary>
    public ReadOnlyMemory<byte> Bytecode { get; init; }

    public bool Succeeded => Module is not null;
}

/// <summary>
/// The compiler's entry point: analyzed IR (JSON, as Rede.Language emits it) in, <c>.redebc</c> bytecode out.
/// Hosts such as Reder call it in process with the IR they hold in memory; the CLI calls it with a file or stdin.
/// </summary>
/// <remarks>
/// Pipeline: read IR (version and completeness checks) → validate input → lower → validate bytecode → encode.
/// The same IR and options always give the same bytes.
/// </remarks>
public static class RedeCompiler
{
    /// <summary>Compiles IR JSON text.</summary>
    public static CompilationResult Compile(string irJson, CompilationOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(irJson);
        return Compile(Encoding.UTF8.GetBytes(irJson), options);
    }

    /// <summary>Compiles UTF-8 IR JSON.</summary>
    public static CompilationResult Compile(ReadOnlySpan<byte> utf8IrJson, CompilationOptions? options = null)
    {
        options ??= CompilationOptions.Default;
        var diagnostics = new List<CompilerDiagnostic>();

        var program = IrReader.Read(SkipByteOrderMark(utf8IrJson), diagnostics);
        if (program is null || !IrValidator.Validate(program, diagnostics))
        {
            return new CompilationResult { Diagnostics = diagnostics };
        }

        var module = Lowerer.Lower(program, options.IncludeDebugInfo);

        // The input was valid, so invalid output is the compiler's fault: report it rather than emit it.
        var problems = BytecodeValidator.Validate(module);
        if (problems.Count > 0)
        {
            diagnostics.AddRange(problems.Select(problem => new CompilerDiagnostic(
                DiagnosticCodes.InternalError,
                DiagnosticSeverity.Error,
                $"The compiler produced invalid bytecode (a compiler bug): {problem}")));
            return new CompilationResult { Diagnostics = diagnostics };
        }

        return new CompilationResult
        {
            Diagnostics = diagnostics,
            Module = module,
            Bytecode = BytecodeSerializer.Write(module),
        };
    }

    private static ReadOnlySpan<byte> SkipByteOrderMark(ReadOnlySpan<byte> utf8) =>
        utf8.StartsWith(Encoding.UTF8.Preamble) ? utf8[Encoding.UTF8.Preamble.Length..] : utf8;
}
