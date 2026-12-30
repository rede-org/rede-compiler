# Walkthrough: your own `.rede` file to a run, by hand

You take the place of a host, the program that runs the tools for its user (Reder is one example): you write a Rede program, analyze it with `rede-lang`, compile the IR with `redec`, inspect what each step produced, and run the result with `rede-net`. Steps 1 to 8 use the command-line tools one at a time. Step 9 does it the way a host can (the language server, with the IR passed in memory) using a script, and checks that both routes give identical bytecode.

Commands are Windows PowerShell (5.1 or 7). They assume your repositories are in `$HOME\Repos`; adjust the first block if not.

---

## 0. Prerequisites (once)

```powershell
$Repos    = "$HOME\Repos"
$RedeLang = "$env:LOCALAPPDATA\Rede\toolchains\rede-lang\0.1.0\rede-lang.exe"
$Redec    = "$Repos\Rede.Compiler\src\Rede.Compiler.Cli\bin\Debug\net11.0\redec.exe"
$RedeNet  = "$env:LOCALAPPDATA\Rede\runtimes\rede.net\0.1.0\rede-net.exe"
$Console  = "$env:LOCALAPPDATA\Rede\bindings\rede.net.console\0.1.0"
```

1. **rede-lang**, installed in the Rede toolchain folder:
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
   & $Redec version                  # redec 0.2.0 (<commit>) (bytecode 0, IR 1)
   ```
3. **rede-net** and its console binding, for step 8, installed from Rede.Net:
   ```powershell
   Push-Location "$Repos\Rede.Net"; ./eng/install-local.ps1; Pop-Location
   & $RedeNet version                # rede-net 0.1.0
   ```
4. If PowerShell refuses to run `.ps1` scripts, allow them for this window only:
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
  "languageVersion": "0.1.0",
  "sources": ["main.rede"],
  "capabilities": [
    { "id": "rede.console", "version": "0.1.0", "path": "capabilities/console" }
  ]
}
'@)
```

Language versions have three parts. Two are still read, so `0.1` means `0.1.0`.

