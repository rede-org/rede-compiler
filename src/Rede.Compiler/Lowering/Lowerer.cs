using Rede.Compiler.Contracts.Bytecode;
using Rede.Compiler.Input;
using Rede.Compiler.Input.Ir;

namespace Rede.Compiler.Lowering;

/// <summary>
/// Translates a validated IR program into a bytecode module. Declarations keep their symbol ids. Types keep
/// their IR order, and operations get the order of <see cref="OperationOrder"/>. Operation bodies become stack
/// instructions (expressions in evaluation order, then the instruction that uses them).
/// </summary>
internal sealed class Lowerer
{
    private readonly IrProgram _program;
    private readonly bool _includeDebugInfo;
    private readonly List<BytecodeDocument> _documents = [];
    private readonly Dictionary<string, int> _documentIndexes = new(StringComparer.Ordinal);

    private Lowerer(IrProgram program, bool includeDebugInfo)
    {
        _program = program;
        _includeDebugInfo = includeDebugInfo;
    }

    /// <summary>Lowers a program that <see cref="Input.IrValidator"/> accepted.</summary>
    public static BytecodeModule Lower(IrProgram program, bool includeDebugInfo) =>
        new Lowerer(program, includeDebugInfo).Run();

    private BytecodeModule Run()
    {
        foreach (var document in _program.Documents)
        {
            DocumentIndex(document.Path, document.Origin);
        }

        var types = new List<BytecodeDataType>();
        var operations = new List<BytecodeOperation>();
        var symbols = new List<BytecodeSymbolDebug>();

        foreach (var (declarations, kind) in new[] { (_program.Contexts, BytecodeDataTypeKind.Context), (_program.Records, BytecodeDataTypeKind.Record) })
        {
            foreach (var declaration in declarations)
            {
                types.Add(LowerType(declaration, kind));
                symbols.Add(new BytecodeSymbolDebug { Id = declaration.Id, Name = declaration.Name, Location = Locate(declaration.Location) });
            }
        }

        foreach (var operation in OperationOrder.Sort(_program.Operations, operation => operation.Id))
        {
            var (lowered, instructionLocations, conditions) = LowerOperation(operation);
            operations.Add(lowered);
            symbols.Add(new BytecodeSymbolDebug
            {
                Id = operation.Id,
                Name = operation.Name,
                Location = Locate(operation.Location),
                Instructions = instructionLocations,
                Conditions = conditions,
            });
        }

        return new BytecodeModule
        {
            IrVersion = _program.IrVersion,
            LanguageVersion = _program.LanguageVersion,
            Capabilities = [.. _program.Capabilities.Select(capability => new BytecodeCapability { Id = capability.Id, Version = capability.Version })],
            Types = types,
            Operations = operations,
            Debug = _includeDebugInfo ? new BytecodeDebugInfo { Documents = _documents, Symbols = symbols } : null,
        };
    }

    private static BytecodeDataType LowerType(IrDataType type, BytecodeDataTypeKind kind) => new()
    {
        Id = type.Id,
        Kind = kind,
        Fields = [.. type.Fields.Select(field => new BytecodeField
        {
            Name = field.Name,
            Type = field.Type,
            IsPrimary = field.IsPrimary,
            Default = field.Default is { } value ? new BytecodeValue { Type = value.Type, Value = value.Value } : null,
        })],
    };

    private (BytecodeOperation Operation, List<BytecodeLocation?> InstructionLocations, List<BytecodeConditionDebug>? Conditions) LowerOperation(IrOperation operation)
    {
        var qualifications = new List<BytecodeQualification>();
        List<BytecodeConditionDebug>? conditions = null;
        foreach (var qualification in operation.Qualifications)
        {
            if (qualification is IrCondition condition)
            {
                var values = new List<BytecodeInstruction>();
                var valueLocations = new List<BytecodeLocation?>();
                LowerExpression(condition.Left, values, valueLocations);
                LowerExpression(condition.Right, values, valueLocations);
                qualifications.Add(new ConditionQualification { Negated = condition.Negated, Comparison = condition.Comparison, Values = values });
                (conditions ??= []).Add(new BytecodeConditionDebug { Location = Locate(condition.Location), Instructions = valueLocations });
            }
            else
            {
                // IrValidator accepts no other kinds.
                qualifications.Add(new WhenInitializedQualification());
            }
        }

        var body = new List<BytecodeInstruction>();
        var locations = new List<BytecodeLocation?>();
        foreach (var statement in operation.Body)
        {
            LowerStatement(statement, body, locations);
        }

        var lowered = new BytecodeOperation
        {
            Id = operation.Id,
            Parameters = [.. operation.Parameters.Select(parameter => new BytecodeParameter { Name = parameter.Name, Type = parameter.Type })],
            Qualifications = qualifications,
            Ordering = [.. operation.Ordering.Select(ordering => new BytecodeOrdering { Relation = ordering.Relation, Operation = ordering.Operation })],
            IsExternal = operation.IsExternal,
            Body = body,
        };
        return (lowered, locations, conditions);
    }

