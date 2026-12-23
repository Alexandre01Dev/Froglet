# Package managers that a project plugs in

Status: a proposal, for the author to decide. Nothing here is written yet; what works today is in
[foreign-packages.md](../froglet/foreign-packages.md). Asked for on 2026-12-23: no manager is there until the project adds it, a command does it, one
command adds all of them, a registry that frog does not know can be added by hand, a missing library makes frog ask where to look, and
a project can be taken from GitHub or any other forge.

## What changes for who writes a program

A project says which package managers it uses, as it says which languages it speaks:

```froglet
project pond {
    registries {
        rust   = "crates.io"
        python = "pypi.org"
        work   = "https://maven.example.com/releases" { kind = java }
    }
    dependencies {
        "rust:regex" = "1.13"
        "work:com.example:tides" = "2.0"
        "rust:lily" = "github:frogs/lily@v1.2.0"
    }
}
```

`registries` exists already, for Froglet's own packages ([PACKAGES.md](../PACKAGES.md#private-libraries)): this gives it the other languages' too.

| You type | It does |
|---|---|
| `frog registry list` | the managers frog knows, those this project uses, and whether the tool each needs is on the machine |
| `frog registry add rust` | adds crates.io: one line of `project.pad`. `python`, `java`, `csharp`, `npm`; the names people know work too: `cargo`, `pip`, `maven`, `nuget` |
| `frog registry add all` | adds every manager frog knows |
| `frog registry add work https://maven.example.com/releases --kind java` | adds one that frog does not know: a name, an address, and how it speaks |
| `frog registry remove rust` | takes it out; refused while a dependency comes from it, and says which |

`frog add rust regex` in a project without Rust's manager asks, once:

```text
$ frog add rust regex
This project takes no packages from crates.io yet. Add crates.io to project.pad, then regex? [y/N]
```

`-y` (or `--yes`) answers yes before it is asked: `frog add rust regex -y` adds crates.io, then regex, and stops for nothing, which is what a script needs.
One thing it never accepts: a package that must run its own code to be installed. That one is named, `--allow-build regex`, with or without `-y`. In a
script without `-y`, a question is an error that says what to add to the command.

## When a library is missing

```text
$ frog run main.flet
error FLET1733: this project has no `regex` for Rust.
  --> main.flet:1:13
Look for `regex` on crates.io? [y/N] y
  regex  1.13.2  1.6 billion downloads  An implementation of regular expressions for Rust.
Add it? [y/N]
```

- It asks only when a person is at the terminal, and nothing goes on the network before the first yes.
- Everywhere else (the editor, a script, an agent, a continuous build) the error ends with the command, `frog add rust regex`, and frog does not wait.
- The name that is looked for is the one the program wrote, and the person sees what was found before it is added: a name one letter away from a
  known package is said to be one. A yes to one library is not a yes to the next.
- For a file of the project that is missing, the nearest name of the folder comes first, as today.

## From a repository

The short form or the link, pasted as the browser shows it, mean the same:

```text
frog add github:frogs/lily
frog add https://github.com/frogs/lily
frog add https://github.com/frogs/lily/releases/tag/v1.2.0
```

frog looks at the root of the repository and says what it found: a `project.pad` is a Froglet project, a `Cargo.toml` a Rust one, and so on by the table
below. With more than one, it asks which, or the language is written, `frog add rust github:frogs/lily`. The link of a page
that is not a repository is an error that says so; it is never downloaded.

`frog add github:frogs/lily@v1.2.0` takes a Froglet project today. For the other languages:

| You type | What must be at the root of the repository |
|---|---|
| `frog add rust github:frogs/lily@v1.2.0` | a `Cargo.toml` with a library |
| `frog add python github:frogs/lily@v1.2.0` | a `pyproject.toml`; making it a package runs its code, so `--allow-build lily` is asked for, as today |
| `frog add java github:frogs/lily@v1.2.0` | refused at first: building it means running its Maven or Gradle files. A `.jar` of its releases can be named |
| `frog add csharp github:frogs/lily@v1.2.0` | a `.csproj`; its build runs code too, so the same question is asked |
| `frog add c github:frogs/lily@v1.2.0` | headers and their `.c` files, which frog compiles as those of the project |

`gitlab:`, `codeberg:` and `git+https://…`, `git+ssh://…` work the same. Without `@…`, frog takes the newest version tag and writes it. A branch is
refused, since it moves: a tag or a commit, and `frog.lock` holds the commit and the hash of the files. git runs with no hook, no submodule
and no prompt, as it does for Froglet's packages.

## A manager that frog does not know at all

A registry by hand speaks one of the ways frog knows: `rust` (cargo's index), `python` (PyPI's simple pages), `java` (a Maven repository), `csharp`
(NuGet 3), `npm`, `froglet`. That covers companies' registries (Artifactory, Nexus, GitHub Packages, GitLab) and mirrors.

A manager with a way of its own (Conan, vcpkg, LuaRocks) needs code. It would be a Froglet package that answers four questions (search, versions, the files of a
version with their hashes, what it needs), and never writes in the project: frog checks the hashes and unpacks. **This is a second step**: it runs code
of somebody else when a package is added, so it needs a permission of its own, and a review of its security.

## What it costs

- One more line for the first package of each language. The question of `frog add` writes it, so nobody types it.
- A project that has `"rust:regex"` today and no `registries` is refused after the change, with the command that repairs it. No version with
  these packages is out yet, so nobody is broken.
- The addresses of `FROG_CRATES_URL` and the like stay for tests; a mirror of a company moves to `project.pad`, where the whole team has it.

## Other ways that were weighed

| Way | Why not |
|---|---|
| Every manager is on, as today | the author wants the project to say where its code comes from; it is also what an audit reads |
| Plugged in for the machine, not the project | a colleague who takes the project would not have them, and the project would not say it |
| Each manager is a package to install first | nothing works before a download, for four managers everybody expects; kept for those that frog does not know |

## In what order

1. `registries` for the five known ways, `frog registry list, add, remove, add all`, and the question of `frog add`.
2. The question for a missing library, in a terminal.
3. `github:` and the others for Rust, C and Froglet; then Python and C#, whose build runs code.
4. npm, once TypeScript or JavaScript is called from Froglet.
5. Managers written as packages.

## To decide

1. **Where it is written**: `registries { rust = "crates.io" }` in `project.pad` (recommended), or a list, `managers rust, python`.
2. **The question for a missing library**: in `frog run` and `frog check` (recommended), or in `frog add` only.
3. **A repository without a tag**: the newest version tag (recommended), or always ask for one.
