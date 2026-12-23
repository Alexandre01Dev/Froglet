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
`FLETJVM_OUT/<package folders>/<name>.class`, and the classes of its Froglet classes and records beside it.
`FLETJVM_DUMP=1` prints the bytecode as read (classes and records too), then each method with its size, max_stack,
max_locals and frame count. `FLETJVM_RELEASE=8` writes Java 8 class files (below). No jar is written:
`jar cf m.jar -C classes .` makes one.


Two back ends live here. The one this page describes from the next section on compiles a part of the language from a `.fletbc`,
for the frozen C# frog (`main.flet`, `Jvm/Emitter.flet`, `Jvm/Analysis.flet`, `Jvm/ClassEmitter.flet`). The full one is what
`frog build --target jvm` runs.

## The full back end

`Jvm/Full*.flet` compiles any program. It is part of `frog` (`Tools/FrogCliSelfHost/assemble.sh` copies it to `Jvm/`), and reads
the module that `Cli/NativeModule.flet` makes in memory, the one the native back end reads.

| File | What it does |
|---|---|
| `FullFlow.flet` | follows every function until nothing changes: the types on the stack before and after each instruction, those of the locals, the variables that closures share, the tries |
| `FullTypes.flet` | the types, by number, and how each is held: `long`, `double`, `boolean`, or an object |
| `FullPlan.flet` | the names of the classes and the methods, what is reachable, the methods called by their name; what a build asks for (`JvmTarget`) |
| `FullBody.flet` | the instructions of one function |
| `FullClasses.flet`, `FullEmitter.flet` | the classes of the program's types and closures; the whole program |
| `JavaApi.flet` | the public members of a library, and their source for editors |
| `JavaTypes.flet` | what each of its types is to Java, its enums and the source for editors: shared with the jar that keeps the library compiled for the machine (`Tools/FrogCliSelfHost/src/Cli/Bindings/Java.flet`), so that both have the same classes, names and signatures. `tests/foreign/lib-java` compares them |
| `FullNatives.flet` | which method of the runtime each function of the standard modules is |
| `RuntimeClasses.flet` | the runtime (`runtime/dev/froglet/rt`, Java 8), compiled and deflated: written by `scripts/embed-runtime.sh`, checked by `--check` |

- **A function is a static method**, a method of a class too: `this` is its first parameter, and the cells a closure captured
  come before all. A call whose target is known is an `invokestatic`; the others go through a virtual method that each class has.
- **Types are an optimisation.** A value typed `Any`, or that the analysis lost, is an object, and is checked where a type is
  needed: a mistake of the analysis is a slower program or a refusal, not a wrong result.
- **The JVM checks the rest.** Every class has its stack map frames, and the tests run with `-Xverify:all`.
- **What it cannot compile is refused** with the function and the line (`Plan.refusal`, FLETJVM1001), and only when it is
  reachable. A failure of its own checks is FLETJVM9xxx, and writes nothing.
- **Threads.** A worker is a Java thread with an event loop of its own (`Loop`). It shares the static fields of the program: the
  front end refuses a worker whose code reaches one that changes (FLET1983).
- **Java of the program** (`Cli/JvmJava.flet`): the plans of `Tools/FletSelfHost/Foreign/JavaPlan.flet` say how each method is
  reached; a shape, a few letters, says how each value crosses (`runtime/dev/froglet/rt/Java.java`, and `Bridge.java` for the
  callers of a library).

To work on it without building frog: `frog build --target jvm` compiles the back end itself, and that jar compiles programs on
any Java.

## ABI (Docs/froglet/java.md)

- Every function of the module is a `public static` method of `FLETJVM_CLASS`, called or not (the wrapper of
  `frog build --java` calls it). Int is `J`, Float `D`, Bool `Z`, String `Ljava/lang/String;`, Void `V`.
