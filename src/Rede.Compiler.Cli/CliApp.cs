using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Rede.Compiler.Bytecode;
using Rede.Compiler.Compilation;
using Rede.Compiler.Contracts;
using Rede.Compiler.Contracts.Bytecode;
using Rede.Compiler.Diagnostics;

namespace Rede.Compiler.Cli;

/// <summary>
/// <c>redec</c>: the compiler as a standalone tool. stdout carries only requested output (bytecode, a listing, version
/// information); diagnostics go to stderr. Exit codes: 0 success, 1 errors in the input, 2 incorrect usage.
/// </summary>
internal static class CliApp
{
    public const int Success = 0;
    public const int InputErrors = 1;
    public const int UsageError = 2;

    /// <summary>UTF-8 without a byte-order mark.</summary>
    public static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    private const string Usage = """
        Usage:
          redec compile <ir.json | -> [-o <out.redebc | ->] [--no-debug] [--format text|json]
              Compiles analyzed IR (from `rede-lang analyze --emit-ir`) into bytecode. '-' reads IR from stdin.
              Without -o, writes next to the input (hello.ir.json -> hello.redebc), or to stdout for stdin input.
              --format json writes diagnostics to stderr as JSON.
          redec dump <file.redebc | ->
              Validates bytecode and prints a readable listing.
          redec version [--json]
          redec help
        """;

    public static int Run(string[] args, Stream stdin, Stream stdout, TextWriter stderr)
    {
        ArgumentNullException.ThrowIfNull(args);
        if (args.Length == 0)
        {
            return UsageFailure(stderr, "No command given.");
        }

        try
        {
            return args[0] switch
            {
                "compile" => Compile(args[1..], stdin, stdout, stderr),
                "dump" => Dump(args[1..], stdin, stdout, stderr),
                "version" => Version(args[1..], stdout, stderr),
                "help" or "--help" or "-h" => WriteText(stdout, Usage.Replace("\r\n", "\n", StringComparison.Ordinal) + "\n"),
                _ => UsageFailure(stderr, $"Unknown command '{args[0]}'."),
            };
        }
        catch (IOException exception)
        {
            stderr.WriteLine($"error: {exception.Message}");
            return InputErrors;
        }
        catch (UnauthorizedAccessException exception)
        {
            stderr.WriteLine($"error: {exception.Message}");
            return InputErrors;
        }
    }

    private static int Compile(string[] args, Stream stdin, Stream stdout, TextWriter stderr)
    {
        string? input = null;
        string? output = null;
        var includeDebugInfo = true;
        var json = false;
        for (var index = 0; index < args.Length; index++)
        {
            switch (args[index])
            {
                case "-o" or "--output" when index + 1 < args.Length:
                    output = args[++index];
                    break;
                case "--no-debug":
                    includeDebugInfo = false;
                    break;
                case "--format" when index + 1 < args.Length && args[index + 1] is "text" or "json":
                    json = args[++index] == "json";
                    break;
                case var argument when input is null && (argument == "-" || !argument.StartsWith('-')):
                    input = argument;
                    break;
                default:
                    return UsageFailure(stderr, $"Unexpected argument '{args[index]}'.");
            }
        }

        if (input is null)
        {
            return UsageFailure(stderr, "compile needs an IR file, or '-' for stdin.");
        }

        var result = RedeCompiler.Compile(ReadAll(input, stdin), new CompilationOptions { IncludeDebugInfo = includeDebugInfo });
        WriteDiagnostics(result.Diagnostics, json, stderr);
        if (!result.Succeeded)
        {
            return InputErrors;
        }

        output ??= input == "-" ? "-" : DefaultOutputPath(input);
        if (output == "-")
        {
            stdout.Write(result.Bytecode.Span);
            stdout.Flush();
        }
        else
        {
            if (Path.GetDirectoryName(Path.GetFullPath(output)) is { } directory)
            {
                Directory.CreateDirectory(directory);
            }

            File.WriteAllBytes(output, result.Bytecode.Span);
            if (!json)
            {
                stderr.WriteLine($"Wrote {output}");
            }
        }

        return Success;
    }

