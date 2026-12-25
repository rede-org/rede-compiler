namespace Rede.Compiler.Contracts;

/// <summary>
/// Versions of the formats Rede.Compiler shares across process boundaries. These are independent of the tool
/// version, the language version and the IR version. Increment a value only for a breaking change to that format;
/// additive, optional fields do not require a bump.
/// </summary>
public static class BytecodeVersions
{
    /// <summary>The <c>.redebc</c> module format. Version 0 is the readable JSON encoding, still provisional.</summary>
    public const int Bytecode = 0;

    /// <summary>The value of a module's <c>format</c> property: identifies a file as Rede bytecode.</summary>
    public const string FormatName = "redebc";

    /// <summary>The analyzed IR versions (Rede.Language <c>ContractVersions.Ir</c>) this compiler accepts.</summary>
    public static IReadOnlyList<int> SupportedIrVersions { get; } = [1];
}
