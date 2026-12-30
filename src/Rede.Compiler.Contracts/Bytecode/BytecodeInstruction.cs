using System.Text.Json.Serialization;

namespace Rede.Compiler.Contracts.Bytecode;

/// <summary>
/// One step of an operation body. Bodies run on an operand stack: each instruction pops its inputs and pushes its
/// result. The stack is empty at the start and end of a body. The discriminator is <c>op</c>.
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "op")]
[JsonDerivedType(typeof(PushInstruction), "push")]
[JsonDerivedType(typeof(InputInstruction), "input")]
[JsonDerivedType(typeof(NamedInstruction), "named")]
[JsonDerivedType(typeof(NewInstruction), "new")]
[JsonDerivedType(typeof(ReadInstruction), "read")]
[JsonDerivedType(typeof(OperatorInstruction), "operator")]
[JsonDerivedType(typeof(NegativeInstruction), "negative")]
[JsonDerivedType(typeof(ConvertInstruction), "convert")]
[JsonDerivedType(typeof(TextInstruction), "text")]
[JsonDerivedType(typeof(AsInstruction), "as")]
[JsonDerivedType(typeof(NameInstruction), "name")]
[JsonDerivedType(typeof(ChangeInstruction), "change")]
[JsonDerivedType(typeof(EvaluateInstruction), "evaluate")]
[JsonDerivedType(typeof(EvaluateTogetherInstruction), "evaluateTogether")]
public abstract record BytecodeInstruction;

/// <summary>Pushes a constant. Stack: … → …, value.</summary>
public sealed record PushInstruction : BytecodeInstruction
{
    public required BytecodeValue Value { get; init; }
}

/// <summary>
/// A parameter's name used as a value (S-INPUT-1): pushes the context instance the operation was given for that
/// parameter. It is that same instance each time, never a copy. Stack: … → …, instance.
/// </summary>
public sealed record InputInstruction : BytecodeInstruction
{
    /// <summary>The name of one of the operation's own parameters.</summary>
    public required string Name { get; init; }
}

/// <summary>
/// The name that a <see cref="NameInstruction"/> gave, used as a value (S-NEW-1): pushes what has that name. A context is
/// that same instance, never a copy. Stack: … → …, value.
/// </summary>
public sealed record NamedInstruction : BytecodeInstruction
{
    public required string Name { get; init; }
}

/// <summary>
/// <c>Type [name[value]]</c> (S-NEW-1): pops a value for each of <see cref="Data"/> and pushes a new instance that has them.
/// Its other data are at their defaults. The values were pushed in the same order, so the last is on top. A record is
/// copied (S-DATA-3). Stack: …, value 1, …, value n → …, instance.
/// </summary>
public sealed record NewInstruction : BytecodeInstruction
{
    /// <summary>The symbol id of the context or record.</summary>
    public required string Type { get; init; }

    /// <summary>The fields that are given, each once; <c>itself</c> for the primary value. Often empty.</summary>
    public required IReadOnlyList<string> Data { get; init; }
}

/// <summary>
/// <c>value(name)</c> (S-DATA-1): pops a context or record instance and pushes one of its data, as it is at that moment.
/// A record that is read is a copy (S-DATA-3). Stack: …, instance → …, value.
/// </summary>
public sealed record ReadInstruction : BytecodeInstruction
{
    /// <summary>The field's name; <c>itself</c> for the primary value.</summary>
    public required string Name { get; init; }
}

/// <summary>
/// <c>a + b</c> and the other operators (S-NUM-2, S-NUM-3, S-TEXT-1): pops the right value and then the left, and pushes the result.
/// If the left value is a context or record, the operator works on its primary value, and the result is a new instance
/// with that result as its primary value and copies of the left value's other data. Neither value changes.
/// Stack: …, left, right → …, result.
/// </summary>
public sealed record OperatorInstruction : BytecodeInstruction
{
    /// <summary>One of <see cref="BytecodeOperators"/>.</summary>
    public required string Operator { get; init; }

    /// <summary>The type of the left value, and so of the result.</summary>
    public required string Type { get; init; }
}

/// <summary>The operators of <see cref="OperatorInstruction"/>.</summary>
public static class BytecodeOperators
{
    public const string Add = "add";
    public const string Subtract = "subtract";
    public const string Multiply = "multiply";
    public const string Divide = "divide";
    public const string Remainder = "remainder";

    /// <summary><c>+</c> on text (S-TEXT-1): the left text and then the right.</summary>
    public const string Join = "join";

