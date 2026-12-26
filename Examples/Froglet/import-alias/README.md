# Import a module under a local name

Run `frog run main.flet` here. It prints `42`. `score.twice` comes from `game/score.flet` and `io.print` from `std`.

Edition 2026 also accepts `include game.score as score;`. Try that spelling on a copy, then run `frog migrate --check`
to preview the conversion and `frog migrate` to apply it. The edition stays at 2026.
