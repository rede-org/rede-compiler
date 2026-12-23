# Rede.Net: hand-off from Rede.Compiler

A brief for the Rede.Net project: what it receives from Rede.Compiler, what it must build first, and how to verify it. Written in Rede.Compiler (`docs/handoffs/Rede.Net.md`) on 2026-12-21. Copy it into Rede.Net and keep it current there.

**Sources of truth, in order:** Rede.Language's [Execution Semantics](https://github.com/rede-org/rede-language/blob/main/docs/language/semantics.md) (`docs/language/semantics.md`) for what programs do; Rede.Compiler's `docs/bytecode.md` for the `.redebc` format; then this brief. When they disagree, the earlier one wins. Raise the gap where it belongs: semantics in Rede.Language, format in Rede.Compiler.

## Where Rede.Net sits

```
.rede ─► Rede.Language (rede-lang) ─► IR (JSON) ─► Rede.Compiler (redec) ─► .redebc ─► Rede.Net ─► program behavior
                                                                                         ▲
                                                                       capability bindings (C#)
```

- **Rede.Language** decides what a program means. **Rede.Compiler** turns the analyzed program into `.redebc`, a target-independent, high-level bytecode.
- **Rede.Net is the C# target runtime.** It loads `.redebc`, implements the execution semantics exactly, and hosts **capability bindings**: C# implementations of capabilities' external operations.
- **Reder** orchestrates. It analyzes, compiles, and then runs the bytecode on a chosen runtime with that runtime's bindings.

Rede.Net shares **only documented formats** with the other projects. It never parses Rede source, never reads the IR, and never repeats analysis or compilation.

## What Rede.Net owns

1. **The interpreter (first):** load, validate and run `.redebc` with bindings injected. This is the first path to running programs: one bytecode file runs anywhere the runtime does.
2. **The binding host and the runtime–binding contract.** The contract is "the external operation with this symbol id, given these context values". It should be defined **independently of any language**, so that bindings from several stacks can serve one program later, even though Rede.Net's first bindings are C#.
3. **The console binding** for `rede.console` (stand-in capability, see below).
4. **A runner** (CLI) so Reder and people can run bytecode: `rede-net run program.redebc`.
5. **Traces:** a structured record of what happened (operations performed, evaluations, binding calls). This is how the semantics are verified, and the seed of the deterministic reference runtime that Rede.Language's README places beside the compiler.
6. **Later: transpiling** bytecode to C# source (readable output in C# types, for cross-stack programs). Not now. Keep the interpreter's structure close to the bytecode model so a translator can reuse it.

## Input: `.redebc` version 0

The format is specified in Rede.Compiler's `docs/bytecode.md`. Summary:

- A JSON module: `format: "redebc"`, `bytecodeVersion: 0`, `irVersion`, `languageVersion`, `capabilities`, `types` (contexts and records with fields, `isPrimary` and effective defaults), `operations` (parameters, qualifications, ordering, `isExternal`, body), and an optional `debug` section.
- Bodies are stack instructions: `push` (a constant), `as` (value → context instance, S-AS-1), `evaluate` (instance → performs qualifying operations, S-EVAL-1).
- Everything is referred to by **symbol id**, `"<origin>:<name>"` (e.g. `rede.console:Console Message`). Names contain spaces.

**Reading it:** either reference `Rede.Compiler.Contracts` (model, `BytecodeSerializer`, `BytecodeValidator`; .NET 11, AOT-compatible, no dependencies), or implement `docs/bytecode.md` yourself. There is no package yet, so referencing means a project reference to a sibling checkout (`../Rede.Compiler/src/Rede.Compiler.Contracts/`). Either way:

- **Refuse** a `format` other than `redebc` and any `bytecodeVersion` other than `0`, with a clear message.
- **Validate before running** (everything `BytecodeValidator` checks: references resolve, stack correctness, types). A module that fails validation never runs.
- **Ignore unknown properties.** Additive fields don't change the version.

