# Rede.Compiler: hand-off from Reder

What Reder needs from Rede.Compiler to use `redec` as an installed tool, the way an end user's Reder would. Written in Reder (`.dev/Handoffs/Rede.Compiler.md`) on 2026-12-22, for the Hello World end-to-end milestone. Copy it into Rede.Compiler and keep it current there.

## How Reder will use the compiler

- **As an installed tool, never as a project reference.** Reder doesn't reference `Rede.Compiler` or `Rede.Compiler.Contracts`, and doesn't assume a local checkout or build. It finds `redec` in an installed, per-version folder, as it finds `rede-lang`.
- **Installed with the language.** The user picks a Rede *language version* (today only `0.1`). Reder treats "the language is installed" as "a `rede-lang` that supports that language version **and** a `redec` that accepts that `rede-lang`'s `irVersion` are both installed". Reder will install both together; a user installing by hand installs both. The user never sees tool versions.
- **Invocation:** Reder holds the IR from `rede/analyze` in memory and pipes it in:
  ```
  redec compile - -o -                                        --format json   # the compile check after each clean analysis; output discarded
  redec compile - -o <project>/.reder/build/<Name>.redebc     --format json   # on Run
  ```
  Reder reads the JSON diagnostics from stderr and the exit code (0, 1, 2), and shows diagnostics that have a location (such as `RC0006`) as squiggles in the editor. Reder only pipes the IR; it doesn't fall back to a file.
- **Selection:** Reder picks the highest installed `redec` whose `version --json` lists the IR version that the chosen `rede-lang` reports. It checks the result's `bytecodeVersion` against what the chosen runtime accepts (see the Rede.Net hand-off).

## What's missing today

| # | Need | Today |
|---|---|---|
| 1 | **Packaging per platform:** `redec-<version>-<rid>.zip` (Windows) or `.tar.gz`, holding only the executable (Native AOT, as `PublishAot` is already set), plus a `-NoAot` self-contained single-file fallback. Mirror Rede.Language's `eng/publish.ps1`. | Only a Debug build under `src/Rede.Compiler.Cli/bin`. |
| 2 | **Install location:** `%LOCALAPPDATA%\Rede\toolchains\redec\<version>\redec.exe` (other OSes: `~/.local/share/rede/toolchains/redec/<version>/`), beside `toolchains\rede-lang\`. Never overwrite another version. | None. |
| 3 | **A local installer (agreed, and needed first: Reder's R016 starts with it)** for development now and for Reder later, like Rede.Language's `eng/install-local.ps1`: publish, package, install into the folder above, check `version --json`, and write a local `release-index.json` with `file:` URLs and SHA-256 hashes. | None. |
| 4 | **A release index** in the same shape as `rede-lang`'s (`schemaVersion`, `releases[]` with `version`, `assets.{rid}.{url, sha256, format}`), plus the compiler's facts: `irVersions` (accepted) and `bytecodeVersion` (produced). Reder reads it to choose and verify a download. | None. |
| 5 | **A release workflow** on a tag (`v0.1.0`): build per RID, package, index, GitHub release. | None. |
| 6 | **`version --json` as a documented, stable contract.** It already prints `toolVersion`, `bytecodeVersion` and `irVersions`. Document it in the README as a contract Reder relies on, and keep the field names. | Exists, but isn't documented as a contract. |
| 7 | **`--format json` diagnostics as a documented contract:** the shape (`code`, `severity`, `message`, `symbol`, `location` with 1-based lines and UTF-16 columns, as in the IR), which stream it is written to, and that it stays additive. Reder shows these with source locations. | Exists (`DiagnosticJson`), but isn't documented as a contract. |
| 8 | **stdin rules:** UTF-8, and a leading byte-order mark is tolerated, as `rede-lang` tolerates one. | Unconfirmed. |

**Status (Rede.Compiler, 2026-12-23):** 1 to 4 are done (`eng/publish.ps1`, `eng/install-local.ps1`, `eng/update-release-index.ps1`), and 6 to 8 are documented in the README under "Contracts for hosts" and covered by tests. 8 already worked. 5, the release workflow, waits until January 2027, when CI credits are available again.

## Verification Reder will run

- Delete `toolchains\redec`, install from the local index, and check that `version --json` matches the index entry.
- Corrupt the zip or its hash: Reder refuses to install.
- Pipe hello world's IR from `rede-lang server` into the installed `redec`. The bytes equal those of `redec compile` on the CLI's `--emit-ir` output (the oracle check in `docs/walkthrough-source-to-bytecode.md`).
- Incomplete IR gives `RC0003`, and an unknown IR version gives `RC0002`, as JSON on stderr with exit code 1.

## Open

- Whether one "Rede toolchain" release should carry both `rede-lang` and `redec`, or each keeps its own index (assumed above). Reder can work with either, as long as each tool reports its versions through `version --json`.
