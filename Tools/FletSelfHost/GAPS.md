# What Froglet could not express in the port

Tools/FletSelfHost ports the C# Froglet compiler to Froglet, keeping the C# structure file for file.
This file lists every place where the port had to change its shape because Froglet has no way to say what the C# says.
Each entry gives the C# construct, the Froglet limitation behind it, what the port does instead, and the smallest
change to Froglet that would remove the difference. The sources cite these entries as `GAPS.md §n`.

None of these workarounds is meant to change behaviour; the entries where the port may still differ from C# say so.
The parity tests (Tests/Froglet.Tests/SelfHost) compare both compilers' dumps on every .flet file of the repository, on
6,747 string literals taken from the C# tests, and on malformed inputs written for the lexer's and the parser's error
paths. Stage 4 adds bytecode parity: the module and the diagnostics both compilers produce, compared through a
canonical dump, and the module the port emits run on the C# virtual machine
(Tests/Froglet.Tests/SelfHost/FletSelfHostBytecodeTests.cs).

## Strings, text and numbers

### §1. A String's characters

- **C#:** `text[i]`, `char` values and literals such as `'\n'`, plus `char` arithmetic (`c - '0'`). In the compiler:
  `char.IsLetter(typeName[index])` (EncodeRuntimeTypeName), `left[row - 1] == right[column - 1]` (EditDistance),
  `char.IsAsciiLetter(value[0])` (the extern checks), and appending a `char` built from its code
  (FletJsonDecodeSynthesis.Mangle, `ToString("x4")`).
- **Froglet:** a String has no indexer that returns a character code, no character type and no character literal.
  `substring(i, 1)` returns a String, and no function makes a String from a code.
- **The port:** SourceText keeps the text's UTF-16 code units in a `List<Int>`. Host/Chars.flet decodes them from the
  file's UTF-8 bytes, with .NET's maximal-subpart rule for U+FFFD. The lexer compares Int codes, and each comparison
  names its character in a comment. The compiler classifies code units from `codeUnitsOf` (a character outside the BMP
  is two units, neither a letter, as in C#). Mangle takes an ASCII letter or digit from a 62-character table with
  `substring`, and `ToString("x4")` is a loop over `"0123456789abcdef"`.
- **Smallest fix:** `String.codeUnitAt(i): Int` (UTF-16, as .NET indexes), a character literal that is an Int, and
  `String.fromCodeUnit(code)`.

### §2. Files and program arguments

- **C#:** `File.ReadAllText`, `File.WriteAllText`, `File.Exists`, `Directory.GetCurrentDirectory`, and `args`.
- **Froglet:** the standard library reads and writes no file, and a program receives no command-line arguments.
- **The port:** Host/Files.flet calls the C runtime through `extern "c"` (fopen, fread, fwrite, fclose, getenv), which
  needs `native c` in project.pad. The entry point reads its list of files and its mode from the environment
  variables FLETSH_LIST and FLETSH_MODE. Host/FileSystem.flet takes the current directory from `_getcwd` and a file's
  existence from `fopen(path, "rb")`. A file holding a NUL byte cannot be read (§36).
- **Smallest fix:** a `std.fs` module (readText, writeText, readBytes, exists, currentDirectory) and
  `std.process.args()`.

### §3. StringBuilder and string.Join

- **C#:** `StringBuilder` and `string.Join`.
- **Froglet:** `List.join(separator)` joins a List of Strings in one allocation, on every tier. There is no
  StringBuilder class.
- **The port:** Host/StringBuilder.flet keeps the parts in a list and calls `join` once in `toString`; Host's `join`
  is `values.join(separator)`. Until `List.join` existed, the parts were joined pairwise, which was 40 % of the native
  parse.
- **Smallest fix:** none left for the port's needs.

### §6. Parsing a number from a String

- **C#:** `long.TryParse` and `double.TryParse` with the invariant culture.
- **Froglet:** no conversion from a String to an Int or a Float.
- **The port:** Host/Numbers.flet parses ASCII digits itself (for Int) and calls the C runtime's `strtod` (for Float),
  which rounds correctly, as .NET does.
- **Smallest fix:** `Int.parse(text): Int?` and `Float.parse(text): Float?`.

### §7. Unicode categories

- **C#:** `char.IsLetter`, `char.IsDigit`, and `string.IsNullOrWhiteSpace` (the extern checks).
- **Froglet:** no Unicode category function.
- **The port:** Host/UnicodeTables.flet holds the ranges of U+0080..U+FFFF for which .NET says yes.
  `FletSelfHostParityTests.TheUnicodeTablesMatchSystemChar` regenerates the tables and fails when .NET's data changes.
  IsNullOrWhiteSpace is `trim().length == 0`, as FletTypeFacts.throwIfNullOrWhiteSpace does. Froglet's `trim` may not
  remove every white space character .NET knows, so on such text the port may differ from C#.
- **Smallest fix:** `isLetter(code)`, `isDigit(code)` and `isWhiteSpace(code)` on code units, in std.

### §27. String.LastIndexOf

- **C#:** `typeName.LastIndexOf('.')`, in the parser, in the compiler (SuggestedBindingName, the narrowing analysis)
  and in System.IO.Path.
- **Froglet:** a String has `indexOf` but no `lastIndexOf`.
- **The port:** a loop over `substring(i, 1)` (Parser.suggestBindingName and its copies), and a `lastIndexOf` helper
  in Host/FileSystem.flet.
- **Smallest fix:** `String.lastIndexOf`.

### §17. Exponent literals

- **C#:** `1e-30` and `double.MaxValue`.
- **Froglet:** no exponent in a number literal.
- **The port:** writes the decimal digits out, or computes the value.
- **Smallest fix:** accept `e`/`E` exponents in Float literals.

### §33. Sorting with a comparison

- **C#:** `List<T>.Sort(comparison)` and `Array.Sort` (an unstable introsort, BuildValuePoints and FletDebugInfo),
  and `OrderBy`/`ThenBy`/`Order` (stable).
- **Froglet:** the standard library has no sort that takes a comparison.
- **The port:** Host/IntroSort.flet follows .NET's ArraySortHelper step for step, so that equal keys (debug points
  that share an instruction) come out in the order C# gives them. The stable sorts are insertion sorts
  (`orderByOrdinal`, the debug info's ordering).
- **Smallest fix:** `List.sort(comparison)` in std. Parity on ties with .NET's unstable sort would still need
  IntroSort.flet.

### §34. Comparing Strings

- **C#:** `string.CompareOrdinal`, `StringComparer.Ordinal` in sorts, and `StringComparison.OrdinalIgnoreCase` (the
  `.flet` extension tests of SourceModuleGraph).