    private static int Dump(string[] args, Stream stdin, Stream stdout, TextWriter stderr)
    {
        if (args.Length != 1 || (args[0] != "-" && args[0].StartsWith('-')))
        {
            return UsageFailure(stderr, "dump needs one bytecode file, or '-' for stdin.");
        }

        var read = BytecodeSerializer.Read(ReadAll(args[0], stdin));
        if (read.Module is not { } module)
        {
            stderr.WriteLine($"error: {read.Error}");
            return InputErrors;
        }

        var problems = BytecodeValidator.Validate(module);
        foreach (var problem in problems)
        {
            stderr.WriteLine($"error: {problem}");
        }

        WriteText(stdout, BytecodeListing.Format(module));
        return problems.Count == 0 ? Success : InputErrors;
    }

    private static int Version(string[] args, Stream stdout, TextWriter stderr)
    {
        var json = args is ["--json"];
        if (!json && args.Length > 0)
        {
            return UsageFailure(stderr, "version accepts only --json.");
        }

        // The SDK writes "<version>+<commit>" when it builds from a Git checkout.
        var build = typeof(CliApp).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+', 2) ?? ["unknown"];
        var info = new VersionInfo(
            build[0],
            build.Length > 1 ? build[1] : null,
            BytecodeVersions.Bytecode,
            [.. BytecodeVersions.SupportedIrVersions]);
        return WriteText(stdout, json
            ? JsonSerializer.Serialize(info, CliJsonContext.Default.VersionInfo) + "\n"
            : $"redec {info.ToolVersion}{(info.Commit is { } commit ? $" ({commit[..Math.Min(7, commit.Length)]})" : "")} (bytecode {info.BytecodeVersion}, IR {string.Join(", ", info.IrVersions)})\n");
    }

    private static string DefaultOutputPath(string input)
    {
        var name = Path.GetFileName(input);
        foreach (var suffix in new[] { ".ir.json", ".json" })
        {
            if (name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                name = name[..^suffix.Length];
                break;
            }
        }

        return Path.Combine(Path.GetDirectoryName(input) ?? "", name + ".redebc");
    }

    private static byte[] ReadAll(string path, Stream stdin)
    {
        if (path != "-")
        {
            return File.ReadAllBytes(path);
        }

        using var buffer = new MemoryStream();
        stdin.CopyTo(buffer);
        return buffer.ToArray();
    }

    private static void WriteDiagnostics(IReadOnlyList<CompilerDiagnostic> diagnostics, bool json, TextWriter stderr)
    {
        if (json)
        {
            var dtos = diagnostics.Select(diagnostic => new DiagnosticJson(
                diagnostic.Code,
                diagnostic.Severity == DiagnosticSeverity.Error ? "error" : "warning",
                diagnostic.Message,
                diagnostic.Symbol,
                diagnostic.Location)).ToList();
            stderr.WriteLine(JsonSerializer.Serialize(dtos, CliJsonContext.Default.ListDiagnosticJson));
            return;
        }

        foreach (var diagnostic in diagnostics)
        {
            stderr.WriteLine(diagnostic.ToString());
        }
    }

    private static int WriteText(Stream stdout, string text)
    {
        stdout.Write(Utf8.GetBytes(text));
        stdout.Flush();
        return Success;
    }

    private static int UsageFailure(TextWriter stderr, string message)
    {
        stderr.WriteLine($"error: {message}");
        stderr.WriteLine(Usage.Replace("\r\n", "\n", StringComparison.Ordinal));
        return UsageError;
    }
}

internal sealed record VersionInfo(string ToolVersion, string? Commit, int BytecodeVersion, IReadOnlyList<int> IrVersions);

internal sealed record DiagnosticJson(string Code, string Severity, string Message, string? Symbol, SourceLocation? Location);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(VersionInfo))]
[JsonSerializable(typeof(List<DiagnosticJson>))]
internal sealed partial class CliJsonContext : JsonSerializerContext;
