# Hello World, end to end

A walkthrough for taking hello world from source to output through every project: **Rede.Language** (analysis), **Reder** (orchestration), **Rede.Compiler** (bytecode), a **target runtime**, and a **console capability with its binding**. It lists what each piece must do for hello world, and how to verify each piece on its own and the whole flow together.

Written in Rede.Language on 2026-12-15. Commands are PowerShell, run from the Rede.Language repository root unless noted.

```rede
Output Hello World ::
    operation when initialized?
        evaluate "Hello World!" as Console Message.
```

**Goal:** Reder opens a project containing this file, shows no errors, compiles it for one target runtime, and running the result prints `Hello World!`.

---

## The flow, and what passes between pieces

```
 Reder                                   rede-lang (installed)          Rede.Compiler           target runtime
 ─────                                   ─────────────────────          ─────────────           ──────────────
 1. install rede-lang  ◄── release-index.json (+ archive, SHA-256)
 2. import console capability (package with Rede declarations + bindings)
 3. start `rede-lang server --stdio` ──► initialize / rede/analyze ──►  diagnostics + IR (JSON)
 4. show diagnostics; keep the IR
 5. build ──────────────────────────────────────────────────────────►  IR ──► hello.redebc
 6. run ─────────────────────────────────────────────────────────────────────────────────────► load .redebc
                                                                                                + console binding
                                                                                                ──► "Hello World!"
```

| Piece | Consumes | Produces | Status |
|---|---|---|---|
| Rede.Language (`rede-lang`) | Rede sources, capability declaration sources | Diagnostics, analyzed IR (JSON) | **Done** for hello world |
| Installer (in Reder) | `release-index.json`, release archives | An installed, verified `rede-lang` per version | Scripts here; Reder's client to build |
| Reder | Project, installed `rede-lang`, capability packages | Analysis shown to the user; IR for the compiler; a run | To build |
| Console capability | — | Rede declarations (+ a binding per target) | Stand-in exists here; real one to decide |
| Rede.Compiler | Complete IR | `.redebc` bytecode | To build |
| Target runtime | `.redebc`, bindings | Program behaviour | To build (one target first) |
| Console binding | Context values from the runtime | Text on the console | To build |

---

## 0. Small decisions to make first

Hello world needs only minimal answers. Each can grow later.

1. **The real console capability:** its id and version (the stand-in uses `rede.console` / `0.1.0`), its context's name (the book uses `Console Message`), and the operation that handles it. The stand-in in `tests/conformance/_capabilities/console/console.rede` is a reasonable starting point:
   ```rede
   Console Message :: a String of text to show in the console : context.
   Write Console Message :: writes a Console Message to the console : operation <message>.
   ```
   (The book models console output as a behavior in chapter 4; a single external operation is enough for hello world.)
2. **The first target runtime.** C# is the lowest-friction choice: same toolchain as Rede.Language and likely Reder, and easy to debug. Python is a fine second.
3. **`.redebc` version 0.** A readable form first (e.g. a structured text or JSON encoding of the bytecode model) makes every later step easier to inspect; a compact binary encoding can follow with the same model.
4. **The runtime–binding contract, version 0:** for hello world, a binding implements *"external operation `<symbol id>` given these context values"*. A minimal shape: an operation id such as `rede.console:Write Console Message`, plus the parameter contexts as plain data (`{ "message": { "itself": "Hello World!" } }`).
5. **How Reder stores a project:** Reder's own project format is authoritative. Optionally, Reder writes a `rede.project.json` too, so the standalone CLI can analyze the same project (handy for verification).

---

## 1. Rede.Language: analysis (done)

**What it does for hello world:** parses the operation; resolves `Console Message` to the capability's context; checks that a `String` suits its primary value; produces IR with a `whenInitialized` qualification and an `evaluate` of an `as` value.

**Verify:**
```powershell
dotnet test --solution Rede.Language.slnx                                          # all pass, none skipped
dotnet run --project src/Rede.Language.Cli -- analyze --project tests/conformance/hello-world
```
Expected: the IR tree in `tests/conformance/hello-world/expected.txt`, ending `0 error(s), 0 warning(s)`, exit code 0.

The IR for the application operation (from `--emit-ir`, locations omitted):
```json
{
  "id": "app:Output Hello World", "name": "Output Hello World", "origin": "app", "description": "",
  "parameters": [],
  "qualifications": [ { "kind": "whenInitialized" } ],
  "ordering": [],
  "body": [
    { "kind": "evaluate",
      "target": { "kind": "as", "context": "rede.console:Console Message", "type": "rede.console:Console Message",
                  "value": { "kind": "literal", "type": "String", "value": "Hello World!" } } }
  ],
  "isExternal": false,
  "dependsOn": [ "rede.console:Console Message" ]
}
```
The IR also contains the context `rede.console:Console Message` (a single primary `String` field, default `""`) and the external operation `rede.console:Write Console Message` with one parameter `message` of that context type.

**Negative checks** (each should produce exactly the diagnostic named):
- Misspell `Console message` → `RL2008` at the name.
- Remove the capability from the manifest → `RL2008` (the context is unknown without its capability).
- `evaluate "Hello World!".` (no `as`) → `RL2012`.