    private void LowerStatement(IrStatement statement, List<BytecodeInstruction> body, List<BytecodeLocation?> locations)
    {
        switch (statement)
        {
            case IrEvaluateStatement { Target: IrOperable operable }:
                foreach (var context in operable.Contexts)
                {
                    LowerExpression(context, body, locations);
                }

                Emit(new EvaluateTogetherInstruction { Count = operable.Contexts.Count }, statement.Location, body, locations);
                break;

            case IrEvaluateStatement evaluate:
                LowerExpression(evaluate.Target, body, locations);
                Emit(new EvaluateInstruction(), statement.Location, body, locations);
                break;

            case IrNameStatement name:
                LowerExpression(name.Value, body, locations);
                Emit(new NameInstruction { Name = name.Name }, statement.Location, body, locations);
                break;

            case IrChangeStatement change:
                foreach (var item in change.Changes)
                {
                    LowerExpression(item.Value, body, locations);
                }

                // IrValidator accepts only targets that are places.
                Emit(new ChangeInstruction { Places = [.. change.Changes.Select(item => IrValidator.PlaceOf(item.Target)!)] }, statement.Location, body, locations);
                break;

            default:
                throw new InvalidOperationException($"IrValidator should have rejected statement kind {statement.GetType().Name}.");
        }
    }

    private void LowerExpression(IrExpression expression, List<BytecodeInstruction> body, List<BytecodeLocation?> locations)
    {
        switch (expression)
        {
            case IrLiteral literal:
                Emit(new PushInstruction { Value = new BytecodeValue { Type = literal.Type, Value = literal.Value } }, literal.Location, body, locations);
                break;

            case IrInput input:
                Emit(new InputInstruction { Name = input.Name }, input.Location, body, locations);
                break;

            case IrNamed named:
                Emit(new NamedInstruction { Name = named.Name }, named.Location, body, locations);
                break;

            case IrNew instance:
                foreach (var data in instance.Data)
                {
                    LowerExpression(data.Value, body, locations);
                }

                Emit(new NewInstruction { Type = instance.Type, Data = [.. instance.Data.Select(data => data.Name)] }, instance.Location, body, locations);
                break;

            case IrRead read:
                LowerExpression(read.Value, body, locations);
                Emit(new ReadInstruction { Name = read.Name }, read.Location, body, locations);
                break;

            case IrOperator operation:
                LowerExpression(operation.Left, body, locations);
                LowerExpression(operation.Right, body, locations);
                Emit(new OperatorInstruction { Operator = operation.Operator, Type = operation.Type }, operation.Location, body, locations);
                break;

            case IrNegative negative:
                LowerExpression(negative.Value, body, locations);
                Emit(new NegativeInstruction { Type = negative.Type }, negative.Location, body, locations);
                break;

            case IrConvert convert:
                LowerExpression(convert.Value, body, locations);
                Emit(new ConvertInstruction { Type = convert.Type }, convert.Location, body, locations);
                break;

            case IrText text:
                foreach (var part in text.Parts)
                {
                    LowerExpression(part, body, locations);
                }

                Emit(new TextInstruction { Count = text.Parts.Count }, text.Location, body, locations);
                break;

            case IrAs asExpression:
                LowerExpression(asExpression.Value, body, locations);
                Emit(new AsInstruction { Context = asExpression.Context }, asExpression.Location, body, locations);
                break;

            default:
                throw new InvalidOperationException($"IrValidator should have rejected expression kind {expression.GetType().Name}.");
        }
    }

    private void Emit(BytecodeInstruction instruction, IrLocation? location, List<BytecodeInstruction> body, List<BytecodeLocation?> locations)
    {
        body.Add(instruction);
        locations.Add(Locate(location));
    }

    private BytecodeLocation? Locate(IrLocation? location) =>
        location is null
            ? null
            : new BytecodeLocation
            {
                Document = DocumentIndex(location.Path, origin: null),
                Start = location.Start,
                Length = location.Length,
                StartLine = location.StartLine,
                StartColumn = location.StartColumn,
                EndLine = location.EndLine,
                EndColumn = location.EndColumn,
            };

    /// <summary>The index of a document, adding it (in first-use order, so deterministically) when the IR didn't list it.</summary>
    private int DocumentIndex(string path, string? origin)
    {
        if (!_documentIndexes.TryGetValue(path, out var index))
        {
            index = _documents.Count;
            _documents.Add(new BytecodeDocument { Path = path, Origin = origin ?? "" });
            _documentIndexes.Add(path, index);
        }

        return index;
    }
}
