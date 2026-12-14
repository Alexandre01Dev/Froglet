# Canon examples and resource lifetimes

Use a CLI built from this checkout. Install the matching local Canon packages before
running the projects, or use the integration tests below, which build frogsys locally.

| Working directory | Command | What to check |
| --- | --- | --- |
| `Examples/canon/lines` | `frog run -- --json --top 1 sample` | The leading extension only. Table totals include every matching file. |
| `Examples/canon/concurrent` | `frog run` | Durations use `5ms` and `n * 5ms` directly. The deadline produces a timeout. |
| `Examples/canon/crypto` | `frog run` | The right password succeeds. The altered header, archive and webhook fail authentication. |
| `Examples/Froglet/ecs` | `frog run sparse.flet --vm` | Two packed labels, one original survivor and zero labels after cleanup. |
| Repository root | `frog run Examples/modular/resources/main.flet` | A grouped `using` unwinds in reverse order even on partial acquisition. |

`lines` counts bytes in 8192-byte chunks. A late zero byte discards the whole file.
A stat or read failure logs the path and preserves the other counts. A partial report
uses `writeOutLine` before exiting with status 1.

`first` and `withTimeout` resolve once and release their timer and completion references.
Work already submitted may continue. Wait for `settleAll` when every outcome matters.

The password example stores the salt and cost with the hash. It uses a fresh 16-byte salt
and 600,000 PBKDF2-HMAC-SHA256 iterations following the
[OWASP work factor guidance](https://cheatsheetseries.owasp.org/cheatsheets/Password_Storage_Cheat_Sheet.html#pbkdf2).
`sealMessage` generates a random 12-byte nonce and returns it alongside the ciphertext and tag.
The caller supplies the same cipher, key and authenticated header to `openMessage`.
The demo creates new signing and webhook keys on each run. Real services need key management
and rotation. These byte lists do not guarantee secure erasure.

For sparse storage and independent queries, see the [ECS example](../Examples/Froglet/ecs/README.md).
The `component`, `system` and `query` declarations come from the
[declarative package](../Examples/Froglet/ecs/core-ecs/froglet-package.json).

Run the tests from the repository root with .NET, Cargo and Clang installed.

```powershell
dotnet test Tests/Froglet.Tests --filter "FullyQualifiedName`CanonExampleTests.AnExampleFolder|FullyQualifiedName`CanonExampleTests.Lines_|FullyQualifiedName`ModularTests|FullyQualifiedName`EcsPackageTests"
```
