using System.Text.Json.Serialization;

namespace Rede.Compiler.Input.Ir;

// The analyzed IR, version 1, as Rede.Language documents it (src/Rede.Language.Contracts/Ir/IrDtos.cs there).
// Re-implemented rather than referenced, so the projects share only the documented JSON. Only what the compiler
// reads is declared; unknown properties are ignored, since additive fields don't change the IR version.
//
// A node of a kind that isn't declared here is read as its base type, so the compiler can report it as unsupported
// with a location instead of failing to read the IR.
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
[JsonDerivedType(typeof(IrCondition), "condition")]
internal record IrQualification
{
    public IrLocation? Location { get; init; }
}

internal sealed record IrWhenInitialized : IrQualification;

/// <summary>A comparison that must hold for the operation to occur. Both sides have the same built-in type.</summary>
internal sealed record IrCondition : IrQualification
{
    public bool Negated { get; set; }
    public required string Comparison { get; init; }
    public required IrExpression Left { get; init; }
    public required IrExpression Right { get; init; }
}

internal sealed record IrOrdering
{
    public required string Relation { get; init; }
    public required string Operation { get; init; }
}

[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind", IgnoreUnrecognizedTypeDiscriminators = true)]
[JsonDerivedType(typeof(IrEvaluateStatement), "evaluate")]
[JsonDerivedType(typeof(IrNameStatement), "name")]
[JsonDerivedType(typeof(IrChangeStatement), "change")]
internal record IrStatement
{
    public IrLocation? Location { get; init; }
}

internal sealed record IrEvaluateStatement : IrStatement
{
    public required IrExpression Target { get; init; }
}

/// <summary>
/// Names a value from the next statement to the end of the operation. An operation gives each name once, and none is also a
/// parameter. The name of a context is that context, and anything else is copied.
/// </summary>
internal sealed record IrNameStatement : IrStatement
{
    public required string Name { get; init; }
    public required IrExpression Value { get; init; }
}

/// <summary>Gives data new values. Every value is worked out first, in order, and then the targets are set in order.</summary>
internal sealed record IrChangeStatement : IrStatement
{
    public required IReadOnlyList<IrDataChange> Changes { get; init; }
}

internal sealed record IrDataChange
{
    /// <summary>The expression that reads the place whose data is set, which is inside the context itself and not in a copy.</summary>
    public required IrExpression Target { get; init; }

    /// <summary>Has the target's type.</summary>
    public required IrExpression Value { get; init; }
}

[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind", IgnoreUnrecognizedTypeDiscriminators = true)]
[JsonDerivedType(typeof(IrLiteral), "literal")]
[JsonDerivedType(typeof(IrInput), "input")]
[JsonDerivedType(typeof(IrRead), "read")]
[JsonDerivedType(typeof(IrNamed), "named")]
[JsonDerivedType(typeof(IrNew), "new")]
[JsonDerivedType(typeof(IrOperator), "operator")]
[JsonDerivedType(typeof(IrNegative), "negative")]
[JsonDerivedType(typeof(IrConvert), "convert")]
[JsonDerivedType(typeof(IrText), "text")]
[JsonDerivedType(typeof(IrAs), "as")]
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

/// <summary>
/// One of the data of a context or record, named by its field: <c>itself</c> is the primary value. The IR has one wherever
/// a context or record stands for its primary value.
/// </summary>
internal sealed record IrRead : IrExpression
{
    public required IrExpression Value { get; init; }
    public required string Name { get; init; }
}

/// <summary>A value that the operation named in an earlier <see cref="IrNameStatement"/>.</summary>
internal sealed record IrNamed : IrExpression
{
    public required string Name { get; init; }
}

/// <summary>A new instance of a context or record, which is its type. Data that isn't given has its default.</summary>
internal sealed record IrNew : IrExpression
{
    public required IReadOnlyList<IrGivenData> Data { get; init; }
}

internal sealed record IrGivenData
{
    public required string Name { get; init; }
    public required IrExpression Value { get; init; }
}

/// <summary>
/// Two values and an operator, <see cref="Left"/> first. The type is that of <see cref="Left"/>. If that is a context or
/// record, the operator works on its primary value, and the result is a new instance with the other data of <see cref="Left"/>.
/// </summary>
internal sealed record IrOperator : IrExpression
{
    public required string Operator { get; init; }
    public required IrExpression Left { get; init; }
    public required IrExpression Right { get; init; }
}

/// <summary>The negative of a value, whose type it keeps as <see cref="IrOperator"/> does.</summary>
internal sealed record IrNegative : IrExpression
{
    public required IrExpression Value { get; init; }
}

/// <summary>A Num as the text it is written as. The type is what it is converted to, which can only be String so far.</summary>
internal sealed record IrConvert : IrExpression
{
    public required IrExpression Value { get; init; }
}

/// <summary>A String made of parts that are worked out in order. Each part is a String itself.</summary>
internal sealed record IrText : IrExpression
{
    public required IReadOnlyList<IrExpression> Parts { get; init; }
}

/// <summary>A new instance of a context or record, named by <see cref="Context"/>, whose primary value is <see cref="Value"/>.</summary>
internal sealed record IrAs : IrExpression
{
    public required IrExpression Value { get; init; }
    public required string Context { get; init; }
}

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
