# Rede.Compiler

Rede.Compiler compiles analyzed Rede programs into Rede bytecode (`.redebc`). Its input is the **analyzed IR** that Rede.Language emits: a complete, target-independent program whose names, types and rules have already been resolved and checked. Its output is a compact, static, target-independent form that target runtimes run or translate.

## Role in the toolchain

```
.rede source ─► Rede.Language (rede-lang) ─► analyzed IR (JSON) ─► Rede.Compiler ─► .redebc
                                                                                      │
                                     target runtime (Rede.Net for C#, …) ◄────────────┘
                                     + capability bindings for that runtime
```

- **Rede.Language** answers *what the program means*. It parses, resolves names, checks types and rules, computes defaults, and emits the analyzed IR plus diagnostics. Capability declarations tell it what a program can use, without their implementations.
- **Reder** (the Semantic Development Environment) orchestrates. It runs `rede-lang`, keeps the IR in memory, passes it to Rede.Compiler, and runs the result on a target runtime with that runtime's bindings.
- **Rede.Compiler** answers *how the program executes*. It validates the IR, lowers it, and writes `.redebc`. It never parses Rede source and never repeats semantic analysis.
- **A target runtime** (one per target, e.g. Rede.Net for C#) loads bytecode, implements the [Execution Semantics](https://github.com/rede-org/rede-language/blob/main/docs/language/semantics.md) exactly, and hosts **capability bindings**: per-target implementations of capabilities' external operations. Everything package-specific is a binding; the compiler has no plugins.

The projects share **only documented formats**: the IR (Rede.Language's) and `.redebc` ([docs/bytecode.md](docs/bytecode.md), this project's). Any tool that produces valid IR can use the compiler.

Hand-offs from Rede.Language: [docs/handoffs/Rede.Compiler.md](docs/handoffs/Rede.Compiler.md) (what the compiler receives and owns) and [docs/handoffs/Hello-World-End-to-End.md](docs/handoffs/Hello-World-End-to-End.md) (hello world through every piece, with checks). When they disagree with Rede.Language's own docs, Rede.Language's docs win.

## Input: the analyzed IR

- **How it arrives:** as JSON. Reder passes the IR it holds from `rede/analyze` in process (`RedeCompiler.Compile`) or through `redec compile -` on stdin. From the command line, `rede-lang analyze … --emit-ir out.ir.json` writes it to a file.
- **Versions:** the compiler checks `irVersion` (currently `1`) before reading anything else and refuses versions it doesn't know.
- **Only complete programs:** IR with `isComplete: false` comes from a program with errors. It exists for editors and is always refused.
- **Identity:** declarations are referenced by symbol id, `"<origin>:<name>"`, where the origin is `app` or a capability id (`rede.console:Console Message`). Bytecode, bindings and debug information use the same ids.
- **What can be compiled today** (language 0.1): contexts and records with fields and defaults, capabilities, operations with context parameters, `when initialized`, ordering references, external operations, and bodies made of `evaluate` statements over literals and `as`. Rede leans on declarative selection (operations qualified by contexts and circumstances) rather than traditional control flow, so the compiler follows the IR's constructs as the language defines them. Behaviors, compositions and other node kinds are refused as unsupported (`RC0006`) until the language defines them.

## Output: `.redebc`

[docs/bytecode.md](docs/bytecode.md) specifies the format. In short:

- **High-level and target-independent:** types, operations, qualifications and ordering stay visible. Operation bodies are a few stack instructions (`push`, `as`, `evaluate`), and each runtime implements selection and evaluation.
- **Version 0 is readable JSON**, so every step can be inspected. The model is the contract: a compact binary encoding of the same model follows once the format settles.
- **Deterministic:** the same IR and options always give the same bytes.
- **A debug section** (like .NET's `.pdb`) maps every declaration and instruction to its symbol id and source location, so failures in a runtime or generated code point at Rede source and can be shown in Reder.

**Direction.** Targets will consume bytecode in two ways from the same model. **Interpreting** is a small runtime per target, with bindings injected, that runs `.redebc` directly: simplest, and the first path (Rede.Net). **Transpiling** translates the bytecode into target-language source (C#, Python, …): readable output in the target's own types, which matters most for cross-stack programs. Keeping the bytecode high-level is what keeps both possible.

## Using it

```powershell
dotnet build Rede.Compiler.slnx
dotnet test --solution Rede.Compiler.slnx

$redec = "src/Rede.Compiler.Cli/bin/Debug/net11.0/redec.exe"
& $redec compile hello.ir.json              # writes hello.redebc
& $redec compile - -o - < hello.ir.json     # stdin to stdout, as a host would use it
& $redec dump hello.redebc                  # validates, then prints a readable listing
& $redec version --json                     # tool, bytecode and supported IR versions
```

`compile` options: `-o <file | ->`, `--no-debug`, and `--format json` (diagnostics as JSON). stdout carries only the requested output; diagnostics go to stderr. Exit codes: `0` success, `1` errors in the input, `2` incorrect usage.

In process:

```csharp
var result = RedeCompiler.Compile(irJson);           // or UTF-8 bytes
if (result.Succeeded) Save(result.Bytecode);         // result.Module is the bytecode model
foreach (var d in result.Diagnostics) Show(d);       // code, severity, message, location, symbol
```

### Diagnostics

| Code | Meaning |
|---|---|
| `RC0001` | The input isn't readable IR JSON. |
| `RC0002` | Unsupported IR version. |
| `RC0003` | Incomplete program (analysis reported errors). |
| `RC0004` | Duplicate symbol id. |
| `RC0005` | Unresolved reference (type, context or operation). |
| `RC0006` | Valid IR that can't be compiled yet. |
| `RC0007` | Inconsistent program (a value unsuited to its type, an external operation with a body, …). |
| `RC9001` | The compiler produced invalid bytecode: a compiler bug. |

## Pipeline and layout

```text
IR JSON → read (version, completeness) → validate input → lower → validate bytecode → encode .redebc
```

```text
src/Rede.Compiler.Contracts/   The .redebc format: model, versions, reader/writer, validator. Shared with runtimes.
src/Rede.Compiler/
  Compilation/                 RedeCompiler: the entry point, options and results
  Input/                       IR DTOs (re-implemented from the documented JSON), reading, input validation
  Lowering/                    IR → bytecode model, including debug information
  Bytecode/                    The readable listing (redec dump)
  Diagnostics/                 Structured diagnostics with codes and source locations
src/Rede.Compiler.Cli/         redec, the standalone tool
tests/Rede.Compiler.Tests/     Golden, determinism, rejection, format and CLI tests; fixtures in Fixtures/
docs/                          The bytecode format; hand-offs from Rede.Language
```

Dependencies only point down the list: the CLI references the compiler, the compiler references the contracts, and the contracts reference nothing. The compiler doesn't reference Rede.Language.

### Engineering rules

- **Warnings are errors.** The .NET analyzers run at `latest-recommended`, code style is enforced in the build, and culture-sensitive string APIs are errors.
- **Determinism is enforced.** `BannedSymbols.txt` bans clocks, random numbers, GUIDs and `Environment.NewLine` in shipping code. Tests compare output byte for byte against golden files (`.gitattributes` stops git from converting their line endings).
- **The compiler checks its own output.** Every module is validated before it's written. A failure there is reported as `RC9001`, never emitted.
- *Planned:* mutation testing (Stryker) over input validation and the bytecode reader/writer, once the format settles.

## Open

- **Separately compiled units**, linked by symbol id at load time. Reder re-analyzes the whole program (it's cheap), compares declarations, and recompiles a declaration only if it or anything it transitively depends on (`dependsOn`) changed.
- **Stable symbol identity** that survives renames (open in Rede.Language).
- **The runtime–binding contract**, defined independently of any language, with Rede.Net.
- **Operations' semantics** (conditions, selection, ordering, termination, concurrency) as Rede.Language settles them. These shape the instructions and qualifications the bytecode needs.

## Requirements

- .NET 11 SDK
