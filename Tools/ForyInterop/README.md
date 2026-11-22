# Froglet ↔ Apache Fory XLang interoperability

This test checks that Froglet's `fory` module and the official Apache Fory libraries read each other's bytes.

## What to install

- **Python (what the script runs):** the official Apache Fory Python library.

  ```bash
  python3 -m pip install pyfory
  ```

- **Java (optional, by hand):** `org.apache.fory:fory-core` from Maven Central, built in XLang mode with reference
  tracking off and in schema-consistent mode. The peer registers the same names as the script:
  `fory.register(Point.class, "demo", "Point")`, `fory.register(Color.class, "demo", "Color")`.

## Running it

From the repository root:

```bash
Tools/ForyInterop/interop.sh
```

The script runs three steps:

1. pyfory writes eleven messages to `<tmp>/python`, one per case: Int, a large negative Int, String, Float, Bool,
   a list of strings, a map of ints, bytes, a dataclass registered as `demo.Point`, an enum `demo.Color`, and a
   dataclass registered by id 100.
2. `ForyInteropTests` decodes each message on the VM and on typed IL and compares the value. It then writes
   Froglet's own messages to `<tmp>/froglet`, including `int@guide.bin`, which uses the implementation guide's
   header byte.
3. pyfory decodes Froglet's messages and compares them.

Every case prints `PASS` or `FAIL` with its bytes. The script exits 0 only when every case passes both ways, and 2
when pyfory is missing.

## If a case fails

The bytes are printed on both sides, and `Froglet.Fory/README.md` ("Ambiguities") lists the points the
specification leaves open, which are the likely culprits:

- **The header byte.** Compare `int.bin` with `int@guide.bin`.
- **The meta string header.** This shows up in the named cases only.
- **A struct class-version hash** that the peer writes.

With pyfory, also check that it runs in XLang mode with `compatible=False`.