- Names: an overload `area(Int,Int)` is `area$Int$Int`, `area()` is `area$`. Inside the parentheses each comma
  becomes `$`, spaces and `)` go, and every other character but a letter, a digit or `_` becomes `_`
  (`f(List<Int>)` is `f$List_Int_`). In a plain name `.`, `;`, `[`, `/`, `<` and `>` become `_`. Two functions that
  end up with the same name and descriptor are refused (FLETJVM1005). The exception is generated Java
  bridges from different classes. For example, Integer.max and Math.max both use (JJ)J on the Froglet
  side. Later bridges get a `$java$<function id>` suffix. Each still calls its original Java descriptor.
  A Froglet name never holds `$`, so the
  helpers (`$add`, `$fmt`, …) never meet a function.
- `<clinit>` runs the top-level code; globals are `private static` fields (static fields of classes are globals too). Loading the class runs the program, so
  `Class.forName(name)` is `frog run`. A failure there reaches the caller as `ExceptionInInitializerError` whose cause
  is the `FrogletException`, and the class is then unusable (JVM rule); a failure in a method call is the
  `FrogletException` itself.
- Failures throw `dev.froglet.FrogletException(code, message)` with the virtual machine's code and message:
  FLET2003 (Int overflow of `+ - *`, negation, `MIN / -1`, `MIN % -1`), FLET2002 (Int or Float division and
  remainder by zero), FLET2505 (a range step of 0). The class is in `runtime/dev/froglet`; the runtime jar of the
  Java bindings ships the same one. Nothing else is needed: the helpers are private methods of each class.

## Class files

Version 61 (Java 17): the oldest long-term release, with the StackMapTable frames the type-checking verifier
requires. With `FLETJVM_RELEASE=8`, version 52 (Java 8), which reads the same frames: no Java 9 API is called (`$mul`
checks overflow with `Math.multiplyExact` and its `ArithmeticException` instead of `Math.multiplyHigh`), and since
classes are nestmates only from version 55 on, the helpers and globals lose `private` (package access: every class
of a module is in its package). Unset or `17` is version 61. Every method is checked by `java -Xverify:all` in the kernel run. Frames are always `full_frame`: the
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
  `print(a, b, ...)` of such values (lists and records too) joins their texts with one space; a null argument is
  refused. `print()` writes an empty line.
- `max` and `min` of two Ints (`Math.max`, `Math.min`).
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

- Classes (the ABI below): fields with their defaults, inits (named ones too, `super(...)`), instance methods
  dispatched by name as JVM virtual methods, overrides, `super.method()`, static methods, objects as locals,
  globals, parameters, results and fields, `==` and `!=` of objects (identity) and with null, nullable class types.
  A field read, a field store and a method call on a null object fail with the virtual machine's FLET2401 and
  FLET2404, a CheckType of a class that is not nullable with FLET2005 (`$nn`, skipped on `this` and on an object
  just made).
- interop.jvm (Froglet/StandardLibrary/Jvm/InteropJvmModule.cs): each native is `invokestatic` of
  `dev.froglet.jvm.JvmHost` (Tools/FrogJava/runtime), which the jar of `frog build --target jvm` holds: `property`,
  `env`, `version`, `vendor` give a String, `maxMemory` an Int, `args` a `java.util.List<String>` copied into a list
  of the module. Any other native module is refused.
- Records: `Name(field: value)`, field reads, `with`, `==` by value (a Float field as the virtual machine's
  double.Equals), `print` and `str` (`Point(1, 2)`), records inside records. Their fields are Int, Float, Bool,
  String or records, none nullable.

## What is refused

Everything else, at compile time, with `FLETJVM1001: <what> at <function> (instruction <ip>)` and a non-zero
status, and no class written: maps and other collections, list methods but `add`, lists of anything but Int, Float,
Bool and String (lists of objects or records too), an Int stored into a `List<Float>` (the virtual machine keeps it an
Int, SPEC.md 2026-12-12), the text of an object (`<Point #7>`: its number is the virtual machine's identity counter,
which lists and maps advance too), interfaces, abstract methods, structs, `==` of objects when a class of the module
has an `equals` method (the virtual machine's `==` calls it), a downcast (CheckType of a base class value against a
subclass), a field of a value type (Int, Float, Bool, String, List, Error) whose default is null and that an init may
read before setting it (the virtual machine reads null there; only the straight code an init starts with is checked:
field stores, calls of plain functions and static methods, and `super(...)` when the base init lets `this` reach no
method), an override whose JVM descriptor differs from the base class's, a method named `wait`,
`notify`, `notifyAll` or `getClass`, record fields of other types, enums, closures and function values, `ref`
parameters and references but `xs[i] = v` and field references,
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
for byte, the status and the failure code with `frog run` of the same source; with `FLETJVM_RELEASE=8` it also
checks that each class is version 52. JvmHost is on the class path beside FrogletException. It checks that each
`kernels/refused/*.flet` is refused with a FLETJVM1xxx code and no class, and calls `kernels/abi/scoring.flet` from
Java (`ScoringCheck.java`). FROG names frog (default: this checkout's Release build of Tools/FrogCli, which has
`build --bytecode`).

