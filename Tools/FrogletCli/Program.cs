// FrogletCli is deprecated: `frog` is the one command-line tool of Froglet. This alias stays so that existing
// scripts keep working. It prints one notice on standard error, then hands the command line to `frog run`,
// which takes every option FrogletCli had (--il, --port, --max-instructions, --invoke, --arg) and runs the
// file the same way, in this process.
using Froglet.Cli;

Console.Error.WriteLine("FrogletCli is deprecated: use 'frog run <file.flet>', which takes the same options.");
string[] forwarded = args is ["--help"] or ["-h"] ? ["help", "run"] : ["run", .. args];
return await FrogCommandLine.RunAsync(forwarded);