**Getting bytecode:** Rede.Compiler's `tests/Rede.Compiler.Tests/Fixtures/hello-world/hello.redebc` is hello world. To compile your own programs, follow Rede.Compiler's `docs/walkthrough-source-to-bytecode.md`:
```powershell
rede-lang analyze --emit-ir out\program.ir.json
redec compile out\program.ir.json            # out\program.redebc
redec dump out\program.redebc                # readable listing
```

## The semantics to implement now

Rule IDs refer to `semantics.md`; read the full rules there. What each one means for the runtime:

| Rule | Runtime obligation |
|---|---|
| **S-MODEL-1** | Only contexts are evaluated; records are plain data inside contexts. Contexts never nest. Never evaluate a record. |
| **S-STATE-1** | Every value has a default; there is no null. A new instance starts with every field at its effective default: the field's `default` from the bytecode, or for record-typed fields (`default` absent) a new default instance of that record, built recursively. |
| **S-INIT-1** | When the application starts, perform every operation qualified `whenInitialized`. |
| **S-AS-1** | `as`: a **new** instance of the context whose primary value (`itself`) is the popped value and whose other fields are at their defaults. |
| **S-EVAL-1** | `evaluate`: perform every operation the instance **qualifies**, meaning it can fill the operation's parameters by type and all of the operation's qualifications hold. The evaluating operation **waits** until all of them have finished. If none qualifies, nothing happens; that's not an error. Each operation occurs **at most once** per evaluation. |
| **S-CAP-1** | An external operation is selected exactly like any other. When it occurs, call the binding registered for its symbol id with the evaluated context values. If an external operation is selected and **no binding is registered**, fail with a clear error naming the operation and capability. |

### Gaps to handle explicitly (raise them in Rede.Language; don't invent semantics silently)

These are open in `semantics.md`. Pick the conservative behavior listed, document it in Rede.Net as provisional, and add an issue or note for Rede.Language:

