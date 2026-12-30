using System.Text.Json.Serialization;

namespace Rede.Compiler.Contracts.Bytecode;

// The .redebc bytecode model.
//
// A module is target-independent and high-level: context and record types, operations with their parameters,
// qualifications and ordering, and operation bodies as a short sequence of stack instructions. Runtimes implement
// evaluation and selection themselves (.dev/Language/Semantics.md in Rede.Language); the bytecode states *what*
// each operation does, not how a target matches operations to contexts.
//
// Everything is referred to by symbol id ("<origin>:<name>", e.g. "rede.console:Console Message"), the same ids the
// analyzed IR uses, so bindings and debug information agree across tools.
//
// The model is the contract; JSON is its version-0 encoding. A compact binary encoding can follow with the same model.
//
// Convention (as in Rede.Language.Contracts): optional properties with a default value use { get; set; } = default,
// because the JSON source generator assigns default to absent init-only properties, discarding the initializer.

/// <summary>A compiled Rede program: the root of a <c>.redebc</c> file.</summary>
public sealed record BytecodeModule
{
    /// <summary>Always <see cref="BytecodeVersions.FormatName"/>: identifies the file as Rede bytecode.</summary>
    public string Format { get; set; } = BytecodeVersions.FormatName;

    public int BytecodeVersion { get; set; } = BytecodeVersions.Bytecode;

    /// <summary>The IR version the module was compiled from.</summary>
    public required int IrVersion { get; init; }

    /// <summary>The Rede language version the program was analyzed against.</summary>
    public required string LanguageVersion { get; init; }

    /// <summary>Capabilities the program uses. A runtime needs a binding for each external operation that can occur.</summary>
    public IReadOnlyList<BytecodeCapability> Capabilities { get; set; } = [];

    /// <summary>Context and record types, in IR order.</summary>
    public IReadOnlyList<BytecodeDataType> Types { get; set; } = [];

    /// <summary>
    /// Operations, in the order in which those that occur for the same reason are performed (S-ORD-1). The compiler
    /// chooses the order, so that every runtime performs a program in the same one. See <see cref="OperationOrder"/>.
    /// </summary>
    public IReadOnlyList<BytecodeOperation> Operations { get; set; } = [];

    /// <summary>Maps the module back to symbols and source locations. Absent when compiled without debug information.</summary>
    public BytecodeDebugInfo? Debug { get; init; }
}

/// <summary>A capability the program uses.</summary>
public sealed record BytecodeCapability
{
    public required string Id { get; init; }
    public required string Version { get; init; }
}

/// <summary>Whether a data type is a context (evaluable state) or a record (plain data).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<BytecodeDataTypeKind>))]
public enum BytecodeDataTypeKind
{
    [JsonStringEnumMemberName("context")] Context,
    [JsonStringEnumMemberName("record")] Record,
}

/// <summary>A context or record type.</summary>
public sealed record BytecodeDataType
{
    /// <summary>The type's symbol id.</summary>
    public required string Id { get; init; }

    public required BytecodeDataTypeKind Kind { get; init; }

    public IReadOnlyList<BytecodeField> Fields { get; set; } = [];
}

/// <summary>A data value of a context or record.</summary>
public sealed record BytecodeField
{
    /// <summary>The data name; <c>itself</c> for the primary value.</summary>
    public required string Name { get; init; }

    /// <summary>A built-in type (<see cref="BuiltInTypes"/>) or a record's symbol id.</summary>
    public required string Type { get; init; }

    public bool IsPrimary { get; set; }

    /// <summary>The effective default; null means the default instance of the field's record type.</summary>
    public BytecodeValue? Default { get; init; }
}

/// <summary>A constant of a built-in type.</summary>
public sealed record BytecodeValue
{
    /// <summary>A built-in type name (<see cref="BuiltInTypes"/>).</summary>
    public required string Type { get; init; }

    /// <summary>The canonical text form (invariant culture), as in the IR.</summary>
    public required string Value { get; init; }
}

/// <summary>The language's built-in types.</summary>
public static class BuiltInTypes
{
    public const string Num = "Num";

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Naming", "CA1720", Justification = "The Rede type's name.")]
    public const string String = "String";

    public static bool IsBuiltIn(string type) => type is Num or String;