- **Froglet:** `<` takes numbers only, and the standard library has no String comparison, ordinal or case-insensitive.
- **The port:** Host/Ordinal.flet compares UTF-16 code units, then lengths (`compareOrdinal`, `orderByOrdinal`).
  `endsWithIgnoreCase` folds both sides with `toLower`, which equals .NET's ordinal-ignore-case for the ASCII literals
  it is given.
- **Smallest fix:** `String.compareTo` (ordinal, by UTF-16 code units) and `String.equalsIgnoreCase`.

### §35. Paths

- **C#:** `Path.GetFullPath`, `GetDirectoryName`, `Combine`, `GetExtension`, `GetFileName`,
  `GetFileNameWithoutExtension`, `IsPathRooted`.
- **Froglet:** the standard library has no path functions.
- **The port:** Host/FileSystem.flet, and the compiler's `pathGetFileName` and file-name helper, write out .NET's
  Windows algorithms ('\' and '/' separators, a "C:" drive root). The port may differ from C# where .NET does: on
  Linux, .NET splits on '/' only, so a name holding '\' differs; on Windows, UNC and device paths, a drive-relative
  path on another drive, the trimming of trailing dots and spaces, and non-ASCII directories are not handled
  (Host/FileSystem.flet's header lists them). The parity corpus has none of them.
- **Smallest fix:** a `std.path` module.

### §36. A String holding NUL

- **C#:** `library.Contains('\0')` (the extern checks), and `File.ReadAllText` of a file that holds a NUL byte.
- **Froglet:** no `\0` escape (FLET1003), and a String is a C string, so it cannot hold NUL.
- **The port:** `codeUnitsOf(library).contains(0)`, always false today. Host/Files.flet's `readAllText` returns null
  for such a file, so the port reports FLET1302 where C# reads the file: a difference in behaviour.
- **Smallest fix:** `\0` and `\u{...}` escapes, and Strings that may hold NUL.

### §37. Regular expressions

- **C#:** `Regex` (the KotlinClass and SwiftType patterns of FletForeignLanguages.IsValidOwner).
- **Froglet:** no regular expressions.
- **The port:** a hand matcher over code units (`matchesOwnerPattern`), including .NET's `$` that also matches before a
  final "\n".
- **Smallest fix:** a `std.regex` module, or `String.matches`.

### §38. A value's text as C# writes it

- **C#:** `$"{x}"` of a `string?` (null is ""), of a `bool` (`True`), of a token value (GetLiteralPatternKey's
  `object.ToString()`), and `FletValue.ToDisplayString()` (FLET1234's message).
- **Froglet:** interpolation writes null as `null` and a Bool as `true`; a record has no generated ToString; the port's
  FletValue has no display method yet.
- **The port:** `${x ?? ""}` wherever the value is nullable; `literalValueText` gives C#'s texts for null, Bool and
  unit values (only the equality of two keys matters there; `1` and `1.0` still collide as in C#);
  `numericValueDisplayString` stands in for ToDisplayString and is marked TODO(FletValue). It writes a Float through
  `str`, which matches .NET's "G" form (`1`, `1E+20`); a change to the C# method would not reach it.
- **Smallest fix:** none in the language. Port FletValue.ToDisplayString.

### §39. Which operating system

- **C#:** `OperatingSystem.IsWindows()` (FletTypeFacts's CLong and CULong aliases: Int32 and UInt32 on Windows, Int64
  and UInt64 elsewhere).
- **Froglet:** `std.platform.name()`; the port was written without it.
- **The port:** `runsOnWindows` of Host/System.flet takes Windows's answer, as Host/FileSystem.flet takes Windows's path
  rules, because the C# it is compared with runs on Windows. The self-hosted frog's own Host/System.flet
  (Tools/FrogCliSelfHost/src/Host) asks `std.platform`, so CLong is 64 bits wide there on macOS and Linux.
- **Smallest fix:** none left.

### §40. Math.Min, Math.Max and Math.Clamp

- **C#:** `Math.Min`, `Math.Max`, `Math.Clamp`.
- **Froglet:** none in the standard library.
- **The port:** `if` expressions inline, and `clampDebugPosition`, which throws when min > max as Clamp does.
- **Smallest fix:** `min`, `max` and `clamp` on Int and Float in std.

### §41. List.Insert, List.last and Set.add's result

- **C#:** `_finallyScopes.Insert(index, body)`, `fixes.Insert(0, fix)`, `xs[^1]` and `Stack.Peek`, and
  `HashSet<string>.Add` used for its Bool inside `||` chains.
- **Froglet:** a List has no `insert` and no `last()` (FLET1213, although CONVENTIONS.md lists it), and `Set.add`
  returns nothing.
- **The port:** `insertFinallyScope` grows the same list object and shifts it in place, so every reader of
  `finallyScopes` sees what C# sees; the fixes are a new list with the fix first; `xs[xs.length - 1]`;
  `SourceModuleGraphBuilder.setAdd` returns whether it added, keeping C#'s short-circuit order.
- **Smallest fix:** `List.insert(index, value)`, `List.last()`, and `Set.add` returning Bool.

### §42. LINQ and Stack

- **C#:** `Where`, `Select`, `Any`, `All`, `FirstOrDefault`, `OrderBy(...).ThenBy(...).FirstOrDefault()`, `GroupBy` on a
  tuple key, `MaxBy`, `Min`, and `new Stack<T>(sequence)` with Push and Pop.
- **Froglet:** no LINQ and no Stack.
- **The port:** loops in LINQ's order that stop where it stops (`All` at the first mismatch). An
  `OrderBy(...).ThenBy(...).FirstOrDefault()` is a minimum search on the same keys (the keys are distinct, so it is the
  stable sort's first element). GroupBy is a Map keyed by the joined key, in first-appearance order; MaxBy keeps the
  first largest. A Stack is a List: `add` pushes, `pop` takes the last.
- **Smallest fix:** none needed; the loops keep LINQ's order and early exits.

## Types and declarations

### §4. Records with members or a base type

- **C#:** `record Foo(...)` with methods, computed properties, or a base record (for example
  InterpolatedStringTokenPart, FletSyntaxCapture, AnnotationArgumentSyntax, every record of FletPackageModel); `with`
  copies (EventContractBuilder, FieldBuilder, AsyncLowerer's Context, RefFlow); value equality of record structs
  (`next == entry` on RefFlow, `Equals(a, b)` on RefPath.Root); `default(ConstantPath)`.
- **Froglet:** a record has fields only. It has no methods and no inheritance, and it is built with named fields. A
  class has no `with`, no value equality and no `default`.
- **The port:** classes with positional constructors. A `with` copy is the full constructor with every other field
  copied (the same lists), or a copy method (`inClosure()`, `withJumps(...)`). Where the compiler compares by value,
  the port says so explicitly: `RefFlow.sameAs(other)`, `refRootsEqual` and `indexConstantsEqual`, which dispatch with
  `is` over `Any` fields. `default(ConstantPath)` becomes null, returned before resolving, which is where the default's
  NotConstant kind leads.
- **Smallest fix:** methods on records, or a `data class` with value equality.

### §13. Partial classes, and import cycles

- **C#:** `partial class Parser` spread over 15 files. Node classes in several files that reference one another
  (SyntaxNodes.cs ↔ ArgumentSyntax.cs, ChildBlockSyntax.cs, GenericSyntax.cs).
- **Froglet:** no partial class, and an import cycle is an error (FLET1303).
- **The port:** Parsing/Parser.flet is one class in one file, and Syntax/SyntaxNodes.flet holds every node class. Each C#
  file is a section marked `// ==== Froglet/<path> ====`, in the C# order. SyntaxTree.flet imports the Parser, so
  nothing under Syntax imports SyntaxTree.
- **Smallest fix:** allow cycles between the modules of one package (resolve every declaration of the package before
  any body), or allow `extend class` in another file of the same package.

### §10. Field initialisers

- **C#:** `private readonly Dictionary<...> _x = new(...)`, `static readonly int[] T = [...]`, and any expression as a
  field initialiser. In the compiler: `static readonly string[] EqualityHookNames = [...]`, `NonOverloadableMethods`,
  `static readonly HashSet<string> MutatingListMembers = new() {...}`, `_genericInstantiations = new()`, and
  `HashSet<T>` fields, in a class whose constructor is in another part.
- **Froglet:** a field's default must be a literal or an empty collection (FLET1405). `Set<T>()` is not one.
- **The port:** assigns the field in the constructor. The Unicode tables fill a static field on first use. The
  compiler's static lists are static methods (`equalityHookNames()`, `nonOverloadableMethods()`,
  `mutatingListMembers()`, ...) that return a new list or fill a nullable static cache on first use; its `new()`
  fields are nullable and created on first use (`genericInstantiationTable()`). A Set-typed field declared without a
  value starts empty (`loopGlobalSlots`); elsewhere a set is a `Map<K, Bool> = {}`.
- **Smallest fix:** allow any expression, evaluated at construction (instance fields) or on first use (static ones).
  Short of that, accept `Set<T>()` as `[]` and `{}` are.

### §24. Constants as class members

- **C#:** `const string AwaitWord = "await"`, and FletPackageLimits' and FletPackageCodes' `const`s.
- **Froglet:** a class has no constant member.
- **The port:** inlines the word where the parser has one use, and uses `static var` for the limits and codes.
- **Smallest fix:** `static const` members.

### §11. Exported variables

- **C#:** a static field that other files read.
- **Froglet:** a module cannot export a variable.
- **The port:** static fields of a class.
- **Smallest fix:** `export var` / `export const`.

### §8. Private methods

- **C#:** `private` methods and constructors.
- **Froglet:** `private` applies to fields only (FLET1103 on a method).
- **The port:** the methods are public. Behaviour is unchanged, but the API surface is wider.
- **Smallest fix:** `private` on methods and constructors.

### §16. Properties

- **C#:** `public X Y => ...` computed properties, including Kind and Span on every node.
- **Froglet:** no property syntax.
- **The port:** a stored property becomes a field. A computed one becomes a method without parameters (`span()`,
  `kind()`, `hasInitializer()`, `name()`). A stored Span is the field `spanValue`, read through `span()`.
  `FletProjectManifest.NativeLibraries => Package.NativeLibraryNames` is a field, because the compiler reads
  `governing.nativeLibraries` as one.
- **Smallest fix:** `get` members.

### §23. Interfaces with properties

- **C#:** `IWhenPlatformSyntax` declares properties.
- **Froglet:** an interface declares methods only.
- **The port:** accessor methods (`getWhenToken()`, `getArms()` and so on).
- **Smallest fix:** the same as §16.

### §19. Flags enums and bitwise operators

- **C#:** `[Flags]` enums (FletSyntaxContexts, FletAnnotationTargets, FletFeaturePermission) and `(a & b) != 0`;
  `~`, FletPlatformSet's masks, `moveMask |= 1L << index`, `low + ((high - low) >> 1)`, and the unsigned bounds check
  `(uint)a < (uint)b`.
- **Froglet:** an enum has no underlying value, there is no bitwise operator, and no unsigned reinterpretation.
- **The port:** classes of Int constants with `has(value, flag)`, computed with `/` and `%`; `permissionsExcept` and
  `DefaultPlatformSelection.intersect` loop over the bits. `moveMask += workerMaskBit(index)` (each bit is set once,
  so `+` is `|`), `/ 2` for `>> 1` (the operands are non-negative), and `a >= 0 && a < b` for the unsigned compare.
- **Smallest fix:** bitwise operators on Int, then enums with explicit values.

### §20. Reflection

- **C#:** SyntaxNodeChildren walks a node's public properties by reflection, and the C# dump does the same.
- **Froglet:** no reflection.
- **The port:** every node lists its properties by hand in `properties()`, in reflection's order (base class first,
  then declaration order). The parity harness checked the lists against reflection over Froglet.dll for all 96 node
  classes.
- **Smallest fix:** a compiler-generated `fields()` on classes. A derive such as `@reflect` would do.

### §29. A getter that throws

- **C#:** a property whose getter throws, such as TypeReferenceSyntax.Name on a function type without a return type.
  The C# dump catches it per property.
- **Froglet:** `properties()` evaluates every entry at once, so one throw ends the whole list.
- **The port:** the dump cannot print `!throws` for one entry. No input of the corpus reaches such a getter.
- **Smallest fix:** lazy entries (a closure per property), which Froglet already supports. This is a choice in the
  dump, not a language gap, kept here because it limits what parity can show.

### §30. The type of an enum value

- **C#:** `value.GetType().IsEnum`.
- **Froglet:** `typeOf(v)` returns the enum's name, with no way to ask whether that name is an enum.
- **The port:** TreeDump lists the enum types a node property can hold.
- **Smallest fix:** `isEnum(value)`, or `typeOf` returning a descriptor.

### §32. A nullable function type

- **C#:** `JumpTransfer? Break` in AsyncLowerer's record Context: a delegate field that may be null.
- **Froglet:** a function type cannot be made nullable. `(fun(Int): T)?` does not parse (FLET1103), and `fun(Int): T?`
  makes the return nullable.
- **The port:** each delegate type (ReturnTransfer, ThrowTransfer, JumpTransfer) is a class with one function field
  `run`, so `JumpTransfer?` can be null.
- **Smallest fix:** parenthesised types in type positions, so that `(fun(A): B)?` parses.

### §43. Generic methods

- **C#:** `T? SelectOverloadForValue<T>(IReadOnlyList<T> members, string? expectedType, Func<T, (..)> describe)`.
- **Froglet:** a method cannot declare type parameters (FLET1277: only module-level functions, records and enums are
  generic).
- **The port:** the method is specialised to FunctionBuilder, the only T any of its four callers passes. The tuple the
  delegate returns is `SelectOverloadForValueResult`.
- **Smallest fix:** type parameters on methods.

### §44. Local functions

- **C#:** local functions such as `void Add(string name, FletValue defaultValue)` in AddBuiltInErrorFields, and
  `LocalName`, `Consider` and `UpvalueName` in BuildValuePoints, which assign the enclosing locals.
- **Froglet:** no named function inside a body.
- **The port:** static methods (`addBuiltInErrorField`, `buildValuePointsLocalName`, `buildValuePointsUpvalueName`)
  that take what they read as parameters; Consider is inlined as a loop.
- **Smallest fix:** local `fun` declarations that see the enclosing locals.

### §45. A static and an instance member of one name

- **C#:** `static int LineOf(ModuleState, TextSpan)` beside `int LineOf(SyntaxNode)`, and the instance
  `FindThisEscape(ClassBuilder)` beside the static `FindThisEscape(ClassDeclarationSyntax)`.
- **Froglet:** FLET1402 "Class member is already declared": overloads resolve only among methods of one kind. A
  field and a method of one name clash too, so with the port's names C#'s field `_free` and method `Free` collide.
- **The port:** both overloads are instance methods (`this.lineOf(module, span)`, `findThisEscape`), the static one
  not touching `this`. `Free` is `freeBinding`.
- **Smallest fix:** resolve a static and an instance member of one name by their signatures, as C# does.

### §46. Overloads on two nullable class types

- **C#:** `CompileNativeArguments(CallExpressionSyntax, FletNativeFunctionInterface?)` and
  `CompileNativeArguments(CallExpressionSyntax, FletNativeMemberInterface?)`.
- **Froglet:** FLET1442 refuses the pair ("a call with 2 argument(s) can fit both"): `null` fits both `A?` and `B?`.
- **The port:** one `compileNativeArguments(call, nativeInterface: Any?)` that tests the type with `is` and forwards;
  null forwards as both C# overloads do.
- **Smallest fix:** resolve by the argument's static type, as C# does, and report an ambiguity only for a bare `null`.

### §47. Nested types

- **C#:** `RefAliasFlow.LoopFrame`, and WorkerChecks' own nested `LoopFrame`.
- **Froglet:** no nested types, so both would be one top-level name.
- **The port:** top-level classes with prefixed names (`RefAliasFlowLoopFrame`; the parts' tuple classes are prefixed
  for the same reason).
- **Smallest fix:** nested classes.

### §48. Maps and sets keyed by an object

- **C#:** `Dictionary<SyntaxNode, ...>`, `Dictionary<ExpressionSyntax, string>`, `Dictionary<FunctionBuilder, ...>`,
  `HashSet<SourceModule>` and `Dictionary<VariableSymbol, ...>` with ReferenceEqualityComparer, `HashSet<TextSpan>`,
  `Dictionary<TextSpan, string>`, `HashSet<(string, TextSpan)>`, `HashSet<List<FunctionBuilder>>`.
- **Froglet:** a Map key must be a String or a number. Objects have no identity hash, and a struct is not a key.
- **The port:** a key made from the object: `FunctionBuilder.id`, `ClassBuilder.id`, `SourceModule.sourceIndex`, a
  MoveBinding `id` from a static counter, a span as `"start\nlength"`, a tuple as `"code\nstart"`. Syntax nodes go in
  buckets keyed by `"start\nlength\nkind"`, searched with reference `==` (GenericInstantiationTable,
  ExpectedTypeHintTable). Small sets are Lists searched with `==` (`contains`, `removeAt(indexOf(...))`).
- **Smallest fix:** Maps and Sets keyed by object identity (or `identityOf(obj): Int`), and struct keys compared by
  value.

### §49. An enum value's position

- **C#:** `(int)kind`, FletValueKind's position as an operand of CreateCollection.
- **Froglet:** no conversion from an enum to Int (`Int(k)` is FLET1216, `k.ordinal` is undefined).
- **The port:** `BytecodeCompiler.valueKindNumber(kind)`, a `match` that gives each FletValueKind its C# position. It
  must be changed with the enum, or the emitted operands differ from C#.
- **Smallest fix:** `Int(enumValue)` for a payload-less enum, or an `ordinal` property.

### §58. .NET types (System.Type)

- **C#:** FletNumericType.ClrType and FletExternFunction's scalar types are `System.Type` values (`typeof(long)`), which
  the IL backend and the extern marshalling read, and TryMapScalar compares.
- **Froglet:** no runtime type objects of the host; a Froglet program has no .NET types to name.
- **The port:** leaves ClrType out. TryMapScalar maps a numeric type by its canonical name, the same one-to-one table
  as C#'s ClrType comparison (Runtime/FletNumericType.flet, Bytecode/FletExternFunction.flet).
- **Smallest fix:** none needed until the IL backend is ported; it would need its own model of .NET types then.

## Expressions and statements

### §5. Or-patterns

- **C#:** `kind is A or B or C`, and `case A: case B:`.
- **Froglet:** a match arm has one pattern, and `is` takes one type.
- **The port:** chains of `==` joined with `||`.
- **Smallest fix:** `A | B` in match arms.

### §15. out parameters

- **C#:** `bool TryGetX(..., out T value)`. In the compiler: `TryResolveExternRecord(..., out type, out bool refused)`,
  whose callers read `refused` after false; TryJoinCovariantInstances, whose true with a null join means something;
  helpers with several outs (`out reason`, `out contentsKnown`); `out string[] parameters, out _` of
  FletTypeFacts.TryGetFunctionType.
- **Froglet:** has `ref` parameters but no `out`. A ref argument must be an initialised variable of the exact type,
  declared before the call.
- **The port:** `TryX` returns `T?` (null where C# returns false). The Lexer's two-out TryGetUnitSuffix returns a small
  class. `ref int end` (Parser.Extensions.cs) stays a Froglet `ref end: Int`. Where null would lose information, a
  result class is returned always (ResolveExternRecordResult, JoinCovariantInstancesResult?, ClassifyCrossingResult,
  ClassifyMovableResult). TryGetFunctionType returns `[return type, parameter types...]`.
- **Smallest fix:** `out` arguments declared at the call (`tryGet(key, out var value)`).

### §18. Tuples

- **C#:** named tuples (Parser.ParseMatchParts, Parser.ParseWhenPlatformParts), the compiler's tuple lists and
  dictionaries (`List<(ExpressionSyntax, VariableSymbol)>`, `Dictionary<int, (string Name, bool IsConst, string?
  Type)>`), the deconstruction `(container, element) = cond ? (a, b) : (b, a)`, and
  `IReadOnlyList<KeyValuePair<string, FletConstantValue>> Entries`.
- **Froglet:** no tuple type and no pair type.
- **The port:** small classes (MatchParts, WhenPlatformParts, FindOverlapResult, WorkerStaticsEntry and others); the
  deconstruction is two `if` expressions. FletConstantValue's entries are a `Map<String, FletConstantValue>` in
  insertion order (FromMap still refuses duplicate keys).
- **Smallest fix:** anonymous records `(a: T, b: U)`.

### §22. An empty collection literal takes no type from its context

- **C#:** `[]` in `return []`, in `x ?? []`, or as an argument, takes the target type.
- **Froglet:** an untyped `[]` is `List<Any>`, and `{}` is `Map<Any, Any>`. Neither is assignable to `List<T>` or
  `Map<K, V>` (FLET1215, FLET1216).
- **The port:** declares a typed local first (`List<StatementSyntax> noStatements = [];`).
- **Smallest fix:** type an empty literal from its target, as C# does.

### §25. If expressions over sibling types

- **C#:** `x ? derivedA : derivedB`, typed as the target `ExpressionSyntax`.
- **Froglet:** an `if` expression whose branches are two different subclasses is an error (FLET1299), even when the
  target type is their common base.
- **The port:** an `if` statement assigning a variable of the base type.
- **Smallest fix:** type the expression from its target, or as the branches' nearest common base class.

### §12. Leading-dot and leading-operator continuation

- **C#:** a fluent chain with each `.Method()` on its own line, and a long condition with the operator leading each
  line (`|| b`).
- **Froglet:** a line that starts with `.` is a contextual enum member, not a continuation. A line that starts with `||`
  is a parse error (FLET1102, then FLET1101): the line break ended the statement.
- **The port:** one statement per call; the operators end the lines instead (CompileVariableDeclaration's
  isKnownReferenceType).
- **Smallest fix:** for `.`, none needed: the grammar's choice is deliberate (Parser.Continuation.cs). For operators,
  continue the statement when the next line starts with a binary operator that cannot start an expression (`||`,
  `&&`, `??`).

### §9 and §21. Line breaks inside import lists and parameter lists

- **C#:** `import`-like lists and method signatures over several lines.
- **Froglet:** a line break inside `{...}` of an import list, or inside the parentheses of a `fun` or `init` parameter
  list, is an error (FLET1103). Call arguments may span lines (Parser.Continuation.cs), but parameters may not.
- **The port:** every import list and signature is on one line, some of them long.
- **Smallest fix:** in ParseParameterList and ParseGroupedImport, skip line breaks as ParseCallArgumentList does.

### §14. Members of an unimported type

- **C#:** `using` brings a namespace's types. A member of a value is reachable whatever was imported.
- **Froglet:** reading a field of a value whose class the file did not import fails ("Undefined native property").
- **The port:** each file imports every type whose members it touches, even ones it never names (TextPosition in
  Parser.flet, for `getPosition(...).line`; TextSpan in the semantic analyses, for `fact.region.start`).
- **Smallest fix:** resolve members through the value's declared type, whichever module declared it.

### §31. Keywords as names

- **C#:** `case ExportDeclarationSyntax { Declaration: ExternBlockSyntax exported } export:` binds a local named
  `export`; contextual keywords such as `emit` are ordinary identifiers. In the compiler: the method `Next.Emit`, the
  members `Try`, `Use` and `Defer`, and locals named `defer`, `emit`, `use`, `import`, `include`, `exclude`.
- **Froglet:** `export`, `emit`, `defer` and the other keywords are reserved everywhere, binding names, member names
  after `.` and method declarations included (`x is ExportDeclarationSyntax export` and `next.emit(...)` are parse
  errors).
- **The port:** renames them (`exportDeclaration` in Parser.addModuleStatement, `emitStatements`, `tryOp`, `useOp`,
  `deferValue`, `deferStatement`, `importValue`, and `makeVar`/`makeConst`/`makeBlock` for AsyncLowerer's builders).
- **Smallest fix:** accept a keyword as a binding name where no declaration can start (after `is T`, after `var`), and
  as a member name after `.` and in a member declaration.

### §50. The conditional operator

- **C#:** `c ? a : b`.
- **Froglet:** no conditional operator.
- **The port:** an `if` expression, `if (c) a else b`.
- **Smallest fix:** accept `?:`.

### §51. `is` bindings inside `&&`, negated and property patterns

- **C#:** `x is T name && name.Y == 0`, `!member.IsSafe && member.Receiver is NameExpressionSyntax receiver`,
  `if (x is not T name) return;` followed by uses of `name`, property patterns
  (`x is BinaryExpressionSyntax { OperatorToken.Kind: BangEqualsToken } binary`), and `switch` arms with type patterns
  and `when` guards.
- **Froglet:** an `is` binding is available only when the test is the whole condition of an `if` or a `while`
  (FLET1242). There is no `is not` binding and no property pattern.
- **The port:** nested `if`s in C#'s order; `if (!(x is T)) { ...; return; }` then `T name = x as T;`; a Bool or a
  local for a property pattern's test. A switch is a chain of `if (x is T t) { if (guard) ... }` in case order: where
  C# falls through to the next arm, the chain does too (InferExpressionType's call arms are `inferCallExpressionType`,
  null when no arm matched). A switch expression over string constants is an if/else chain.
- **Smallest fix:** let a binding introduced on the left of `&&` flow into the right operand and the then-branch, and
  one introduced by `is not` into the code after an exiting branch, as C# and Kotlin do; then property patterns.

### §52. A local assigned on every path

- **C#:** `StatementSyntax body;` followed by `if (...) body = a; else body = b;` (definite assignment).
- **Froglet:** a local of a non-nullable type needs an initialiser (FLET1234). Froglet checks definite assignment in
  constructors (FLET1433) but not for locals.
- **The port:** a nullable local and an `as` cast where it is used (ControlFlowAnalyzer, the match case).
- **Smallest fix:** run the constructor's definite-assignment rule on locals too.

### §53. A static method as a function value

- **C#:** `IsTypeAssignableTo` passed as a `Func<string, string, bool>`; `.Any(Leaves)`, `.All(ArmLeaves)`; lambdas
  `(a, b) => ...`.
- **Froglet:** `Type.method` is not a value (FLET1438, "has no static field"), and a lambda must be written
  `fun(a: T): R => ...`.
- **The port:** explicit loops, or a `fun(...) => ...` lambda.
- **Smallest fix:** let a static method's name be read as a function value.

### §54. `|=` and `&=` on Bool

- **C#:** `a |= f()`, which calls `f()` even when `a` is already true.
- **Froglet:** no compound assignment on Bool.
- **The port:** the call into a local first, then `a = a || local`, so the call still happens.
- **Smallest fix:** `|=` and `&=` on Bool.

### §55. Iterators

- **C#:** `IEnumerable<T>` methods with `yield return` (MentionedTypeNames, TopLevelMoves).
- **Froglet:** no generators.
- **The port:** a List filled eagerly in the same order. The consumers read the whole sequence, so the lost laziness
  is not observable.
- **Smallest fix:** generators, or nothing.

### §56. Ranges, indexes from the end, and spreads

- **C#:** `leftType[..start]`, `leftType[(start + 1)..^1]`, `path[^1]`, and `[.. path, step]`.
- **Froglet:** no range or from-end index on a String, and no spread in a list literal.
- **The port:** `substring(0, start)`, `substring(start + 1, length - 1 - (start + 1))`, `substring(length - 1, 1)`;
  `appendMatchPathStep` copies the list and adds the step.
- **Smallest fix:** `String.slice(start, end)` accepting negative ends, and spread in list literals.

### §57. Reassigned parameters

- **C#:** `call = RejectNamedArguments(call, ...)`, `call = BindCallArguments(...)`, assigning a parameter.
- **Froglet:** not a gap. A parameter can be assigned (`fun f(x: Int): Int { x = x + 1; return x; }` runs and gives
  2 for 1; checked on 6 December 2026).
- **The port:** the parameter is `callSyntax`, copied into a local `call` (CompileCallExpression,
  CompileQualifiedModuleCall, CompileConstructorCall, CompileImplicitErrorConstructor). The copy was written before
  this was checked. It changes no behaviour.
- **Smallest fix:** none in Froglet; the port can drop the copy and assign the parameter as C# does.

## Stand-ins for C# not yet ported

The compiler calls a few C# files that have no Froglet port yet. The port copies what it needs; a change to the C#
file does not reach the copy, and where the port does less, its behaviour differs.

- **FletPlatformSet** (Hosting/FletPlatforms.cs) is a `List<String>` of the set's names in canonical order, with
  `contains` and `platformSetToString` for Contains and ToString.
- **One-line copies**, each marked TODO in the compiler: FletExternCalls.IsListElementSupported
  (`isExternListElementSupported`), DomApi.IsHandleType, FletCollectionFactory.AcceptsSource, and the names of
  FletJsonDecodeSynthesis, FletDomSynthesis, DomApi and the trace module.
- **Source providers and extension lowering** can require C# callbacks.
  The port reports FLETSH01 and FLETSH04 when it needs them. Project-independent
  modules supplied by the host, including std.ui with std.dom, compile from source. JSON,
  DOM, trace, future and handle helpers are generated by the port for entry points and imports.
- **Mapped modules.** ModuleGrammar reads a module language registered in the importing library's
  adjacent project.pad. It supports character classes, literals, grouped repetitions, ordered
  alternatives and text templates. It limits parser depth, input length and expanded output.
  This is a standalone subset of the workbench, without editor metadata or source maps. Unsupported
  modules return FLETSH04. The manifest must name a sibling grammar. Host/Files cannot verify
  symlink targets, so only compile trusted projects.
- **Per-platform imports.** The compilation pass selects the most precise implementation and
  falls back to the contract file on incompatible exports. Full project checks for untargeted files
  and FLET4120 diagnostics still belong to the separate multi-platform pass.
- **Components.** The lexer lowers markup, state, stores and effects, including keyed lists and
  expressions inside attributes. The parser tracks state reads and writes across blocks. The
  bytecode compiler selects typed and reactive std.ui calls. The comparison covers file imports,
  form pickers and VM output. Packaging HTML templates and checking browser layout are separate
  steps outside the standalone bytecode driver.
- **Copy controls.** Classes, records and collections use generated helpers. Deep reads and
  readonly parameters are enforced during checking and erased from the VM signature. The execution
  corpus covers dynamic dispatch, cycles, nested views and copies without construction.

## Bugs found in the C# implementation of Froglet

These are not language gaps. The port works around each one and names it here so the workaround can go once the bug
is fixed.

- **Int comparison goes through double.** FletVirtualMachine.Fast.cs `TryCompare` converts both Int operands to `double`,
  so `922337203685477580 > 922337203685477579` is false on the virtual machine. Host/Numbers.flet checks a 19-digit
  number against Int's maximum digit by digit instead. A fix of the virtual machine is in flight (fix/vm-int-compare).
- **A declared type named like a built-in.** `enum LengthUnit { Px }` plus
  `class H { var unit: LengthUnit; init() { this.unit = LengthUnit.Px; } }` passes `frog check` but fails at run time
  with FLET2403 "Field 'unit' expects 'LengthUnit', but received 'LengthUnit'". Length and LengthUnit are built-in type
  names (FletTypeFacts.NamedBuiltInTypes). Two defects:
  - The checker and the virtual machine resolve the name differently. The checker should refuse the declaration, or
    resolve the name the same way in both places.
  - The diagnostic is a defect in its own right: it names two different types with the same text. A user type that
    shadows a built-in should be named apart from it in messages, for example with its module (`main.LengthUnit`).

  The port only renames its own copies FletLength and FletLengthUnit (Runtime/FletValue.flet); it does not work
  around the message.
- **Displaying a long String truncates it.** `str(s)` and `"${s}"` cut a String longer than 16,370 characters to 16,384
  with "<output-limit>" (FletValueDisplayContext.MaximumCharacters, applied by FletValue.TryFormatFast to Strings).
  Concatenation keeps the whole String. The module dump's `source` line (Dump/ModuleDump.flet) and the lex dump's token
  line (Dump/DumpWriter.flet) concatenate because of this.
- **Checking a method chain takes exponential time.** For `b.a("x").a("x")...`, where `a` returns its receiver's class,
  `frog check` took 0.5 s at 5 calls, 1.2 s at 6, 3.4 s at 7, 28.5 s at 8, and more than 100 s at 12 (frog built from
  feat/selfhost at fd84645, 6 December 2026). Each call seems to infer its receiver's type again, once per enclosing
  call. The port's glue writer (Compilation/FletExternGlueSynthesis.flet) writes one `glue.append(...)` statement per
  piece instead of C#'s chained `.Append(...)` for this reason.
- **Checking a module alone.** `frog check Compilation/Semantics/X.flet` resolves the file's imports against the file's
  own folder (FLET1302 on `...\Compilation\Semantics\Runtime\FletTypeFacts.flet`), not against the project root where
  project.pad is. Each file of the port was checked through an entry file at the root of a copy of the package. Imports
  should resolve from the folder of project.pad when the checked file sits below it.
- **The IL tier and the native backend refuse a nullable `if` expression.** `T? t = if (c) next() else null;`, where
  `next()` returns a class T, is FLETIL1305 "Control-flow paths have incompatible IL stacks"; the same as an `if`
  statement that assigns `t` compiles. The native backend inherits it (FLETC1503, the typed lowering refused the
  function). The port has 50 such expressions (in the parser, the bytecode compiler and FletTypeFacts), the first
  refused being Parser.parseBinaryExpression, so `frog run --il` and `frog run --native` both stop there and only
  the virtual machine runs the port. The port keeps the C# shape; the fix belongs in the typed lowering. Only the
  first refusal is known: the tiers report one at a time. The repro:

  ```
  class T {
      var v: Int = 1;
  }

  fun next(): T {
      return T();
  }

  fun f(c: Bool): Int {
      T? t = if (c) next() else null;
      if (t == null) {
          return 0;
      }
      return 1;
  }

  print(f(true));
  ```

  fix/il-nullable-if-join (07906f3) gets past this one: the else branch of such an `if` now jumps to the join, and
  Parser.parseBinaryExpression compiles. The next refusal, with that frog, is another shape: both branches of type
  String (one smart-cast from String?) assigned to a String?, in FunctionBuilder.toFunction
  (Compilation/BytecodeCompiler.flet, `returnType = if (written != null) written.name() else this.inferredReturnTypeName;`).
  Sent to the VM/IL session. Its repro:

  ```
  fun pick(written: String?, inferred: String): String? {
      String? returnType = null;
      returnType = if (written != null) written else inferred;
      return returnType;
  }
  print(pick(null, "Void") ?? "none");
  ```

  0e3d15f (the else branch always jumps to the join) fixes that one too: the IL tier compiles and runs the whole port
  (COMPARISON.md, §Speed).
- **The native backend does not index a nullable list narrowed by a null test.** After `if (bytes == null) { return
  ...; }`, `bytes[0]` on a `List<UInt8>?` is FLETC1510 "The C backend does not emit indexing into 'List<UInt8>?' yet",
  where the VM and the IL tier take it. It is the first refusal of `frog run --native` on the port, with frog at
  0e3d15f: Host/Files.flet's readAllText, the port's own file reading (not a port of C#). The repro:

  ```
  fun bytesOf(empty: Bool): List<UInt8>? {
      if (empty) {
          return null;
      }
      List<UInt8> all = [];
      all.add(7);
      return all;
  }
  fun first(empty: Bool): Int {
      List<UInt8>? bytes = bytesOf(empty);
      if (bytes == null) {
          return -1;
      }
      return bytes[0];
  }
  print(first(false));
  ```
