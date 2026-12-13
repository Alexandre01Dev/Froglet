# FletJvm: a JVM backend for Froglet

FletJvm turns Froglet bytecode (`.fletbc`) into one JVM class file, which `java` runs without the virtual machine.
It is written in Froglet and has the shape of `Tools/FletLlvm` (DESIGN.md there): the same bytecode reader (copied
into `Bytecode/`, a project cannot import another's modules yet), the same kind of type analysis, an emitter that
writes class files instead of LLVM IR. No library: the class file format is written byte by byte (`Jvm/ClassFile.flet`).

```
frog build --bytecode scoring.flet -o scoring.fletbc
cd Tools/FletJvm && FLETJVM_FILE=…/scoring.fletbc FLETJVM_OUT=…/classes FLETJVM_CLASS='com/acme/scoring/Scoring$Impl' frog run main.flet
java -cp <runtime>;…/classes …            (the runtime: dev.froglet.FrogletException, runtime/ here)
```

`FLETJVM_CLASS` is the binary name, with `/` or `.` (default `FrogletModule$Impl`); the class goes to
`FLETJVM_OUT/<package folders>/<name>.class`. `FLETJVM_DUMP=1` prints the bytecode as read, then each method with
its size, max_stack, max_locals and frame count. No jar is written: `jar cf m.jar -C classes .` makes one.

## ABI (Docs/froglet/java.md)

- Every function of the module is a `public static` method of `FLETJVM_CLASS`, called or not (the wrapper of
  `frog build --java` calls it). Int is `J`, Float `D`, Bool `Z`, String `Ljava/lang/String;`, Void `V`.
- Names: an overload `area(Int,Int)` is `area$Int$Int`, `area()` is `area$`. Inside the parentheses each comma
  becomes `$`, spaces and `)` go, and every other character but a letter, a digit or `_` becomes `_`
  (`f(List<Int>)` is `f$List_Int_`). In a plain name `.`, `;`, `[`, `/`, `<` and `>` become `_`. Two functions that
  end up with the same name and descriptor are refused (FLETJVM1005). A Froglet name never holds `$`, so the
  helpers (`$add`, `$fmt`, …) never meet a function.
- `<clinit>` runs the top-level code; globals are `private static` fields. Loading the class runs the program, so
  `Class.forName(name)` is `frog run`. A failure there reaches the caller as `ExceptionInInitializerError` whose cause
  is the `FrogletException`, and the class is then unusable (JVM rule); a failure in a method call is the
  `FrogletException` itself.
- Failures throw `dev.froglet.FrogletException(code, message)` with the virtual machine's code and message:
  FLET2003 (Int overflow of `+ - *`, negation, `MIN / -1`, `MIN % -1`), FLET2002 (Int or Float division and
  remainder by zero), FLET2505 (a range step of 0). The class is in `runtime/dev/froglet`; the runtime jar of the
  Java bindings ships the same one. Nothing else is needed: the helpers are private methods of each class.

## Class files

Version 61 (Java 17): the oldest long-term release, with the StackMapTable frames the type-checking verifier
requires. Every method is checked by `java -Xverify:all` in the kernel run. Frames are always `full_frame`: the
analysis knows every local's and every stack slot's type at each jump target, and the prologue sets every local
that is not a parameter to its type's zero, so one list of locals is true everywhere. An exception table only for
try/catch (below), no `jsr`, 16-bit branches (a branch farther than 32 KB, or a method over 64 KB, is refused: FLETJVM1003).

## What is compiled

The Froglet operand stack maps onto the JVM's; `null` (what `print` and a Void call leave) takes no slot.

- Int, Float, Bool and String locals, parameters, results and globals; an Int stored where a Float is declared
  (CheckType, parameter, result) becomes a Float (`l2d`), as on the virtual machine (SPEC.md, 2026-12-12).
- Int `+ - * / %` through checked helpers; Float arithmetic (`/` and `%` test the divisor); negation; `!`.
- Comparisons without branches (`lcmp`, then shifts), or one conditional branch when a JumpIfFalse follows.
  Float `==` is the virtual machine's `double.Equals` (NaN equals NaN); `<`, `<=`, `>`, `>=` are false with NaN.
- if, while, for over ranges (with CheckRangeStep), `&&`, `||`, calls, recursion, top-level code with its locals.
- Strings: literals, `+`, interpolation (`str` of each scalar), `length` (UTF-16 units, as .NET), `==`, `!=`.
- `print` of a scalar or String: UTF-8 bytes and the system line separator in one write, what the virtual machine
  writes (`\r\n` on Windows). Float text is .NET's "G" (Froglet/Runtime/FletFloatText.cs): the shortest digits that
  read back, plain from 1E-04 to below 1E+17, else `1.2345E-05`; built from `Double.toString` and `BigDecimal`.
- `Float(x)` and std.math (`sqrt`, `sin`, …, `round` half away from zero, `isNaN`, `isFinite`).
- Lists of Int, Float, Bool or String (`Jvm/Lists.flet`): literals, empty lists typed by their declaration, `add`,
  `xs[i]` and `xs[i] = v` (a negative index counts from the end; FLET2501 outside), `length`, `for (x in xs)` with the
  virtual machine's version check (FLET2504 when the loop's list changes), lists as locals, globals, parameters and
  results, and their text (`[1, 2.5]`). A module with lists gets a second class, `<class>$List` (an `Object[]` of
  boxed elements, its size, its version), written beside the first; the operations are helpers of the module's class.
