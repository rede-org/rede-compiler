using System.Globalization;

namespace Rede.Compiler.Contracts.Bytecode;

/// <summary>
/// Checks that a module is well formed: every reference resolves, every value suits its type, and every body is
/// stack-correct. Runtimes should validate a module before running it; the compiler validates its own output.
/// </summary>
public static class BytecodeValidator
{
    /// <summary>Returns every problem found, in module order; empty when the module is valid.</summary>
    public static IReadOnlyList<string> Validate(BytecodeModule module)
    {
        ArgumentNullException.ThrowIfNull(module);
        var problems = new List<string>();
        var types = IndexTypes(module, problems);
        var operations = IndexOperations(module, types, problems);
        var capabilities = IndexCapabilities(module, problems);

        foreach (var type in module.Types)
        {
            ValidateType(type, types, problems);
        }

        ValidateRecordsDoNotContainThemselves(module, types, problems);

        foreach (var operation in module.Operations)
        {
            ValidateOperation(operation, types, operations, capabilities, problems);
        }

        if (module.Debug is { } debug)
        {
            ValidateDebug(module, debug, problems);
        }

        return problems;
    }

    private static Dictionary<string, BytecodeDataType> IndexTypes(BytecodeModule module, List<string> problems)
    {
        var types = new Dictionary<string, BytecodeDataType>(StringComparer.Ordinal);
        foreach (var type in module.Types)
        {
            if (!types.TryAdd(type.Id, type))
            {
                problems.Add($"Type '{type.Id}' is declared more than once.");
            }
        }

        return types;
    }

    private static Dictionary<string, BytecodeOperation> IndexOperations(
        BytecodeModule module, Dictionary<string, BytecodeDataType> types, List<string> problems)
    {
        var operations = new Dictionary<string, BytecodeOperation>(StringComparer.Ordinal);
        foreach (var operation in module.Operations)
        {
            if (types.ContainsKey(operation.Id) || !operations.TryAdd(operation.Id, operation))
            {
                problems.Add($"Symbol '{operation.Id}' is declared more than once.");
            }
        }

        return operations;
    }

    private static HashSet<string> IndexCapabilities(BytecodeModule module, List<string> problems)
    {
        var capabilities = new HashSet<string>(StringComparer.Ordinal);
        foreach (var capability in module.Capabilities)
        {
            if (!capabilities.Add(capability.Id))
            {
                problems.Add($"Capability '{capability.Id}' is listed more than once.");
            }
        }

        return capabilities;
    }

    private static void ValidateType(BytecodeDataType type, Dictionary<string, BytecodeDataType> types, List<string> problems)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        var primaryCount = 0;
        foreach (var field in type.Fields)
        {
            var where = $"Field '{field.Name}' of '{type.Id}'";
            if (!names.Add(field.Name))
            {
                problems.Add($"{where} is declared more than once.");
            }

            if (field.IsPrimary)
            {
                primaryCount++;
            }

            if (BuiltInTypes.IsBuiltIn(field.Type))
            {
                if (field.Default is null)
                {
                    problems.Add($"{where} has type {field.Type} but no default value.");
                }
                else if (ValueProblem(field.Default, field.Type) is { } valueProblem)
                {
                    problems.Add($"{where}: {valueProblem}");
                }
            }
            else if (!types.TryGetValue(field.Type, out var fieldType) || fieldType.Kind != BytecodeDataTypeKind.Record)
            {
                problems.Add($"{where} has type '{field.Type}', which is neither a built-in type nor a record.");
            }
            else if (field.Default is not null)
            {
                problems.Add($"{where} has record type '{field.Type}', so its default must be the record's default instance (null).");
            }
        }

