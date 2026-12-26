# A kernel in its own language

Run `frog run totals.calc` here. Both files use [calc.fgram](calc.fgram).
The `Policy` rule reads `choose product` in [extend.calc](extend.calc) and
produces the restricted `extend` function. It binds `calc.combine` to
`calc.product`. The `Calculation` rule can now use that operation:
`combine 6 7` prints `42`. Change the policy to `choose sum` to get `13`.

The compiler first reads a private copy of the standalone grammar with
the kernel disabled. It uses the grammar text being assembled and the
manifest text that supplied the grant. It does not reopen those paths to
choose the policy language. A separate policy grammar is read independently.
Use literal templates or `core` calls in the policy.
A rule whose lowering calls a local operation cannot participate in this
first parse. For example, putting `combine 1 2` in `extend.calc` reports
`kernel cycle: calc.fgram -> extend.calc -> calc.fgram -> Calculation`.
The second pass checks all the original templates with the alias installed.

The [permission, VM and file limits](../kernel-extension/README.md) also
apply here. The language server requires a saved project grant.
