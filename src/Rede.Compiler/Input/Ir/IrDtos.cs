using System.Text.Json.Serialization;

namespace Rede.Compiler.Input.Ir;

// The analyzed IR, version 1, as Rede.Language documents it (src/Rede.Language.Contracts/Ir/IrDtos.cs there).
// Re-implemented rather than referenced, so the projects share only the documented JSON. Only what the compiler
// reads is declared; unknown properties are ignored, since additive fields don't change the IR version.
//
// Node kinds the compiler can't compile yet are still declared (or fall back to the base type for unknown kinds), so
// it can report them as unsupported with a location instead of failing to read the IR.
//
// Convention: optional properties with a default value use { get; set; } = default (see RedeJson in Rede.Language).

internal sealed record IrProgram
{
    public int IrVersion { get; set; }
    public string LanguageVersion { get; set; } = "";
    public bool IsComplete { get; set; }
    public IReadOnlyList<IrCapability> Capabilities { get; set; } = [];
    public IReadOnlyList<IrDocument> Documents { get; set; } = [];
    public IReadOnlyList<IrDataType> Contexts { get; set; } = [];
    public IReadOnlyList<IrDataType> Records { get; set; } = [];
    public IReadOnlyList<IrOperation> Operations { get; set; } = [];
    public IReadOnlyList<IrNamedDeclaration> Behaviors { get; set; } = [];
    public IReadOnlyList<IrNamedDeclaration> Compositions { get; set; } = [];
}

internal sealed record IrCapability
{
    public required string Id { get; init; }
    public required string Version { get; init; }
}

internal sealed record IrDocument
{
    public required string Path { get; init; }
    public required string Origin { get; init; }
}

internal sealed record IrDataType
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public IReadOnlyList<IrField> Fields { get; set; } = [];
    public IrLocation? Location { get; init; }
}

internal sealed record IrField
{
    public required string Name { get; init; }
    public required string Type { get; init; }
    public bool IsPrimary { get; set; }
    public IrLiteral? Default { get; init; }
    public IrLocation? Location { get; init; }
    public IrLocation? TypeLocation { get; init; }
}

internal sealed record IrOperation
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public IReadOnlyList<IrParameter> Parameters { get; set; } = [];
    public IReadOnlyList<IrQualification> Qualifications { get; set; } = [];
    public IReadOnlyList<IrOrdering> Ordering { get; set; } = [];
    public IReadOnlyList<IrStatement> Body { get; set; } = [];
    public bool IsExternal { get; set; }
    public IrLocation? Location { get; init; }
}

internal sealed record IrParameter
{
    public required string Name { get; init; }
    public required string Type { get; init; }
    public IrLocation? Location { get; init; }
    public IrLocation? TypeLocation { get; init; }
}

[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind", IgnoreUnrecognizedTypeDiscriminators = true)]
[JsonDerivedType(typeof(IrWhenInitialized), "whenInitialized")]
internal record IrQualification
{
    public IrLocation? Location { get; init; }
}

internal sealed record IrWhenInitialized : IrQualification;

internal sealed record IrOrdering
{
    public required string Relation { get; init; }
    public required string Operation { get; init; }
}

/// <summary>A behavior or composition. The compiler reads only enough to report them as unsupported.</summary>
internal sealed record IrNamedDeclaration
{
    public required string Id { get; init; }
    public IrLocation? Location { get; init; }
}

[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind", IgnoreUnrecognizedTypeDiscriminators = true)]
[JsonDerivedType(typeof(IrEvaluateStatement), "evaluate")]
[JsonDerivedType(typeof(IrExpressionStatement), "expression")]
internal record IrStatement
{
    public IrLocation? Location { get; init; }
}

internal sealed record IrEvaluateStatement : IrStatement
{
    public required IrExpression Target { get; init; }
}

internal sealed record IrExpressionStatement : IrStatement;

[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind", IgnoreUnrecognizedTypeDiscriminators = true)]
[JsonDerivedType(typeof(IrLiteral), "literal")]
[JsonDerivedType(typeof(IrInput), "input")]
[JsonDerivedType(typeof(IrAs), "as")]
[JsonDerivedType(typeof(IrContextInstance), "contextInstance")]
[JsonDerivedType(typeof(IrContextTypeReference), "contextType")]
[JsonDerivedType(typeof(IrFieldAccess), "fieldAccess")]
[JsonDerivedType(typeof(IrOperable), "operable")]
[JsonDerivedType(typeof(IrErrorExpression), "error")]
internal record IrExpression
{
    public string Type { get; set; } = "";
    public IrLocation? Location { get; init; }
}

internal sealed record IrLiteral : IrExpression
{
    public required string Value { get; init; }
}

/// <summary>A context the operation was given, named by the operation's own parameter. Its type is the parameter's.</summary>
internal sealed record IrInput : IrExpression
{
    public required string Name { get; init; }
}

internal sealed record IrAs : IrExpression
{
    public required IrExpression Value { get; init; }
    public required string Context { get; init; }
}

internal sealed record IrContextInstance : IrExpression;

internal sealed record IrContextTypeReference : IrExpression;

internal sealed record IrFieldAccess : IrExpression;

/// <summary>Several contexts evaluated together, in the order written. Only the target of an evaluate statement.</summary>
internal sealed record IrOperable : IrExpression
{
    public required IReadOnlyList<IrExpression> Contexts { get; init; }
}

internal sealed record IrErrorExpression : IrExpression;

internal sealed record IrLocation
{
    public required string Path { get; init; }
    public required int Start { get; init; }
    public required int Length { get; init; }
    public required int StartLine { get; init; }
    public required int StartColumn { get; init; }
    public required int EndLine { get; init; }
    public required int EndColumn { get; init; }
}