---

## 2. Installing rede-lang the way Reder will

Reder installs a specific version of `rede-lang` per project into a per-version folder, verifying a SHA-256 from a release index. You can reproduce exactly that locally, without a GitHub release.

```powershell
./eng/install-local.ps1 -NoAot
```
This:
1. publishes and packages `rede-lang` (`artifacts/packages/rede-lang-<version>-win-x64.zip`). `-NoAot` builds a self-contained single file (about 75 MB) and needs no C++ toolchain; without it, Native AOT is used, which needs Visual Studio's *Desktop development with C++* workload but gives a much smaller, faster-starting binary;
2. installs it to `%LOCALAPPDATA%\Rede\toolchains\rede-lang\<version>\rede-lang.exe` (other OSes: `~/.local/share/rede/toolchains/rede-lang/<version>/`);
3. checks the installed binary's `version --json` reports that version;
4. writes `artifacts/local-index/release-index.json`, in the same format as real releases but with `file:` download URLs and SHA-256 hashes. Install another version with `-Version 0.1.1` and both appear in the index.

**Verify (manually):**
```powershell
$exe = "$env:LOCALAPPDATA\Rede\toolchains\rede-lang\0.1.0\rede-lang.exe"
& $exe version --json                                       # toolVersion 0.1.0, protocolVersions [1], irVersion 1
Get-FileHash artifacts\packages\rede-lang-0.1.0-win-x64.zip  # equals the index's sha256 (lowercase)
& $exe analyze --project tests\conformance\hello-world      # same output as step 1; exit code 0
./eng/server-smoke.ps1                                       # full server session; "All checks passed."
```

