# Walkthrough: your own `.rede` file to `.redebc`, by hand

You take Reder's place: you write a Rede program, analyze it with `rede-lang`, compile the IR with `redec`, and inspect what each step produced. Part A uses the command-line tools one step at a time. Part B does what Reder does (the language server, with the IR passed in memory) using a script, and checks that both routes give identical bytecode.

Commands are Windows PowerShell (5.1 or 7). They assume your repositories are in `$HOME\Repos`; adjust the first block if not.

---

## 0. Prerequisites (once)

```powershell
$Repos    = "$HOME\Repos"
$RedeLang = "$env:LOCALAPPDATA\Rede\toolchains\rede-lang\0.1.0\rede-lang.exe"
$Redec    = "$Repos\Rede.Compiler\src\Rede.Compiler.Cli\bin\Debug\net11.0\redec.exe"
```

1. **rede-lang**, installed the way Reder installs it:
   ```powershell
   & $RedeLang version --json        # expect toolVersion 0.1.0, irVersion 1
   ```
   If it's missing, or Rede.Language has changed since you installed it, (re)install it from Rede.Language:
   ```powershell
   Push-Location "$Repos\Rede.Language"; ./eng/install-local.ps1 -NoAot; Pop-Location
   ```
2. **redec**, built from this repository:
   ```powershell
   dotnet build "$Repos\Rede.Compiler\Rede.Compiler.slnx"
   & $Redec version                  # redec 0.1.0 (bytecode 0, IR 1)
   ```
3. If PowerShell refuses to run `.ps1` scripts (Part B), allow them for this window only:
   ```powershell
   Set-ExecutionPolicy -Scope Process Bypass
   ```

## 1. Create a project

A project is a folder with a manifest, your sources, and the capabilities it uses. The console capability is still a stand-in from Rede.Language's conformance tests: a `Console Message` context and an external `Write Console Message` operation.

```powershell
$Sandbox = "$HOME\rede-sandbox"
New-Item -ItemType Directory -Force "$Sandbox\capabilities", "$Sandbox\out" | Out-Null
Copy-Item -Recurse -Force "$Repos\Rede.Language\tests\conformance\_capabilities\console" "$Sandbox\capabilities\"
Set-Location $Sandbox

[IO.File]::WriteAllText("$Sandbox\rede.project.json", @'
{
  "schemaVersion": 1,
  "languageVersion": "0.1",
  "sources": ["main.rede"],
  "capabilities": [
    { "id": "rede.console", "version": "0.1.0", "path": "capabilities/console" }
  ]
}
'@)
```

