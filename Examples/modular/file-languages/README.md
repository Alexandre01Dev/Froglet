# Three grammars for `.temp` files

Run these commands in this folder with the self-hosted `frog`:

| Command | Syntax | Output |
|---|---|---|
| `frog run today.temp` | `show 12` | `12` |
| `frog run morning.degrees` | `show 8` | `8` |
| `frog run legacy/winter/night.temp` | `read -5` | `-5` |
| `frog run legacy/report.temp` | Two `report` lines | `8`, then `12` |

The paths in [project.pad](project.pad) start here. The exact report path
overrides the archive rule, which overrides the project-wide suffix.
Paths in `include` start at the grammar that contains them. Both
[standard.fgram](grammars/weather/standard.fgram) and
[report.fgram](grammars/reports/report.fgram) reach the same
[reading](grammars/weather/pieces/numbers.fgram) from different folders.

`frog doc grammars/reports/report.fgram --check` checks the shared rule,
the report grammar and the two lines of output without running the example.
