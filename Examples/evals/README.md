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