- try/catch of `Error`, `throw`, `Error(message)` (code FLET4000) and `Error(code, message)`, `e.code`, `e.message`,
  Error locals, parameters, results and globals. An Error is a `dev.froglet.FrogletException`, the same object the
  helpers throw for FLET2002, FLET2003, …, so a catch sees the virtual machine's code and message for both. Each try
  is an exception-table entry over the bytes of the instructions that run inside it (the analysis follows which
  tries and catches every instruction runs in), innermost first; a catch keeps its exception in a local of its own
  for a bare `throw`. A call unwinds through the JVM's frames, as the virtual machine pops its own.

## What is refused

Everything else, at compile time, with `FLETJVM1001: <what> at <function> (instruction <ip>)` and a non-zero
status, and no class written: classes and objects, maps and other collections, list methods but `add`, lists of
anything but Int, Float, Bool and String, an Int stored into a `List<Float>` (the virtual machine keeps it an Int,
SPEC.md 2026-12-12), records, enums, closures and function values, `ref` parameters and references but `xs[i] = v`,
a catch of another type than `Error`, a try entered with values on the operand stack (the JVM empties it on a catch,
the virtual machine goes back to it), a jump out of a try or a catch that skips its LeaveTry or LeaveCatch (`break`
and `continue` inside a try: the virtual machine keeps that try's handler, which later failures would reach), the
text of an Error, async, String ordering, other natives. One refused function refuses the module, since every
function is part of the class.

## Known differences

- Deep recursion uses the JVM thread's stack; the virtual machine's frames live on the heap. `FletJvmMain` runs the
  program on a thread with a 1 GiB stack; a caller of the methods gets `StackOverflowError` from its own thread's
  limit, not a Froglet code.
- `sin`, `cos`, `tan`, `exp`, `log`, `log10`, `pow`, `atan2` and `hypot` call `java.lang.Math`, which may differ
  from .NET's in the last bit (as .NET differs between systems). `sqrt`, `abs`, `floor`, `ceil` and `round` are exact.
- On .NET runtimes whose "G" does not read back (FletFloatText.cs), the virtual machine writes 17 digits; FletJvm
  writes the shortest ones.

## Tests

`scripts/run-kernels.sh [work folder]` compiles each `kernels/*.flet` and the benchmark suite's `calls`, `control`
and `float` kernels, runs them with `java -Xverify:all` through `runtime/FletJvmMain.java`, and compares stdout byte
for byte, the status and the failure code with `frog run` of the same source. It checks that each
`kernels/refused/*.flet` is refused with a FLETJVM1xxx code and no class, and calls `kernels/abi/scoring.flet` from
Java (`ScoringCheck.java`). FROG names frog (default: this checkout's Release build of Tools/FrogCli, which has
`build --bytecode`).

2026-12-13, Windows, JDK 25: 24 kernels identical to the virtual machine (21 kernels of this folder, 3 of the suite),
the ABI check, and 6 refusals.

## Class ABI (planned: classes are refused today)

How an exported Froglet class is meant to appear to Java once FletJvm compiles classes, so the wrapper of
`frog build --java` can map FletJavaClass onto it:

- Class `Point` of the module class `pkg/Mod$Impl` is `pkg/Mod$Impl$Point`, `public final` (a class with subclasses
  is `public`, an abstract one `public abstract`, an interface a JVM interface), extending its base class's class.
- Fields are `public` JVM fields of the type table above (a field of a class type is that class, nullable).
- `init(x: Int, y: Int)` is a constructor `<init>(JJ)V` that sets the field defaults and runs the init's body;
  overloads follow the method naming rule (`init$Int$Int`-style descriptors differ, so they stay `<init>`).
- A method `fun len(): Float` is a `public` instance method `len()D`; a static method is `public static`. Methods
  are virtual, as `CallObjectMethod` dispatches by name on the receiver's class.
- A null receiver or a null field access throws the virtual machine's code as a `FrogletException`.
- A record is a `final` class with `equals`/`hashCode` from its fields, matching the virtual machine's `==`.

## Next steps

1. The other List methods (`removeAt`, `contains`, `insert`, …) with the virtual machine's codes, unboxed storage
   per element type (`long[]`, `double[]`), lists of lists.
2. Classes with fields and methods as JVM classes (the ABI above); records as final classes with value equality.
   The class section (8) of the bytecode is written by Froglet/Bytecode/Serialization/FletBytecodeWriter.cs
   (WriteClasses); Bytecode/Module.flet skips it today.
3. Maps (String and Int keys, insertion order, FLET2504 on a change during iteration); a jar written by FletJvm.
4. Closures as `invokedynamic`-free inner classes.
