using System.Globalization;
using System.Text;
using System.Text.Json;
using Rede.Compiler.Contracts.Bytecode;

namespace Rede.Compiler.Bytecode;

/// <summary>A readable listing of a bytecode module, for inspection and golden tests. Lines end with "\n".</summary>
public static class BytecodeListing
{
    private const int InstructionColumnWidth = 44;

    public static string Format(BytecodeModule module)
    {
        ArgumentNullException.ThrowIfNull(module);
        var text = new StringBuilder();
        Line(text, 0, $"redebc {module.BytecodeVersion} (IR {module.IrVersion}, language {module.LanguageVersion})");

        foreach (var capability in module.Capabilities)
        {
            Line(text, 0, $"capability {capability.Id}@{capability.Version}");
        }

        var debugSymbols = module.Debug?.Symbols
            .GroupBy(symbol => symbol.Id, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal)
            ?? [];

        foreach (var type in module.Types)
        {
            var kind = type.Kind == BytecodeDataTypeKind.Context ? "context" : "record";
            Line(text, 0, $"{kind} {type.Id}{SourceSuffix(module, debugSymbols.GetValueOrDefault(type.Id)?.Location)}");
            foreach (var field in type.Fields)
            {
                var primary = field.IsPrimary ? " (primary)" : "";
                var defaultValue = field.Default is { } value ? FormatConstant(value) : "default instance";
                Line(text, 1, $"field {field.Name} : {field.Type}{primary} = {defaultValue}");
            }
        }

        foreach (var operation in module.Operations)
        {
            var debug = debugSymbols.GetValueOrDefault(operation.Id);
            var external = operation.IsExternal ? " (external)" : "";
            Line(text, 0, $"operation {operation.Id}{external}{SourceSuffix(module, debug?.Location)}");
            foreach (var parameter in operation.Parameters)
            {
                Line(text, 1, $"parameter {parameter.Name} : {parameter.Type}");
            }

            var conditionCount = 0;
            foreach (var qualification in operation.Qualifications)
            {
                if (qualification is ConditionQualification condition)
                {
                    var conditionDebug = debug?.Conditions?.ElementAtOrDefault(conditionCount++);
                    Line(text, 1, $"when {(condition.Negated ? "not " : "")}{condition.Comparison}{SourceSuffix(module, conditionDebug?.Location)}");
                    Instructions(text, module, condition.Values, conditionDebug?.Instructions);
                }
                else
                {
                    Line(text, 1, qualification is WhenInitializedQualification ? "when initialized" : "unknown qualification");
                }
            }

            foreach (var ordering in operation.Ordering)
            {
                Line(text, 1, $"{ordering.Relation} {ordering.Operation}");
            }

            if (operation.Body.Count > 0)
            {
                Line(text, 1, "body");
                Instructions(text, module, operation.Body, debug?.Instructions);
            }
        }

        return text.ToString();
    }

    private static void Instructions(
        StringBuilder text, BytecodeModule module, IReadOnlyList<BytecodeInstruction> instructions, IReadOnlyList<BytecodeLocation?>? locations)
    {
        for (var index = 0; index < instructions.Count; index++)
        {
            var instruction = string.Create(CultureInfo.InvariantCulture, $"{index:D4}  {FormatInstruction(instructions[index])}");
            var source = SourceSuffix(module, locations?.ElementAtOrDefault(index));
            Line(text, 2, source.Length == 0 ? instruction : instruction.PadRight(InstructionColumnWidth - 2) + "  " + source.TrimStart());
        }
    }

    private static string FormatInstruction(BytecodeInstruction instruction) => instruction switch
    {
        PushInstruction push => $"push {FormatValue(push.Value)}",
        InputInstruction input => $"input {input.Name}",
        NamedInstruction named => $"named {named.Name}",
        NewInstruction instance => $"new {instance.Type}{(instance.Data.Count == 0 ? "" : $" [{string.Join(", ", instance.Data)}]")}",
        NameInstruction name => $"name {name.Name}",
        ReadInstruction read => $"read {read.Name}",
        OperatorInstruction operation => $"{operation.Operator} {operation.Type}",
        NegativeInstruction negative => $"negative {negative.Type}",
        ConvertInstruction convert => $"convert to {convert.Type}",
        TextInstruction text => string.Create(CultureInfo.InvariantCulture, $"text of {text.Count}"),
        AsInstruction asInstruction => $"as {asInstruction.Context}",
        ChangeInstruction change => $"change {string.Join(", ", change.Places.Select(FormatPlace))}",
        EvaluateInstruction => "evaluate",
        EvaluateTogetherInstruction together => string.Create(CultureInfo.InvariantCulture, $"evaluate {together.Count} together"),
        _ => "unknown",
    };

    /// <summary>A place as source writes it, such as <c>segment(start)(x)</c>.</summary>
    private static string FormatPlace(BytecodePlace place) => place.Name + string.Concat(place.Path.Select(name => $"({name})"));

    private static string FormatValue(BytecodeValue value) => $"{value.Type} {FormatConstant(value)}";

    /// <summary>The value alone: strings quoted and escaped as in JSON, other values in their canonical form.</summary>
    private static string FormatConstant(BytecodeValue value) => value.Type == BuiltInTypes.String
        ? JsonSerializer.Serialize(value.Value, ListingJsonContext.Default.String)
        : value.Value;

    /// <summary><c>"  ; path(line,column)"</c>, or empty without debug information.</summary>
    private static string SourceSuffix(BytecodeModule module, BytecodeLocation? location)
    {
        var documents = module.Debug?.Documents;
        if (location is null || documents is null || location.Document < 0 || location.Document >= documents.Count)
        {
            return "";
        }

        return string.Create(CultureInfo.InvariantCulture, $"  ; {documents[location.Document].Path}({location.StartLine},{location.StartColumn})");
    }

    private static void Line(StringBuilder text, int indent, string line) =>
        text.Append(' ', indent * 2).Append(line).Append('\n');
}

[System.Text.Json.Serialization.JsonSerializable(typeof(string))]
internal sealed partial class ListingJsonContext : System.Text.Json.Serialization.JsonSerializerContext;
