# Test fixtures

- `hello-world/hello.ir.json`: the IR of Rede.Language's `tests/conformance/hello-world` case, produced from the Rede.Language repository root with:
  ```powershell
  dotnet run --project src/Rede.Language.Cli -- analyze --project tests/conformance/hello-world --emit-ir hello.ir.json
  ```
  Regenerate it the same way when the IR changes.
- `several-contexts/several-contexts.ir.json`, `input-contexts/input-contexts.ir.json` and `num-values/num-values.ir.json`: the same for the case of the same name in `tests/conformance`.
- `hello-world/hello.redebc`, `hello-world/hello.listing.txt`, `several-contexts/several-contexts.listing.txt`, `input-contexts/input-contexts.redebc`, `input-contexts/input-contexts.listing.txt`, `num-values/num-values.redebc`, `num-values/num-values.listing.txt`: golden output. After an intended change to the output, regenerate them with `REDE_UPDATE_GOLDEN=1` set and review the diff:
  ```powershell
  $env:REDE_UPDATE_GOLDEN = "1"; dotnet test --solution Rede.Compiler.slnx; Remove-Item Env:REDE_UPDATE_GOLDEN
  ```

Fixtures are compared byte for byte; `.gitattributes` keeps git from converting their line endings.
