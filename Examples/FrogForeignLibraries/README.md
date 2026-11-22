# Foreign libraries for your platform

`frog` brings native libraries onto the machine it runs on, for that machine's platform only, and `extern` calls
them the same way on the VM, the IL tier and native C. This sample shows three of the five kinds
(see [Docs/PACKAGES.md](../../Docs/PACKAGES.md#libraries-for-your-platform-worked-examples) for all of them):

| Folder | What it is | How it reaches the app |
|--------|------------|------------------------|
| `fnv/` | a small C library (FNV-1a), written for the sample | `native fnv source csrc fnv1a.c`: built from source by `frog add` |
| `stats/` | a header-only C++ library (`shim/ministats.hpp`) behind an `extern "C"` shim | `native stats source shim shim.cpp`: built with clang++ (`-std=c++20`, libc++); C++ exceptions are caught by frog's `froglet_boundary.hpp` and come back as Froglet errors |
| `adler/` | the source of a "prebuilt" Adler-32 library | the script compiles it as a CI would and serves it on localhost; the app's manifest pins it: `native adler <platform> <url> sha256:<hex>` |
| `app/` | the application | `frog add fnv stats`, then `frog run` on each tier |

```bash
Examples/FrogForeignLibraries/run-sample.sh
```

It prints what `frog add` built and downloaded, the licence and upstream of each package (`frog list` too), the same
number from the VM, native C and the IL tier, and:

```text
caught STATS_INVALID: the C++ library refused its argument
```

Everything happens in a temporary folder with its own `FROG_HOME`; nothing reaches the network beyond localhost.
