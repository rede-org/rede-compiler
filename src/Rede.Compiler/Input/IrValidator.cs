using Rede.Compiler.Contracts.Bytecode;
using Rede.Compiler.Diagnostics;
using Rede.Compiler.Input.Ir;

namespace Rede.Compiler.Input;

/// <summary>
/// Checks that a complete IR program is one the compiler can lower: every reference resolves, every construct is
/// supported, and values suit their types. This is not semantic analysis (Rede.Language has done that); it guards
/// against IR from other producers, version skew, and constructs the compiler doesn't support yet.
/// </summary>
internal sealed class IrValidator
{
    private readonly IrProgram _program;
    private readonly List<CompilerDiagnostic> _diagnostics;
    private readonly Dictionary<string, IrDataType> _contexts = new(StringComparer.Ordinal);
    private readonly Dictionary<string, IrDataType> _records = new(StringComparer.Ordinal);
    private readonly HashSet<string> _operations = new(StringComparer.Ordinal);
    private readonly HashSet<string> _capabilities = new(StringComparer.Ordinal);

    /// <summary>The types of what the current operation has named so far; null for a value that isn't valid.</summary>
    private readonly Dictionary<string, string?> _named = new(StringComparer.Ordinal);

    private IrValidator(IrProgram program, List<CompilerDiagnostic> diagnostics)
    {
        _program = program;
        _diagnostics = diagnostics;
    }

    /// <summary>Adds a diagnostic for every problem; returns true when there were none.</summary>
    public static bool Validate(IrProgram program, List<CompilerDiagnostic> diagnostics)
    {
        var errorsBefore = diagnostics.Count;
        new IrValidator(program, diagnostics).Run();
        return diagnostics.Count == errorsBefore;
    }

    private void Run()
    {
        IndexDeclarations();

        foreach (var context in _program.Contexts)
        {
            ValidateDataType(context);
        }

        foreach (var record in _program.Records)
        {
            ValidateDataType(record);
            if (ContainsItself(record))
            {
                Report(DiagnosticCodes.InvalidProgram, $"Record '{record.Id}' contains itself, so it has no finite default instance.", record.Location, record.Id);
            }
        }

        foreach (var operation in _program.Operations)
        {
            ValidateOperation(operation);
        }
    }

    private void IndexDeclarations()
    {
        var symbols = new HashSet<string>(StringComparer.Ordinal);
        foreach (var capability in _program.Capabilities)
        {
            if (!_capabilities.Add(capability.Id))
            {
                Report(DiagnosticCodes.DuplicateSymbol, $"Capability '{capability.Id}' is listed more than once.", null, null);
            }
        }

        foreach (var (declarations, index) in new[] { (_program.Contexts, _contexts), (_program.Records, _records) })
        {
            foreach (var declaration in declarations)
            {
                if (symbols.Add(declaration.Id))
                {
                    index[declaration.Id] = declaration;
                }
                else
                {
                    ReportDuplicate(declaration.Id, declaration.Location);
                }
            }
        }

        foreach (var operation in _program.Operations)
        {
            if (symbols.Add(operation.Id))
            {
                _operations.Add(operation.Id);
            }
            else
            {
                ReportDuplicate(operation.Id, operation.Location);
            }
        }
    }