**What Reder's installer must do** (test it against the local index first):
1. Read the project's required tool version (`toolVersion`, e.g. `0.1.*`).
2. Fetch the index: the local file, or for real releases `https://github.com/rede-org/rede-language/releases/latest/download/release-index.json`.
3. Pick the highest release matching the pattern (rules: `ToolVersionPattern`) that has an asset for this platform and a protocol version Reder speaks.
4. Download, **verify the SHA-256**, extract into `…\toolchains\rede-lang\<version>\`, never overwriting another version.
5. Run `version --json` and confirm the version and protocol.

**Verify Reder's installer:**
- Delete the installed folder, point Reder at `artifacts/local-index/release-index.json`, and confirm it installs `0.1.0` into the same folder and that `version --json` matches.
- Corrupt a byte of the zip (or edit the index's hash) → Reder must refuse to install.
- Install a second version (`./eng/install-local.ps1 -NoAot -Version 0.1.1`) → both folders exist; a project pinned to `0.1.0` uses `0.1.0`.

**Real releases:** pushing a tag `v0.1.0` runs `.github/workflows/release.yml` (Native AOT for Windows, Linux and macOS; packages; index; GitHub release). This workflow has never run yet. On the first tag, check that the release has three archives and `release-index.json`, that the index's hashes match the archives, and that Reder installs from it the same way as from the local index.

---

## 3. Reder ↔ rede-lang: analysis over the server

**What Reder must do:**
1. Start `rede-lang server --stdio` from the installed folder, one process per open project.
2. Send `initialize` with the protocol versions it speaks (`[1]`); check the returned `protocolVersion` and `tool`.
3. Send `rede/analyze` with the documents **and the capability packages' sources inline**:
   ```json
   { "documents": [ { "path": "main.rede", "text": "…" } ],
     "capabilities": [ { "id": "rede.console", "version": "0.1.0",
                         "documents": [ { "path": "console.rede", "text": "…" } ] } ],
     "languageVersion": "0.1", "includeIr": true }
   ```
4. Show the diagnostics (1-based lines and columns, UTF-16 offsets) and keep the IR for building.
5. On closing: `shutdown`, then `exit`.

Framing is LSP-style (`Content-Length: N\r\n\r\n` + UTF-8 JSON). stdout carries only protocol messages; logs go to stderr. Don't write a byte-order mark to the server's stdin. (The server tolerates one at the very start, but .NET Framework clients emit one by default.)

**Verify:**
- `./eng/server-smoke.ps1` is a working reference client: compare Reder's requests with it, and its printed results with what Reder shows.
- **Oracle check:** for the same inputs, the IR Reder receives should equal `rede-lang analyze --project <dir> --format json`'s `ir` (except for paths, which are whatever Reder sends).
- Error cases: `./eng/server-smoke.ps1 -Case operation-errors` shows the eight diagnostics Reder should display; edit the hello world text in Reder to misspell `Console Message` and confirm Reder shows `RL2008` at the right line and column.
- Protocol: send `initialize` with `protocolVersions: [99]` → error `-32001`; send `rede/analyze` before `initialize` → error `-32002`.

---

## 4. The console capability

**What it needs:** a package Reder can import, containing the Rede declarations (step 0) and, per target, a binding. For analysis only the declarations matter; Reder sends their text inline.

**Verify:**
- Analyze hello world against the real package (copy it over the stand-in, or point the conformance case's manifest at it) → still `0 error(s)`, and the IR names the real context and operation.
- In Reder: with the capability not imported, hello world shows `RL2008`; after importing, no errors.

---

## 5. Rede.Compiler: IR → `.redebc`

See `docs/handoffs/Rede.Compiler.md` for the compiler's general expectations. For hello world, the compiler must:
1. Read the IR; refuse `irVersion` other than `1` and any IR with `isComplete: false`.
2. Emit bytecode containing:
   - the context type `rede.console:Console Message`: one primary `String` value, default `""`;
   - the external operation `rede.console:Write Console Message` with one parameter of that context type (no body: a binding supplies it);
   - the operation `app:Output Hello World`: qualification *when initialized*; body: create a `Console Message` instance with primary value `"Hello World!"`, then evaluate it (waiting for the operations it causes);
   - debug information mapping each to its symbol id and source location (e.g. the `evaluate` at `main.rede(3,9)`).

**Get the input:**
```powershell
rede-lang analyze --project tests\conformance\hello-world --emit-ir hello.ir.json
```

**Verify:**
- Compile `hello.ir.json` → `hello.redebc`. A **dump tool** (`.redebc` → readable listing) is worth building first; its listing should show the three items above.
- **Determinism:** compiling the same IR twice gives identical bytes.
- **Rejections:** change `isComplete` to `false` → refused with a clear message; change `irVersion` to `2` → refused.
- **Partial recompilation (later):** change the greeting string → only `app:Output Hello World` needs recompiling (it's the only declaration whose content changed, and nothing depends on it).

---

## 6. The target runtime (one target)

**Minimal behaviour for hello world** (the specification is `docs/language/semantics.md`):
- Load the bytecode; know the context types and operations.
- **S-INIT-1:** at startup, perform every operation qualified *when initialized*.
- **S-AS-1:** `value as Context` creates an instance whose primary value is the value and whose other data are at their defaults.
- **S-EVAL-1:** `evaluate` performs every operation whose parameters the evaluated context can fill and whose qualifications hold, and waits for them; if none qualifies, nothing happens.
- **S-CAP-1:** an external operation is selected like any other; performing it calls the binding registered for it, passing the context values.
- Report a clear error if an external operation is selected but no binding is registered for it.

**Verify with a recording binding first** (no console involved): register a test binding for `rede.console:Write Console Message` that records what it receives. Running hello world should produce exactly this trace:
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
Also check: with no binding registered → the clear error; with an extra application operation that also takes a `Console Message` → both operations occur for the one evaluation.

---

## 7. The console binding

**What it does:** implements `rede.console:Write Console Message` for the chosen runtime: writes the message's primary value as a line to the console.

**Verify:**
- Unit-test the binding alone: give it a `Console Message` value `"Hello World!"` → `Hello World!` plus a newline on stdout.
- Then run hello world's bytecode on the runtime with this binding → the console shows `Hello World!`, and the process exits normally.

---

## 8. Reder: the whole flow

**What Reder orchestrates:** open project → ensure `rede-lang` installed (step 2) → analyze over the server (step 3) → on build, pass the IR to Rede.Compiler (step 5) → on run, start the chosen target runtime with the bytecode and the capability's binding for that runtime (steps 6–7).

**Full-flow checklist:**

| # | Do | Expect |
|---|---|---|
| 1 | Fresh machine state: delete `%LOCALAPPDATA%\Rede\toolchains\rede-lang` | — |
| 2 | Open a new project in Reder with the hello world source; import the console capability | Reder installs `rede-lang` (from the local index or a release); shows no errors |
| 3 | Misspell `Console Message` | `RL2008` shown at the name; build disabled or refused (IR incomplete) |
| 4 | Fix it | Errors clear |
| 5 | Build for the chosen target runtime | `.redebc` produced; its dump shows the three items |
| 6 | Run | `Hello World!` in the console; normal exit |
| 7 | Change the text to `"Hello, Rede!"`, rebuild, run | `Hello, Rede!` |
| 8 | Remove the capability import | `RL2008`; build refused |
| 9 | Pin the project to a tool version that isn't installed (`toolVersion: "0.1.1"`) | Reder installs it side by side (or reports it can't be found in the index) |

---

## Troubleshooting

- **The server says "Message is missing a valid Content-Length header":** the client sent something before the header, usually a UTF-8 byte-order mark (fixed in rede-lang from 2026-12-15; reinstall) or a log line written to the server's stdin.
- **Native AOT publish fails with "Platform linker not found" or vswhere errors:** install Visual Studio's *Desktop development with C++* workload, or use `-NoAot`.
- **`rede-lang analyze` reports `RL2008` for `Console Message`:** the capability isn't included: check the project's `capabilities` entry (`path` for the standalone CLI) or Reder's import.
- **Windows PowerShell can't parse a Rede JSON file:** Rede's JSON files allow `//` comments; Windows PowerShell's `ConvertFrom-Json` doesn't (PowerShell 7 does). `eng/server-smoke.ps1` strips them.
- **The CLI's output paths look different from Reder's:** the CLI shows paths relative to its working directory with `/`; the server echoes whatever paths the client sends.
