using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json.Nodes;
using Rede.Compiler.Bytecode;
using Rede.Compiler.Compilation;
using Rede.Compiler.Contracts.Bytecode;

namespace Rede.Compiler.Tests.Support;

/// <summary>Test inputs and golden files.</summary>
internal static class Fixtures
{
    /// <summary>Set to 1 to rewrite golden files from the current output instead of comparing.</summary>
    private const string UpdateGoldenVariable = "REDE_UPDATE_GOLDEN";

    public static string HelloWorldIrPath => Path.Combine(AppContext.BaseDirectory, "Fixtures", "hello-world", "hello.ir.json");

    public static string HelloWorldIr() => File.ReadAllText(HelloWorldIrPath);

    /// <summary>The IR of a program that evaluates two contexts together.</summary>
    public static string SeveralContextsIr() =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "several-contexts", "several-contexts.ir.json"));

    /// <summary>The IR of a program whose operation evaluates the contexts it was given, one after the other.</summary>
    public static string InputContextsIr() =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "input-contexts", "input-contexts.ir.json"));

    /// <summary>The IR of the Rede.Language conformance case with the given name.</summary>
    public static string ConformanceIr(string name) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name, $"{name}.ir.json"));

    /// <summary>Compiles a conformance case, and compares its bytecode and listing with the golden files beside its IR.</summary>
    public static void AssertConformance(string name)
    {
        var result = RedeCompiler.Compile(ConformanceIr(name));

        Assert.Empty(result.Diagnostics);
        AssertGolden($"{name}/{name}.redebc", result.Bytecode.ToArray());
        AssertGolden($"{name}/{name}.listing.txt", BytecodeListing.Format(result.Module!));
    }

    /// <summary>The hello world IR as a mutable tree, for deriving invalid or unsupported variants.</summary>
    public static JsonObject HelloWorldIrNode() => JsonNode.Parse(HelloWorldIr())!.AsObject();

    /// <summary>The <c>$app:Output Hello World</c> operation within an IR tree.</summary>
    public static JsonObject OutputHelloWorld(JsonObject ir) =>
        ir["operations"]!.AsArray().Select(node => node!.AsObject()).Single(op => (string?)op["id"] == "$app:Output Hello World");

    /// <summary>The operation with the given name among a module's application operations.</summary>
    public static BytecodeOperation AppOperation(BytecodeModule module, string name) =>
        module.Operations.Single(operation => operation.Id == $"$app:{name}");

    /// <summary>The <c>evaluate</c> statement's target expression within an IR tree.</summary>
    public static JsonObject EvaluateTarget(JsonObject ir) => OutputHelloWorld(ir)["body"]![0]!["target"]!.AsObject();

    /// <summary>Compares <paramref name="actual"/> with a golden file in the source tree (Fixtures/...).</summary>
    public static void AssertGolden(string relativePath, byte[] actual, [CallerFilePath] string callerPath = "")
    {
        var sourcePath = Path.Combine(ProjectDirectory(callerPath), "Fixtures", relativePath);
        if (Environment.GetEnvironmentVariable(UpdateGoldenVariable) == "1")
        {
            File.WriteAllBytes(sourcePath, actual);
            return;
        }

        Assert.True(File.Exists(sourcePath), $"Golden file {sourcePath} is missing; run with {UpdateGoldenVariable}=1 to create it.");
        var expected = File.ReadAllBytes(sourcePath);
        Assert.Equal(Encoding.UTF8.GetString(expected), Encoding.UTF8.GetString(actual));
        Assert.Equal(expected, actual);
    }

    public static void AssertGolden(string relativePath, string actual, [CallerFilePath] string callerPath = "") =>
        AssertGolden(relativePath, Encoding.UTF8.GetBytes(actual), callerPath);

    private static string ProjectDirectory(string callerPath)
    {
        var directory = new DirectoryInfo(Path.GetDirectoryName(callerPath)!);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Rede.Compiler.Tests.csproj")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("Can't find the test project directory.");
    }
}