        if (primaryCount > 1)
        {
            problems.Add($"Type '{type.Id}' has more than one primary value.");
        }
    }

    private static void ValidateRecordsDoNotContainThemselves(
        BytecodeModule module, Dictionary<string, BytecodeDataType> types, List<string> problems)
    {
        // Default instances are built recursively, so a type containing itself (directly or not) would never end.
        foreach (var type in module.Types)
        {
            if (ReachesItself(type.Id, type.Id, types, new HashSet<string>(StringComparer.Ordinal)))
            {
                problems.Add($"Type '{type.Id}' contains itself, so it has no finite default instance.");
            }
        }
    }

    private static bool ReachesItself(string start, string current, Dictionary<string, BytecodeDataType> types, HashSet<string> visited)
    {
        if (!types.TryGetValue(current, out var type) || !visited.Add(current))
        {
            return false;
        }

        return type.Fields.Any(field => field.Type == start || ReachesItself(start, field.Type, types, visited));
    }

    private static void ValidateOperation(
        BytecodeOperation operation,
        Dictionary<string, BytecodeDataType> types,
        Dictionary<string, BytecodeOperation> operations,
        HashSet<string> capabilities,
        List<string> problems)
    {
        var where = $"Operation '{operation.Id}'";
        var parameterNames = new HashSet<string>(StringComparer.Ordinal);
        foreach (var parameter in operation.Parameters)
        {
            if (!parameterNames.Add(parameter.Name))
            {
                problems.Add($"{where} has more than one parameter named '{parameter.Name}'.");
            }

            if (!IsContext(parameter.Type, types))
            {
                problems.Add($"{where}: parameter '{parameter.Name}' has type '{parameter.Type}', which is not a context.");
            }
        }

        if (operation.Qualifications.Any(qualification => qualification is WhenInitializedQualification)
            && operation.Parameters.DistinctBy(parameter => parameter.Type, StringComparer.Ordinal).Count() != operation.Parameters.Count)
        {
            problems.Add($"{where} occurs when initialized, so it can't require more than one context of a type.");
        }

        foreach (var condition in operation.Qualifications.OfType<ConditionQualification>())
        {
            ValidateCondition(where, condition, operation, types, problems);
        }

        foreach (var ordering in operation.Ordering)
        {
            if (ordering.Relation is not ("before" or "after"))
            {
                problems.Add($"{where}: ordering relation '{ordering.Relation}' is neither 'before' nor 'after'.");
            }

            if (!operations.ContainsKey(ordering.Operation))
            {
                problems.Add($"{where} is ordered against '{ordering.Operation}', which is not an operation.");
            }
        }

        if (operation.IsExternal)
        {
            if (operation.Body.Count > 0)
            {
                problems.Add($"{where} is external, so it must not have a body.");
            }

            if (!capabilities.Contains(SymbolIds.OriginOf(operation.Id)))
            {
                problems.Add($"{where} is external, but its origin is not a capability of the module.");
            }

            return;
        }

        ValidateBody(where, operation, types, problems);
    }

    private static void ValidateBody(
        string where, BytecodeOperation operation, Dictionary<string, BytecodeDataType> types, List<string> problems)
    {
        if (Simulate(where, operation, operation.Body, types, problems) is { Count: > 0 } stack)
        {
            problems.Add($"{where}: the body leaves {stack.Count.ToString(CultureInfo.InvariantCulture)} value(s) on the stack.");
        }
    }

    private static void ValidateCondition(
        string where, ConditionQualification condition, BytecodeOperation operation, Dictionary<string, BytecodeDataType> types, List<string> problems)
    {
        where += ", condition";
        if (!BytecodeComparisons.IsKnown(condition.Comparison))
        {
            problems.Add($"{where}: '{condition.Comparison}' is not a comparison.");
            return;
        }

        if (condition.Values.Any(instruction => instruction is EvaluateInstruction or EvaluateTogetherInstruction or ChangeInstruction or NameInstruction))
        {
            problems.Add($"{where}: only a body can evaluate, change or name anything.");
            return;
        }

        if (Simulate(where, operation, condition.Values, types, problems) is not { } stack)
        {
            return;
        }

        if (stack.Count != 2)
        {
            problems.Add($"{where}: it leaves {stack.Count.ToString(CultureInfo.InvariantCulture)} value(s) on the stack instead of 2.");
            return;
        }

        var right = stack.Pop();
        var left = stack.Pop();
        if (!BytecodeComparisons.CanCompare(condition.Comparison, left, right))
        {
            problems.Add($"{where}: '{condition.Comparison}' can't compare {left} with {right}.");
        }
    }

    /// <summary>
    /// Follows instructions by the types of the values on the stack, which starts empty. Returns what is left on it, or
    /// null after a problem that makes the rest meaningless.
    /// </summary>
    private static Stack<string>? Simulate(
        string where, BytecodeOperation operation, IReadOnlyList<BytecodeInstruction> instructions, Dictionary<string, BytecodeDataType> types, List<string> problems)
    {
        var stack = new Stack<string>();
        var named = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var index = 0; index < instructions.Count; index++)
        {
            var at = $"{where}, instruction {index.ToString(CultureInfo.InvariantCulture)}";
            switch (instructions[index])
            {
                case PushInstruction push:
                    if (!BuiltInTypes.IsBuiltIn(push.Value.Type))
                    {
                        problems.Add($"{at}: '{push.Value.Type}' is not a built-in type.");
                        return null;
                    }

                    if (ValueProblem(push.Value, push.Value.Type) is { } valueProblem)
                    {
                        problems.Add($"{at}: {valueProblem}");
                    }

                    stack.Push(push.Value.Type);
                    break;

                case InputInstruction input:
                    var parameter = operation.Parameters.FirstOrDefault(parameter => parameter.Name == input.Name);
                    if (parameter is null)
                    {
                        problems.Add($"{at}: 'input' names '{input.Name}', which is not a parameter of the operation.");
                        return null;
                    }

                    stack.Push(parameter.Type);
                    break;

                case NamedInstruction namedInstruction:
                    if (!named.TryGetValue(namedInstruction.Name, out var namedType))
                    {
                        problems.Add($"{at}: 'named' uses '{namedInstruction.Name}', which has not been named.");
                        return null;
                    }

                    stack.Push(namedType);
                    break;

                case NameInstruction name:
                    if (!stack.TryPop(out var typeToName))
                    {
                        problems.Add($"{at}: 'name' needs a value on the stack.");
                        return null;
                    }

                    if (operation.Parameters.Any(parameter => parameter.Name == name.Name) || !named.TryAdd(name.Name, typeToName))
                    {
                        problems.Add($"{at}: 'name' gives the name '{name.Name}', which the operation already has.");
                        return null;
                    }

                    break;

                case NewInstruction instance:
                    if (!types.TryGetValue(instance.Type, out var newType))
                    {
                        problems.Add($"{at}: 'new' names '{instance.Type}', which is not a context or record.");
                        return null;
                    }

                    if (instance.Data.Distinct(StringComparer.Ordinal).Count() != instance.Data.Count)
                    {
                        problems.Add($"{at}: 'new' gives the same data more than once.");
                    }

                    foreach (var data in instance.Data.Reverse())
                    {
                        if (newType.Fields.FirstOrDefault(field => field.Name == data) is not { } givenField)
                        {
                            problems.Add($"{at}: 'new' gives '{data}', which '{newType.Id}' doesn't have.");
                            return null;
                        }

                        if (!stack.TryPop(out var givenType))
                        {
                            problems.Add($"{at}: 'new' needs {instance.Data.Count.ToString(CultureInfo.InvariantCulture)} value(s) on the stack.");
                            return null;
                        }

                        if (givenType != givenField.Type)
                        {
                            problems.Add($"{at}: 'new' received {givenType} for '{data}', which has type {givenField.Type}.");
                        }
                    }

                    stack.Push(newType.Id);
                    break;

                case ReadInstruction read:
                    if (!stack.TryPop(out var readType))
                    {
                        problems.Add($"{at}: 'read' needs a context or record instance on the stack.");
                        return null;
                    }

                    if (!types.TryGetValue(readType, out var readFrom))
                    {
                        problems.Add($"{at}: 'read' received {readType}, which has no data.");
                        return null;
                    }

                    if (readFrom.Fields.FirstOrDefault(field => field.Name == read.Name) is not { } readField)
                    {
                        problems.Add($"{at}: 'read' names '{read.Name}', which '{readFrom.Id}' doesn't have.");
                        return null;
                    }

                    stack.Push(readField.Type);
                    break;

                case OperatorInstruction operatorInstruction:
                    if (BytecodeOperators.OperandType(operatorInstruction.Operator) is not { } operandType)
                    {
                        problems.Add($"{at}: '{operatorInstruction.Operator}' is not an operator.");
                        return null;
                    }

                    if (!stack.TryPop(out var rightType) || !stack.TryPop(out var leftType))
                    {
                        problems.Add($"{at}: '{operatorInstruction.Operator}' needs two values on the stack.");
                        return null;
                    }

                    if (leftType != operatorInstruction.Type || rightType != operandType || !IsOrHolds(leftType, operandType, types))
                    {
                        problems.Add($"{at}: '{operatorInstruction.Operator}' for {operatorInstruction.Type} received {leftType} and {rightType}.");
                    }

                    stack.Push(operatorInstruction.Type);
                    break;

                case NegativeInstruction negative:
                    if (!stack.TryPop(out var negatedType))
                    {
                        problems.Add($"{at}: 'negative' needs a value on the stack.");
                        return null;
                    }

                    if (negatedType != negative.Type || !IsOrHolds(negatedType, BuiltInTypes.Num, types))
                    {
                        problems.Add($"{at}: 'negative' for {negative.Type} received {negatedType}.");
                    }

                    stack.Push(negative.Type);
                    break;

                case ConvertInstruction convert:
                    if (convert.Type != BuiltInTypes.String)
                    {
                        problems.Add($"{at}: 'convert' can't convert to '{convert.Type}'.");
                        return null;
                    }

                    if (!stack.TryPop(out var convertedType))
                    {
                        problems.Add($"{at}: 'convert' needs a value on the stack.");
                        return null;
                    }

                    if (convertedType != BuiltInTypes.Num)
                    {
                        problems.Add($"{at}: 'convert' received {convertedType}, but only a Num can be converted.");
                    }

                    stack.Push(convert.Type);
                    break;

                case TextInstruction text:
                    if (text.Count < 1)
                    {
                        problems.Add($"{at}: 'text' needs a count of at least 1, not {text.Count.ToString(CultureInfo.InvariantCulture)}.");
                        return null;
                    }

                    for (var remaining = text.Count; remaining > 0; remaining--)
                    {
                        if (!stack.TryPop(out var partType))
                        {
                            problems.Add($"{at}: 'text' needs {text.Count.ToString(CultureInfo.InvariantCulture)} values on the stack.");
                            return null;
                        }

                        if (partType != BuiltInTypes.String)
                        {
                            problems.Add($"{at}: 'text' received {partType}, but every part must be a String.");
                        }
                    }

                    stack.Push(BuiltInTypes.String);
                    break;

                case AsInstruction asInstruction:
                    if (!types.TryGetValue(asInstruction.Context, out var created))
                    {
                        problems.Add($"{at}: 'as' names '{asInstruction.Context}', which is not a context or record.");
                        return null;
                    }

                    var primary = created.Fields.FirstOrDefault(field => field.IsPrimary);
                    if (primary is null)
                    {
                        problems.Add($"{at}: '{created.Id}' has no primary value for 'as'.");
                        return null;
                    }

                    if (!stack.TryPop(out var valueType))
                    {
                        problems.Add($"{at}: 'as' needs a value on the stack.");
                        return null;
                    }

                    if (valueType != primary.Type)
                    {
                        problems.Add($"{at}: 'as' received {valueType}, but '{created.Id}' has a {primary.Type} primary value.");
                    }

                    stack.Push(created.Id);
                    break;

                case ChangeInstruction change:
                    if (change.Places.Count == 0)
                    {
                        problems.Add($"{at}: 'change' needs at least one place.");
                        return null;
                    }

                    foreach (var place in change.Places.Reverse())
                    {
                        if (TypeOfPlace(place, operation, named, types) is not { } placeType)
                        {
                            problems.Add($"{at}: 'change' names a place in '{place.Name}' that doesn't exist.");
                            return null;
                        }

                        if (!stack.TryPop(out var changedType))
                        {
                            problems.Add($"{at}: 'change' needs {change.Places.Count.ToString(CultureInfo.InvariantCulture)} value(s) on the stack.");
                            return null;
                        }

                        if (changedType != placeType)
                        {
                            problems.Add($"{at}: 'change' received {changedType} for data of type {placeType}.");
                        }
                    }

                    break;

                case EvaluateInstruction:
                    if (!stack.TryPop(out var evaluatedType))
                    {
                        problems.Add($"{at}: 'evaluate' needs a context instance on the stack.");
                        return null;
                    }

                    if (!IsContext(evaluatedType, types))
                    {
                        problems.Add($"{at}: 'evaluate' received {evaluatedType}, which is not a context.");
                    }

                    break;

                case EvaluateTogetherInstruction together:
                    if (together.Count < 2)
                    {
                        problems.Add($"{at}: 'evaluateTogether' needs a count of at least 2, not {together.Count.ToString(CultureInfo.InvariantCulture)}.");
                        return null;
                    }

                    for (var remaining = together.Count; remaining > 0; remaining--)
                    {
                        if (!stack.TryPop(out var togetherType))
                        {
                            problems.Add($"{at}: 'evaluateTogether' needs {together.Count.ToString(CultureInfo.InvariantCulture)} context instances on the stack.");
                            return null;
                        }

                        if (!IsContext(togetherType, types))
                        {
                            problems.Add($"{at}: 'evaluateTogether' received {togetherType}, which is not a context.");
                        }
                    }

                    break;

                default:
                    problems.Add($"{at}: unknown instruction.");
                    return null;
            }
        }

        return stack;
    }

    private static void ValidateDebug(BytecodeModule module, BytecodeDebugInfo debug, List<string> problems)
    {
        var bodies = new Dictionary<string, int>(StringComparer.Ordinal);
        var conditions = new Dictionary<string, List<int>>(StringComparer.Ordinal);
        foreach (var type in module.Types)
        {
            bodies.TryAdd(type.Id, 0);
        }

        foreach (var operation in module.Operations)
        {
            bodies.TryAdd(operation.Id, operation.Body.Count);
            conditions.TryAdd(operation.Id, [.. operation.Qualifications.OfType<ConditionQualification>().Select(condition => condition.Values.Count)]);
        }

        foreach (var symbol in debug.Symbols)
        {
            if (!bodies.TryGetValue(symbol.Id, out var instructionCount))
            {
                problems.Add($"Debug information names '{symbol.Id}', which is not declared.");
                continue;
            }

            if (symbol.Instructions.Count != 0 && symbol.Instructions.Count != instructionCount)
            {
                problems.Add($"Debug information for '{symbol.Id}' maps {symbol.Instructions.Count.ToString(CultureInfo.InvariantCulture)} instruction(s), but it has {instructionCount.ToString(CultureInfo.InvariantCulture)}.");
            }

            if (symbol.Conditions is { } mapped
                && !mapped.Select(condition => condition.Instructions.Count).SequenceEqual(conditions.GetValueOrDefault(symbol.Id, [])))
            {
                problems.Add($"Debug information for '{symbol.Id}' doesn't map the instructions of its conditions.");
            }

            var conditionLocations = (symbol.Conditions ?? []).SelectMany(condition => condition.Instructions.Prepend(condition.Location));
            foreach (var location in symbol.Instructions.Prepend(symbol.Location).Concat(conditionLocations))
            {
                if (location is not null && (location.Document < 0 || location.Document >= debug.Documents.Count))
                {
                    problems.Add($"Debug information for '{symbol.Id}' refers to document {location.Document.ToString(CultureInfo.InvariantCulture)}, which does not exist.");
                }
            }
        }
    }

    private static bool IsContext(string type, Dictionary<string, BytecodeDataType> types) =>
        types.TryGetValue(type, out var dataType) && dataType.Kind == BytecodeDataTypeKind.Context;

    /// <summary>The type of the data at a place, or null if there is no such place.</summary>
    private static string? TypeOfPlace(
        BytecodePlace place, BytecodeOperation operation, Dictionary<string, string> named, Dictionary<string, BytecodeDataType> types)
    {
        var type = named.GetValueOrDefault(place.Name) ?? operation.Parameters.FirstOrDefault(parameter => parameter.Name == place.Name)?.Type;
        if (place.Path.Count == 0 && type is not null && IsContext(type, types))
        {
            // A name never moves to another context.
            return null;
        }

        foreach (var name in place.Path)
        {
            type = type is null ? null : types.GetValueOrDefault(type)?.Fields.FirstOrDefault(field => field.Name == name)?.Type;
        }

        return type;
    }

    /// <summary>Whether a type is the built-in one given, or a context or record whose primary value has that type.</summary>
    private static bool IsOrHolds(string type, string builtIn, Dictionary<string, BytecodeDataType> types) =>
        type == builtIn || types.GetValueOrDefault(type)?.Fields.FirstOrDefault(field => field.IsPrimary)?.Type == builtIn;

    /// <summary>Why a constant doesn't suit a built-in type, or null when it does.</summary>
    private static string? ValueProblem(BytecodeValue value, string expectedType)
    {
        if (value.Type != expectedType)
        {
            return $"the value has type {value.Type}, but {expectedType} is required.";
        }

        return expectedType == BuiltInTypes.Num && !BuiltInTypes.IsCanonicalNum(value.Value)
            ? $"'{value.Value}' is not a Num."
            : null;
    }

}

/// <summary>Helpers for symbol ids (<c>"&lt;origin&gt;:&lt;name&gt;"</c>).</summary>
public static class SymbolIds
{
    /// <summary>
    /// The origin part of a symbol id: <c>$app</c> or a capability id. A capability id may contain ':', but a name never
    /// does, so the last ':' separates them.
    /// </summary>
    public static string OriginOf(string symbolId)
    {
        ArgumentNullException.ThrowIfNull(symbolId);
        var separator = symbolId.LastIndexOf(':', StringComparison.Ordinal);
        return separator < 0 ? string.Empty : symbolId[..separator];
    }
}
