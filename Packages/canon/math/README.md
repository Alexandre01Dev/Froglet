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
import canon.math.{gcd, powMod, isqrt, floorMod};
import canon.math.bigint.{BigInt, factorial};
import canon.math.decimal.{Decimal, Rounding};
import canon.math.random.{Random};
import canon.math.uuid.{Uuid};
include canon.math.decimal as dec;

print(gcd(84, 36), powMod(2, 100, 1000000007), isqrt(1000000), floorMod(-7, 3));
print(factorial(30).toString());
print(Decimal.of(1).divide(Decimal.of(3), 4, Rounding.HalfEven));
print(dec.parseOrZero("2.345").setScale(2, Rounding.HalfEven).toString());
var dice = Random.seeded(42);
print(dice.nextInt(6) + 1, dice.nextInt(6) + 1, dice.nextInt(6) + 1);
print(Uuid.parse("F81D4FAE-7DEC-11D0-A765-00A0C91E6BF6"));
```

```output
12 976371285 1000 2
265252859812191058636308480000000
Ok(0.3333)
2.34
3 2 4
Ok(f81d4fae-7dec-11d0-a765-00a0c91e6bf6)
```

`Random` is not for secrets: keys and tokens come from `randomBytes` (and `Uuid.v4`, which uses it). This package
calls frogsys for those, so a program using it is granted `ffi`.
