using System.Text.Json.Serialization;

namespace Rede.Compiler.Contracts.Bytecode;

/// <summary>
/// One step of an operation body. Bodies run on an operand stack: each instruction pops its inputs and pushes its
/// result. The stack is empty at the start and end of a body. The discriminator is <c>op</c>.
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "op")]
[JsonDerivedType(typeof(PushInstruction), "push")]
[JsonDerivedType(typeof(AsInstruction), "as")]
[JsonDerivedType(typeof(EvaluateInstruction), "evaluate")]
public abstract record BytecodeInstruction;

/// <summary>Pushes a constant. Stack: … → …, value.</summary>
public sealed record PushInstruction : BytecodeInstruction
{
    public required BytecodeValue Value { get; init; }
}

/// <summary>
/// <c>value as Context</c> (S-AS-1): pops a value and pushes a new instance of <see cref="Context"/> whose primary
/// value is that value and whose other data are at their defaults. Stack: …, value → …, instance.
/// </summary>
public sealed record AsInstruction : BytecodeInstruction
{
    /// <summary>The context type's symbol id.</summary>
    public required string Context { get; init; }
}

/// <summary>
/// <c>evaluate</c> (S-EVAL-1): pops a context instance and performs every operation it qualifies, waiting until all
/// have finished. Stack: …, instance → ….
/// </summary>
public sealed record EvaluateInstruction : BytecodeInstruction;