1. **Order** among several `whenInitialized` operations, and among the operations one evaluation selects (S-ORD-1 is a template). Use **module order** (it is deterministic), say that the order is unspecified, and write no test or example that depends on it, apart from a test showing the runtime is deterministic.
2. **What qualifies in version 0:** an operation whose parameters are exactly **one** context of the evaluated type, with **no** qualifications. `whenInitialized` operations occur only at startup and are never selected by `evaluate`. Operations needing several contexts (operables) are never selected by a single evaluation yet.
3. **Termination:** cascades that never end (evaluations triggering each other) aren't specified. Guard with a configurable depth limit that fails with a clear error naming the evaluation chain, rather than overflowing the stack.
4. **Failure:** when a binding throws, stop the run with an error that names the operation, the binding and, using the debug section, the Rede source location of the `evaluate` that caused it (S-ERR isn't written yet).
5. **What a binding may do to Rede state** (e.g. evaluate further contexts): nothing in version 0. Bindings receive values and return when they're done.
6. **Concurrency:** none. Run operations one at a time. `evaluate` is synchronous with respect to the program, even if bindings are `async` in C#.

## Runtime–binding contract, version 0

Minimal, and language-independent in shape:

- **Call:** operation symbol id, plus arguments as plain data. Each parameter name maps to the context's value: an object of field name → value. `String` is a JSON string, `Int` is an integer (its range isn't fixed by the language yet, so don't truncate silently), and records are nested objects. For hello world:
  ```json
  { "operation": "rede.console:Write Console Message",
    "arguments": { "message": { "itself": "Hello World!" } } }
  ```
- **Result:** completion, or a failure with a message. No return values in version 0.
- **Declaration:** each binding declares the contract version it implements (`0`), its capability id and version range, the operation ids it implements, and how it's hosted (in-process for now; later a language bridge or a separate process).
- **In C#:** an in-process interface is fine (for example, one async method taking the operation id and the arguments). Keep the data shape above so the same contract can later cross a process boundary as JSON.
- **At load time:** check every external operation in the module. Report which have no binding (a warning; it becomes an error only if one is selected, per S-CAP-1), and refuse bindings whose capability version doesn't match the module's `capabilities`.

## The console capability (stand-in)

The real console capability isn't decided. Until it is, implement the stand-in from Rede.Language's `tests/conformance/_capabilities/console/`:

```rede
Console Message :: a String of text to show in the console : context.
Write Console Message :: writes a Console Message to the console : operation <message>.
```

Its id is `rede.console` and its version `0.1.0`. The binding implements `rede.console:Write Console Message`: it writes the message's primary value (`itself`) as one line to stdout.

## Verification

**1. Loading:** `hello.redebc` loads and validates. These are refused with clear messages:
- `bytecodeVersion` set to 1;
- `format` changed;
- an `as` naming an unknown context (validation).

**2. A recording binding first, with no console involved.** Register a test binding for `rede.console:Write Console Message` that records its calls. Running hello world must give exactly this trace (from Rede.Language's `docs/handoffs/Hello-World-End-to-End.md`):
```
start
  perform app:Output Hello World                       (when initialized)
    evaluate rede.console:Console Message { itself: "Hello World!" }
      perform rede.console:Write Console Message        (external → binding)
        binding received message = { itself: "Hello World!" }
    evaluate finished
  app:Output Hello World finished
end
```

**3. Semantics checks:**
- With no binding registered: a clear error that names `rede.console:Write Console Message`.
- With an extra application operation that takes a `Console Message` (build the module by hand, or edit the JSON): both operations occur for the one evaluation, each once.
- With an evaluation that nothing qualifies for: no error.
- Defaults: an `as` on a context with other fields gives those fields their defaults. A record-typed field gets a fresh default instance, not one shared between instances.
- Two runs of the same module give identical traces.

**4. The console binding alone:** given `{ "itself": "Hello World!" }`, it writes `Hello World!` and a newline to stdout.

**5. End to end:** `rede-net run hello.redebc` prints `Hello World!` and exits with code 0. Then run a program you compiled yourself (the walkthrough's sample prints three lines). Change the text, rebuild with `redec`, run again, and see the new text.

**6. Source locations in errors:** make the binding throw, and check that the error points at the `evaluate`'s `main.rede(line,column)` via the debug section.

## Engineering expectations

Match Rede.Compiler and Rede.Language:
- .NET 11, with warnings as errors, nullable enabled, the built-in analyzers at `latest-recommended`, and central package management.
- xUnit v3 on Microsoft.Testing.Platform.
- Golden traces for the hello world and semantics cases.
- No clocks, randomness or culture-dependent formatting in anything that affects traces, so runs stay deterministic.

Suggested layout:
```
src/Rede.Net.Runtime/            Loader, validation hook, interpreter, binding host, traces
src/Rede.Net.Bindings.Console/   The rede.console binding
src/Rede.Net.Cli/                rede-net run <file.redebc> [--trace]
tests/Rede.Net.Tests/
```

## Open decisions that affect Rede.Net

1. **Ordering, selection with several contexts, termination, failure and concurrency**: all open in `semantics.md` (see the gaps above). These define most of the runtime's later work.
2. **The binding contract** beyond version 0: return values, bindings that evaluate contexts, out-of-process hosting, and how a binding package is declared and discovered by Reder.
3. **The real console capability:** its id, version, contexts and operations.
4. **Bytecode changes:** a binary encoding and separately compiled units linked by symbol id are planned in Rede.Compiler. The model stays the same, so keep loading separate from interpretation.
5. **Transpiling to C#:** after the interpreter works, from the same bytecode model.

## Where to look

| What | Where |
|---|---|
| Execution semantics (the runtime's spec) | Rede.Language `docs/language/semantics.md` |
| Glossary and grammar (for reading Rede programs) | Rede.Language `docs/language/glossary.md`, `grammar.md` |
| Hello world across every project, with the trace | Rede.Language `docs/handoffs/Hello-World-End-to-End.md`, step 6–7 |
| `.redebc` format | Rede.Compiler `docs/bytecode.md` |
| Bytecode model, reader/writer, validator | Rede.Compiler `src/Rede.Compiler.Contracts/` |
| Hello world bytecode | Rede.Compiler `tests/Rede.Compiler.Tests/Fixtures/hello-world/hello.redebc` |
| Compiling your own programs | Rede.Compiler `docs/walkthrough-source-to-bytecode.md`, `eng/reder-standin.ps1` |
