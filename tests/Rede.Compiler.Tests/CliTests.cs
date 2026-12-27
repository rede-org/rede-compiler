using System.Text;
using System.Text.Json;
using Rede.Compiler.Cli;
using Rede.Compiler.Compilation;
using Rede.Compiler.Tests.Support;

namespace Rede.Compiler.Tests;

/// <summary>The <c>redec</c> command line, run in process.</summary>
public sealed class CliTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("redec-tests-").FullName;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    [Fact]
    public void Compile_writes_next_to_the_input_by_default()
    {
        var input = Path.Combine(_directory, "hello.ir.json");
        File.Copy(Fixtures.HelloWorldIrPath, input);

        var run = Run(["compile", input]);

        Assert.Equal(CliApp.Success, run.ExitCode);
        Assert.Equal(RedeCompiler.Compile(Fixtures.HelloWorldIr()).Bytecode.ToArray(), File.ReadAllBytes(Path.Combine(_directory, "hello.redebc")));
        Assert.Empty(run.Stdout);
    }

    [Fact]
    public void Compile_creates_the_output_directory()
    {
        var output = Path.Combine(_directory, "out", "nested", "program.redebc");

        var run = Run(["compile", Fixtures.HelloWorldIrPath, "-o", output]);

        Assert.Equal(CliApp.Success, run.ExitCode);
        Assert.True(File.Exists(output));
    }

    [Fact]
    public void Compile_reads_stdin_and_writes_stdout()
    {
        var run = Run(["compile", "-"], File.ReadAllBytes(Fixtures.HelloWorldIrPath));

        Assert.Equal(CliApp.Success, run.ExitCode);
        Assert.Equal(RedeCompiler.Compile(Fixtures.HelloWorldIr()).Bytecode.ToArray(), run.Stdout);
        Assert.Empty(run.Stderr);
    }

    [Fact]
    public void Compile_ignores_a_leading_byte_order_mark()
    {
        var ir = File.ReadAllBytes(Fixtures.HelloWorldIrPath);

        var run = Run(["compile", "-"], [.. Encoding.UTF8.Preamble, .. ir]);

        Assert.Equal(CliApp.Success, run.ExitCode);
        Assert.Equal(Run(["compile", "-"], ir).Stdout, run.Stdout);
    }

    [Fact]
    public void Compile_without_debug_information()
    {
        var run = Run(["compile", "-", "--no-debug"], File.ReadAllBytes(Fixtures.HelloWorldIrPath));

        Assert.DoesNotContain("\"debug\"", Encoding.UTF8.GetString(run.Stdout), StringComparison.Ordinal);
    }

    [Fact]
    public void Compile_errors_go_to_stderr_with_exit_code_1()
    {
        var ir = Fixtures.HelloWorldIrNode();
        ir["isComplete"] = false;

        var run = Run(["compile", "-"], Encoding.UTF8.GetBytes(ir.ToJsonString()));

        Assert.Equal(CliApp.InputErrors, run.ExitCode);
        Assert.Empty(run.Stdout);
        Assert.StartsWith("error RC0003:", run.Stderr, StringComparison.Ordinal);
    }

    [Fact]
    public void Compile_errors_as_json()
    {
        var ir = Fixtures.HelloWorldIrNode();
        Fixtures.EvaluateTarget(ir)["context"] = "$app:Missing";

        var run = Run(["compile", "-", "--format", "json"], Encoding.UTF8.GetBytes(ir.ToJsonString()));

        using var json = JsonDocument.Parse(run.Stderr);
        var diagnostic = Assert.Single(json.RootElement.EnumerateArray().ToList());
        Assert.Equal(["code", "severity", "message", "symbol", "location"], PropertyNames(diagnostic));
        Assert.Equal(
            ["path", "start", "length", "startLine", "startColumn", "endLine", "endColumn"],
            PropertyNames(diagnostic.GetProperty("location")));
        Assert.Equal("RC0005", diagnostic.GetProperty("code").GetString());
        Assert.Equal("error", diagnostic.GetProperty("severity").GetString());
        Assert.Equal("$app:Output Hello World", diagnostic.GetProperty("symbol").GetString());
        Assert.Equal(5, diagnostic.GetProperty("location").GetProperty("startLine").GetInt32());
    }

    [Fact]
    public void Compile_without_diagnostics_writes_an_empty_json_array()
    {
        var run = Run(["compile", "-", "--format", "json"], File.ReadAllBytes(Fixtures.HelloWorldIrPath));

        Assert.Equal(CliApp.Success, run.ExitCode);
        Assert.Equal("[]\n", run.Stderr);
    }

    [Fact]
    public void Dump_prints_the_listing()
    {
        var bytecode = RedeCompiler.Compile(Fixtures.HelloWorldIr()).Bytecode.ToArray();

        var run = Run(["dump", "-"], bytecode);

        Assert.Equal(CliApp.Success, run.ExitCode);
        Fixtures.AssertGolden("hello-world/hello.listing.txt", run.Stdout);
    }

    [Fact]
    public void Dump_refuses_files_that_are_not_bytecode()
    {
        var run = Run(["dump", "-"], File.ReadAllBytes(Fixtures.HelloWorldIrPath));

        Assert.Equal(CliApp.InputErrors, run.ExitCode);
        Assert.Contains("not Rede bytecode", run.Stderr, StringComparison.Ordinal);
    }

    [Fact]
    public void A_missing_input_file_is_reported()
    {
        var run = Run(["compile", Path.Combine(_directory, "missing.ir.json")]);

        Assert.Equal(CliApp.InputErrors, run.ExitCode);
        Assert.StartsWith("error:", run.Stderr, StringComparison.Ordinal);
    }

    [Fact]
    public void Version_shows_the_commit_it_was_built_from()
    {
        using var json = JsonDocument.Parse(Run(["version", "--json"]).Stdout);
        var version = json.RootElement.GetProperty("toolVersion").GetString();
        var commit = json.RootElement.TryGetProperty("commit", out var value) ? $" ({value.GetString()![..7]})" : "";

        Assert.StartsWith($"redec {version}{commit} (bytecode 0, IR 1)", Encoding.UTF8.GetString(Run(["version"]).Stdout), StringComparison.Ordinal);
    }

    [Fact]
    public void Version_as_json()
    {
        var run = Run(["version", "--json"]);

        using var json = JsonDocument.Parse(run.Stdout);
        // "commit" is there only when the tool was built from a Git checkout.
        Assert.Equal(["toolVersion", "bytecodeVersion", "irVersions"], PropertyNames(json.RootElement).Where(name => name != "commit"));
        Assert.DoesNotContain("+", json.RootElement.GetProperty("toolVersion").GetString(), StringComparison.Ordinal);
        Assert.Equal(0, json.RootElement.GetProperty("bytecodeVersion").GetInt32());
        Assert.Equal([1], json.RootElement.GetProperty("irVersions").EnumerateArray().Select(v => v.GetInt32()));
    }

    [Theory]
    [InlineData]
    [InlineData("frobnicate")]
    [InlineData("compile")]
    [InlineData("compile", "a.json", "b.json")]
    [InlineData("compile", "a.json", "--format", "xml")]
    [InlineData("dump")]
    [InlineData("version", "--yaml")]
    public void Incorrect_usage_exits_with_code_2(params string[] args)
    {
        var run = Run(args);

        Assert.Equal(CliApp.UsageError, run.ExitCode);
        Assert.Contains("Usage:", run.Stderr, StringComparison.Ordinal);
    }

    // Hosts rely on these names (README, "Contracts for hosts"): adding one is fine, renaming or removing one is not.
    private static string[] PropertyNames(JsonElement element) => [.. element.EnumerateObject().Select(property => property.Name)];

    private static CliRun Run(string[] args, byte[]? stdin = null)
    {
        using var input = new MemoryStream(stdin ?? []);
        using var output = new MemoryStream();
        using var error = new StringWriter { NewLine = "\n" };
        var exitCode = CliApp.Run(args, input, output, error);
        return new CliRun(exitCode, output.ToArray(), error.ToString());
    }

    private sealed record CliRun(int ExitCode, byte[] Stdout, string Stderr);
}