    private void ValidateDataType(IrDataType type)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var field in type.Fields)
        {
            var where = $"Field '{field.Name}' of '{type.Id}'";
            if (!names.Add(field.Name))
            {
                Report(DiagnosticCodes.InvalidProgram, $"{where} is declared more than once.", field.Location, type.Id);
            }

            if (BuiltInTypes.IsBuiltIn(field.Type))
            {
                if (field.Default is null)
                {
                    Report(DiagnosticCodes.InvalidProgram, $"{where} has type {field.Type} but no default value.", field.Location, type.Id);
                }
                else
                {
                    ValidateLiteral(field.Default, field.Type, type.Id);
                }
            }
            else if (_contexts.ContainsKey(field.Type))
            {
                // S-MODEL-1: contexts never nest.
                Report(DiagnosticCodes.InvalidProgram, $"{where} has context type '{field.Type}'; contexts can't be part of contexts or records.", field.TypeLocation ?? field.Location, type.Id);
            }
            else if (!_records.ContainsKey(field.Type))
            {
                Report(DiagnosticCodes.UnresolvedReference, $"{where} has type '{field.Type}', which is neither a built-in type nor a record.", field.TypeLocation ?? field.Location, type.Id);
            }
            else if (field.Default is not null)
            {
                Report(DiagnosticCodes.InvalidProgram, $"{where} has record type '{field.Type}', so its default must be the record's default instance.", field.Location, type.Id);
            }
        }

        foreach (var extra in type.Fields.Where(field => field.IsPrimary).Skip(1))
        {
            Report(DiagnosticCodes.InvalidProgram, $"Field '{extra.Name}' of '{type.Id}' is a second primary value; a type has at most one.", extra.Location, type.Id);
        }
    }

    /// <summary>Whether a record reaches itself through its fields. Default instances are built recursively, so it could never have one.</summary>
    private bool ContainsItself(IrDataType record)
    {
        var visited = new HashSet<string>(StringComparer.Ordinal);
        var pending = new Stack<IrDataType>([record]);
        while (pending.TryPop(out var current))
        {
            foreach (var field in current.Fields)
            {
                if (field.Type == record.Id)
                {
                    return true;
                }

                if (_records.TryGetValue(field.Type, out var next) && visited.Add(field.Type))
                {
                    pending.Push(next);
                }
            }
        }

        return false;
    }

    private void ValidateOperation(IrOperation operation)
    {
        var parameterNames = new HashSet<string>(StringComparer.Ordinal);
        foreach (var parameter in operation.Parameters)
        {
            if (!parameterNames.Add(parameter.Name))
            {
                Report(DiagnosticCodes.InvalidProgram, $"'{operation.Id}' has more than one parameter named '{parameter.Name}'.", parameter.Location ?? operation.Location, operation.Id);
            }

            if (!_contexts.ContainsKey(parameter.Type))
            {
                Report(DiagnosticCodes.UnresolvedReference, $"Parameter '{parameter.Name}' of '{operation.Id}' has type '{parameter.Type}', which is not a context.", parameter.TypeLocation ?? parameter.Location, operation.Id);
            }
        }

        foreach (var qualification in operation.Qualifications)
        {
            if (qualification is IrCondition condition)
            {
                ValidateCondition(condition, operation);
            }
            else if (qualification is not IrWhenInitialized)
            {
                Report(DiagnosticCodes.UnsupportedConstruct, $"'{operation.Id}' has a qualification that can't be compiled yet.", qualification.Location ?? operation.Location, operation.Id);
            }
        }

        if (operation.Qualifications.Any(qualification => qualification is IrWhenInitialized))
        {
            // S-INIT-2: an application starts with at most one context of each type.
            var parameterTypes = new HashSet<string>(StringComparer.Ordinal);
            foreach (var parameter in operation.Parameters)
            {
                if (!parameterTypes.Add(parameter.Type))
                {
                    Report(DiagnosticCodes.InvalidProgram, $"'{operation.Id}' can't occur 'when initialized', because it requires more than one '{parameter.Type}' and an application starts with at most one context of each type.", parameter.TypeLocation ?? parameter.Location ?? operation.Location, operation.Id);
                }
            }
        }

        foreach (var ordering in operation.Ordering)
        {
            if (ordering.Relation is not ("before" or "after"))
            {
                Report(DiagnosticCodes.InvalidProgram, $"'{operation.Id}' has ordering relation '{ordering.Relation}'; expected 'before' or 'after'.", operation.Location, operation.Id);
            }

            if (!_operations.Contains(ordering.Operation))
            {
                Report(DiagnosticCodes.UnresolvedReference, $"'{operation.Id}' is ordered against '{ordering.Operation}', which is not an operation.", operation.Location, operation.Id);
            }
        }

        if (operation.IsExternal)
        {
            if (operation.Body.Count > 0)
            {
                Report(DiagnosticCodes.InvalidProgram, $"External operation '{operation.Id}' must not have a body.", operation.Location, operation.Id);
            }

            if (!_capabilities.Contains(SymbolIds.OriginOf(operation.Id)))
            {
                Report(DiagnosticCodes.InvalidProgram, $"External operation '{operation.Id}' doesn't come from a capability of the program.", operation.Location, operation.Id);
            }
        }

        _named.Clear();
        foreach (var statement in operation.Body)
        {
            ValidateStatement(statement, operation);
        }
    }

    private void ValidateCondition(IrCondition condition, IrOperation operation)
    {
        var left = ValidateExpression(condition.Left, operation);
        var right = ValidateExpression(condition.Right, operation);
        if (!BytecodeComparisons.IsKnown(condition.Comparison))
        {
            Report(DiagnosticCodes.UnsupportedConstruct, $"The comparison '{condition.Comparison}' can't be compiled yet.", condition.Location ?? operation.Location, operation.Id);
        }
        else if (left is not null && right is not null && !BytecodeComparisons.CanCompare(condition.Comparison, left, right))
        {
            Report(DiagnosticCodes.InvalidProgram, $"A condition can't compare {left} with {right} by '{condition.Comparison}'.", condition.Location ?? operation.Location, operation.Id);
        }
    }

    private void ValidateStatement(IrStatement statement, IrOperation operation)
    {
        switch (statement)
        {
            case IrEvaluateStatement evaluate:
                ValidateEvaluate(evaluate, operation);
                break;

            case IrNameStatement name:
                ValidateName(name, operation);
                break;

            case IrChangeStatement change:
                ValidateChange(change, operation);
                break;

            default:
                Report(DiagnosticCodes.UnsupportedConstruct, "This kind of statement can't be compiled yet.", statement.Location, operation.Id);
                break;
        }
    }

    private void ValidateName(IrNameStatement name, IrOperation operation)
    {
        // The value can't use the name, which exists only from the next statement on.
        var type = ValidateExpression(name.Value, operation);
        if (operation.Parameters.Any(parameter => parameter.Name == name.Name) || !_named.TryAdd(name.Name, type))
        {
            Report(DiagnosticCodes.InvalidProgram, $"'{operation.Id}' already has something named '{name.Name}'.", name.Location, operation.Id);
        }
    }

    private void ValidateChange(IrChangeStatement change, IrOperation operation)
    {
        if (change.Changes.Count == 0)
        {
            Report(DiagnosticCodes.InvalidProgram, "A change must have something to change.", change.Location, operation.Id);
        }

        foreach (var item in change.Changes)
        {
            var targetType = ValidateExpression(item.Target, operation);
            var valueType = ValidateExpression(item.Value, operation);
            if (targetType is not null && (PlaceOf(item.Target) is not { } place || (place.Path.Count == 0 && _contexts.ContainsKey(targetType))))
            {
                Report(DiagnosticCodes.InvalidProgram, "Only the data of a context that the operation has, or a number, text or record that it has named, can be changed.", item.Target.Location ?? change.Location, operation.Id);
            }
            else if (targetType is not null && valueType is not null && valueType != targetType)
            {
                Report(DiagnosticCodes.InvalidProgram, $"Data of type {targetType} can't be changed to a value of type {valueType}.", item.Value.Location ?? change.Location, operation.Id);
            }
        }
    }

    /// <summary>The place that an expression reads, as a change names it, or null if it isn't in something with a name.</summary>
    internal static BytecodePlace? PlaceOf(IrExpression target)
    {
        var path = new Stack<string>();
        while (target is IrRead read)
        {
            path.Push(read.Name);
            target = read.Value;
        }

        // An input and a named value never have the same name.
        var name = target switch
        {
            IrInput input => input.Name,
            IrNamed named => named.Name,
            _ => null,
        };
        return name is null ? null : new BytecodePlace { Name = name, Path = [.. path] };
    }

    private void ValidateEvaluate(IrEvaluateStatement evaluate, IrOperation operation)
    {
        if (evaluate.Target is IrOperable { Contexts.Count: < 2 } single)
        {
            Report(DiagnosticCodes.InvalidProgram, "Evaluating contexts together needs at least two.", single.Location ?? evaluate.Location, operation.Id);
            return;
        }

        foreach (var target in evaluate.Target is IrOperable operable ? operable.Contexts : [evaluate.Target])
        {
            if (ValidateExpression(target, operation) is { } type && !_contexts.ContainsKey(type))
            {
                // S-EVAL-1: only contexts are evaluated.
                Report(DiagnosticCodes.InvalidProgram, $"Only contexts can be evaluated, but this is {type}.", target.Location ?? evaluate.Location, operation.Id);
            }
        }
    }

    /// <summary>Validates an expression and returns its type, or null when it is invalid.</summary>
    private string? ValidateExpression(IrExpression expression, IrOperation operation)
    {
        var symbol = operation.Id;
        switch (expression)
        {
            case IrLiteral literal:
                return ValidateLiteral(literal, literal.Type, symbol) ? literal.Type : null;

            case IrInput input:
                return ValidateInput(input, operation);

            case IrNamed named:
                return ValidateNamed(named, operation);

            case IrNew instance:
                return ValidateNew(instance, operation);

            case IrRead read:
                return ValidateRead(read, operation);

            case IrOperator operatorExpression:
                return ValidateOperator(operatorExpression, operation);

            case IrNegative negative:
                return ValidateNegative(negative, operation);

            case IrConvert convert:
                return ValidateConvert(convert, operation);

            case IrText text:
                return ValidateText(text, operation);

            case IrAs asExpression:
                return ValidateAs(asExpression, operation);

            case IrOperable:
                Report(DiagnosticCodes.InvalidProgram, "Contexts can be grouped only directly after 'evaluate'.", expression.Location, symbol);
                return null;

            default:
                Report(DiagnosticCodes.UnsupportedConstruct, "This kind of expression can't be compiled yet.", expression.Location, symbol);
                return null;
        }
    }

    private string? ValidateInput(IrInput input, IrOperation operation)
    {
        var parameter = operation.Parameters.FirstOrDefault(parameter => parameter.Name == input.Name);
        if (parameter is null)
        {
            Report(DiagnosticCodes.UnresolvedReference, $"'{input.Name}' is not a parameter of '{operation.Id}'.", input.Location, operation.Id);
            return null;
        }

        if (input.Type != parameter.Type)
        {
            Report(DiagnosticCodes.InvalidProgram, $"Input '{input.Name}' has type '{input.Type}', but the parameter's type is '{parameter.Type}'.", input.Location, operation.Id);
            return null;
        }

        // A parameter that isn't a context has been reported where it is declared.
        return _contexts.ContainsKey(parameter.Type) ? parameter.Type : null;
    }

    private string? ValidateNamed(IrNamed named, IrOperation operation)
    {
        if (!_named.TryGetValue(named.Name, out var type))
        {
            Report(DiagnosticCodes.UnresolvedReference, $"'{operation.Id}' uses '{named.Name}' before naming it.", named.Location, operation.Id);
            return null;
        }

        return type is null ? null : CheckStatedType(named, type, operation);
    }

    private string? ValidateNew(IrNew instance, IrOperation operation)
    {
        if (FindType(instance.Type) is not { } type)
        {
            Report(DiagnosticCodes.UnresolvedReference, $"A new instance needs a context or record, but '{instance.Type}' is neither.", instance.Location, operation.Id);
            return null;
        }

        var isValid = true;
        var given = new HashSet<string>(StringComparer.Ordinal);
        foreach (var data in instance.Data)
        {
            var valueType = ValidateExpression(data.Value, operation);
            var location = data.Value.Location ?? instance.Location;
            var fieldType = type.Fields.FirstOrDefault(field => field.Name == data.Name)?.Type;
            if (fieldType is null)
            {
                Report(DiagnosticCodes.UnresolvedReference, $"'{type.Id}' has no data named '{data.Name}'.", location, operation.Id);
            }
            else if (!given.Add(data.Name))
            {
                Report(DiagnosticCodes.InvalidProgram, $"'{data.Name}' of a new '{type.Id}' is given more than once.", location, operation.Id);
            }
            else if (valueType is not null && valueType != fieldType)
            {
                Report(DiagnosticCodes.InvalidProgram, $"'{data.Name}' of a new '{type.Id}' needs a value of type {fieldType}, but this is {valueType}.", location, operation.Id);
            }

            isValid &= fieldType is not null && valueType == fieldType;
        }

        return isValid ? type.Id : null;
    }

    private string? ValidateRead(IrRead read, IrOperation operation)
    {
        if (ValidateExpression(read.Value, operation) is not { } valueType)
        {
            return null;
        }

        if (FindType(valueType) is not { } type)
        {
            Report(DiagnosticCodes.InvalidProgram, $"Only contexts and records have data to read, but this is {valueType}.", read.Location, operation.Id);
            return null;
        }

        if (type.Fields.FirstOrDefault(field => field.Name == read.Name) is not { } field)
        {
            Report(DiagnosticCodes.UnresolvedReference, $"'{type.Id}' has no data named '{read.Name}'.", read.Location, operation.Id);
            return null;
        }

        return CheckStatedType(read, field.Type, operation);
    }

    private string? ValidateOperator(IrOperator expression, IrOperation operation)
    {
        var left = ValidateExpression(expression.Left, operation);
        var right = ValidateExpression(expression.Right, operation);
        if (BytecodeOperators.OperandType(expression.Operator) is not { } operandType)
        {
            Report(DiagnosticCodes.UnsupportedConstruct, $"The operator '{expression.Operator}' can't be compiled yet.", expression.Location, operation.Id);
            return null;
        }

        if (left is null || right is null)
        {
            return null;
        }

        if (!IsOrHolds(left, operandType))
        {
            Report(DiagnosticCodes.InvalidProgram, $"'{expression.Operator}' needs a {operandType}, or a context or record whose primary value is one, on its left side, but this is {left}.", expression.Left.Location ?? expression.Location, operation.Id);
            return null;
        }

        if (right != operandType)
        {
            Report(DiagnosticCodes.InvalidProgram, $"'{expression.Operator}' needs a {operandType} on its right side, but this is {right}.", expression.Right.Location ?? expression.Location, operation.Id);
            return null;
        }

        return CheckStatedType(expression, left, operation);
    }

    private string? ValidateNegative(IrNegative negative, IrOperation operation)
    {
        if (ValidateExpression(negative.Value, operation) is not { } type)
        {
            return null;
        }

        if (!IsOrHolds(type, BuiltInTypes.Num))
        {
            Report(DiagnosticCodes.InvalidProgram, $"Only a Num, or a context or record whose primary value is one, has a negative, but this is {type}.", negative.Location, operation.Id);
            return null;
        }

        return CheckStatedType(negative, type, operation);
    }

    private string? ValidateConvert(IrConvert convert, IrOperation operation)
    {
        if (ValidateExpression(convert.Value, operation) is not { } type)
        {
            return null;
        }

        if (type != BuiltInTypes.Num || convert.Type != BuiltInTypes.String)
        {
            Report(DiagnosticCodes.UnsupportedConstruct, $"Converting {type} to {convert.Type} can't be compiled yet; only a Num can be converted, to a String.", convert.Location, operation.Id);
            return null;
        }

        return convert.Type;
    }

    private string? ValidateText(IrText text, IrOperation operation)
    {
        if (text.Parts.Count == 0)
        {
            Report(DiagnosticCodes.InvalidProgram, "Text made of parts needs at least one.", text.Location, operation.Id);
            return null;
        }

        var isValid = true;
        foreach (var part in text.Parts)
        {
            var type = ValidateExpression(part, operation);
            if (type is not null and not BuiltInTypes.String)
            {
                Report(DiagnosticCodes.InvalidProgram, $"Every part of a text must be a String, but this is {type}.", part.Location ?? text.Location, operation.Id);
            }

            isValid &= type == BuiltInTypes.String;
        }

        return isValid ? CheckStatedType(text, BuiltInTypes.String, operation) : null;
    }

    /// <summary>Whether a type is the built-in one given, or a context or record whose primary value has that type.</summary>
    private bool IsOrHolds(string type, string builtIn) =>
        type == builtIn || FindType(type)?.Fields.FirstOrDefault(field => field.IsPrimary)?.Type == builtIn;

    private string? ValidateAs(IrAs asExpression, IrOperation operation)
    {
        var symbol = operation.Id;
        var valueType = ValidateExpression(asExpression.Value, operation);
        if (FindType(asExpression.Context) is not { } type)
        {
            Report(DiagnosticCodes.UnresolvedReference, $"'as' names '{asExpression.Context}', which is not a context or record.", asExpression.Location, symbol);
            return null;
        }

        var primary = type.Fields.FirstOrDefault(field => field.IsPrimary);
        if (primary is null)
        {
            Report(DiagnosticCodes.InvalidProgram, $"'{type.Id}' has no primary value, so 'as' can't create it.", asExpression.Location, symbol);
            return null;
        }

        if (valueType is not null && valueType != primary.Type)
        {
            Report(DiagnosticCodes.InvalidProgram, $"'as' gives {valueType}, but the primary value of '{type.Id}' is {primary.Type}.", asExpression.Location, symbol);
            return null;
        }

        return type.Id;
    }

    /// <summary>Checks the type that the IR states for an expression against the one it has, and returns it if they agree.</summary>
    private string? CheckStatedType(IrExpression expression, string type, IrOperation operation)
    {
        if (expression.Type == type)
        {
            return type;
        }

        Report(DiagnosticCodes.InvalidProgram, $"The IR gives this value the type '{expression.Type}', but its type is {type}.", expression.Location, operation.Id);
        return null;
    }

    /// <summary>The context or record with the given id, or null.</summary>
    private IrDataType? FindType(string id) => _contexts.GetValueOrDefault(id) ?? _records.GetValueOrDefault(id);

    private bool ValidateLiteral(IrLiteral literal, string expectedType, string symbol)
    {
        var problem = !BuiltInTypes.IsBuiltIn(literal.Type) ? $"'{literal.Type}' is not a built-in type."
            : literal.Type != expectedType ? $"The value has type {literal.Type}, but {expectedType} is required."
            : literal.Type == BuiltInTypes.Num && !BuiltInTypes.IsCanonicalNum(literal.Value) ? $"'{literal.Value}' is not a Num."
            : null;
        if (problem is not null)
        {
            Report(DiagnosticCodes.InvalidProgram, problem, literal.Location, symbol);
        }

        return problem is null;
    }

    private void ReportDuplicate(string id, IrLocation? location) =>
        Report(DiagnosticCodes.DuplicateSymbol, $"Symbol '{id}' is declared more than once.", location, id);

    private void Report(string code, string message, IrLocation? location, string? symbol) =>
        _diagnostics.Add(new CompilerDiagnostic(code, DiagnosticSeverity.Error, message, location.ToSourceLocation(), symbol));
}

internal static class IrLocationExtensions
{
    public static SourceLocation? ToSourceLocation(this IrLocation? location) =>
        location is null
            ? null
            : new SourceLocation(location.Path, location.Start, location.Length, location.StartLine, location.StartColumn, location.EndLine, location.EndColumn);
}
