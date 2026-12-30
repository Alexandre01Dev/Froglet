# Homebrew tap for frog

> The formula needs a matching native archive with VM companion libraries. No tap is published by this branch. See [native branch instructions](../../HANDOVER-native.md) first.

`frog.rb.in` is the template of the formula; `installer/release/build-release.sh` fills in the version and the
checksums of a release and writes `frog.rb` beside the release's files. The tap is the forge repository
`alexandre/homebrew-frog`, which holds `Formula/frog.rb`.

The formula installs `frog` and the standalone language server `froglet-lsp` (both embed the .NET runtime), for
macOS (Apple Silicon, Intel) and Linux (x64, arm64). The VS Code extension and the registry come after:
`frog setup --only vscode,registry`. Homebrew updates frog (`brew upgrade frog`); `frog update --self` refuses a
Homebrew install and says so.

## Using it

```sh
brew tap alexandre/frog ssh://git@192.168.0.78/alexandre/homebrew-frog.git
export HOMEBREW_FROG_DOWNLOAD_TOKEN=<Forgejo token>   # while the forge asks for one
brew install alexandre/frog/frog
```

## Updating it for a release

After `installer/release/publish-release.ps1`:

```sh
bash installer/homebrew/update-tap.sh artifacts/release/<version>/frog.rb
```

## Creating the tap (once)

The repository is created with the forge's API, with the token of the PC (`write:repository` and `write:user`), then
given to the `agents` account like the other repositories:

```powershell
$t = (Get-Content -Raw "$env:USERPROFILE\.config\forgejo\token").Trim()
$h = @{ Authorization = "token $t" }
Invoke-RestMethod -Method Post -Uri https://forge.home.taillet.net/api/v1/user/repos -Headers $h -ContentType application/json -Body '{"name":"homebrew-frog","private":true,"description":"Homebrew tap: frog, the Froglet command-line tool"}'
Invoke-RestMethod -Method Put -Uri https://forge.home.taillet.net/api/v1/repos/alexandre/homebrew-frog/collaborators/agents -Headers $h -ContentType application/json -Body '{"permission":"write"}'
```

## Limits

- The forge sits behind an authenticating proxy: outside the LAN, and without a token, neither the tap nor the
  downloads are reachable. The formula sends `HOMEBREW_FROG_DOWNLOAD_TOKEN` to the forge when it is set.
- The release's macOS programs are built off a Mac and are not signed; the formula signs them ad hoc on install, which
  Apple Silicon accepts for a program the user installed. Distributing to others without that step needs a Developer
  ID certificate and notarization (`codesign --options runtime`, `xcrun notarytool`).
