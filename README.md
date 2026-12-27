# Rede.Compiler

Rede.Compiler compiles analyzed Rede programs into Rede bytecode (`.redebc`). Its input is the **analyzed IR** that Rede.Language emits: a complete, target-independent program whose names, types and rules have already been resolved and checked. Its output is a compact, static, target-independent form that target runtimes run or translate.

What it does today, feature by feature, is in the [feature map](.dev/Features/FeatureMap.html) (open it in a browser). To take your own program from source to a run, follow the [walkthrough](.dev/Reference/Walkthrough.md). What is wrong now is in the [known issues](.dev/Issues/KnownIssues.html).

## Role in the toolchain

```
.rede source ─► Rede.Language (rede-lang) ─► analyzed IR (JSON) ─► Rede.Compiler ─► .redebc
                                                                                      │
                                     target runtime (Rede.Net for C#, …) ◄────────────┘
                                     + capability bindings for that runtime
```

- **Rede.Language** answers *what the program means*. It parses, resolves names, checks types and rules, computes defaults, and emits the analyzed IR plus diagnostics. Capability declarations tell it what a program can use, without their implementations.
- **A host** orchestrates. It is any program that runs the toolchain, such as an editor or a build tool. It gets the IR from `rede-lang`, passes it to the compiler, and runs the result on a target runtime with that runtime's bindings. Reder, the Semantic Development Environment, is one example: it keeps the IR in memory and runs the installed `redec`.
- **Rede.Compiler** answers *how the program executes*. It validates the IR, lowers it, and writes `.redebc`. It never parses Rede source and never repeats semantic analysis.
- **A target runtime** (one per target, e.g. Rede.Net for C#) loads bytecode, implements the [Execution Semantics](https://github.com/rede-org/rede-language/blob/main/.dev/Language/Semantics.md) exactly, and hosts **capability bindings**: per-target implementations of capabilities' external operations. Everything package-specific is a binding; the compiler has no plugins.

The projects share **only documented formats**: the IR (Rede.Language's) and `.redebc` ([Bytecode.md](.dev/Reference/Bytecode.md), this project's). Any tool that produces valid IR can use the compiler.

## Input: the analyzed IR

- **How it arrives:** as JSON. A host can pipe the IR it holds from `rede/analyze` to `redec compile -` on stdin. A .NET host can also compile in process (`RedeCompiler.Compile`). From the command line, `rede-lang analyze … --emit-ir out.ir.json` writes it to a file.
- **Versions:** the compiler checks `irVersion` (currently `1`) before reading anything else and refuses versions it doesn't know.
- **Only complete programs:** IR with `isComplete: false` comes from a program with errors. It exists for editors and is always refused.
- **Identity:** declarations are referenced by symbol id, `"<origin>:<name>"`, where the origin is `$app` for the application or a capability id (`rede.console:Console Message`). Bytecode, bindings and debug information use the same ids.
- **What can be compiled today:** the [feature map](.dev/Features/FeatureMap.html) lists each language construct, whether Rede.Language produces it and whether the compiler compiles it, with a page on how each works. Constructs the compiler doesn't support yet are refused with `RC0006`. Rede leans on declarative selection (operations qualified by contexts and circumstances) rather than traditional control flow, so the compiler follows the IR's constructs as the language defines them.

## Output: `.redebc`

[Bytecode.md](.dev/Reference/Bytecode.md) specifies the format. In short:

- **High-level and target-independent:** types, operations, qualifications and ordering stay visible. Operation bodies are a few stack instructions (`push`, `input`, `as`, `evaluate`, `evaluateTogether`), and each runtime implements selection and evaluation.
- **Version 0 is readable JSON**, so every step can be inspected. The model is the contract: a compact binary encoding of the same model follows once the format settles.
- **Deterministic:** the same IR and options always give the same bytes. The compiler also fixes the order of operations that occur for the same reason, so every runtime performs them alike.
- **A debug section** (like .NET's `.pdb`) maps every declaration and instruction to its symbol id and source location, so failures in a runtime or generated code point at Rede source and can be shown there by any editor or tool.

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
| `RC0001` | The input isn't readable IR JSON, or has `null` where the IR needs a value. |
| `RC0002` | Unsupported IR version. |
| `RC0003` | Incomplete program (analysis reported errors). |
| `RC0004` | Duplicate symbol id. |
| `RC0005` | Unresolved reference (type, context or operation). |
| `RC0006` | Valid IR that can't be compiled yet. |
| `RC0007` | Inconsistent program (a value unsuited to its type, a repeated field name, a record that contains itself, …). |
| `RC9001` | The compiler produced invalid bytecode: a compiler bug. |

### Installing locally

`redec` can be installed as a tool, one folder per version, where any host can find it. To install it from this repository:

```powershell
./eng/install-local.ps1 -NoAot                  # -NoAot: no C++ toolchain needed; omit for Native AOT
./eng/install-local.ps1 -NoAot -Version 0.1.1   # another version, side by side
```

The script:

1. publishes `redec` and packages the executable alone as `artifacts/packages/redec-<version>-<rid>.zip` (`.tar.gz` for other platforms), using `eng/publish.ps1`;
2. installs it to `%LOCALAPPDATA%\Rede\toolchains\redec\<version>\` (other OSes: `~/.local/share/rede/toolchains/redec/<version>/`), replacing only an earlier install of the same version;
3. checks that the installed binary's `version --json` reports that version;
4. adds the version to `artifacts/local-index/release-index.json`, whose `file:` URLs let any installer that reads the index be tested without a GitHub release.

On Linux and macOS, run it with PowerShell 7 and pass `-Rid` (such as `linux-x64`). Native AOT needs the [AOT prerequisites](https://aka.ms/nativeaot-prerequisites): on Windows, Visual Studio's *Desktop development with C++* workload.

## Contracts for hosts

A host is any program that runs `redec`, such as an editor, a build tool or Reder. Hosts can rely on the following. Changes are **additive**: new properties may appear, so ignore ones you don't know. Existing names, types and meanings stay.

### `redec version --json`

One JSON object on stdout, with exit code `0`:

```json
{"toolVersion":"0.1.0","commit":"35d7f9be85111defdf24912002999fe206a6ad4f","bytecodeVersion":0,"irVersions":[1]}
```

| Property | Meaning |
|---|---|
| `toolVersion` | This `redec`'s version: the name of its install folder and its `version` in the release index. |
| `commit` | The Git commit it was built from, which tells apart builds of the same version. Omitted when it wasn't built from a Git checkout. |
| `bytecodeVersion` | The `.redebc` version it writes. |
| `irVersions` | The IR versions it accepts. |

### `redec compile --format json`

- **Input:** UTF-8 IR, from a file or, with `-`, from stdin. One leading byte-order mark is ignored.
- **Exit codes:** `0` success, `1` errors in the input or a file that can't be read or written, `2` incorrect usage.
- **stdout** carries only bytecode, when the output is `-`, and nothing when compilation fails.
- **stderr** carries one line: a JSON array of diagnostics, `[]` when there are none.
- **Exceptions:** incorrect usage, and files that can't be read or written, are reported as plain text starting with `error: `, even with `--format json`. If only writing the output fails, that text follows the diagnostics line.

```json
[{"code":"RC0005","severity":"error","message":"...","symbol":"$app:Output Hello World","location":{"path":"main.rede","start":165,"length":33,"startLine":5,"startColumn":18,"endLine":5,"endColumn":51}}]
```

| Property | Meaning |
|---|---|
| `code` | A stable code from the [diagnostics table](#diagnostics). Codes are never reused. |
| `severity` | `error` or `warning`. |
| `message` | What is wrong, for people. The wording can change. |
| `symbol` | The symbol id of the declaration concerned. Omitted when there is none. |
| `location` | The source span, as the IR gives it. Omitted when there is none. `start` and `length` are UTF-16 offsets. Lines and columns are 1-based, and columns count UTF-16 code units. |

### The release index

`release-index.json` lists the versions that can be installed. It has the same shape as `rede-lang`'s, with the compiler's own facts, and `redec` keeps its own index. It is UTF-8 without a byte-order mark.

```json
{
  "schemaVersion": 1,
  "releases": [
    {
      "version": "0.1.0",
      "irVersions": [1],
      "bytecodeVersion": 0,
      "assets": {
        "win-x64": { "url": "file:///C:/.../redec-0.1.0-win-x64.zip", "sha256": "<lowercase hex>", "format": "zip" }
      }
    }
  ]
}
```

`assets` is keyed by .NET runtime identifier, and `format` is `zip` or `tar.gz`. Releases are not sorted by version. There are no GitHub releases yet, so only the local index exists today.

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
eng/                           Packaging, local install, release index, and a stand-in for a host
tests/Rede.Compiler.Tests/     Golden, determinism, rejection, format and CLI tests; fixtures in Fixtures/
.dev/Features/                 The feature map, and a page for each language and compiler feature
.dev/Issues/                   What is known to be wrong
.dev/Reference/                The bytecode format, and the walkthrough from source to a run
```

Dependencies only point down the list: the CLI references the compiler, the compiler references the contracts, and the contracts reference nothing. The compiler doesn't reference Rede.Language.

### Engineering rules

- **Warnings are errors.** The .NET analyzers run at `latest-recommended`, code style is enforced in the build, and culture-sensitive string APIs are errors.
- **Determinism is enforced.** `BannedSymbols.txt` bans clocks, random numbers, GUIDs and `Environment.NewLine` in shipping code. Tests compare output byte for byte against golden files (`.gitattributes` stops git from converting their line endings).
- **The compiler checks its own output.** Every module is validated before it's written. A failure there is reported as `RC9001`, never emitted.
- *Planned:* mutation testing (Stryker) over input validation and the bytecode reader/writer, once the format settles.

## Open

- **Separately compiled units**, linked by symbol id at load time. A host could then re-analyze the whole program (it's cheap), compare declarations, and recompile a declaration only if it or anything it transitively depends on (`dependsOn`) changed.
- **Stable symbol identity** that survives renames (open in Rede.Language).
- **Operations' semantics** (further conditions, stated ordering) as Rede.Language settles them. These shape the instructions and qualifications the bytecode needs.

## Requirements

- .NET 11 SDK

## License

Copyright (c) 2026 rede-org. Licensed under the [Apache License 2.0 with LLVM Exceptions](LICENSE) (`Apache-2.0 WITH LLVM-exception`).