    /// <summary>
    /// True when <paramref name="text"/> is the canonical form of a Num, an exact decimal of any size (S-NUM-1): digits
    /// with '-' in front if it is negative, and a decimal point only if it isn't a whole number. There are no unneeded
    /// zeros, so two numbers are equal exactly when their texts are.
    /// </summary>
    public static bool IsCanonicalNum(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var digits = text is ['-', ..] ? text.AsSpan(1) : text.AsSpan();
        var point = digits.IndexOf('.');
        var whole = point < 0 ? digits : digits[..point];
        return AreDigits(whole)
            && (whole.Length == 1 || whole[0] != '0')
            && (point < 0 || (AreDigits(digits[(point + 1)..]) && digits[^1] != '0'))
            && text != "-0";
    }

    private static bool AreDigits(ReadOnlySpan<char> text) => !text.IsEmpty && !text.ContainsAnyExceptInRange('0', '9');
}

/// <summary>An operation: logic that occurs when the contexts it requires are evaluated and its qualifications hold.</summary>
public sealed record BytecodeOperation
{
    /// <summary>The operation's symbol id; bindings for external operations are registered under it.</summary>
    public required string Id { get; init; }

    /// <summary>The contexts the operation requires, in declaration order.</summary>
    public IReadOnlyList<BytecodeParameter> Parameters { get; set; } = [];

    public IReadOnlyList<BytecodeQualification> Qualifications { get; set; } = [];

    public IReadOnlyList<BytecodeOrdering> Ordering { get; set; } = [];

    /// <summary>True when a binding supplies the body. External operations have no instructions.</summary>
    public bool IsExternal { get; set; }

    /// <summary>The body, run in order on an operand stack that starts and ends empty.</summary>
    public IReadOnlyList<BytecodeInstruction> Body { get; set; } = [];
}

/// <summary>A context an operation requires.</summary>
public sealed record BytecodeParameter
{
    public required string Name { get; init; }

    /// <summary>The context type's symbol id.</summary>
    public required string Type { get; init; }
}

[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(WhenInitializedQualification), "whenInitialized")]
[JsonDerivedType(typeof(ConditionQualification), "condition")]
public abstract record BytecodeQualification;

/// <summary>
/// <c>when initialized</c>: the operation occurs when the application starts (S-INIT-1). If it has parameters, it occurs
/// only if the application was started with a context of each of their types (S-INIT-2). No two have the same type.
/// </summary>
public sealed record WhenInitializedQualification : BytecodeQualification;

/// <summary>
/// <c>when count > 0</c> (S-WHEN-1): a comparison that must hold for the operation to occur. It is checked when the
/// operation's turn comes. If working out its values divides by zero, the operation doesn't occur, even if
/// <see cref="Negated"/>, and that isn't an error.
/// </summary>
public sealed record ConditionQualification : BytecodeQualification
{
    /// <summary>True if the comparison must not hold.</summary>
    public bool Negated { get; set; }

    /// <summary>One of <see cref="BytecodeComparisons"/>: how the left value must compare with the right.</summary>
    public required string Comparison { get; init; }

    /// <summary>
    /// Instructions that start with an empty stack and leave the left value and then the right on it. They only work out
    /// values, so checking a condition never changes anything.
    /// </summary>
    public required IReadOnlyList<BytecodeInstruction> Values { get; init; }
}

/// <summary>The comparisons of <see cref="ConditionQualification"/>.</summary>
public static class BytecodeComparisons
{
    public const string Equal = "equal";
    public const string Less = "less";
    public const string Greater = "greater";
    public const string LessOrEqual = "lessOrEqual";
    public const string GreaterOrEqual = "greaterOrEqual";

    public static bool IsKnown(string name) => name is Equal or Less or Greater or LessOrEqual or GreaterOrEqual;

    /// <summary>Whether a comparison works on values of these types: two of Num, or for <see cref="Equal"/> also two of String.</summary>
    public static bool CanCompare(string name, string left, string right) =>
        IsKnown(name) && left == right && (left == BuiltInTypes.Num || (left == BuiltInTypes.String && name == Equal));
}

/// <summary>An explicit ordering relative to another operation.</summary>
public sealed record BytecodeOrdering
{
    /// <summary><c>before</c> or <c>after</c>.</summary>
    public required string Relation { get; init; }

    /// <summary>The other operation's symbol id.</summary>
    public required string Operation { get; init; }
}
