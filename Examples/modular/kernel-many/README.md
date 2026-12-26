# Choose several local operations together

Run these commands here with the self-hosted `frog`:

```sh
frog lower totals.bill
frog run totals.bill
```

`buy 6 at 7 plus 3` prints `45`: six items at seven each, plus a fee of three.
The [grammar](bill.fgram) calls `bill.at` and `bill.plus`. The
[kernel](extend.flet) returns `"at=times\nplus=sum\ntimes=product"`.
`at` points forward to `times`, so both take the signature and body of
`bill.product`. `plus` takes those of `bill.sum`.

In `frog lsp`, follow `at` in the bill or `bill.at` in the grammar to `product`.
Completion after `bill.` includes all three aliases. Change the last line of
the result to `times=at` and the editor reports a cycle. All three aliases
disappear until you fix it.

The [kernel contract and limits](../kernel-extension/README.md#contract)
also apply when the result contains just one alias.
