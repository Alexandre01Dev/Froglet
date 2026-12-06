# What Froglet could not express in the port of the virtual machine

Tools/FletVm ports the C# bytecode virtual machine of Froglet (Froglet/Runtime, Froglet/Bytecode and the part of
Froglet/StandardLibrary a mod reaches) to Froglet, so that a mod runs where .NET does not and where native code may not
be loaded. This file lists every place where the port had to change its shape because Froglet has no way to say what
the C# says. Each entry gives the C# construct, the Froglet limitation, what the port does instead, and the smallest
change to Froglet that would remove the difference. The sources cite these entries as `GAPS.md §n`.

Unless an entry says otherwise, the difference is one of shape, not of behaviour: the parity test
(Tests/Froglet.Tests/FletVm) compares the output of every corpus program on the C# machine and on this one.

## Bits and numbers

### §1. Bitwise operators

- **C#:** `&`, `|`, `^`, `<<`, `>>` on integers: LEB128 groups, zigzag decoding, the format's flag bits.
- **Froglet:** no bitwise operator.
- **The port:** arithmetic. A LEB128 group is `byte % 128` and the continuation `byte >= 128`; zigzag is
  `value / 2` and `value % 2`; a flag test is `(flags / bit) % 2 == 1`. ByteSource.flet checks the ranges C# checks with
  shifts by comparing with powers of two.
- **Smallest fix:** `&`, `|`, `^`, `<<`, `>>` on Int.

### §2. Files and program arguments

- **C#:** `File.ReadAllBytes(path)` and `args`.
- **Froglet:** the standard library reads no file as bytes, and a program receives no arguments.
- **The port:** Host/Files.flet calls the C runtime through `extern "c"` (fopen, fread, fclose, getenv), with
  `native c` in project.pad. The driver reads the path of the bytecode from the environment variable FLETVM_FILE.
- **Smallest fix:** `std.readBytes(path): List<UInt8>?` and `std.args(): List<String>`.

### §5. A double's bits

- **C#:** `BitConverter.Int64BitsToDouble` reads a constant's eight bytes; `BitConverter.DoubleToInt64Bits` tells -0
  from 0.
- **Froglet:** no reinterpretation of bits.
- **The port:** Host/Floats.flet rebuilds the double from its sign, exponent and mantissa with exact arithmetic
  (powers of two, subnormals, infinities, NaN as `inf - inf`). A NaN's payload is not kept (every NaN reads as the
  same NaN; Froglet cannot observe the difference). Math.Max's rule that 0 is above -0 tells -0 by its display, "-0".
- **Smallest fix:** `Float.fromBits(Int)` and `Float.bits`.

### §9. Float equality and NaN

- **C#:** `double.Equals`, under which NaN equals NaN and 0 equals -0, is the language's `==` on two Floats.
- **Froglet:** a Froglet `==` on two Floats is that `Equals` on the C# machine, but IEEE comparison natively, where
  NaN differs from NaN. A program cannot rely on either.
- **The port:** `floatsEqual` asks `isNaN` first (`!(x >= x)`, true for NaN on every tier) and uses `==` only on two
  numbers that are not NaN, where both rules agree.
- **Smallest fix:** a `Float.isNaN` member and one rule for `==` on every tier.

### §12. CLong and CULong

- **C#:** `CLong` is 32 bits wide on Windows and 64 elsewhere (`OperatingSystem.IsWindows()`).
- **Froglet:** a program cannot ask which system it runs on.
- **The port:** 32 bits, as on Windows, where the parity tests run. A mod checked against CLong on Linux would see
  values above 2^31 refused that the C# machine there accepts.
- **Smallest fix:** `std.platform(): String`.

### §14. A range longer than an Int

- **C#:** `range(a, b, step)` counts its values in Int128, so the error for a range of more values than a List holds
  gives the exact count even when it is past 2^63.
- **Froglet:** no integer wider than 64 bits.
- **The port:** the count is exact when the distance fits an Int; past that the message says "more than
  9223372036854775807 values". Both fail with FLET3002; only that message's text differs.
- **Smallest fix:** none needed in practice; an Int128 or BigInteger type would remove it.

## Text

### §7. Character escapes

- **C#:** `"\u001E"`, `"\u001F"` (the separators inside a record's runtime type key).
- **Froglet:** a string literal knows `\n`, `\r`, `\t`, `\"` and `\\` only.
- **The port:** Host/Text.flet builds them with `fromUtf8([30])` and `fromUtf8([31])`.
- **Smallest fix:** `\u{...}` escapes.

### §11. The display limit counts String.length

- **C#:** FletValueDisplayContext counts UTF-16 code units and never cuts a surrogate pair in two.
- **Froglet:** a String has no code-unit view.
- **The port:** the limit counts what `String.length` counts and cuts with `substring`. Output under 16,384 characters
  (every corpus program) is unaffected.
- **Smallest fix:** `String.codeUnitAt(i)`, as FletSelfHost's GAPS.md §1 asks.

