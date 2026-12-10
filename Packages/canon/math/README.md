# canon.math

The arithmetic Froglet's operators leave out, in plain Froglet (no bit operator is needed anywhere).

- `canon.math`: `floorDiv`, `floorMod`, `gcd`, `lcm`, `powInt`, `powMod`, `isqrt`, `clamp`, `absInt`, `signum`, and
  `MathError`, the error of every module below.
- `canon.math.bigint`: `BigInt`, integers of any size (base 10^9 limbs): `plus`, `minus`, `times`, `divide`,
  `remainder`, `floorDiv`, `floorMod`, `pow`, `powMod`, `gcd`, `sqrt`, `parse`, `toString`, `toIntOrNull`;
  `factorial`.
- `canon.math.decimal`: `Decimal`, exact decimals (an unscaled `BigInt` and a scale), with `Rounding`'s seven modes
  (`HalfEven`, `HalfUp`, `HalfDown`, `Up`, `Down`, `Ceiling`, `Floor`) for `divide` and `setScale`.
- `canon.math.random`: `Random`, L'Ecuyer's MRG32k3a (the same numbers for a seed on every tier), with `nextInt`
  (unbiased), `nextFloat`, `nextGaussian`, `permutation`, `sample`, a savable `state`; `randomBytes`, the
  operating system's cryptographic source.
- `canon.math.uuid`: `Uuid` versions 4 and 7, `parse`, `toString`, `compareTo`.

```froglet
import canon.math.bigint.{BigInt, factorial};
import canon.math.decimal.{Decimal, Rounding};
import canon.math.random.{Random};
include canon.math.decimal as dec;

print(factorial(30));                                                  // 265252859812191058636308480000000
print(Decimal.of(1).divide(Decimal.of(3), 4, Rounding.HalfEven));      // Ok(0.3333)
print(dec.parseOrZero("2.345").setScale(2, Rounding.HalfEven));        // 2.34
var dice = Random.seeded(42);
print(dice.nextInt(6) + 1);
```

`Random` is not for secrets: keys and tokens come from `randomBytes` (and `Uuid.v4`, which uses it). This package
calls frogsys for those, so a program using it is granted `ffi`.
