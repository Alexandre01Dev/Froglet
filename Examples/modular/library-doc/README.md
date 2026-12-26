# Price a basket

The price library uses cents. Three items at 14 cents each cost 42 cents.

```froglet
import demo.prices as prices;
print(prices.subtotal(14, 3));
```

The first argument is the unit price, the second is the quantity.

```sh
frog doc . --frogpkg
frog translate README.md --from froglet --to receipt.fgram
```

The documentation package is built in `.frog/doc`. It contains the examples in
both languages, the public API and the assembled language reference. The
standalone translation command writes Markdown to standard output.