    /// <summary>The built-in type an operator works on, or null if there is no such operator.</summary>
    public static string? OperandType(string name) => name switch
    {
        Add or Subtract or Multiply or Divide or Remainder => BuiltInTypes.Num,
        Join => BuiltInTypes.String,
        _ => null,
    };
}

/// <summary>
/// <c>-a</c> (S-NUM-2): pops a value and pushes its negative. A context or record gives a new instance, as with
/// <see cref="OperatorInstruction"/>. Stack: …, value → …, result.
/// </summary>
public sealed record NegativeInstruction : BytecodeInstruction
{
    /// <summary>The type of the value, and so of the result.</summary>
    public required string Type { get; init; }
}

/// <summary>
/// <c>number to String</c> (S-TO-1): pops a Num and pushes the text it is written as, which is its canonical form
/// (<see cref="BuiltInTypes.IsCanonicalNum"/>) on every target. Stack: …, value → …, text.
/// </summary>
public sealed record ConvertInstruction : BytecodeInstruction
{
    /// <summary>What the value is converted to: <c>String</c>, the only possibility so far.</summary>
    public required string Type { get; init; }
}

/// <summary>
/// <c>"a \(b) c"</c> (S-TEXT-1): pops <see cref="Count"/> Strings and pushes them joined, in the order they were pushed.
/// Stack: …, part 1, …, part n → …, text.
/// </summary>
public sealed record TextInstruction : BytecodeInstruction
{
    /// <summary>How many parts the text has: at least 1.</summary>
    public required int Count { get; init; }
}

/// <summary>
/// <c>value as Type</c> (S-AS-1): pops a value and pushes a new instance of <see cref="Context"/> whose primary value is
/// that value and whose other data are at their defaults. Stack: …, value → …, instance.
/// </summary>
public sealed record AsInstruction : BytecodeInstruction
{
    /// <summary>The symbol id of the context or record. The name is from when it could only be a context.</summary>
    public required string Context { get; init; }
}

/// <summary>
/// <c>name is value</c> (S-NEW-1): pops a value and names it, until the operation has finished. The name of a context is
/// that context, and anything else is copied (S-DATA-3). Each time an operation occurs, it has names of its own.
/// Stack: …, value → ….
/// </summary>
public sealed record NameInstruction : BytecodeInstruction
{
    /// <summary>Given once in an operation, and never the name of one of its parameters.</summary>
    public required string Name { get; init; }
}

/// <summary>
/// <c>target is value</c> (S-DATA-2): pops as many values as there are places, and then sets the places to them, from the
/// first to the last. The values were pushed in the same order, so the last is on top. A record is copied (S-DATA-3).
/// Stack: …, value 1, …, value n → ….
/// </summary>
public sealed record ChangeInstruction : BytecodeInstruction
{
    /// <summary>What is set: at least one place.</summary>
    public required IReadOnlyList<BytecodePlace> Places { get; init; }
}

/// <summary>
/// Data that can be changed, such as <c>segment(start)(x)</c>. It is inside what has the name, never in a copy, so
/// everyone who has a context sees its change.
/// </summary>
public sealed record BytecodePlace
{
    /// <summary>The name of one of the operation's own parameters, or one that a <see cref="NameInstruction"/> gave before.</summary>
    public required string Name { get; init; }

    /// <summary>
    /// The fields that lead to the data, from the outside in; <c>itself</c> is a primary value. Empty for a named number,
    /// text or record that is replaced as a whole. A context never is, so its path has at least one.
    /// </summary>
    public required IReadOnlyList<string> Path { get; init; }
}

/// <summary>
/// <c>evaluate</c> (S-EVAL-1): pops a context instance and performs every operation it qualifies, waiting until all
/// have finished. Stack: …, instance → ….
/// </summary>
public sealed record EvaluateInstruction : BytecodeInstruction;

/// <summary>
/// <c>evaluate &lt;a, b&gt;</c> (S-EVAL-2): pops <see cref="Count"/> context instances and performs every operation that
/// requires exactly those contexts, waiting until all have finished. The instances were pushed in the order written,
/// which decides between parameters of the same type. Stack: …, instance 1, …, instance n → ….
/// </summary>
/// <remarks>
/// It is separate from <see cref="EvaluateInstruction"/>, and not a count on it, because readers ignore properties they
/// don't know. A runtime without support for it refuses the module instead of evaluating only one of the contexts.
/// </remarks>
public sealed record EvaluateTogetherInstruction : BytecodeInstruction
{
    /// <summary>How many contexts are evaluated together: at least 2.</summary>
    public required int Count { get; init; }
}