(`[IO.File]::WriteAllText` writes UTF-8 without a byte-order mark. Windows PowerShell's `Set-Content -Encoding utf8` would add one.)

## 2. Write your program

Create `main.rede` in any editor (VS Code saves UTF-8 without a byte-order mark), or start from this:

```powershell
[IO.File]::WriteAllText("$Sandbox\main.rede", @'
`My first Rede program. Text in backticks is a comment.`

Counter :: an Int that counts : context itself[5].

Say Hello :: operation when initialized?
    evaluate "Hello from my own file!" as Console Message.

Say More :: operation when initialized?
    evaluate "Two messages," as Console Message,
    evaluate "one operation." as Console Message.
'@)
```

**What language 0.1 can express and the compiler can compile today:**

| Construct | Example |
|---|---|
| Comment | `` `anything` `` |
| Context (evaluable state) with defaults | `Position :: a location by Int and Int : context x[-1], y[-1].` |
| Context whose primary value is the type itself | `Counter :: Int : context itself[5].` |
| Record (plain data inside contexts) | `Point :: Int, Int : record x, y.` and `Segment :: from one Point to another Point : context start, finish.` |
| Operation at startup | `Name :: operation when initialized? evaluate "text" as Console Message.` |
| Several statements | separate them with `,` and end with `.` |

Not yet possible: `Int` literals in statements (`evaluate 7 as Score` gives `RL1009`), your own operations taking parameters with logic, conditions, behaviors and compositions. The language defines these step by step in Rede.Language's `docs/language/`.

## 3. Check: diagnostics only

```powershell
& $RedeLang check; "exit code $LASTEXITCODE"
```
Expect `0 error(s), 0 warning(s)` and exit code 0. With no arguments, `rede-lang` uses `rede.project.json` in the current folder.

## 4. Analyze: the IR

```powershell
& $RedeLang analyze --emit-ir out\program.ir.json; "exit code $LASTEXITCODE"
```
This prints the analyzed program as a tree: capabilities, documents, your contexts with their effective defaults, operations with `when initialized`, and each `evaluate … as …`. It also writes the full IR as JSON:

```powershell
notepad out\program.ir.json
```
Things to look for: `"irVersion": 1`, `"isComplete": true`, symbol ids such as `"app:Say Hello"` and `"rede.console:Console Message"`, each declaration's `dependsOn`, and source locations.

> The `out` folder must exist: `rede-lang` 0.1.0 fails with an internal error (exit code 3) if it doesn't. Step 1 created it.

## 5. Compile: IR to bytecode

```powershell
& $Redec compile out\program.ir.json; "exit code $LASTEXITCODE"
```
Expect `Wrote out\program.redebc` and exit code 0.

## 6. Inspect the bytecode

```powershell
& $Redec dump out\program.redebc
```
For the program above:
```text
redebc 0 (IR 1, language 0.1)
capability rede.console@0.1.0
context rede.console:Console Message  ; capabilities/console/console.rede(4,1)
  field itself : String (primary) = ""
context app:Counter  ; main.rede(3,1)
  field itself : Int (primary) = 5
operation rede.console:Write Console Message (external)  ; capabilities/console/console.rede(7,1)
  parameter message : rede.console:Console Message
operation app:Say Hello  ; main.rede(5,1)
  when initialized
  body
    0000  push String "Hello from my own file!"  ; main.rede(6,14)
    0001  as rede.console:Console Message       ; main.rede(6,14)
    0002  evaluate                              ; main.rede(6,5)
operation app:Say More  ; main.rede(8,1)
  ...
```
Each operation body is a few stack instructions: push the string, turn it into a `Console Message` (`as`), then `evaluate` it. A runtime will select `Write Console Message` for that evaluation and call the console binding. The `; file(line,column)` comments come from the debug section.

The file itself is readable JSON (version 0 of the format, specified in `docs/bytecode.md`):
```powershell
notepad out\program.redebc
```

## 7. Checks worth doing

**Determinism:** the same IR always gives the same bytes.
```powershell
& $Redec compile out\program.ir.json -o out\again.redebc
(Get-FileHash out\program.redebc).Hash -eq (Get-FileHash out\again.redebc).Hash     # True
```

**Errors stop at analysis:** misspell `Console Message` as `Console message` in `main.rede`, then:
```powershell
& $RedeLang analyze --emit-ir out\broken.ir.json; "exit code $LASTEXITCODE"   # RL2008 at the name; exit code 1
& $Redec compile out\broken.ir.json; "exit code $LASTEXITCODE"                 # RC0003: the program is incomplete; exit code 1
```
`rede-lang` still writes the (partial) IR for editors, and `redec` refuses it. Undo the misspelling afterwards.

**Version check:**
```powershell
(Get-Content -Raw out\program.ir.json) -replace '"irVersion": 1', '"irVersion": 2' | & $Redec compile - ; "exit code $LASTEXITCODE"   # RC0002
```

**Without debug information,** the file is smaller and behaves the same:
```powershell
& $Redec compile out\program.ir.json -o out\nodebug.redebc --no-debug
(Get-Item out\program.redebc).Length; (Get-Item out\nodebug.redebc).Length
```

**Diagnostics as JSON** (what a host parses):
```powershell
& $Redec compile out\broken.ir.json --format json
```

## 8. As Reder: language server and IR in memory

Reder doesn't use files between the tools. It runs `rede-lang server --stdio` (JSON-RPC), sends the sources inline, keeps the returned IR in memory, and passes it to the compiler. `eng/reder-standin.ps1` does the same and reports each step:

```powershell
& "$Repos\Rede.Compiler\eng\reder-standin.ps1" -Project $Sandbox
```
Expect these steps: 1. read the project, 2. start the server (`initialize`), 3. `rede/analyze` (diagnostics, `IR complete: True`), 4. shutdown, 5. build (IR piped to `redec compile -` on stdin, written to `out\program.redebc`), and 6. the dump. With `-ShowIr` it prints the IR it received; with `-KeepIr` it saves it next to the bytecode.

**Oracle check:** the server route and the command-line route produce identical bytecode.
```powershell
& $RedeLang analyze --emit-ir out\cli.ir.json | Out-Null
& $Redec compile out\cli.ir.json -o out\cli.redebc
& "$Repos\Rede.Compiler\eng\reder-standin.ps1" -Project $Sandbox | Out-Null
(Get-FileHash out\cli.redebc).Hash -eq (Get-FileHash out\program.redebc).Hash      # True
```

Misspell `Console Message` again and rerun the script: step 3 shows `RL2008` with its line and column, and step 5 says *Build refused*. That's the behavior the Reder checklist expects (build disabled while the IR is incomplete).

## 9. Next: running it

Running the bytecode needs a target runtime, which Rede.Net is to provide (see `docs/handoffs/Rede.Net.md`). Once it exists, the last step will be along the lines of:
```powershell
rede-net run out\program.redebc      # Hello from my own file! / Two messages, / one operation.
```

## Troubleshooting

| Symptom | Cause |
|---|---|
| `redec` isn't recognized / not found | Build Rede.Compiler (step 0), or fix `$Redec`. |
| `rede-lang` reports `RL2008` for `Console Message` | The capability isn't in the project: check `capabilities` in `rede.project.json` and that `capabilities\console\rede.capability.json` exists. |
| `internal error: … DirectoryNotFoundException` from `rede-lang` | The `--emit-ir` folder doesn't exist; create it. |
| Odd characters or parse errors at the start of a file | It was saved with a byte-order mark; save it as UTF-8 without one. |
| Script blocked by execution policy | `Set-ExecutionPolicy -Scope Process Bypass` |
