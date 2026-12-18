# Average students' grades and assign letter grades

Group the scores per student in a `Map<String, List<Int>>`, average them as Floats, and turn the average into a letter with an `if` chain from the highest bound down. `math.round` from `std.math` rounds a half away from zero.

Signatures:
```froglet
module std.math
export fun round(x: Float): Float
```

Output:
```text
Ada: 91.7 A
Alan: 72.3 C
Grace: 89.5 B
```

Not: `var average = Float(sum / marks.length)` — prints `Ada: 91 A` instead of `Ada: 91.7 A`.

Keywords: grade book, average, letter grade, GPA, students, scores, Map of lists, report card
