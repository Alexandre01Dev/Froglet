// FrogletCli is deprecated: `frog` is the one command-line tool of Froglet. This alias stays so that existing
// scripts and editors keep working. `FrogletCli debug` becomes `frog debug` silently, since an editor speaks the
// Debug Adapter Protocol on standard output and reads nothing else; any other command line prints one notice on
// standard error, then goes to `frog run`, which takes every option FrogletCli had (--il, --port,
// --max-instructions, --invoke, --arg) and runs the file the same way, in this process.
using Froglet.Cli;

if (args is ["debug", ..])
    return await FrogCommandLine.RunAsync(args);

Console.Error.WriteLine("FrogletCli is deprecated: use 'frog run <file.flet>', which takes the same options.");
string[] forwarded = args is ["--help"] or ["-h"] ? ["help", "run"] : ["run", .. args];
return await FrogCommandLine.RunAsync(forwarded);