2026-12-13, Windows, JDK 25: 30 kernels identical to the virtual machine (27 kernels of this folder, 3 of the suite),
the ABI check (classes and records included), Examples/FrogletJava/params as a jar, and 11 refusals; the same with
`FLETJVM_RELEASE=8` (every class version 52).

## Class ABI

How a Froglet class and a record appear to Java (Jvm/Classes.flet, Jvm/Emitter.flet), for the wrapper of
`frog build --java` to map FletJavaClass onto:

- Class `Point` of the module class `pkg/Mod$Impl` is `pkg/Mod$Impl$Point`, `public final` (`public` when a class
  of the module extends it), extending its base class's class (else `java/lang/Object`). The classes of a module are
  nestmates of the module class (NestHost/NestMembers), which keeps its helpers and globals private.
- Fields are `public` JVM fields of the type table above, declared by the class that declares them (a field of a class
  or record type is that class, nullable). The defaults are set by a synthetic `protected <init>(Ljava/lang/Void;)V`
  ("blank"), the base class's first: what the virtual machine's CreateObject does.
- An init is a `public final synthetic` instance method `$<Class>_<name>(parameters)LClass;` that runs its body on a
  blank object and returns it; the bytecode's `Point(1, 2)` is `new`, the blank constructor and that method, and
  `super(...)` a call of the base class's on `this`. So an init sees every field at its default, code before
  `super(...)` runs, and an init needs no JVM constructor rules. For Java, `init(x: Int, y: Int)` is also a public
  constructor `<init>(JJ)V` (blank, then the init), and a named init `init onAxis(x: Float)` a public static factory
  `onAxis(D)LPoint;`. Two inits with one JVM descriptor are refused (FLETJVM1005).
- A method `fun len(): Float` is a `public` instance method `len()D` (an overload `add(Int)` is `add$Int`, the method
  naming rule); a static method is `public static` in the class. CallObjectMethod is `invokevirtual` on the static
  class of the receiver: the JVM finds the override the virtual machine's dispatch by name finds, since an override
  must keep the descriptor; `super.m()` is `invokespecial`.
- A null object fails with the virtual machine's code as a `FrogletException`: FLET2401 for a field, FLET2404 for a
  method call, FLET2005 for a CheckType of a class that is not nullable (`Expected a value of type 'Box', found
  'Null'.`), FLET2005 `Expected record 'Pair'.` for a record.
- A record `Pair` is `public final` `pkg/Mod$Impl$Pair` with `public final` fields, a constructor of all of them in
  order, `equals(Object)` (the virtual machine's `==`), a `hashCode()` that agrees with it, `toString()` (the virtual
  machine's text) and a static synthetic `$with<i>(Pair, value)` per field for `with`. `==` of records is
  `java.util.Objects.equals`.

## Next steps

1. The other List methods (`removeAt`, `contains`, `insert`, …) with the virtual machine's codes, unboxed storage
   per element type (`long[]`, `double[]`), lists of lists.
2. The rest of classes: interfaces as JVM interfaces, abstract classes and methods, lists of objects and records
   (the list class already holds Objects: the element type needs a checkcast), the text of an object (needs the
   virtual machine's identity counter, advanced by every object, list and map it makes), `equals`/`hashCode`/
   `toString` methods as the virtual machine's hooks, downcasts (`checkcast` with FLET2005).
3. Maps (String and Int keys, insertion order, FLET2504 on a change during iteration); a jar written by FletJvm.
4. Closures as `invokedynamic`-free inner classes.
