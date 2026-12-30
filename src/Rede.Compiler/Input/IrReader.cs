using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Rede.Compiler.Contracts;
using Rede.Compiler.Diagnostics;
using Rede.Compiler.Input.Ir;

namespace Rede.Compiler.Input;

[JsonSerializable(typeof(IrProgram))]
internal sealed partial class IrJsonContext : JsonSerializerContext;

/// <summary>Reads IR JSON, refusing versions the compiler doesn't know and partial programs.</summary>
internal static class IrReader
{
    /// <summary>As deep as Rede.Language writes. The default of 64 would refuse programs whose values are deep inside each other.</summary>
    private const int MaxDepth = 1000;

    // Matches Rede.Language's RedeJson: camelCase, case-insensitive, comments and trailing commas allowed.
    private static readonly IrJsonContext Context = new(new JsonSerializerOptions
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        AllowOutOfOrderMetadataProperties = true,
        MaxDepth = MaxDepth,
        // An explicit null where the IR needs a value is malformed input, not something for later stages to trip over.
        RespectNullableAnnotations = true,
    });

    private static readonly JsonDocumentOptions DocumentOptions = new()
    {
        CommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        MaxDepth = MaxDepth,
    };

    /// <summary>The program, or null with the diagnostics explaining why it can't be compiled.</summary>
    public static IrProgram? Read(ReadOnlySpan<byte> utf8Json, List<CompilerDiagnostic> diagnostics)
    {
        try
        {
            var reader = new Utf8JsonReader(utf8Json, new JsonReaderOptions
            {
                CommentHandling = DocumentOptions.CommentHandling,
                AllowTrailingCommas = DocumentOptions.AllowTrailingCommas,
                MaxDepth = DocumentOptions.MaxDepth,
            });
            using (var document = JsonDocument.ParseValue(ref reader))
            {
                // The header first: a newer IR version may not even have a shape this compiler can read.
                if (!CheckHeader(document.RootElement, diagnostics))
                {
                    return null;
                }
            }

            var program = JsonSerializer.Deserialize(utf8Json, Context.IrProgram);
            if (program is null)
            {
                diagnostics.Add(Error(DiagnosticCodes.MalformedInput, "The input contains no IR program."));
                return null;
            }

            if (HasNullItem(program))
            {
                diagnostics.Add(Error(DiagnosticCodes.MalformedInput, "The input is not valid IR JSON: a list contains null instead of an item."));
                return null;
            }

            return program;
        }
        // InvalidOperationException: a name with a broken Unicode escape, such as "\ud800".
        catch (Exception exception) when (exception is JsonException or InvalidOperationException)
        {
            diagnostics.Add(Error(DiagnosticCodes.MalformedInput, $"The input is not valid IR JSON: {exception.Message}"));
            return null;
        }
    }

    private static bool CheckHeader(JsonElement root, List<CompilerDiagnostic> diagnostics)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            diagnostics.Add(Error(DiagnosticCodes.MalformedInput, "The input is not an IR program (expected a JSON object)."));
            return false;
        }

        if (!TryGetProperty(root, "irVersion", out var versionElement)
            || versionElement.ValueKind != JsonValueKind.Number
            || !versionElement.TryGetInt32(out var version))
        {
            diagnostics.Add(Error(DiagnosticCodes.MalformedInput, "The input has no valid \"irVersion\"."));
            return false;
        }

        if (!BytecodeVersions.SupportedIrVersions.Contains(version))
        {
            var supported = string.Join(", ", BytecodeVersions.SupportedIrVersions.Select(v => v.ToString(CultureInfo.InvariantCulture)));
            diagnostics.Add(Error(
                DiagnosticCodes.UnsupportedIrVersion,
                string.Create(CultureInfo.InvariantCulture, $"IR version {version} is not supported; this compiler supports IR version(s) {supported}.")));
            return false;
        }

        if (!TryGetProperty(root, "isComplete", out var complete) || complete.ValueKind != JsonValueKind.True)
        {
            diagnostics.Add(Error(
                DiagnosticCodes.IncompleteProgram,
                "The program is incomplete (analysis reported errors), so it can't be compiled. Fix the errors and analyze again."));
            return false;
        }

        return true;
    }

    // The deserializer checks properties for null, but not the items of lists.
    private static bool HasNullItem(IrProgram program) =>
        program.Capabilities.Contains(null!)
        || program.Documents.Contains(null!)
        || program.Contexts.Concat(program.Records).Any(type => type is null || type.Fields.Contains(null!))
        || program.Operations.Any(operation => operation is null
            || operation.Parameters.Contains(null!)
            || operation.Qualifications.Any(qualification => qualification is null
                || (qualification is IrCondition condition && (HasNullItem(condition.Left) || HasNullItem(condition.Right))))
            || operation.Ordering.Contains(null!)
            || operation.Body.Any(HasNullItem));

    private static bool HasNullItem(IrStatement? statement) => statement switch
    {
        null => true,
        IrEvaluateStatement evaluate => HasNullItem(evaluate.Target),
        IrNameStatement name => HasNullItem(name.Value),
        IrChangeStatement change => change.Changes.Any(item => item is null || HasNullItem(item.Target) || HasNullItem(item.Value)),
        _ => false,
    };

    private static bool HasNullItem(IrExpression expression) => expression switch
    {
        IrRead read => HasNullItem(read.Value),
        IrNew instance => instance.Data.Any(data => data is null || HasNullItem(data.Value)),
        IrOperator operation => HasNullItem(operation.Left) || HasNullItem(operation.Right),
        IrNegative negative => HasNullItem(negative.Value),
        IrConvert convert => HasNullItem(convert.Value),
        IrText text => text.Parts.Any(part => part is null || HasNullItem(part)),
        IrAs asExpression => HasNullItem(asExpression.Value),
        IrOperable operable => operable.Contexts.Any(context => context is null || HasNullItem(context)),
        _ => false,
    };

    // The deserializer is case-insensitive; the header check matches it.
    private static bool TryGetProperty(JsonElement element, string name, out JsonElement value)
    {
        foreach (var property in element.EnumerateObject())
        {
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                value = property.Value;
                return true;
            }
        }

        value = default;
        return false;
    }

    private static CompilerDiagnostic Error(string code, string message) => new(code, DiagnosticSeverity.Error, message);
}
