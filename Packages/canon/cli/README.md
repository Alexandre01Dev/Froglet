# canon.cli

Command-line arguments: declare flags, options, positional arguments and sub-commands, then parse the words
`canon.process.args()` gives. The help is generated from the declarations.

Accepted forms: `--name`, `--name value`, `--name=value`, `-n`, `-n value`, `-nvalue`, grouped flags (`-vq`), and
`--` after which every word is positional.

```froglet
import canon.cli.{Cli, Matches, describeError, isHelp};
import canon.text.{lines};

var cli = Cli("lines", "Counts lines by extension");
cli.flag("verbose", "v", "say what is read");
cli.option("depth", "d", "how deep to go", "N", "8");
cli.positional("folder", "where to look", false);

// A program gives cli.parse(canon.process.args()), and on an error writes describeError(error) to the standard
// error and exits with canon.process.exit(if (isHelp(error)) 0 else 2). Here, three command lines:
for (words in [["-vd3", "src"], ["--depth=x"], ["--help"]]) {
    match (cli.parse(words)) {
        Ok(found) => print(found.positional("folder") ?? ".", found.flag("verbose"), found.intValue("depth", 8)),
        Err(error) => print(if (isHelp(error)) "help:" else "error:", lines(describeError(error))[0])
    }
}
```

```output
src true Ok(3)
. false Err(InvalidValue(depth, x, not an integer))
help: lines — Counts lines by extension
```
