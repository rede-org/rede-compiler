# Rede.Compiler: hand-off from Rede.Language

A short brief for the Rede.Compiler project on what it receives from Rede.Language, what it owns, and what is still open. Written in Rede.Language (`rede-org/rede-language`, `docs/handoffs/Rede.Compiler.md`) on 2026-12-14; copy it into Rede.Compiler and keep it current there. When this brief and Rede.Language's docs disagree, Rede.Language's docs win.

## Where the compiler sits

```
.rede source ─► Rede.Language (rede-lang) ─► analyzed IR (JSON) ─► Rede.Compiler ─► .redebc
                                                                                      │
                                         target runtime (Python, C#, native, …) ◄─────┘
                                         + optional capability bindings for that runtime
```

- **Rede.Language** answers *what the program means*: it parses, resolves names, checks types and rules, computes defaults, and emits the analyzed IR plus diagnostics. Its IR is target-independent and tooling-rich.
- **Rede.Compiler** answers *how it executes*: it turns a complete IR program into **`.redebc` bytecode**, a compact, static, target-independent form.
- **A target runtime** (one per target) runs or translates bytecode, implements the execution semantics, and is the glue for capability bindings. **Capability bindings** are optional plug-ins for a runtime, implementing capabilities' external operations on that target.
- **Reder** orchestrates: it runs `rede-lang`, then compiles for a chosen target runtime with the bindings available for it.

The two projects share **only documented formats**. Rede.Compiler doesn't reference Rede.Language's code and must never parse Rede source or repeat semantic analysis.

## Input: the analyzed IR

**How to get it**
- `rede-lang analyze <files or --project dir> --emit-ir out.ir.json` writes the IR on its own. `--format json` prints diagnostics plus IR. The exit code is 0 only when there are no errors.
- From Reder: the `rede/analyze` result over `rede-lang server --stdio` (JSON-RPC) contains the same IR.
- The JSON shapes are defined as C# types in the `Rede.Language.Contracts` project (`Contracts/Ir/IrDtos.cs`; source-generated, AOT-safe serialization in `RedeJson`). Referencing that small package or re-implementing the documented JSON are both fine.

**Rules for the compiler**
- **Check `irVersion`** (`ContractVersions.Ir`, currently `1`) and refuse versions it doesn't know. The IR is versioned independently of the tool and the language.
- **Compile only complete programs.** `isComplete` is false whenever analysis reported errors. A partial IR exists for editors and must never be compiled.
- **Identity:** every declaration has a program-wide symbol id `"<origin>:<name>"`. The origin is `app` or a capability id, and names may contain spaces (`app:Some Int`). Ids are how bytecode, bindings and debug information should refer to declarations. *Open: ids are name-based today, so a rename changes identity.*
- **Partial recompilation:** each declaration lists `dependsOn`, the declarations it refers to. Analysis is whole-program and cheap, so re-analyze, compare declarations, and recompile a declaration only if it or anything it transitively depends on changed.
- **Ignore what's for tools:** descriptions and most locations are for Reder. Keep symbol ids and locations only as debug information (see below).

**What the IR contains today** (language version 0.1)

| Part | Status |
|---|---|
| `contexts`, `records`: id, name, origin, description, fields (name, type, `isPrimary`, effective `default`, `isDefaultExplicit`, locations), `dependsOn` | **Produced** by the analyzer |
| Types: the built-in `Int` (default `0`) and `String` (default `""`); contexts and records by symbol id. A field whose `default` is null takes its record type's own default instance (recursively; records can't contain themselves). | **Produced** |
| `capabilities` (id, version, alias), `documents` (path, origin) | **Produced** (aliases arrive with the aliasing grammar) |
| `operations`: description, parameters (contexts required), qualifications (`whenInitialized`), body (`evaluate` statements of string literals and `as` values), `isExternal`, `dependsOn` | **Produced.** Hello world (book 3.1) analyzes completely; see `tests/conformance/hello-world/`. |
| Built-in `String` (default `""`); string literals; `as` (a value as a context instance whose primary value it is) | **Produced** |
| Operation conditions, ordering, `behaviors`, `compositions`, other procedural nodes (context instances, field access, …) | **Shape partly defined, provisional**; produced as their grammar is defined |

## What Rede.Compiler owns

- **The `.redebc` format**, its own version number, its validation, and loading or linking rules.
- **Separately compiled units** (per declaration or per document), linked by symbol id at load time, so Reder can recompile only what changed and the same bytecode can move between targets without recompiling.
- **A debug section** mapping bytecode back to symbol ids and source locations (like .NET's `.pdb`), so failures in generated code or native executables can point at Rede source and show up in Reder.
- **Lowering decisions**, within the constraint that the bytecode stays target-independent.

## Expectations for target runtimes and bindings

- **Each runtime must implement the [Execution Semantics](https://github.com/rede-org/rede-language/blob/main/docs/language/semantics.md) exactly.** That document is the runtime's specification: what evaluation does, how operations are selected and ordered, and how state and defaults behave. If two runtimes could behave differently for one program, the semantics doc is incomplete; raise it there.
- **Already specified:**
  - *S-MODEL-1:* only contexts are evaluated; records are plain data inside contexts or operations; contexts never nest.
  - *S-STATE-1:* every data value has a default, a new instance starts at its defaults, and there is no null.
- **Define the runtime–binding contract independently of any language.** A binding implements "the external operation with this symbol id, given these context values". Contexts are pure data, which makes cross-stack runtimes possible (bindings from several languages in one program). Bindings should declare which contract version they implement and how they're hosted (in-process, a language bridge, a separate process).

## Open decisions that affect the compiler

1. **How high-level the bytecode is.** The leaning is high-level: contexts, operations, conditions, ordering and `evaluate` stay visible, and each runtime implements evaluation and matching. This keeps translated output readable and maps directly to the semantics. A lower-level form makes native output simpler. It could be lowered further for native targets later.
2. **How targets consume bytecode:** loading and running it directly (a small VM per target: one `.redebc` runs everywhere), translating it into source code (readable C#/Python), or both, per target.
3. **Stable symbol identity** that survives renames (open in Rede.Language).
4. **The runtime–binding contract** and binding hosting declarations.
5. **Everything about operations** (conditions, selection, ordering, synchronous vs deferred evaluation, termination, concurrency). See the checklist at the top of `semantics.md`. These answers define most of each runtime's work.

## Where to look in Rede.Language

| What | Where |
|---|---|
| Overview, architecture, CLI, server protocol | `README.md` |
| Language definition | `docs/language/` (`glossary.md`, `grammar.md`, `semantics.md`) |
| IR wire format | `src/Rede.Language.Contracts/Ir/IrDtos.cs` |
| Contract versions | `src/Rede.Language.Contracts/ContractVersions.cs` |
| Example programs with their expected analysis output | `tests/conformance/*/` (`main.rede` and `expected.txt`) |
