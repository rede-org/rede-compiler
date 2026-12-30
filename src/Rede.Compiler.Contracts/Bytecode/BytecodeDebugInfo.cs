namespace Rede.Compiler.Contracts.Bytecode;

/// <summary>
/// Maps bytecode back to symbols and source, so failures in a runtime, generated code or a native executable can
/// point at Rede source. Kept apart from the executable parts of the module: removing it never changes behavior.
/// </summary>
public sealed record BytecodeDebugInfo
{
    /// <summary>Source documents, as the IR names them. Locations refer to these by index.</summary>
    public IReadOnlyList<BytecodeDocument> Documents { get; set; } = [];

    /// <summary>One entry per declaration (types and operations), in module order.</summary>
    public IReadOnlyList<BytecodeSymbolDebug> Symbols { get; set; } = [];
}

/// <summary>A source document.</summary>
public sealed record BytecodeDocument
{
    public required string Path { get; init; }

    /// <summary><c>$app</c>, or the id of the capability the document belongs to.</summary>
    public required string Origin { get; init; }
}

/// <summary>Debug information for one declaration.</summary>
public sealed record BytecodeSymbolDebug
{
    /// <summary>The declaration's symbol id.</summary>
    public required string Id { get; init; }

    /// <summary>The declared name, e.g. <c>Output Hello World</c>.</summary>
    public required string Name { get; init; }

    public BytecodeLocation? Location { get; init; }

    /// <summary>
    /// For operations: the source location of each body instruction, by instruction index; null where none.
    /// Empty for types and external operations.
    /// </summary>
    public IReadOnlyList<BytecodeLocation?> Instructions { get; set; } = [];

    /// <summary>For operations with conditions: an entry for each <see cref="ConditionQualification"/>, in order. Otherwise null.</summary>
    public IReadOnlyList<BytecodeConditionDebug>? Conditions { get; init; }
}

/// <summary>Where a condition is in the source, so that tools can show why an operation didn't occur.</summary>
public sealed record BytecodeConditionDebug
{
    public BytecodeLocation? Location { get; init; }

    /// <summary>The source location of each of the condition's instructions, by index; null where none.</summary>
    public IReadOnlyList<BytecodeLocation?> Instructions { get; set; } = [];
}

/// <summary>A source span. Lines and columns are 1-based; columns and offsets count UTF-16 code units.</summary>
public sealed record BytecodeLocation
{
    /// <summary>Index into <see cref="BytecodeDebugInfo.Documents"/>.</summary>
    public required int Document { get; init; }

    public required int Start { get; init; }
    public required int Length { get; init; }
    public required int StartLine { get; init; }
    public required int StartColumn { get; init; }
    public required int EndLine { get; init; }
    public required int EndColumn { get; init; }
}