## Types and values

### §3. Enums with values

- **C#:** `enum OpCode : byte`, `FletValueKind`, `FletReferenceKind`, `FletCaptureSource`, `LengthUnit`,
  `FletFieldDefaultKind`.
- **Froglet:** an enum's variant has no number, and a number cannot be turned into a variant.
- **The port:** the numbers themselves, as Ints (the tags of the bytecode format, which are the C# values), with a
  function per name where a name reads better (`referenceLocal()`) and `opCodeName` for messages.
- **Smallest fix:** enums with explicit values and a conversion from Int.

### §4. Records with init-only properties

- **C#:** `sealed record FletFunction { ... init; }` and the other definitions of Froglet/Bytecode.
- **Froglet:** a record has no members beyond its fields, no optional field and no base type.
- **The port:** classes with a positional constructor.
- **Smallest fix:** members and defaults on records.

### §6. Arrays of structs

- **C#:** `ImmutableArray<Instruction>`, Instruction a readonly record struct of five fields.
- **Froglet:** a List of objects costs an allocation per instruction and a pointer per field read.
- **The port:** BytecodeModule keeps one `List<Int>` per field: `ops`, `operands`, `operands2`, `sourceIndexes`,
  `spanStarts`, `spanLengths`.
- **Smallest fix:** value types (structs) stored inline in a List.

### §8. Tuples

- **C#:** `(int Start, int Length)` and other tuples returned from the reader.
- **Froglet:** no tuple.
- **The port:** two values read in turn, or a small List.
- **Smallest fix:** tuples.

### §10. FletValue, a tagged struct

- **C#:** `readonly struct FletValue` (a kind, 64 bits, a reference) with `Kind` switched on everywhere.
- **Froglet:** no union and no struct; a class per kind would allocate every Int.
- **The port:** a value is an `Any?`: Froglet's own null, Bool, Int, Float and String, and a class for each kind that
  is a reference in C# (Runtime/Values.flet). The kind is asked with `is`. What C# reads through `ReferenceEquals`
  (a list's identity in a display, a closure's in an equality) is an Int: the object identity C# also keeps
  (`_nextObjectIdentity`, shown in `<Class #id>`), or, for enum values, records, closures, a serial nothing shows.
- **Smallest fix:** none wanted; this is the natural shape in Froglet.

### §13. The collections this machine does not have

- **C#:** FletTypeFacts.IsTypeAssignableTo has branches for Set, Deque, PriorityQueue, the persistent and sorted
  collections, SlotMap, futures and workers.
- **The port:** this machine refuses to create those values (FLETVM03, FLETVM01 for the future opcodes), so no runtime
  type name it asks about is one of them, and the branches are left out. They come back with the collections.

## Control flow

### §15. Exceptions inside the loop

- **C#:** an instruction throws `FletVmErrorException`, caught by the loop and handed to the program's `catch`;
  `FletObjectHookException` (a failed `equals`, `hashCode` or `toString`) and `InvalidOperationException` (an invalid
  bytecode state) escape the loop and end the run.
- **Froglet:** a thrown Error can be caught, but a catch costs on every tier, and the machine's own failures must not
  reach the program's catch blocks.
- **The port:** every handler returns `FletRuntimeError?`, which the loop hands to the program's handlers. What escapes
  in C# is `abortError`, set where it happens and read after each instruction; the instruction finishes first (with a
  value nobody reads), then the run ends with that error, as in C#. Only what a program prints from a `toString` hook
  in the middle of a failing `print` could differ.
- **Smallest fix:** none wanted.

### §16. Partial classes and import cycles

- **C#:** FletVirtualMachine is split over partial files (Closures, Enums, Records); FletValue reaches the machine
  through IFletObjectRuntime for equality, hashing and display.
- **Froglet:** no partial class, and modules cannot import each other in a cycle.
- **The port:** one file, Runtime/FletVirtualMachine.flet, holds the machine and what in C# lives in FletValue but
  needs the machine (equality, truthiness, display, Map hashing). The standard module reaches the machine the other way
  round: it imports it and implements IFletHostModule, which the machine declares.
- **Smallest fix:** partial classes, or imports that may form cycles.

### §17. Map hashing

- **C#:** FletMap is a SwissTable over 32-bit hashes (FletHashing), an object's `hashCode` hook folded to 32 bits.
- **Froglet:** no bit operations to fold or mix a hash (§1).
- **The port:** a key is filed under a text (FletVirtualMachine.hashText) that keys the language calls equal share: a
  number's Float display (with -0 and NaN normalised), a String's text, an object's `hashCode` result or identity.
  Within one text the keys are told apart by the language's equality, as within one hash in C#. The order of a Map is
  its insertion order in both. Two objects whose `hashCode` hooks return different Ints that fold to the same 32-bit
  hash, and whose `equals` says they are equal, are one key in C# and two here.
- **Smallest fix:** §1.