(`[IO.File]::WriteAllText` writes UTF-8 without a byte-order mark. Windows PowerShell's `Set-Content -Encoding utf8` would add one.)

## 2. Write your program

Create `main.rede` in any editor (VS Code saves UTF-8 without a byte-order mark), or start from this:

```powershell
[IO.File]::WriteAllText("$Sandbox\main.rede", @'
`My first Rede program. Text in backticks is a comment.`

Counter :: a Num that counts : context itself[5].

Note :: a String of text : context.

Say Hello :: operation when initialized?
    evaluate "Hello from my own file!" as Console Message.

Say More :: operation when initialized?
    evaluate "Two messages," as Console Message,
    evaluate "one operation." as Console Message,
    evaluate "Anything" as Note.

Reply :: answers a Note : operation <note>?
    evaluate "A note was evaluated." as Console Message.
'@)
```

**Constructs you can try:**

| Construct | Example |
|---|---|
| Comment | `` `anything` `` |
| Context (evaluable state) with defaults | `Position :: a location by Num and Num : context x[-1], y[-1].` |
| Context whose primary value is the type itself | `Counter :: Num : context itself[5].` |
| Record (plain data inside contexts) | `Point :: Num, Num : record x, y.` and `Segment :: from one Point to another Point : context start, finish.` |
| Operation at startup | `Name :: operation when initialized? evaluate "text" as Console Message.` |
| Operation that occurs when a context is evaluated | `Reply :: answers a Note : operation <note>? evaluate "text" as Console Message.` |
| Several contexts evaluated together | `evaluate <"Hi" as Console Message, "Ada" as Note>` performs an operation that requires both, such as `operation <note, greeting>`. |
| An operation evaluating a context it was given | `Repeat :: Console Message with Note : operation <text, note>? evaluate text.` evaluates the message it received. |
| Several statements | separate them with `,` and end with `.` |

These are all in language 0.1.0. Language 0.2.0 adds more, which [step 10](#10-language-020) tries.

The [feature map](../Features/FeatureMap.html) has the full list, including what isn't supported yet. `redec` refuses anything it doesn't support with `RC0006`.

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
Things to look for: `"irVersion": 1`, `"isComplete": true`, symbol ids such as `"$app:Say Hello"` and `"rede.console:Console Message"`, each declaration's `dependsOn`, and source locations.

> If `rede-lang` stops with `internal error: … DirectoryNotFoundException`, it was installed before 2026-12-24 and doesn't create a missing `out` folder. Reinstall it (step 0).

## 5. Compile: IR to bytecode

```powershell
& $Redec compile out\program.ir.json; "exit code $LASTEXITCODE"
```
Expect `Wrote out\program.redebc` and exit code 0.

## 6. Inspect the bytecode

```powershell
& $Redec dump out\program.redebc
```
For the program above (shortened):
```text
redebc 0 (IR 1, language 0.1.0)
capability rede.console@0.1.0
context rede.console:Console Message  ; capabilities/console/console.rede(4,1)
  field itself : String (primary) = ""
context $app:Counter  ; main.rede(3,1)
  field itself : Num (primary) = 5
…
operation $app:Say Hello  ; main.rede(7,1)
  when initialized
  body
    0000  push String "Hello from my own file!"  ; main.rede(8,14)
    0001  as rede.console:Console Message       ; main.rede(8,14)
    0002  evaluate                              ; main.rede(8,5)
operation rede.console:Write Console Message (external)  ; capabilities/console/console.rede(7,1)
  parameter message : rede.console:Console Message
operation $app:Reply  ; main.rede(15,1)
  parameter note : $app:Note
  body
    0000  push String "A note was evaluated."   ; main.rede(16,14)
    0001  as rede.console:Console Message       ; main.rede(16,14)
    0002  evaluate                              ; main.rede(16,5)
```
Each operation body is a few stack instructions: push the string, turn it into a `Console Message` (`as`), then `evaluate` it. A runtime selects `Write Console Message` for that evaluation and calls the console binding. `Reply` has a parameter instead of `when initialized`, so it occurs when a `Note` is evaluated. The `; file(line,column)` comments come from the debug section.

The file itself is readable JSON (version 0 of the format, specified in [Bytecode.md](Bytecode.md)):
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

## 8. Run it

```powershell
& $RedeNet run out\program.redebc $Console; "exit code $LASTEXITCODE"
```
The last argument is the folder of the binding that performs the console capability's operations. Expect exit code 0 and:
```text
Two messages,
one operation.
A note was evaluated.
Hello from my own file!
```
`Say More` comes before `Say Hello` although the file has them the other way round. The language leaves that order unspecified, and the compiler [chooses it](../Features/L005_OperationOrdering.html) from the operations' ids.

Add `--trace` to see each operation occur and what caused it. Leave out `$Console`, and the run stops with an error that names the operation without a binding.

## 9. As a host: language server and IR in memory

A host doesn't need files between the tools. It can run `rede-lang server --stdio` (JSON-RPC), send the sources inline, keep the returned IR in memory, and pass it to the compiler, as Reder does. `eng/host-standin.ps1` does the same and reports each step:

```powershell
& "$Repos\Rede.Compiler\eng\host-standin.ps1" -Project $Sandbox
```
Expect these steps: 1. read the project, 2. start the server (`initialize`), 3. `rede/analyze` (diagnostics, `IR complete: True`), 4. shutdown, 5. build (IR piped to `redec compile -` on stdin, written to `out\program.redebc`), and 6. the dump. With `-ShowIr` it prints the IR it received; with `-KeepIr` it saves it next to the bytecode.

**Oracle check:** the server route and the command-line route produce identical bytecode.
```powershell
& $RedeLang analyze --emit-ir out\cli.ir.json | Out-Null
& $Redec compile out\cli.ir.json -o out\cli.redebc
& "$Repos\Rede.Compiler\eng\host-standin.ps1" -Project $Sandbox | Out-Null
(Get-FileHash out\cli.redebc).Hash -eq (Get-FileHash out\program.redebc).Hash      # True
```

Misspell `Console Message` again and rerun the script: step 3 shows `RL2008` with its line and column, and step 5 says *Build refused*. A program with errors is never built.

## 10. Language 0.2.0

Language 0.2.0 adds data that operations read, change and calculate with. This step needs a `rede-lang` that supports it. If `check` below refuses `"languageVersion": "0.2.0"`, install a newer one (step 0). The step stops before running, because `rede-net` 0.1.0 doesn't know the new instructions.

```powershell
(Get-Content -Raw rede.project.json) -replace '"languageVersion": "0.1.0"', '"languageVersion": "0.2.0"' |
    ForEach-Object { [IO.File]::WriteAllText("$Sandbox\rede.project.json", $_) }

[IO.File]::WriteAllText("$Sandbox\main.rede", @'
Order :: a Num of items, a Num for the price of each and a Num for the total : context
    quantity, price, total.

Total Order :: works out the total of an Order : operation <order>?
    order(total) is order(quantity) * order(price).

Start :: operation when initialized?
    evaluate order is Order [quantity[3], price[5]],
    evaluate "\(order(quantity)) items cost \(order(total))." as Console Message.
'@)

& $RedeLang check
& $RedeLang analyze --emit-ir out\program.ir.json | Out-Null
& $Redec compile out\program.ir.json
& $Redec dump out\program.redebc
```

`Total Order` compiles to this, without the source locations:
```text
operation $app:Total Order
  parameter order : $app:Order
  body
    0000  input order
    0001  read quantity
    0002  input order
    0003  read price
    0004  multiply Num
    0005  change order(total)
```
`Start` names its `Order` and evaluates it. `Total Order` then changes that same instance, so `Start` can read the total from it afterwards. A runtime that supports 0.2.0 prints `3 items cost 15.`

| Construct | Example |
|---|---|
| Reading data | `segment(start)(x)` |
| Arithmetic | `price * 2 + 0.5`, and `score + 1` for a context that is itself a `Num` |
| Text with values | `"Total: \(order(total))"` |
| Conditions | `Count Down :: a Count : operation <count> when count > 0?` |
| Changing data | `order(total) is 5` |
| New instances and names | `evaluate order is Order [price[5]]` |
| Contexts given at startup | `Greet :: operation <settings> when initialized?` |

## Troubleshooting

| Symptom | Cause |
|---|---|
| `redec` isn't recognized / not found | Build Rede.Compiler (step 0), or fix `$Redec`. |
| `rede-lang` reports `RL2008` for `Console Message` | The capability isn't in the project: check `capabilities` in `rede.project.json` and that `capabilities\console\rede.capability.json` exists. |
| `rede-lang` or `rede-net` refuses language version `0.1.0`, or `rede-lang` reports `0.1` | It is from before language versions had three parts. Reinstall it (step 0). |
| `RC0006` from `redec` for a program that `rede-lang` accepts | The compiler doesn't support that construct yet. The [feature map](../Features/FeatureMap.html) lists what it supports. |
| Odd characters or parse errors at the start of a file | It was saved with a byte-order mark; save it as UTF-8 without one. |
| Script blocked by execution policy | `Set-ExecutionPolicy -Scope Process Bypass` |
