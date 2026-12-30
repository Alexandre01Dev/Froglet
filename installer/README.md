# Installing frog

> Use release/build-release.sh with FROG, FLETVM and a new output directory. Review local install options before use. See [native branch instructions](../HANDOVER-native.md) first.

## Native local distribution

Use a fresh prefix and an archive made for this host. The scripts reject an existing installation.
The native archive bundles frog, FletVm and its two companions, runtime sources, AI files and licences.
Run these commands from the repository root with absolute paths to both native executables.

```bash
folder=$(mktemp -d)
FROG=/absolute/frog FLETVM=/absolute/fletvm bash installer/release/build-release.sh "$folder/dist"
(cd "$folder/dist" && shasum -a 256 -c ./*.sha256)
FROG_HOME="$folder/prefix" sh installer/frog/install.sh --from "$folder"/dist/frog-*.tar.gz --no-registry --no-modify-path --yes
"$folder/prefix/bin/frog" --version
```

For Windows use the matching zip with install.ps1. The packaging script accepts --vsix FILE and local
--froglight RID=FILE, --froglight-lib RID=FILE and --project-window RID=DIRECTORY payloads.
The previous cross-build, managed language server and publication procedures are at aa94f6bcfba4.
The manifest is local. No tag or published release is created by the script.
Use the native executable directly for lsp, mcp and debug.
