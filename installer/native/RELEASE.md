# Automatic publication of 0.0.2-c

The Forgejo job on `release/native-v0.0.2-c` waits for verified external archives. This
branch is for release maintainers. Changes to other versions, comments, and ordinary
source pushes leave the public channels untouched. No manual tag is needed.

1. Use the same CLI sources for all platforms. Build and test the Windows x64, macOS
   ARM64, macOS x64 and Linux ARM64 archives. Each must contain its matching `VERSION`,
   CLI and runtime. See `package.py`, `build-portable.sh` and `portable.py`.
2. Push each tested archive to `archives/frog-0.0.2-c-<rid>` with the filename expected
   by `made-elsewhere.sh`. Record the version, RID, source commit and SHA-256 in
   `installer/native/archives.txt`. Push the archive branches before the manifest.
3. Push the updated manifest as the tip of `release/native-v0.0.2-c`. The final change
   to the 0.0.2-c entries starts the full job. The runner needs the existing native
   toolchain and HTTPS access to nodejs.org. The npm step checks the pinned Node.js
   archive against its SHA-256 and uses its bundled npm in a temporary directory.
   The job compiles Linux x64 and verifies the installed CLI,
   example diagnostics and completions, source parity, checksums and package metadata.
4. Forgejo builds the npm tarball from the five binaries and checks the immutable
   objects on get.froglet.run before promoting the public channels. The final readback
   includes `froglet.tgz` and `native.txt`. A failed job can be retried on the same
   commit. Check the last readback if an upload was interrupted during promotion.

The manual `frog-native-v<version>` tag path remains available for releases. Do not
also tag a version already published by the automatic job. No npm registry is used.
