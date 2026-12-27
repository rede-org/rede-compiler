using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Rede.Compiler.Contracts.Bytecode;

/// <summary>Source-generated (Native AOT safe) JSON metadata for the bytecode model.</summary>
[JsonSerializable(typeof(BytecodeModule))]
internal sealed partial class BytecodeJsonContext : JsonSerializerContext;

/// <summary>Reads and writes the version-0 (JSON) encoding of <c>.redebc</c> modules.</summary>
public static class BytecodeSerializer
{
    private static readonly BytecodeJsonContext Context = new(new JsonSerializerOptions
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        AllowOutOfOrderMetadataProperties = true,
        // An explicit null where the format needs a value is damage to report here, not for a runtime to trip over.
        RespectNullableAnnotations = true,
        // Deterministic, OS-independent output: two-space indentation and "\n" line endings everywhere.
        WriteIndented = true,
        IndentSize = 2,
        NewLine = "\n",
        // Keep source text (e.g. string literals) readable; the output is UTF-8 JSON, never embedded in HTML.
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    });

    /// <summary>Encodes a module as UTF-8 JSON, ending with a newline. The same module always gives the same bytes.</summary>
    public static byte[] Write(BytecodeModule module)
    {
        ArgumentNullException.ThrowIfNull(module);
        using var stream = new MemoryStream();
        JsonSerializer.Serialize(stream, module, Context.BytecodeModule);
        stream.WriteByte((byte)'\n');
        return stream.ToArray();
    }

    /// <summary>
    /// Decodes a module, checking that it is Rede bytecode of a version this library reads. Does not validate the
    /// module's contents; use <see cref="BytecodeValidator"/> for that.
    /// </summary>
    public static BytecodeReadResult Read(ReadOnlySpan<byte> utf8Json)
    {
        try
        {
            var reader = new Utf8JsonReader(utf8Json, new JsonReaderOptions { AllowTrailingCommas = false });
            using (var document = JsonDocument.ParseValue(ref reader))
            {
                if (ReadHeaderError(document.RootElement) is { } headerError)
                {
                    return BytecodeReadResult.Failure(headerError);
                }
            }

            var module = JsonSerializer.Deserialize(utf8Json, Context.BytecodeModule);
            return module is null ? BytecodeReadResult.Failure("The file contains no bytecode module.")
                : HasNullItem(module) ? BytecodeReadResult.Failure("The file is not valid Rede bytecode: a list contains null instead of an item.")
                : BytecodeReadResult.Success(module);
        }
        // NotSupportedException: an instruction without "op", or a qualification without "kind".
        // InvalidOperationException: text with a broken Unicode escape, such as "\ud800".
        catch (Exception exception) when (exception is JsonException or NotSupportedException or InvalidOperationException)
        {
            return BytecodeReadResult.Failure($"The file is not valid Rede bytecode: {exception.Message}");
        }
    }

    // The deserializer checks properties for null, but not the items of lists. An instruction's location may be null.
    private static bool HasNullItem(BytecodeModule module) =>
        module.Capabilities.Contains(null!)
        || module.Types.Any(type => type is null || type.Fields.Contains(null!))
        || module.Operations.Any(operation => operation is null
            || operation.Parameters.Contains(null!)
            || operation.Qualifications.Any(qualification => qualification is null || (qualification is ConditionQualification condition && condition.Values.Contains(null!)))
            || operation.Ordering.Contains(null!)
            || operation.Body.Any(instruction => instruction is null || (instruction is NewInstruction instance && instance.Data.Contains(null!))
                || (instruction is ChangeInstruction change && change.Places.Any(place => place is null || place.Path.Contains(null!)))))
        || (module.Debug is { } debug && (debug.Documents.Contains(null!) || debug.Symbols.Any(symbol => symbol is null || symbol.Conditions?.Contains(null!) == true)));

    private static string? ReadHeaderError(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object
            || !root.TryGetProperty("format", out var format)
            || format.ValueKind != JsonValueKind.String
            || format.GetString() != BytecodeVersions.FormatName)
        {
            return $"The file is not Rede bytecode (expected \"format\": \"{BytecodeVersions.FormatName}\").";
        }

        if (!root.TryGetProperty("bytecodeVersion", out var version)
            || version.ValueKind != JsonValueKind.Number
            || !version.TryGetInt32(out var versionNumber))
        {
            return "The bytecode has no valid \"bytecodeVersion\".";
        }

        return versionNumber == BytecodeVersions.Bytecode
            ? null
            : $"Bytecode version {versionNumber} is not supported; this reader supports version {BytecodeVersions.Bytecode}.";
    }
}

/// <summary>The outcome of <see cref="BytecodeSerializer.Read"/>: a module, or why there is none.</summary>
public sealed record BytecodeReadResult
{
    public BytecodeModule? Module { get; private init; }
    public string? Error { get; private init; }

    public static BytecodeReadResult Success(BytecodeModule module) => new() { Module = module };
    public static BytecodeReadResult Failure(string error) => new() { Error = error };
}
