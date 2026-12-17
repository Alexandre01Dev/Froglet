# A permission the program must declare: capability env

`std.env` reads only the variables `project.pad` grants: `capability env "FROG_*"`. A granted variable that is not
set answers null; any other name is refused at run time with FLET3006, whose message names the line to add.

Run: frog run main.flet

Change first: the `capability env` line of `project.pad` (add `PATH`), then run again.
The first line of output assumes `FROG_COLOR` is not set.
