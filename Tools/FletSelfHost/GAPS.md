# What Froglet could not express in the port

Tools/FletSelfHost ports the C# front end of the Froglet compiler to Froglet, keeping the C# structure file for file.
This file lists every place where the port had to change its shape because Froglet has no way to say what the C# says.
Each entry gives the C# construct, the Froglet limitation behind it, what the port does instead, and the smallest
change to Froglet that would remove the difference. The sources cite these entries as `GAPS.md §n`.

None of these workarounds changes behaviour. The parity tests (Tests/Froglet.Tests/SelfHost) compare both compilers'
dumps on every .flet file of the repository, on 6,152 string literals taken from the C# tests, and on malformed inputs
written for the lexer's and the parser's error paths.

## Strings, text and numbers

### §1. A String's characters

- **C#:** `text[i]`, `char` values and literals such as `'\n'`, plus `char` arithmetic (`c - '0'`).
- **Froglet:** a String has no indexer that returns a character code, no character type and no character literal.
  `substring(i, 1)` returns a String.
- **The port:** SourceText keeps the text's UTF-16 code units in a `List<Int>`. Host/Chars.flet decodes them from the
  file's UTF-8 bytes, with .NET's maximal-subpart rule for U+FFFD. The lexer compares Int codes, and each comparison
  names its character in a comment.
- **Smallest fix:** `String.codeUnitAt(i): Int` (UTF-16, as .NET indexes) and a character literal that is an Int.

### §2. Files and program arguments

- **C#:** `File.ReadAllText`, `File.WriteAllText`, and `args`.
- **Froglet:** the standard library reads and writes no file, and a program receives no command-line arguments.
- **The port:** Host/Files.flet calls the C runtime through `extern "c"` (fopen, fread, fwrite, fclose, getenv), which
  needs `native c` in project.pad. The entry point reads its list of files and its mode from the environment
  variables FLETSH_LIST and FLETSH_MODE.
- **Smallest fix:** a `std.fs` module (readText, writeText, readBytes) and `std.process.args()`.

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

- **C#:** `char.IsLetter` and `char.IsDigit`.
- **Froglet:** no Unicode category function.
- **The port:** Host/UnicodeTables.flet holds the ranges of U+0080..U+FFFF for which .NET says yes.
  `FletSelfHostParityTests.TheUnicodeTablesMatchSystemChar` regenerates the tables and fails when .NET's data changes.
- **Smallest fix:** `isLetter(code)` and `isDigit(code)` on code units, in std.

### §27. String.LastIndexOf

- **C#:** `typeName.LastIndexOf('.')`.
- **Froglet:** a String has `indexOf` but no `lastIndexOf`.
- **The port:** a loop over `substring(i, 1)` (Parser.suggestBindingName).
- **Smallest fix:** `String.lastIndexOf`.

### §17. Exponent literals

- **C#:** `1e-30` and `double.MaxValue`.
- **Froglet:** no exponent in a number literal.
- **The port:** writes the decimal digits out, or computes the value.
- **Smallest fix:** accept `e`/`E` exponents in Float literals.

## Types and declarations

### §4. Records with members or a base type

- **C#:** `record Foo(...)` with methods, computed properties, or a base record (for example
  InterpolatedStringTokenPart, FletSyntaxCapture, AnnotationArgumentSyntax, every record of FletPackageModel).
- **Froglet:** a record has fields only. It has no methods and no inheritance, and it is built with named fields.
- **The port:** classes with positional constructors. They lose a record's structural equality, which the front end
  never uses.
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
  field initialiser.
- **Froglet:** a field's default must be a literal or an empty collection (FLET1405).
- **The port:** assigns the field in the constructor. The Unicode tables fill a static field on first use.
- **Smallest fix:** allow any expression, evaluated at construction (instance fields) or on first use (static ones).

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
- **Smallest fix:** `get` members.

### §23. Interfaces with properties

- **C#:** `IWhenPlatformSyntax` declares properties.
- **Froglet:** an interface declares methods only.
- **The port:** accessor methods (`getWhenToken()`, `getArms()` and so on).
- **Smallest fix:** the same as §16.

### §19. Flags enums

- **C#:** `[Flags]` enums (FletSyntaxContexts, FletAnnotationTargets, FletFeaturePermission) and `(a & b) != 0`.
- **Froglet:** an enum has no underlying value, and there is no bitwise operator.
- **The port:** classes of Int constants with `has(value, flag)`, computed with `/` and `%`.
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

## Expressions and statements

### §5. Or-patterns

- **C#:** `kind is A or B or C`, and `case A: case B:`.
- **Froglet:** a match arm has one pattern, and `is` takes one type.
- **The port:** chains of `==` joined with `||`.
- **Smallest fix:** `A | B` in match arms.

### §15. out parameters

- **C#:** `bool TryGetX(..., out T value)`.
- **Froglet:** has `ref` parameters but no `out`. A ref argument must be an initialised variable of the exact type,
  declared before the call.
- **The port:** `TryX` returns `T?` (null where C# returns false). The Lexer's two-out TryGetUnitSuffix returns a small
  class. `ref int end` (Parser.Extensions.cs) stays a Froglet `ref end: Int`.
- **Smallest fix:** `out` arguments declared at the call (`tryGet(key, out var value)`).

### §18. Tuples

- **C#:** named tuples (Parser.ParseMatchParts, Parser.ParseWhenPlatformParts).
- **Froglet:** no tuple type.
- **The port:** small classes (MatchParts, WhenPlatformParts).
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

### §12. Leading-dot continuation

- **C#:** a fluent chain with each `.Method()` on its own line.
- **Froglet:** a line that starts with `.` is a contextual enum member, not a continuation.
- **The port:** one statement per call.
- **Smallest fix:** none needed. The grammar's choice is deliberate (Parser.Continuation.cs).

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
  Parser.flet, for `getPosition(...).line`).
- **Smallest fix:** resolve members through the value's declared type, whichever module declared it.

### §31. Keywords as names

- **C#:** `case ExportDeclarationSyntax { Declaration: ExternBlockSyntax exported } export:` binds a local named
  `export`; contextual keywords such as `emit` are ordinary identifiers.
- **Froglet:** `export`, `emit` and the other keywords are reserved everywhere, binding names included
  (`x is ExportDeclarationSyntax export` is a parse error).
- **The port:** renames the binding (`exportDeclaration` in Parser.addModuleStatement).
- **Smallest fix:** accept a keyword as a binding name where no declaration can start (after `is T`, after `var`).

## Bugs found in the C# implementation of Froglet

These are not language gaps. The port works around each one and names it here so the workaround can go once the bug
is fixed.

- **Int comparison goes through double.** FletVirtualMachine.Fast.cs `TryCompare` converts both Int operands to `double`,
  so `922337203685477580 > 922337203685477579` is false on the virtual machine. Host/Numbers.flet checks a 19-digit
  number against Int's maximum digit by digit instead.
