# canon.cli

Command-line arguments: declare flags, options, positional arguments and sub-commands, then parse the words
`canon.process.args()` gives. The help is generated from the declarations.

Accepted forms: `--name`, `--name value`, `--name=value`, `-n`, `-n value`, `-nvalue`, grouped flags (`-vq`), and
`--` after which every word is positional.

```froglet
import canon.cli.{Cli, describeError, isHelp};
import canon.process.{args, exit, writeErrLine};

var cli = Cli("lines", "Counts lines by extension");
cli.flag("verbose", "v", "say what is read");
cli.option("depth", "d", "how deep to go", "N", "8");
cli.positional("folder", "where to look", false);
match (cli.parse(args())) {
    Ok(found) => { print(found.positional("folder") ?? "."); },
    Err(error) => {
        writeErrLine(describeError(error));
        exit(if (isHelp(error)) 0 else 2);
    }
}
```
