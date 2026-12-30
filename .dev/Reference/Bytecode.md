# The `.redebc` bytecode format

What Rede.Compiler produces and target runtimes consume. Runtimes (such as Rede.Net) may reference `Rede.Compiler.Contracts`, which has the model, the reader and writer, and the validator, or implement this document themselves.

**Status:** version **0**, provisional. Version 0 is a readable JSON encoding of the bytecode model, so every step of the toolchain can be inspected. The model is the contract: a compact binary encoding of the same model will follow, and transpilers to target-language source will consume the same model as interpreters do.

## Principles

- **Target-independent and high-level.** Contexts, operations, qualifications, ordering and `evaluate` stay visible. Each runtime implements selection and evaluation itself, following Rede.Language's [Execution Semantics](https://github.com/rede-org/rede-language/blob/main/.dev/Language/Semantics.md). The bytecode says *what* an operation does, not how a target matches operations to contexts.
- **Symbol ids everywhere.** Declarations are referenced by the IR's program-wide symbol ids, `"<origin>:<name>"` (for example `rede.console:Console Message`). Bindings for external operations are registered under the same ids.
- **Deterministic.** The same IR and options always give the same bytes: UTF-8 without a byte-order mark, two-space indentation, `\n` line endings, a final newline, types in IR order, and operations in a fixed order (see [Order of operations](#order-of-operations)).
- **Debug information is separate.** The `debug` section maps declarations and instructions back to source. Removing it never changes behavior.

## Module

| Property | Meaning |
|---|---|
| `format` | Always `"redebc"`. |
| `bytecodeVersion` | The format version (`0`). Readers must refuse versions they don't know. |
| `irVersion` | The IR version the module was compiled from. |
| `languageVersion` | The Rede language version the program was analyzed against, with three parts, such as `0.2.0`. It is the one in the IR. Older IR and bytecode can have two parts, which mean the same version with `.0` added, so readers must treat `0.2` and `0.2.0` as equal. |
| `capabilities` | `{ id, version }` for each capability the program uses. |
| `types` | Context and record types, in IR order (contexts first). |
| `operations` | Operations, in the order in which a runtime performs those that occur for the same reason. See [Order of operations](#order-of-operations). |
| `debug` | Optional; see below. |

Readers ignore properties they don't know: additive, optional properties don't change the version. They must refuse a module with an instruction (`op`), qualification (`kind`) or `operator` they don't know, so adding one doesn't change the version either.

### Types

`{ id, kind: "context" | "record", fields: [...] }`. Each field is `{ name, type, isPrimary, default }`:

- `type` is a built-in type (`Num`, `String`) or a **record's** symbol id. Contexts never nest (S-MODEL-1).
- `isPrimary` marks the primary value, named `itself`. A type has at most one.
- `default` is `{ type, value }` for built-in types: the effective default (S-STATE-1), with `value` in canonical text form (see [Numbers](#numbers)). It is absent for record-typed fields, which means that record's own default instance (built recursively; records never contain themselves).

### Numbers

A `Num` is an exact decimal of any size (S-NUM-1). Wherever one appears, its `value` is the shortest text that keeps it: digits, with `-` in front if it is negative, and a decimal point only if it isn't a whole number. There are no unneeded zeros on either side, no `+`, no exponent and no `-0`: `7`, `-1`, `0.5`, `123456789012345678901234567890.5`. Two numbers are equal exactly when their texts are.

A runtime must keep every digit, so it needs a number type without a limit.

### Operations

`{ id, parameters, qualifications, ordering, isExternal, body }`:

- `parameters`: `{ name, type }`, where `type` is a context's symbol id, in declaration order.
- `qualifications`: all of them must hold for the operation to occur. `{ "kind": "whenInitialized" }` (S-INIT-1) holds only at startup; see [Starting with contexts](#starting-with-contexts). `{ "kind": "condition", … }` compares two values; see [Conditions](#conditions).
- `ordering`: `{ relation: "before" | "after", operation: <symbol id> }`.
- `isExternal`: a capability's binding supplies the body (S-CAP-1). External operations have an empty `body`.
- `body`: instructions, run in order on an operand stack that is empty at the start and the end.

### Starting with contexts

A runtime can start an application with contexts, at most one of each type (S-INIT-2). Any context in `types` can be given, including a capability's. How they are given is up to the runtime.

- Before anything occurs, the runtime checks that each given context is in `types` and that its values suit its fields. If not, the application must not start, and the error says why. Fields without a value have their defaults.
- An operation with `whenInitialized` occurs once if a context was given for each of its `parameters` and its conditions hold, even if more contexts were given. No two of its parameters have the same type.
- Operations that require the same context get the same instance. Giving a context doesn't evaluate it.

### Conditions

`{ "kind": "condition", negated, comparison, values }` (S-WHEN-1):

- `values`: instructions that start with an empty stack and leave two values on it, first the left one and then the right. They never contain `evaluate`, `evaluateTogether`, `change` or `name`.
- `comparison`: how the left value must compare with the right: `equal`, `less`, `greater`, `lessOrEqual` or `greaterOrEqual`. Both are a `Num`, or for `equal` possibly a `String`. Readers must refuse a comparison they don't know.
- `negated`: `true` if the comparison must not hold.

For example, `when count > 0` is:

```json
{
  "kind": "condition",
  "negated": false,
  "comparison": "greater",
  "values": [
    { "op": "input", "name": "count" },
    { "op": "read", "name": "itself" },
    { "op": "push", "value": { "type": "Num", "value": "0" } }
  ]
}
```

A runtime checks conditions when the operation's turn comes, after every operation before it has finished, and with the data as they are then. Two texts are equal if their stored characters are the same, one by one, without treating different ways to store a letter as equal. If working out a value divides by zero, the operation doesn't occur, even if the condition is negated, and that isn't an error.

### Order of operations

When several operations occur for the same reason (at startup, or for one evaluation), the language leaves their order unspecified, but the same on every run (S-ORD-1). The compiler chooses it, so that every runtime performs a program in the same order:

- **A runtime performs them in the order of `operations`.** It doesn't sort them or compute anything.
- **The compiler sorts `operations`** by the SHA-256 hash of each symbol id's UTF-8 bytes, comparing hashes byte by byte. The order depends only on the ids, and choosing names can't practically steer it.

How this combines with relations in `ordering` isn't defined yet, because Rede source can't state an order.

### Instructions

The discriminator is `op`.

| `op` | Operands | Stack | Meaning |
|---|---|---|---|
| `push` | `value: { type, value }` | … → …, value | Pushes a constant of a built-in type. |
| `input` | `name`: one of the operation's own `parameters` | … → …, instance | The parameter's name used as a value (S-INPUT-1): pushes the context instance the operation was given for that parameter. It is that same instance each time, never a copy. |
| `named` | `name`: one that `name` gave earlier in the body | … → …, value | A name used as a value (S-NEW-1): pushes what has the name, as it is at that moment. A context is that same instance, never a copy. |
| `new` | `type: <symbol id>` of a context or record; `data`: the fields that are given, possibly none | …, value 1, …, value *n* → …, instance | `Type [name[value]]` (S-NEW-1): takes a value for each field in `data`, pushed in that order, and makes a new instance with them. Its other data are at their defaults. |
| `read` | `name`: a field | …, instance → …, value | `value(name)` (S-DATA-1): the data of that name in a context or record, as it is at that moment. `itself` is the primary value. A record that is read is a copy (S-DATA-3), so a later change to the original doesn't change it. |
| `operator` | `operator`: `add`, `subtract`, `multiply`, `divide`, `remainder` or `join`; `type`: the type of the left value | …, left, right → …, result | Arithmetic (S-NUM-2), and `join` for two texts (S-TEXT-1). The right value is a `Num`, or a `String` for `join`. The left value, and the result, have the type `type`: the same built-in type, or a context or record whose primary value has it. In that case the result is a new instance, with the calculated number or text as its primary value and copies of the left value's other data (S-NUM-3). Neither value changes. |
| `negative` | `type`: the type of the value | …, value → …, result | `-a`: the negative of a value, whose type it keeps as `operator` does. |
| `convert` | `type`: always `String` | …, number → …, text | `value to String` (S-TO-1): a `Num` as text, in the form that [Numbers](#numbers) describes, whatever the computer's language or region. |
| `text` | `count`: 1 or more | …, part 1, …, part *count* → …, text | Text with values (S-TEXT-1): joins `count` texts in the order they were pushed, with nothing between them. |
| `as` | `context: <symbol id>` of a context or record | …, value → …, instance | `value as Type` (S-AS-1): a new instance whose primary value is the value and whose other data are at their defaults. |
| `name` | `name` | …, value → … | `name is value` (S-NEW-1): names the value until the operation has finished. The name of a context is that same instance. A body gives each name once, and never one of the operation's `parameters`. |
| `change` | `places`: 1 or more `{ name, path }` | …, value 1, …, value *n* → … | `target is value` (S-DATA-2): takes a value for each place, and then sets the places from the first to the last. See [Places](#places). |
| `evaluate` | — | …, instance → … | `evaluate` (S-EVAL-1): performs every operation that requires exactly that context, and waits until all have finished. |
| `evaluateTogether` | `count`: 2 or more | …, instance 1, …, instance *count* → … | `evaluate <a, b>` (S-EVAL-2): performs every operation that requires exactly these contexts, the same types and as many of each, and waits until all have finished. Instances of one type go to that type's parameters in the order they were pushed. |

For example, `evaluate a` in an operation with the parameter `a` is:

```json
{ "op": "input", "name": "a" },
{ "op": "evaluate" }
```

A runtime keeps the instances an operation was given until that operation has finished. A body can push each of them any number of times, or never. In `evaluate <a, a>`, the one instance is pushed twice and counts as two contexts.

#### Places

A place is data that `change` sets. `name` is one of the operation's own `parameters`, or a name that `name` gave earlier in the body, and `path` has the names of the fields that lead to the data, from the outside in, with `itself` for a primary value. `segment(start)(x) is 5` is:

```json
{ "op": "push", "value": { "type": "Num", "value": "5" } },
{ "op": "change", "places": [{ "name": "segment", "path": ["start", "x"] }] }
```

`path` is empty when a named number, text or record is replaced as a whole. A context is never replaced, so its path is never empty.

The place is inside what has the name, never in a copy, so everyone who has a context sees its change. The values were pushed in the order of the places, so the last is on top. A record is copied (S-DATA-3) when it is read, named, given to a new instance or set: afterwards, changing it in one place never changes it in another. A change doesn't make any operation occur.

#### Arithmetic

Results of `add`, `subtract`, `multiply` and `negative` are exact. `divide` is exact if the quotient's digits end, and otherwise rounded to the nearest number with 34 significant digits. `remainder` is `a - b * q`, where `q` is the exact quotient rounded down to a whole number, so `-7 % 2` is `1`. Dividing by zero in a body stops the program (S-ERR-1), with an error that names the operation and, when known, the place in the source.

### Debug section

`{ documents: [{ path, origin }], symbols: [{ id, name, location, instructions, conditions }] }`

- `documents` lists source documents as the IR names them. Locations refer to them by index.
- `symbols` has one entry per declaration, in module order. `instructions` has the location of each body instruction by index (null where there is none). It is empty for types and external operations. `conditions` has a `{ location, instructions }` for each of the operation's conditions, in order, where `instructions` has the location of each one in `values`. It is absent if there are none.
- A location is `{ document, start, length, startLine, startColumn, endLine, endColumn }`: lines and columns are 1-based, and offsets and columns count UTF-16 code units, as in the IR.

## Validation

A valid module satisfies the following (`BytecodeValidator` checks all of it). Runtimes should validate before running.

- Symbol ids are unique across types and operations, and capability ids are unique.
- Field types and defaults are consistent (see Types), and every `Num` is in its shortest form (see Numbers). No type contains itself.
- Parameter types are contexts. Ordering references name operations.
- External operations have no body and come from a capability listed in `capabilities`.
- Every `input` names a parameter of its own operation, and pushes a value of that parameter's type.
- Every condition's `values` are stack-correct in the same way as a body, leave two values that its `comparison` can compare, and evaluate, change and name nothing.
- An operation with `whenInitialized` has no two parameters of one type.
- Every body is stack-correct: each instruction receives what its row above says, and nothing is left over. The types suit: `read` names a field of the instance it receives, `as` receives a value of the primary value's type, `operator` and `negative` receive the types they state, `convert` receives a `Num`, `text` receives at least 1 `String`, `new` gives each field at most once and receives values of the fields' types, a name is given once and before it is used, `change` has at least 1 place, each exists and receives a value of its type, and only contexts are evaluated, at least 2 for `evaluateTogether`.
- Debug entries name declared symbols, map as many instructions as the body and each condition have, and refer to existing documents.

## Example: hello world

```rede
Output Hello World ::
    operation when initialized?
        evaluate "Hello World!" as Console Message.
```

The `redec dump` listing:

```text
redebc 0 (IR 1, language 0.1.0)
capability rede.console@0.1.0
context rede.console:Console Message  ; …/console.rede(4,1)
  field itself : String (primary) = ""
operation $app:Output Hello World  ; …/main.rede(3,1)
  when initialized
  body
    0000  push String "Hello World!"            ; …/main.rede(5,18)
    0001  as rede.console:Console Message       ; …/main.rede(5,18)
    0002  evaluate                              ; …/main.rede(5,9)
operation rede.console:Write Console Message (external)  ; …/console.rede(7,1)
  parameter message : rede.console:Console Message
```

The full file is [`tests/Rede.Compiler.Tests/Fixtures/hello-world/hello.redebc`](../../tests/Rede.Compiler.Tests/Fixtures/hello-world/hello.redebc).

## Open

- **Separately compiled units**, linked by symbol id at load time, so a host can recompile only what changed (per declaration or per document). Version 0 is one module per program.
- **A compact binary encoding** of the same model (interned symbol ids, indexed constants).
- **Lowering further** for native targets, if needed, without losing the high-level form translators use.
- **Stated order** (`ordering`): how a runtime applies it, once the language defines it.

How a runtime passes values to a capability binding isn't part of this format. Rede.Net defines [version 0 of that contract](https://github.com/rede-org/rede.net/blob/main/.dev/Features/N004_CapabilityBindings.html).
