using System.Text.Json.Nodes;
using Rede.Compiler.Compilation;
using Rede.Compiler.Contracts.Bytecode;

namespace Rede.Compiler.Tests.Support;

/// <summary>
/// A program with one operation, whose statements each test gives as IR. Tests use it for what no conformance case has,
/// such as IR that Rede.Language would never write. The declarations are those of <see cref="Source"/>.
/// </summary>
internal static class TestProgram
{
    public const string Source = """
        Score :: a Num of points, and a String for why : context itself, reason.
        Message :: a String : context.
        Segment :: from one Point to another Point : context start, finish.
        Total :: a Points : context.
        Point :: Num, Num : record x, y.
        Points :: a Num : record.

        Test :: operation <score, message, segment, total>?
        """;

    public const string OperationId = "$app:Test";

    /// <summary>Compiles the program with <paramref name="body"/> as the operation's statements.</summary>
    public static CompilationResult Compile(params JsonNode[] body) => RedeCompiler.Compile(Program(body).ToJsonString());

    /// <summary>The operation's instructions, when <paramref name="body"/> compiles.</summary>
    public static IReadOnlyList<BytecodeInstruction> Instructions(params JsonNode[] body)
    {
        var result = Compile(body);
        Assert.Empty(result.Diagnostics);
        return Fixtures.AppOperation(result.Module!, "Test").Body;
    }

    /// <summary>Checks that the program is refused with exactly one diagnostic, which has this code and message.</summary>
    public static void AssertRefused(string code, string message, params JsonNode[] body)
    {
        var diagnostic = Assert.Single(Compile(body).Diagnostics);
        Assert.Equal((code, message, OperationId), (diagnostic.Code, diagnostic.Message, diagnostic.Symbol));
    }

    /// <summary>What the final check says about the program's module with <paramref name="body"/> as the operation's instructions.</summary>
    public static IReadOnlyList<string> Problems(params BytecodeInstruction[] body)
    {
        var module = RedeCompiler.Compile(Program().ToJsonString()).Module!;
        return BytecodeValidator.Validate(module with { Operations = [module.Operations[0] with { Body = body }], Debug = null });
    }

    /// <summary>The program with one condition, and no logic.</summary>
    public static JsonObject WithCondition(JsonObject condition)
    {
        var program = Program();
        program["operations"]![0]!["qualifications"] = new JsonArray(condition);
        return program;
    }

    public static JsonObject Condition(string comparison, JsonNode left, JsonNode right, bool negated = false) =>
        new() { ["kind"] = "condition", ["negated"] = negated, ["comparison"] = comparison, ["left"] = left, ["right"] = right };

    public static JsonObject Program(params JsonNode[] body) => new()
    {
        ["irVersion"] = 1,
        ["languageVersion"] = "0.2.0",
        ["isComplete"] = true,
        ["contexts"] = new JsonArray(
            Type("Score", ("itself", "Num"), ("reason", "String")),
            Type("Message", ("itself", "String")),
            Type("Segment", ("start", "$app:Point"), ("finish", "$app:Point")),
            Type("Total", ("itself", "$app:Points"))),
        ["records"] = new JsonArray(
            Type("Point", ("x", "Num"), ("y", "Num")),
            Type("Points", ("itself", "Num"))),
        ["operations"] = new JsonArray(new JsonObject
        {
            ["id"] = OperationId,
            ["name"] = "Test",
            ["parameters"] = new JsonArray(Parameter("score"), Parameter("message"), Parameter("segment"), Parameter("total")),
            ["body"] = new JsonArray([.. body]),
        }),
    };

    public static JsonObject Num(string value) => Expression("literal", "Num", ("value", value));

    public static JsonObject Text(string value) => Expression("literal", "String", ("value", value));

    /// <summary>One of the operation's inputs.</summary>
    public static JsonObject Given(string name) => Expression("input", TypeOfInput(name), ("name", name));

    public static JsonObject Read(JsonNode value, string name, string type) => Expression("read", type, ("name", name), ("value", value));

    public static JsonObject As(JsonNode value, string type) => Expression("as", type, ("context", type), ("value", value));

    /// <summary>Two values and an operator. The type is that of the left side.</summary>
    public static JsonObject Operator(string name, JsonNode left, JsonNode right) =>
        Expression("operator", (string)left["type"]!, ("operator", name), ("left", left), ("right", right));

    public static JsonObject Negative(JsonNode value) => Expression("negative", (string)value["type"]!, ("value", value));

    public static JsonObject Convert(JsonNode value, string type = "String") => Expression("convert", type, ("value", value));

    /// <summary>Text made of parts.</summary>
    public static JsonObject Parts(params JsonNode?[] parts) => Expression("text", "String", ("parts", new JsonArray(parts)));

    public static JsonObject Evaluate(JsonNode target) => new() { ["kind"] = "evaluate", ["target"] = target };

    /// <summary><c>target is value</c>, for one or several targets at once.</summary>
    public static JsonObject Change(params (JsonNode Target, JsonNode Value)[] changes) => new()
    {
        ["kind"] = "change",
        ["changes"] = new JsonArray([.. changes.Select(change => new JsonObject { ["target"] = change.Target, ["value"] = change.Value })]),
    };

    public static JsonObject Name(string name, JsonNode value) => new() { ["kind"] = "name", ["name"] = name, ["value"] = value };

    /// <summary>A use of a name that <see cref="Name"/> gave.</summary>
    public static JsonObject Named(string name, string type) => Expression("named", type, ("name", name));

    public static JsonObject New(string type, params (string Name, JsonNode Value)[] data) =>
        Expression("new", type, ("data", new JsonArray([.. data.Select(given => new JsonObject { ["name"] = given.Name, ["value"] = given.Value })])));

    public static JsonObject Expression(string kind, string type, params (string Name, JsonNode? Value)[] properties)
    {
        var expression = new JsonObject { ["kind"] = kind, ["type"] = type };
        foreach (var (name, value) in properties)
        {
            expression[name] = value;
        }

        return expression;
    }

    private static string TypeOfInput(string name) => $"$app:{char.ToUpperInvariant(name[0])}{name[1..]}";

    private static JsonObject Parameter(string name) => new() { ["name"] = name, ["type"] = TypeOfInput(name) };

    private static JsonObject Type(string name, params (string Name, string Type)[] fields) => new()
    {
        ["id"] = $"$app:{name}",
        ["name"] = name,
        ["fields"] = new JsonArray([.. fields.Select(field => new JsonObject
        {
            ["name"] = field.Name,
            ["type"] = field.Type,
            ["isPrimary"] = field.Name == "itself",
            ["default"] = field.Type switch { "Num" => Num("0"), "String" => Text(""), _ => null },
        })]),
    };
}
