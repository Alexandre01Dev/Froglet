# Multiply two matrices stored as lists of lists

A matrix is a `List<List<Int>>`; build each new row as its own list before adding it. Entry (i, j) of A times B sums `a[i][k] * b[k][j]` over k, so the inner index runs over the columns of A.

Output:
```text
[[19, 22], [43, 50]]
[[14]] [[1, 4], [2, 5], [3, 6]]
```

Not: `sum = sum + a[i][k] * b[j][k]` — the run fails with `FLET2501: List index must be an Int within bounds.`.

Keywords: matrix multiplication, 2D list, nested list, transpose, numpy dot, linear algebra, grid
