# A frog-evals run with no model

A three-task suite (`suite/`) and a scripted "learner" (`models/learner.json`) whose answers are files in
`models/answers/`: `strings-shout` is answered wrong first (it forgets the upper case), then right after the grader's
feedback. The run costs nothing and needs no network; it shows every file a real run writes.

From the repository root, in PowerShell:

```powershell
dotnet build Tools/FrogletEvals/FrogletEvals.csproj --nologo -v q -m:4
$evals = "Tools/FrogletEvals/bin/Debug/net10.0/Froglet.Evals.dll"
dotnet $evals verify --suite Examples/evals/suite
dotnet $evals run --suite Examples/evals/suite --model Examples/evals/models/learner.json --out "$env:TEMP\frog-evals\example"
Get-Content "$env:TEMP\frog-evals\example\attempts\check\strings-shout\t1-r1.feedback.txt"
```

The summary shows `check` passing 2 of 3 at round 1 and solving all 3 within its rounds, while `once` stops at the
first answer. Tools/FrogletEvals/README.md explains the columns.

## The repair box on a run

`repair/habits.json` is a scripted model with the habits of other languages: its four answers to tasks of the
shipped `froglet-core` suite write `text[i]` on a String, `Boolean`, `toLowerCase()`, `(Int) -> Int` as a type and
`map[k]` on a missing key. None passes; `repair` replays the run through the box, with no model, and all four pass.

```powershell
$run = "$env:TEMP\frog-evals\habits"
dotnet $evals run --model Examples/evals/repair/habits.json --conditions skill --tasks "strings-palindrome,collections-primes,lambdas-apply-compose,nullable-greeting" --out $run
dotnet $evals repair --run $run
Get-Content "$run-repair\candidates\skill\strings-palindrome\t1-r1.flet"
```

`repair` writes `repair.md`, `repair.jsonl` and the changed answers to `$run-repair`, never into `$run`.

The harness written in Froglet replays the same run with `frog fix` of the Froglet-written frog as the box (bash, on
Linux: `Tools/FrogletEvals/flet/README.md`, section `repair`, has the commands and their output). It rescues two of
the four: `s[i]` on a String and `map[k]` on a missing key compile in the Froglet-written compiler, so `frog fix` has
nothing to repair there. `Tools/FrogletEvals/flet/tests/repair_example.sh` runs both repairs and compares them.
