<p align="center">
  <a href="https://froglet.run/en/">
    <picture>
      <source media="(prefers-color-scheme: dark)" srcset=".github/readme/banner-dark.svg">
      <img src=".github/readme/banner-light.svg" width="100%" alt="Froglet. It is time to reinvent the wheel. A green frog pushes a wheel with eight sides.">
    </picture>
  </a>
</p>

<p align="center">
  <b>Froglet is a programming language that checks your code before it runs,<br>with types where you want them.</b>
</p>

<p align="center">
  <a href="https://froglet.run/en/">Website</a> &nbsp;·&nbsp;
  <a href="https://froglet.run/en/web/playground">Try it in your browser</a> &nbsp;·&nbsp;
  <a href="https://froglet.run/en/book/">The book</a>
</p>

<p align="center">
  <img src=".github/readme/program.svg" width="600" alt="A Froglet program, weather.flet: a frog plans its day for sun, rain or storm. For 12 mm of rain, it prints: 12 mm, a good bath. The same program is below, as text.">
</p>

Take the `.Storm` line away, and Froglet stops you before the program starts: `missing: Storm`.

<details>
<summary>Copy this program</summary>

```froglet run
enum Weather { Sun, Rain(Int), Storm }

fun plan(weather: Weather): String {
    return match (weather) {
        .Sun => "a nap on a lily pad",
        .Rain(mm) => "${mm} mm, a good bath",
        .Storm => "under a leaf",
    };
}

print(plan(Weather.Rain(12)));
```

It prints:

```output
12 mm, a good bath
```

</details>

## Your first program, in five steps

### <img src=".github/readme/step-1.svg" width="44" align="center" alt="1."> What you need

A Mac or a Linux computer, and a terminal. On Windows, take the command from the
[install page](https://froglet.run/en/install), then come back for step 3.

### <img src=".github/readme/step-2.svg" width="44" align="center" alt="2."> Get frog

`frog` is the one command of Froglet. Paste these two lines in your terminal:

```sh
curl -fsSL https://get.froglet.run/install.sh | sh
export PATH="$HOME/.frog/native/bin:$PATH"
```

The second line lasts until you close the terminal. Add it to your shell profile to keep it.

### <img src=".github/readme/step-3.svg" width="44" align="center" alt="3."> Write your first program

Make a file named `hello.flet`, with this line in it:

```froglet run
print("Lily jumps", 3, "times.")
```

### <img src=".github/readme/step-4.svg" width="44" align="center" alt="4."> Run it

In the same folder:

```sh
frog run --vm hello.flet
```

Froglet answers:

```output
Lily jumps 3 times.
```

`--vm` means that you need no C compiler. If you have Clang, leave it out: `frog` then makes a native program.

### <img src=".github/readme/step-5.svg" width="44" align="center" alt="5."> Go further

Change the 3, run it again, then pick a path:

- [Learn the language](https://froglet.run/en/book/), one short chapter at a time
- [Make a web page](https://froglet.run/en/notes/web-page) with a button that counts
- [Use your Python, Rust, Java or C code](https://froglet.run/en/ffi/) from Froglet
- [Let your AI write Froglet](https://froglet.run/en/tools/for-ai-agents), with `frog` to correct it

Froglet is young: this is version 0.0.1, and it is experimental. Begin with something small.

## Say hello

Something broke, or you have an idea? [Open an issue](../../issues). Froglet's code does not take outside changes for now,
but words, reports and ideas are welcome: [how to help](CONTRIBUTING.md).

To read or build the sources, start with [this page](Docs/BUILDING.md).

## License

- **The tools**, such as the compiler and `frog`: [MPL-2.0](LICENSE-MPL).
- **What ends up in your programs or runs them**, the examples and the documentation: [MIT](LICENSE-MIT) or
  [Apache-2.0](LICENSE-APACHE), at your option.
- **The packages in `Packages/lilyframe`** follow [LilyFrame's terms](Packages/lilyframe/README.md#licences), and
  third-party parts keep their own licences.

[LICENSE](LICENSE) says which folder is under which licence.

<br>

<p align="center">
  <img src=".github/readme/star.svg" width="150" alt="The frog of Froglet holds out a yellow star">
</p>

<p align="center">
  <b>Do you like the frog?</b><br>
  <a href="../../stargazers">Give it a star</a>. It helps other people find the pond.
</p>

<p align="center"><sub>Froglet is created by <a href="https://froglet.run/en/author">Alexandre Taillet</a>.</sub></p>
