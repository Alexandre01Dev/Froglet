# Froglet diagnostic codes

One entry per code: `grep -n -A 40 "^## FLET1217$"` reads one. Sources: Froglet.Packages/FrogDiagnosticCodes.cs (every code the sources emit), Froglet.Packages/FrogDiagnosticCatalog.cs (hand-written explanations; its failing and fixed programs are proved by Tests/Froglet.Tests/FrogDiagnosticCatalogTests.cs, the file says), Editors/Language/froglet-language.json (diagnostics: one-line summaries) and the usage examples' prompt.md files. `frog explain <code>` and the MCP tool `frog_explain` answer for any code.

## FLET1001

Explanation (Froglet.Packages/FrogDiagnosticCatalog.cs, line 315): Characters, numbers and strings, compile time.
Cause: The file contains a character Froglet does not use, such as a backtick or a typographic quote.
Fix: Replace it: strings use straight double quotes.

Fails with this code:

```froglet
var name = `frog`;
```

Fixed:

```froglet
var name = "frog";
print(name);
```

Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1002

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1002` gives its family.

## FLET1003

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1003` gives its family.

## FLET1004

Explanation (Froglet.Packages/FrogDiagnosticCatalog.cs, line 320): Characters, numbers and strings, compile time.
Cause: A string was opened with " but never closed on the same line.
Fix: Add the closing quote.

Fails with this code:

```froglet
print("Hello);
```

Fixed:

```froglet
print("Hello");
```

Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1005

Explanation (Froglet.Packages/FrogDiagnosticCatalog.cs, line 325): Characters, numbers and strings, compile time.
Cause: A /* comment was opened but never closed, so the rest of the file is part of it.
Fix: Close the comment with */.

Fails with this code:

```froglet
/* the score starts at zero
var score = 0;
```

Fixed:

```froglet
/* the score starts at zero */
var score = 0;
print(score);
```

Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1006

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1006` gives its family.

## FLET1007

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1007` gives its family.

## FLET1101

Explanation (Froglet.Packages/FrogDiagnosticCatalog.cs, line 330): Syntax, compile time.
Cause: Two statements, members or fields follow each other without a separator, or a list that needs at least one name is empty.
Fix: Put each statement on its own line, or separate them with ';'.

Fails with this code:

```froglet
var a = 1 var b = 2;
```

Fixed:

```froglet
var a = 1;
var b = 2;
print(a + b);
```

Usage examples whose prompt.md names it (the right form is their solution.flet; the wrong form and the message there were measured when written and are not re-checked): `class-constructor`, `class-inheritance`, `enum-guard`, `enum-match`, `enum-payload`, `enum-recursive`, `fn-declare`, `fn-method-callback` and 7 more.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1102

Summary (Editors/Language/froglet-language.json): Expected an expression.
Explanation (Froglet.Packages/FrogDiagnosticCatalog.cs, line 336): Syntax, compile time.
Cause: An expression was expected — after '=', inside parentheses, in an interpolation — and something else came.
Fix: Write the missing value.

Fails with this code:

```froglet
var total = ;
```

Fixed:

```froglet
var total = 0;
print(total);
```

Usage examples whose prompt.md names it (the right form is their solution.flet; the wrong form and the message there were measured when written and are not re-checked): `enum-match-block`, `fn-pass-named-function`, `num-int-power`.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1103

Explanation (Froglet.Packages/FrogDiagnosticCatalog.cs, line 341): Syntax, compile time.
Cause: A specific symbol was expected and another came: most often a closing parenthesis, bracket or brace is missing.
Fix: Count the opening and closing symbols around the position reported.

Fails with this code:

```froglet
print((1 + 2);
```

Fixed:

```froglet
print((1 + 2));
```

Usage examples whose prompt.md names it (the right form is their solution.flet; the wrong form and the message there were measured when written and are not re-checked): `class-constructor`, `class-function-field`, `class-private-field`, `class-type-test`, `enum-no-methods`, `enum-payload`, `enum-plain`, `error-typed-catch` and 12 more.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1104

Explanation (Froglet.Packages/FrogDiagnosticCatalog.cs, line 347): Syntax, compile time.
Cause: A loop or a statement needs a block in braces after it.
Fix: Wrap the body in { and }.

Fails with this code:

```froglet
var i = 0;
while (i < 3) i += 1;
```

Fixed:

```froglet
var i = 0;
while (i < 3) {
    i += 1;
}
print(i);
```

Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1105

Summary (Editors/Language/froglet-language.json): Grouped import cannot be empty.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1106

Summary (Editors/Language/froglet-language.json): Unsupported declaration in a class body.
Usage examples whose prompt.md names it (the right form is their solution.flet; the wrong form and the message there were measured when written and are not re-checked): `class-field-defaults`, `class-named-constructor`, `class-readonly-field`, `iface-property`.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1107

Summary (Editors/Language/froglet-language.json): Invalid assignment target.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1108

Usage examples whose prompt.md names it (the right form is their solution.flet; the wrong form and the message there were measured when written and are not re-checked): `error-finally`.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1109

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1109` gives its family.

## FLET1110

Explanation (Froglet.Packages/FrogDiagnosticCatalog.cs, line 352): Syntax, compile time.
Cause: An if used as a value must say what the value is when the condition is false; a child block also only accepts expressions, initialized locals, if and for.
Fix: Add an else branch.

Fails with this code:

```froglet
var score = 12;
var label = if (score > 10) "high";
```

Fixed:

```froglet
var score = 12;
var label = if (score > 10) "high" else "low";
print(label);
```

Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1111

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1111` gives its family.

## FLET1112

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1112` gives its family.

## FLET1113

Summary (Editors/Language/froglet-language.json): A C-style cast (Enemy) thing: write thing as Enemy, or Int(x) for a number.
Explanation (Froglet.Packages/FrogDiagnosticCatalog.cs, line 529): Casts and type patterns, compile time.
Cause: A type in parentheses before a value, '(Enemy) thing' or '(Int) x', is a C-style cast, which Froglet does not have: a checked cast is written after the value, and a number is converted by a function.
Fix: Write 'thing as Enemy' (checked), 'thing as? Enemy' (null when it is not one), test first with 'if (thing is Enemy enemy)', or convert a number with Int(x) or Float(x).

Fails with this code:

```froglet
class Enemy { var hp: Int = 1; }
Any thing = Enemy();
var e = (Enemy) thing;
```

Fixed:

```froglet
class Enemy { var hp: Int = 1; }
Any thing = Enemy();
var e = thing as Enemy;
print(e.hp);
```

Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1114

Summary (Editors/Language/froglet-language.json): An extern block takes no annotation: annotate one-line externs instead.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1190

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1190` gives its family.

## FLET1201

Explanation (Froglet.Packages/FrogDiagnosticCatalog.cs, line 358): Names and types, compile time.
Cause: A variable, parameter or pattern binding is declared twice in the same scope.
Fix: Give the second one another name, or assign the existing variable instead of declaring it again.

Fails with this code:

```froglet
var score = 1;
var score = 2;
```

Fixed:

```froglet
var score = 1;
score = 2;
print(score);
```

Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1202

Summary (Editors/Language/froglet-language.json): Undefined value name.
Explanation (Froglet.Packages/FrogDiagnosticCatalog.cs, line 363): Names and types, compile time.
Cause: A name is used but nothing visible declares it: a typo, a variable declared in another block, or a symbol from another module that was not imported.
Fix: Correct the spelling, declare the name before using it, or import it.

Fails with this code:

```froglet
var score = 3;
print(scor);
```

Fixed:

```froglet
var score = 3;
print(score);
```

Usage examples whose prompt.md names it (the right form is their solution.flet; the wrong form and the message there were measured when written and are not re-checked): `class-init-defaults`, `class-this-required`, `enum-all-values`, `enum-text`, `fn-lambda`, `fn-named-args`, `module-include-all`, `print-values` and 1 more.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1203

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1203` gives its family.

## FLET1204

Summary (Editors/Language/froglet-language.json): Undefined function.
Explanation (Froglet.Packages/FrogDiagnosticCatalog.cs, line 369): Names and types, compile time.
Cause: A function is called but none with that name is visible.
Fix: Correct the spelling, define the function, or import it from its module.

Fails with this code:

```froglet
prnt("hello");
```

Fixed:

```froglet
print("hello");
```

Usage examples whose prompt.md names it (the right form is their solution.flet; the wrong form and the message there were measured when written and are not re-checked): `class-call-own-method`, `error-throw-catch`, `error-throw-expression`, `error-throw-to-result`, `fn-local-function`, `list-sum`, `module-exclude-std`.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1205

Summary (Editors/Language/froglet-language.json): Function, method, or constructor argument count mismatch.
Explanation (Froglet.Packages/FrogDiagnosticCatalog.cs, line 374): Names and types, compile time.
Cause: A function, constructor or Error is called with a different number of arguments than it declares.
Fix: Pass exactly the parameters the declaration lists, or give the missing ones default values.

Fails with this code:

```froglet
fun add(a: Int, b: Int): Int {
    return a + b;
}
print(add(1));
```

Fixed:

```froglet
fun add(a: Int, b: Int): Int {
    return a + b;
}
print(add(1, 2));
```

Usage examples whose prompt.md names it (the right form is their solution.flet; the wrong form and the message there were measured when written and are not re-checked): `set-membership`.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1206

Summary (Editors/Language/froglet-language.json): Assignment to a constant.
Explanation (Froglet.Packages/FrogDiagnosticCatalog.cs, line 379): Names and types, compile time.
Cause: A const can never be assigned again after its declaration.
Fix: Declare it with var if it has to change.

Fails with this code:

```froglet
const Int lives = 3;
lives = 2;
```

Fixed:

```froglet
var lives = 3;
lives = 2;
print(lives);
```

Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1207

Usage examples whose prompt.md names it (the right form is their solution.flet; the wrong form and the message there were measured when written and are not re-checked): `fn-overload`.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1209

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1209` gives its family.

## FLET1210

Explanation (Froglet.Packages/FrogDiagnosticCatalog.cs, line 384): Names and types, compile time.
Cause: return only means something inside a function; the top level of a file is not one.
Fix: Move the code into a function, or drop the return.

Fails with this code:

```froglet
return 1;
```

Fixed:

```froglet
fun one(): Int {
    return 1;
}
print(one());
```

Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1211

Summary (Editors/Language/froglet-language.json): A ref cannot be returned or stored in a variable, field, global, or collection.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1212

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1212` gives its family.

## FLET1213

Usage examples whose prompt.md names it (the right form is their solution.flet; the wrong form and the message there were measured when written and are not re-checked): `class-list-field`, `enum-text`, `error-match-result`, `fn-compose`, `list-is-empty`, `list-reverse`, `list-sort-by-field`, `list-sort-in-place` and 13 more.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1214

Summary (Editors/Language/froglet-language.json): Unknown annotation type.
Explanation (Froglet.Packages/FrogDiagnosticCatalog.cs, line 389): Names and types, compile time.
Cause: A type name is not known: a typo, or a class, record or enum that is neither declared nor imported.
Fix: Correct the name (types start with a capital letter: Int, String, List) or import the type.

Fails with this code:

```froglet
Strin name = "frog";
```

Fixed:

```froglet
String name = "frog";
print(name);
```

Usage examples whose prompt.md names it (the right form is their solution.flet; the wrong form and the message there were measured when written and are not re-checked): `enum-recursive`, `error-match-result`, `fn-void`, `generic-enum`.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1215

Summary (Editors/Language/froglet-language.json): Annotated variable or field assignment contract mismatch.
Explanation (Froglet.Packages/FrogDiagnosticCatalog.cs, line 394): Names and types, compile time.
Cause: A value of one type is stored in a variable, field or '??' fallback declared with another type.
Fix: Store a value of the declared type, convert it, or change the declaration.

Fails with this code:

```froglet
Int count = "three";
```

Fixed:

```froglet
Int count = 3;
print(count);
```

Usage examples whose prompt.md names it (the right form is their solution.flet; the wrong form and the message there were measured when written and are not re-checked): `generic-explicit-type`, `map-nested`.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1216

Summary (Editors/Language/froglet-language.json): Statically known call argument type mismatch.
Explanation (Froglet.Packages/FrogDiagnosticCatalog.cs, line 399): Names and types, compile time.
Cause: An argument, or a parameter's default value, does not have the type the parameter declares.
Fix: Pass a value of the parameter's type.

Fails with this code:

```froglet
fun add(a: Int, b: Int): Int {
    return a + b;
}
print(add(1, "two"));
```

Fixed:

```froglet
fun add(a: Int, b: Int): Int {
    return a + b;
}
print(add(1, 2));
```

Usage examples whose prompt.md names it (the right form is their solution.flet; the wrong form and the message there were measured when written and are not re-checked): `fn-list-of-functions`, `generic-higher-order`, `generic-nullable-result`, `iface-list`, `null-print`, `print-null`, `text-parse-int`.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1217

Summary (Editors/Language/froglet-language.json): Statically known function return type mismatch.
Explanation (Froglet.Packages/FrogDiagnosticCatalog.cs, line 404): Names and types, compile time.
Cause: A function returns a value whose type differs from the return type it declares.
Fix: Return a value of the declared type, or change the declared return type.

Fails with this code:

```froglet
fun half(n: Int): Int {
    return "half";
}
print(half(8));
```

Fixed:

```froglet
fun half(n: Int): Int {
    return n / 2;
}
print(half(8));
```

Usage examples whose prompt.md names it (the right form is their solution.flet; the wrong form and the message there were measured when written and are not re-checked): `async-declare`, `async-pool-for`, `error-enum-errors`, `generic-record`.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1218

Summary (Editors/Language/froglet-language.json): Annotated receiver type does not expose the requested member.
Usage examples whose prompt.md names it (the right form is their solution.flet; the wrong form and the message there were measured when written and are not re-checked): `list-insert-at`, `list-remove-value`, `text-join`.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1219

Summary (Editors/Language/froglet-language.json): Statically known for-loop collection is not a List, Map, Set or Deque.
Explanation (Froglet.Packages/FrogDiagnosticCatalog.cs, line 409): Names and types, compile time.
Cause: for (x in …) walks a List, Map, Set, Deque or a range; this value is none of them.
Fix: Iterate over a collection, or over a range such as 0..count.

Fails with this code:

```froglet
for (x in 42) {
    print(x);
}
```

Fixed:

```froglet
for (x in 0..3) {
    print(x);
}
```

Usage examples whose prompt.md names it (the right form is their solution.flet; the wrong form and the message there were measured when written and are not re-checked): `loop-string-chars`, `null-optional-loop`, `set-priority-queue`, `text-walk-characters`.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1220

Summary (Editors/Language/froglet-language.json): Statically known range start, end, or step is not an Int.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1221

Summary (Editors/Language/froglet-language.json): Statically known range step is zero.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1222

Summary (Editors/Language/froglet-language.json): break is used outside a loop.
Explanation (Froglet.Packages/FrogDiagnosticCatalog.cs, line 429): Names and types, compile time.
Cause: break leaves a loop, so it must be inside one.
Fix: Move it into the loop, or use return to leave a function.

Fails with this code:

```froglet
break;
```

Fixed:

```froglet
for (i in 0..10) {
    if (i == 3) {
        break;
    }
}
print("done");
```

Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1223

Summary (Editors/Language/froglet-language.json): continue is used outside a loop.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1224

Summary (Editors/Language/froglet-language.json): Statically known operator operand type mismatch.
Usage examples whose prompt.md names it (the right form is their solution.flet; the wrong form and the message there were measured when written and are not re-checked): `generic-compare`, `list-concat`, `list-fill-n`, `list-sort-strings-ignore-case`, `text-compare-order`, `text-concatenate`, `text-repeat`.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1225

Summary (Editors/Language/froglet-language.json): Unsupported generic type shape.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1226

Summary (Editors/Language/froglet-language.json): Statically incompatible typed collection element.
Usage examples whose prompt.md names it (the right form is their solution.flet; the wrong form and the message there were measured when written and are not re-checked): `null-filter-list`.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1227

Summary (Editors/Language/froglet-language.json): Statically non-Int List index or slice bound.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1228

Summary (Editors/Language/froglet-language.json): Invalid ref alias scope or const ref alias.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1229

Summary (Editors/Language/froglet-language.json): Event parameters cannot be ref.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1230

Summary (Editors/Language/froglet-language.json): Ref argument types are invariant.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1231

Summary (Editors/Language/froglet-language.json): Invalid, constant, or read-only ref target.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1232

Summary (Editors/Language/froglet-language.json): A call cannot receive two references that may alias.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1233

Summary (Editors/Language/froglet-language.json): Missing or unexpected ref argument modifier.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1234

Summary (Editors/Language/froglet-language.json): Numeric literal is outside the declared type range.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1235

Summary (Editors/Language/froglet-language.json): Invalid nullable type suffix or nullable type shape.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1236

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1236` gives its family.

## FLET1237

Summary (Editors/Language/froglet-language.json): A catch parameter cannot use ref.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1238

Summary (Editors/Language/froglet-language.json): A catch parameter must have type Error or an Error subclass.
Usage examples whose prompt.md names it (the right form is their solution.flet; the wrong form and the message there were measured when written and are not re-checked): `error-throw-catch`.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1239

Summary (Editors/Language/froglet-language.json): A call cannot receive a reference into a container together with the container.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1240

Summary (Editors/Language/froglet-language.json): Bare throw is allowed only inside a catch block.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1241

Summary (Editors/Language/froglet-language.json): A ref alias is used after its container was resized or replaced.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1242

Summary (Editors/Language/froglet-language.json): An is binding is only available as a direct if or while condition.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1243

Summary (Editors/Language/froglet-language.json): A using resource must implement Disposable.
Usage examples whose prompt.md names it (the right form is their solution.flet; the wrong form and the message there were measured when written and are not re-checked): `std-sync-semaphore`.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1244

Summary (Editors/Language/froglet-language.json): A safe member access cannot be assigned or used as a ref target.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1245

Summary (Editors/Language/froglet-language.json): Optional member access requires ?. or a non-null flow check.
Explanation (Froglet.Packages/FrogDiagnosticCatalog.cs, line 434): Names and types, compile time.
Cause: A member is read on a value that may be null (its type ends with ?), which would fail at run time.
Fix: Read it with ?. and give a fallback with ??, or check the value against null first.

Fails with this code:

```froglet
String? name = null;
print(name.length);
```

Fixed:

```froglet
String? name = null;
print(name?.length ?? 0);
```

Usage examples whose prompt.md names it (the right form is their solution.flet; the wrong form and the message there were measured when written and are not re-checked): `class-nullable-field`.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1246

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1246` gives its family.

## FLET1247

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1247` gives its family.

## FLET1248

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1248` gives its family.

## FLET1249

Summary (Editors/Language/froglet-language.json): A SortedSet or SortedMap key type is not a number type or String.
Usage examples whose prompt.md names it (the right form is their solution.flet; the wrong form and the message there were measured when written and are not re-checked): `list-max-by`, `record-sort-list`.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1250

Usage examples whose prompt.md names it (the right form is their solution.flet; the wrong form and the message there were measured when written and are not re-checked): `class-type-test`.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1251

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1251` gives its family.

## FLET1252

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1252` gives its family.

## FLET1253

Usage examples whose prompt.md names it (the right form is their solution.flet; the wrong form and the message there were measured when written and are not re-checked): `enum-plain`.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1254

Usage examples whose prompt.md names it (the right form is their solution.flet; the wrong form and the message there were measured when written and are not re-checked): `enum-match`.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1255

Usage examples whose prompt.md names it (the right form is their solution.flet; the wrong form and the message there were measured when written and are not re-checked): `enum-match-literal`, `enum-nested-pattern`.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1256

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1256` gives its family.

## FLET1257

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1257` gives its family.

## FLET1258

Usage examples whose prompt.md names it (the right form is their solution.flet; the wrong form and the message there were measured when written and are not re-checked): `error-result`.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1259

Summary (Editors/Language/froglet-language.json): A persistent collection is written in place, or the new collection an update returns is dropped.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1260

Summary (Editors/Language/froglet-language.json): Duplicate event contract.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1261

Summary (Editors/Language/froglet-language.json): Event contract parameters require types.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1262

Summary (Editors/Language/froglet-language.json): Event is not available in this module.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1263

Summary (Editors/Language/froglet-language.json): Event parameter or argument count mismatch.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1264

Summary (Editors/Language/froglet-language.json): Event handler parameter type mismatch.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1265

Summary (Editors/Language/froglet-language.json): Native events cannot be emitted by Froglet.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1266

Summary (Editors/Language/froglet-language.json): Event handlers cannot return a value.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1267

Summary (Editors/Language/froglet-language.json): An imported source event can only be emitted by its declaring module.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1268

Usage examples whose prompt.md names it (the right form is their solution.flet; the wrong form and the message there were measured when written and are not re-checked): `error-question-mark`.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1269

Usage examples whose prompt.md names it (the right form is their solution.flet; the wrong form and the message there were measured when written and are not re-checked): `error-question-mark`.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1270

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1270` gives its family.

## FLET1271

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1271` gives its family.

## FLET1272

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1272` gives its family.

## FLET1273

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1273` gives its family.

## FLET1274

Usage examples whose prompt.md names it (the right form is their solution.flet; the wrong form and the message there were measured when written and are not re-checked): `record-with`.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1275

Usage examples whose prompt.md names it (the right form is their solution.flet; the wrong form and the message there were measured when written and are not re-checked): `recipe-command-line`.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1276

Usage examples whose prompt.md names it (the right form is their solution.flet; the wrong form and the message there were measured when written and are not re-checked): `record-declare`, `record-optional-field`.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1277

Usage examples whose prompt.md names it (the right form is their solution.flet; the wrong form and the message there were measured when written and are not re-checked): `generic-class`.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1278

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1278` gives its family.

## FLET1279

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1279` gives its family.

## FLET1280

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1280` gives its family.

## FLET1281

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1281` gives its family.

## FLET1282

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1282` gives its family.

## FLET1283

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1283` gives its family.

## FLET1284

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1284` gives its family.

## FLET1285

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1285` gives its family.

## FLET1286

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1286` gives its family.

## FLET1287

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1287` gives its family.

## FLET1288

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1288` gives its family.

## FLET1289

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1289` gives its family.

## FLET1290

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1290` gives its family.

## FLET1291

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1291` gives its family.

## FLET1292

Usage examples whose prompt.md names it (the right form is their solution.flet; the wrong form and the message there were measured when written and are not re-checked): `fn-named-args`.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1293

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1293` gives its family.

## FLET1294

Usage examples whose prompt.md names it (the right form is their solution.flet; the wrong form and the message there were measured when written and are not re-checked): `error-fields-constructor`.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1295

Usage examples whose prompt.md names it (the right form is their solution.flet; the wrong form and the message there were measured when written and are not re-checked): `fn-default-params`.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1296

Explanation (Froglet.Packages/FrogDiagnosticCatalog.cs, line 439): Names and types, compile time.
Cause: Once a parameter has a default value, every parameter after it needs one too.
Fix: Move the required parameters first.

Fails with this code:

```froglet
fun move(steps: Int = 1, speed: Int) {
    print(steps * speed);
}
```

Fixed:

```froglet
fun move(speed: Int, steps: Int = 1) {
    print(steps * speed);
}
move(2);
```

Usage examples whose prompt.md names it (the right form is their solution.flet; the wrong form and the message there were measured when written and are not re-checked): `fn-default-params`.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1297

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1297` gives its family.

## FLET1298

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1298` gives its family.

## FLET1299

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1299` gives its family.

## FLET1301

Summary (Editors/Language/froglet-language.json): Invalid source import or source import without an entry file path.
Usage examples whose prompt.md names it (the right form is their solution.flet; the wrong form and the message there were measured when written and are not re-checked): `module-include-alias`.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1302

Summary (Editors/Language/froglet-language.json): Imported source module cannot be read.
Explanation (Froglet.Packages/FrogDiagnosticCatalog.cs, line 444): Modules, imports and exports, compile time.
Cause: The file an import or include names cannot be read. A module path maps to a file relative to the entry file: import tools.{shown} reads tools.flet next to it.
Fix: Check the spelling of the module and that its file exists.

Fails with this code:

```froglet
// file: tools.flet
export fun shown(): Int {
    return 1;
}
// file: main.flet
import tool.{shown};
print(shown());
```

Fixed:

```froglet
// file: tools.flet
export fun shown(): Int {
    return 1;
}
// file: main.flet
import tools.{shown};
print(shown());
```

Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1303

Summary (Editors/Language/froglet-language.json): Source import cycle.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1304

Summary (Editors/Language/froglet-language.json): Duplicate exported name.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1305

Summary (Editors/Language/froglet-language.json): Only functions can be exported.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1306

Summary (Editors/Language/froglet-language.json): Imported source or native symbol is missing or private.
Explanation (Froglet.Packages/FrogDiagnosticCatalog.cs, line 450): Modules, imports and exports, compile time.
Cause: A module is imported correctly, but the symbol asked for is not exported by it: declarations are private to their file unless marked export.
Fix: Add export in front of the declaration, or import a symbol the module does export.

Fails with this code:

```froglet
// file: tools.flet
fun helper(): Int {
    return 2;
}
// file: main.flet
import tools.{helper};
print(helper());
```

Fixed:

```froglet
// file: tools.flet
export fun helper(): Int {
    return 2;
}
// file: main.flet
import tools.{helper};
print(helper());
```

Usage examples whose prompt.md names it (the right form is their solution.flet; the wrong form and the message there were measured when written and are not re-checked): `module-import-names`.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1307

Summary (Editors/Language/froglet-language.json): Imported module contains an event or executable top-level statement.
Explanation (Froglet.Packages/FrogDiagnosticCatalog.cs, line 464): Modules, imports and exports, compile time.
Cause: Only the entry file runs code at its top level; an imported module may only declare things (functions, classes, records, enums, and variables of its own, which are set before the entry runs).
Fix: Move the statements into the entry file, or into a function the entry file calls.

Fails with this code:

```froglet
// file: tools.flet
print("loading tools");
export fun shown(): Int {
    return 1;
}
// file: main.flet
import tools.{shown};
print(shown());
```

Fixed:

```froglet
// file: tools.flet
export fun shown(): Int {
    return 1;
}
// file: main.flet
import tools.{shown};
print("loading tools");
print(shown());
```

Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1308

Summary (Editors/Language/froglet-language.json): Duplicate or conflicting local import name.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1309

Summary (Editors/Language/froglet-language.json): Import or export is outside module scope.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1310

Summary (Editors/Language/froglet-language.json): Distinct imported source types share the same declared name.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1311

Explanation (Froglet.Packages/FrogDiagnosticCatalog.cs, line 456): Modules, imports and exports, compile time.
Cause: An import or include names a declaration another package marks internal: internal fun, class, interface and the like are exported to the modules of their own package only, not to the packages that use it.
Fix: Use what the package exports (export), or move the code into that package if it is yours.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1312

Explanation (Froglet.Packages/FrogDiagnosticCatalog.cs, line 460): Modules, imports and exports, compile time.
Cause: An import or include names a module of a package whose manifest lists its API modules (api { modules = [...] }): its other modules are its implementation, and the packages that use it cannot import them.
Fix: Import one of the modules the message lists, or, in the package, add the module to its api block.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1350

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1350` gives its family.

## FLET1351

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1351` gives its family.

## FLET1352

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1352` gives its family.

## FLET1353

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1353` gives its family.

## FLET1401

Summary (Editors/Language/froglet-language.json): Invalid class placement or class member.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1402

Summary (Editors/Language/froglet-language.json): Duplicate class or class member.
Usage examples whose prompt.md names it (the right form is their solution.flet; the wrong form and the message there were measured when written and are not re-checked): `class-private-field`.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1403

Summary (Editors/Language/froglet-language.json): Missing field or method, or unknown class receiver for field assignment.
Usage examples whose prompt.md names it (the right form is their solution.flet; the wrong form and the message there were measured when written and are not re-checked): `class-static-members`, `fn-method-callback`.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1404

Summary (Editors/Language/froglet-language.json): Cannot assign to a constant field.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1405

Summary (Editors/Language/froglet-language.json): Class field default must be a literal.
Usage examples whose prompt.md names it (the right form is their solution.flet; the wrong form and the message there were measured when written and are not re-checked): `class-field-defaults`.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1407

Summary (Editors/Language/froglet-language.json): Constructor declaration is outside a class.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1408

Summary (Editors/Language/froglet-language.json): Constructor returns an explicit value.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1409

Summary (Editors/Language/froglet-language.json): Invalid toString, equals, or hashCode signature.
Usage examples whose prompt.md names it (the right form is their solution.flet; the wrong form and the message there were measured when written and are not re-checked): `class-equals-hashcode`.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1410

Summary (Editors/Language/froglet-language.json): equals and hashCode must be declared together.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1411

Summary (Editors/Language/froglet-language.json): Private field is accessed outside its declaring class.
Usage examples whose prompt.md names it (the right form is their solution.flet; the wrong form and the message there were measured when written and are not re-checked): `class-private-field`.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1412

Summary (Editors/Language/froglet-language.json): Readonly field is written or referenced outside its declaring class.
Usage examples whose prompt.md names it (the right form is their solution.flet; the wrong form and the message there were measured when written and are not re-checked): `class-readonly-field`.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1413

Summary (Editors/Language/froglet-language.json): A class field cannot combine const and readonly.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1414

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1414` gives its family.

## FLET1415

Summary (Editors/Language/froglet-language.json): An abstract method cannot declare a body.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1416

Summary (Editors/Language/froglet-language.json): An interface method cannot declare a body.
Usage examples whose prompt.md names it (the right form is their solution.flet; the wrong form and the message there were measured when written and are not re-checked): `iface-default-method`.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1417

Summary (Editors/Language/froglet-language.json): A concrete function or method requires a body.
Explanation (Froglet.Packages/FrogDiagnosticCatalog.cs, line 470): Functions, classes and members, compile time.
Cause: A function or method is declared without a body; only extern, abstract and interface members have none.
Fix: Give it a body in braces.

Fails with this code:

```froglet
fun double(n: Int): Int
print(1);
```

Fixed:

```froglet
fun double(n: Int): Int {
    return n * 2;
}
print(double(1));
```

Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1418

Summary (Editors/Language/froglet-language.json): An abstract function is allowed only in an abstract class or interface context.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1419

Summary (Editors/Language/froglet-language.json): An interface cannot declare a constructor.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1420

Summary (Editors/Language/froglet-language.json): Type inheritance contains a cycle.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1421

Summary (Editors/Language/froglet-language.json): A base class is unknown.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1422

Summary (Editors/Language/froglet-language.json): An interface cannot be extended as a class.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1423

Summary (Editors/Language/froglet-language.json): An implemented or inherited interface is unknown.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1424

Summary (Editors/Language/froglet-language.json): A type in an interface list is not an interface.
Usage examples whose prompt.md names it (the right form is their solution.flet; the wrong form and the message there were measured when written and are not re-checked): `class-inheritance`.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1425

Summary (Editors/Language/froglet-language.json): An overriding or implementing method does not match its inherited signature.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1426

Summary (Editors/Language/froglet-language.json): A concrete class does not implement an inherited abstract method.
Usage examples whose prompt.md names it (the right form is their solution.flet; the wrong form and the message there were measured when written and are not re-checked): `iface-several`.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1427

Summary (Editors/Language/froglet-language.json): An interface cannot be instantiated.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1428

Summary (Editors/Language/froglet-language.json): An abstract class cannot be instantiated.
Usage examples whose prompt.md names it (the right form is their solution.flet; the wrong form and the message there were measured when written and are not re-checked): `class-abstract`.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1430

Summary (Editors/Language/froglet-language.json): An override method does not match an inherited method.
Usage examples whose prompt.md names it (the right form is their solution.flet; the wrong form and the message there were measured when written and are not re-checked): `class-override`, `class-tostring`.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1431

Summary (Editors/Language/froglet-language.json): An interface method cannot use the override modifier.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1432

Summary (Editors/Language/froglet-language.json): The override modifier is only valid on class methods.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1433

Summary (Editors/Language/froglet-language.json): An abstract inherited method cannot be called through super.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1434

Summary (Editors/Language/froglet-language.json): No inherited method is available through super.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1435

Summary (Editors/Language/froglet-language.json): A concrete Disposable class must implement dispose() with no parameters.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1436

Summary (Editors/Language/froglet-language.json): A struct cannot be abstract or extend a base class.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1437

Summary (Editors/Language/froglet-language.json): A static method cannot be abstract or override an instance method.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1438

Summary (Editors/Language/froglet-language.json): A type does not expose the requested static member.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1439

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1439` gives its family.

## FLET1440

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1440` gives its family.

## FLET1441

Summary (Editors/Language/froglet-language.json): No overload of the called name accepts these arguments.
Explanation (Froglet.Packages/FrogDiagnosticCatalog.cs, line 475): Functions, classes and members, compile time.
Cause: A call names an overloaded function, method or constructor, but no overload accepts its arguments: their count, their names or their types fit none. The message lists every overload.
Fix: Pass arguments one of the listed overloads accepts, or add an overload for these.

Fails with this code:

```froglet
fun show(value: Int): String {
    return "int";
}
fun show(value: String): String {
    return "string";
}
print(show(true));
```

Fixed:

```froglet
fun show(value: Int): String {
    return "int";
}
fun show(value: String): String {
    return "string";
}
print(show(1));
```

Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1442

Summary (Editors/Language/froglet-language.json): Two overloads could both accept the same call: overloads must be disjoint.
Explanation (Froglet.Packages/FrogDiagnosticCatalog.cs, line 483): Functions, classes and members, compile time.
Cause: Two declarations of one name could both accept the same call, so they cannot be overloads. Overloads must differ in a parameter whose types cannot hold the same value: Any overlaps every type, all numeric types overlap each other (Int, Float and every exact width), a class overlaps its subclasses and interfaces, and a default parameter lets one declaration accept the other's argument count.
Fix: Give one of them another name, or make a parameter's type disjoint from the other's (String and Int, two unrelated classes, two records).

Fails with this code:

```froglet
fun area(size: Int): Int {
    return size * size;
}
fun area(size: Float): Int {
    return 0;
}
print(area(2));
```

Fixed:

```froglet
fun area(size: Int): Int {
    return size * size;
}
fun areaOf(size: Float): Int {
    return 0;
}
print(area(2));
```

Usage examples whose prompt.md names it (the right form is their solution.flet; the wrong form and the message there were measured when written and are not re-checked): `fn-overload`.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1443

Summary (Editors/Language/froglet-language.json): An overloaded name used as a value needs a function type that picks one overload.
Explanation (Froglet.Packages/FrogDiagnosticCatalog.cs, line 494): Functions, classes and members, compile time.
Cause: An overloaded name is used as a value without a call, and nothing says which overload it means.
Fix: Give the reference a function type that names one overload's parameter types: a typed variable, or a parameter of function type.

Fails with this code:

```froglet
fun show(value: Int): String {
    return "int";
}
fun show(value: String): String {
    return "string";
}
var f = show
print(f(1));
```

Fixed:

```froglet
fun show(value: Int): String {
    return "int";
}
fun show(value: String): String {
    return "string";
}
var f: fun(Int): String = show
print(f(1));
```

Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1444

Summary (Editors/Language/froglet-language.json): A value hook (toString, equals, hashCode, dispose) cannot be overloaded.
Explanation (Froglet.Packages/FrogDiagnosticCatalog.cs, line 502): Functions, classes and members, compile time.
Cause: toString, equals, hashCode and dispose are value hooks the runtime calls by name, so a class cannot declare a second one with other parameters.
Fix: Keep the hook's own signature and give the other method another name.

Fails with this code:

```froglet
class Price {
    var cents: Int = 0
    fun toString(): String { return "price"; }
    fun toString(currency: String): String { return currency; }
}
print(Price());
```

Fixed:

```froglet
class Price {
    var cents: Int = 0
    fun toString(): String { return "price"; }
    fun format(currency: String): String { return currency; }
}
print(Price());
```

Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1445

Summary (Editors/Language/froglet-language.json): A generic function cannot be overloaded yet.
Explanation (Froglet.Packages/FrogDiagnosticCatalog.cs, line 510): Functions, classes and members, compile time.
Cause: A generic function cannot be overloaded yet: inferring its type arguments and choosing an overload would have to be solved together.
Fix: Give the generic function or the other declaration another name.

Fails with this code:

```froglet
fun first<T>(items: List<T>): T {
    return items[0];
}
fun first(text: String): String {
    return text;
}
print(first([1, 2]));
```

Fixed:

```froglet
fun first<T>(items: List<T>): T {
    return items[0];
}
fun firstLetter(text: String): String {
    return text;
}
print(first([1, 2]));
```

Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1446

Summary (Editors/Language/froglet-language.json): super(...) or super.name(...) is only allowed as the first statement of a constructor.
Explanation (Froglet.Packages/FrogDiagnosticCatalog.cs, line 518): Functions, classes and members, compile time.
Cause: super(...) or super.name(...) runs a base-class constructor, so it is only allowed as the first statement of a constructor, in a class that extends another class, and naming a constructor that base class has.
Fix: Move the call to the first line of the init, or call an ordinary method instead.

Fails with this code:

```froglet
class Base {
    var a: Int = 0
    init(a: Int) { this.a = a; }
}
class Derived extends Base {
    var b: Int = 0
    init(a: Int) {
        this.b = 1
        super(a)
    }
}
print(Derived(2).a);
```

Fixed:

```froglet
class Base {
    var a: Int = 0
    init(a: Int) { this.a = a; }
}
class Derived extends Base {
    var b: Int = 0
    init(a: Int) {
        super(a)
        this.b = 1
    }
}
print(Derived(2).a);
```

Usage examples whose prompt.md names it (the right form is their solution.flet; the wrong form and the message there were measured when written and are not re-checked): `class-super-method`, `error-custom-class`.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1470

Summary (Editors/Language/froglet-language.json): A cast or a type pattern can never succeed: no value of the static type has the target type.
Explanation (Froglet.Packages/FrogDiagnosticCatalog.cs, line 536): Casts and type patterns, compile time.
Cause: A cast ('as' or 'as?') or a type pattern in a match can never succeed: no value of the static type can be of the target type. Two classes unrelated by inheritance, a String cast to a number or a record, null cast to a type without '?', and a newtype read through a cast are all refused.
Fix: Cast from a type the value may really have (Any, a base class, an interface), cast to 'T?' or use 'as?' for a value that may be null, and read a newtype with '.value'.

Fails with this code:

```froglet
class Player { }
class Enemy { }
Player p = Player();
var e = p as Enemy;
```

Fixed:

```froglet
class Player { }
class Enemy extends Player { var damage: Int = 7; }
Player p = Enemy();
var e = p as Enemy;
print(e.damage);
```

Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1471

Summary (Editors/Language/froglet-language.json): Warning: a redundant cast, an upcast or a cast to the type the value already has.
Explanation (Froglet.Packages/FrogDiagnosticCatalog.cs, line 545): Casts and type patterns, compile time.
Cause: A warning: the cast cannot fail, because the value's static type already is the target. That is an upcast to a base class or an interface, or a cast to the type the value has. The program still runs.
Fix: Remove the cast, or declare the variable with the type you want: Base b = enemy;

Fails with this code:

```froglet
class Base { }
class Enemy extends Base { }
Enemy e = Enemy();
var b = e as Base;
```

Fixed:

```froglet
class Base { }
class Enemy extends Base { }
Enemy e = Enemy();
Base b = e;
print(b is Enemy);
```

Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1472

Summary (Editors/Language/froglet-language.json): 'as' between two numeric types: a cast never converts a number; use Int(x) or Float(x).
Explanation (Froglet.Packages/FrogDiagnosticCatalog.cs, line 551): Casts and type patterns, compile time.
Cause: 'as' was used between two different numeric types. A cast never converts a number: 3.7 as Int would have to choose between truncating and rounding, and 3 as Float between keeping an Int and making a Float.
Fix: Convert with Int(x), which truncates toward zero, or with Float(x). From a value of type Any or Number, 'as Int' is a real test and is allowed.

Fails with this code:

```froglet
Float price = 3.7;
var whole = price as Int;
```

Fixed:

```froglet
Float price = 3.7;
var whole = Int(price);
print(whole);
```

Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1473

Summary (Editors/Language/froglet-language.json): A for-in names a key and a value over something that yields one item per step (only maps yield two), or names both with one name.
Explanation (Froglet.Packages/FrogDiagnosticCatalog.cs, line 414): Names and types, compile time.
Cause: A for-in names one variable, or two over a Map, SortedMap or PersistentMap: for (key, value in map). A List, Set, Deque, range or 'for await' source yields one item per step, so its loop names one; no source takes three names or more; the key and the value need two different names.
Fix: Name one variable, for (item in items), or iterate over a map. For a position and an item, count it yourself or walk a range of indices.

Fails with this code:

```froglet
List<String> names = ["frog", "toad"];
for (i, name in names) {
    print(i, name);
}
```

Fixed:

```froglet
Map<String, Int> ages = {frog: 2, toad: 4};
for (name, age in ages) {
    print(name, age);
}
```

Usage examples whose prompt.md names it (the right form is their solution.flet; the wrong form and the message there were measured when written and are not re-checked): `loop-with-index`.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1474

Explanation (Froglet.Packages/FrogDiagnosticCatalog.cs, line 422): Names and types, compile time.
Cause: In a for source, a postfix '?' on a nullable value, for (item in items?), skips the loop when the value is null. The value in front of it is never null (its type has no '?', or it is the literal null, or an if test or an earlier ? already ruled null out), so there is nothing to skip.
Fix: Remove the '?': for (item in items). Declare the variable as T? where it may really be null.

Fails with this code:

```froglet
List<Int> items = [1, 2];
for (item in items?) {
    print(item);
}
```

Fixed:

```froglet
List<Int>? items = [1, 2];
for (item in items?) {
    print(item);
}
```

Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1501

Summary (Editors/Language/froglet-language.json): Unknown project.pad setting, or invalid native module name.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1502

Summary (Editors/Language/froglet-language.json): Duplicate project auto-include.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1503

Summary (Editors/Language/froglet-language.json): Project manifest cannot be read.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1504

Summary (Editors/Language/froglet-language.json): Auto-included native module is not registered by the host.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1505

Summary (Editors/Language/froglet-language.json): Invalid project startup declaration or unsafe startup file path.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1506

Summary (Editors/Language/froglet-language.json): Duplicate project startup declaration.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1507

Summary (Editors/Language/froglet-language.json): Invalid project feature authorization declaration.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1508

Summary (Editors/Language/froglet-language.json): Duplicate project feature authorization.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1509

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1509` gives its family.

## FLET1510

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1510` gives its family.

## FLET1511

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1511` gives its family.

## FLET1512

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1512` gives its family.

## FLET1513

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1513` gives its family.

## FLET1514

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1514` gives its family.

## FLET1515

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1515` gives its family.

## FLET1516

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1516` gives its family.

## FLET1517

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1517` gives its family.

## FLET1518

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1518` gives its family.

## FLET1519

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1519` gives its family.

## FLET1520

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1520` gives its family.

## FLET1521

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1521` gives its family.

## FLET1522

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1522` gives its family.

## FLET1523

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1523` gives its family.

## FLET1524

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1524` gives its family.

## FLET1525

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1525` gives its family.

## FLET1526

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1526` gives its family.

## FLET1527

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1527` gives its family.

## FLET1528

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1528` gives its family.

## FLET1529

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1529` gives its family.

## FLET1530

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1530` gives its family.

## FLET1531

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1531` gives its family.

## FLET1532

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1532` gives its family.

## FLET1601

Summary (Editors/Language/froglet-language.json): The requested feature manifest is not installed.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1602

Summary (Editors/Language/froglet-language.json): The requested feature is not authorized by the project.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1603

Summary (Editors/Language/froglet-language.json): The requested feature requires an ungranted permission.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1604

Summary (Editors/Language/froglet-language.json): The requested feature requires a missing include module.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1605

Summary (Editors/Language/froglet-language.json): The requested feature is incompatible with another active feature.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1606

Summary (Editors/Language/froglet-language.json): The feature is used more than once in this source module.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1621

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1621` gives its family.

## FLET1622

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1622` gives its family.

## FLET1623

Usage examples whose prompt.md names it (the right form is their solution.flet; the wrong form and the message there were measured when written and are not re-checked): `set-union-intersection`.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1624

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1624` gives its family.

## FLET1625

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1625` gives its family.

## FLET1626

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1626` gives its family.

## FLET1627

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1627` gives its family.

## FLET1701

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1701` gives its family.

## FLET1702

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1702` gives its family.

## FLET1703

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1703` gives its family.

## FLET1704

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1704` gives its family.

## FLET1705

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1705` gives its family.

## FLET1706

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1706` gives its family.

## FLET1707

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1707` gives its family.

## FLET1708

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1708` gives its family.

## FLET1709

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1709` gives its family.

## FLET1710

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1710` gives its family.

## FLET1711

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1711` gives its family.

## FLET1712

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1712` gives its family.

## FLET1713

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1713` gives its family.

## FLET1714

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1714` gives its family.

## FLET1715

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1715` gives its family.

## FLET1716

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1716` gives its family.

## FLET1717

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1717` gives its family.

## FLET1718

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1718` gives its family.

## FLET1719

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1719` gives its family.

## FLET1720

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1720` gives its family.

## FLET1725

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1725` gives its family.

## FLET1730

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1730` gives its family.

## FLET1731

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1731` gives its family.

## FLET1732

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1732` gives its family.

## FLET1733

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1733` gives its family.

## FLET1734

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1734` gives its family.

## FLET1735

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1735` gives its family.

## FLET1736

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1736` gives its family.

## FLET1737

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1737` gives its family.

## FLET1738

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1738` gives its family.

## FLET1739

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1739` gives its family.

## FLET1740

Explanation (Froglet.Packages/FrogDiagnosticCatalog.cs, line 693): Packages and language extensions, compile time.
Cause: A language-extension package (froglet-package.json) is larger than 256 KB. Packages are data written by someone else, so Froglet refuses to read one that large rather than spend the time and memory.
Fix: Split the package into smaller packages, or remove what it does not need (long documentation, unused syntaxes). Docs/froglet/security.md lists every limit.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1741

Explanation (Froglet.Packages/FrogDiagnosticCatalog.cs, line 698): Packages and language extensions, compile time.
Cause: A package nests too deeply: JSON objects and arrays deeper than 32 levels, optional/repeat/choice pattern elements deeper than 4, or expression templates deeper than 8.
Fix: Flatten the pattern or the template. Docs/froglet/security.md lists every limit.
Its programs are built by C# code in the catalogue; `frog explain FLET1741` prints them.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1742

Explanation (Froglet.Packages/FrogDiagnosticCatalog.cs, line 704): Packages and language extensions, compile time.
Cause: A package has too many of something, or something too long: more than 32 features, 128 syntaxes or 128 annotations, 64 pattern elements in one syntax, 16 declarations in one lowering, a repeat of more than 256, or a string over its length.
Fix: Stay within the limit the message names. Docs/froglet/security.md lists every limit.
Its programs are built by C# code in the catalogue; `frog explain FLET1742` prints them.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1743

Explanation (Froglet.Packages/FrogDiagnosticCatalog.cs, line 711): Packages and language extensions, compile time.
Cause: An id or a name in a package uses characters outside its strict alphabet. Package, dependency and syntax ids use [a-z0-9._-]; feature names are dotted lower-case names (vendor.feature); keywords, captures, annotations and parameters are ASCII identifiers. ASCII only, so no two names can look alike.
Its programs are built by C# code in the catalogue; `frog explain FLET1743` prints them.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1744

Explanation (Froglet.Packages/FrogDiagnosticCatalog.cs, line 718): Packages and language extensions, compile time.
Cause: A package starts a syntax with a core Froglet keyword (if, else, for, while, return, fun, class, record, enum, import, include, using, var, on, …) or declares an annotation named like one or like @allow. A package may add words to the language, never redefine or shadow its own.
Fix: Pick another keyword for the syntax.
Its programs are built by C# code in the catalogue; `frog explain FLET1744` prints them.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1745

Explanation (Froglet.Packages/FrogDiagnosticCatalog.cs, line 725): Packages and language extensions, compile time.
Cause: Two packages claim the same syntax keyword or the same annotation name, and a file turns both on (with 'use', 'with syntax', the project's syntax list or a required library). Which one a line means would be a guess, so it is an error; the message names both. Installing both is fine while each file has one on.
Fix: Turn one of them off in this file, deny one in project.pad (syntax.deny = [other.twice]), or ask one author to rename the keyword.
Its programs are built by C# code in the catalogue; `frog explain FLET1745` prints them.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1746

Explanation (Froglet.Packages/FrogDiagnosticCatalog.cs, line 739): Packages and language extensions, compile time.
Cause: Lowering the extensions of a module spent its expansion budget, or generated a name or a string that is too long. Each nested use of a syntax that copies what it captures several times multiplies the work; the budget stops it long before the compiler, the editor or the playground freezes.
Fix: Make the lowering use each capture once, or nest the construct less.
Its programs are built by C# code in the catalogue; `frog explain FLET1746` prints them.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1747

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1747` gives its family.

## FLET1748

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1748` gives its family.

## FLET1749

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1749` gives its family.

## FLET1750

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1750` gives its family.

## FLET1751

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1751` gives its family.

## FLET1752

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1752` gives its family.

## FLET1753

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1753` gives its family.

## FLET1754

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1754` gives its family.

## FLET1755

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1755` gives its family.

## FLET1756

Explanation (Froglet.Packages/FrogDiagnosticCatalog.cs, line 755): Packages and language extensions, compile time.
Cause: A 'syntax' or 'syntax.deny' list of project.pad holds something that is not a syntax name, or a name twice. Each name is written bare: a library, a package, a feature or a keyword (pool, acme.units).
Fix: Write the name without quotes, once: syntax = [acme.shared].
Its programs are built by C# code in the catalogue; `frog explain FLET1756` prints them.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1757

Explanation (Froglet.Packages/FrogDiagnosticCatalog.cs, line 761): Packages and language extensions, compile time.
Cause: A name in the project's 'syntax' list matches no installed syntax: no library, package, feature, keyword or annotation of that name. A misspelt name would otherwise leave the syntax off without a word.
Fix: Fix the name (the message lists the installed packages that bring syntax), or install the library.
Its programs are built by C# code in the catalogue; `frog explain FLET1757` prints them.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1758

Explanation (Froglet.Packages/FrogDiagnosticCatalog.cs, line 767): Packages and language extensions, compile time.
Cause: A warning: a name in 'syntax.deny' matches no installed syntax yet. A project may refuse a syntax before any library brings it, so this is no error; check the spelling.
Fix: Fix the name if it is misspelt; leave it if you mean to refuse a syntax ahead of time.
Its programs are built by C# code in the catalogue; `frog explain FLET1758` prints them.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1759

Explanation (Froglet.Packages/FrogDiagnosticCatalog.cs, line 773): Packages and language extensions, compile time.
Cause: A file writes the keyword of a syntax that project.pad's 'syntax.deny' refuses. The deny always wins: over a library that requires its syntax, over 'import x with syntax' and over 'use'. The message names the line of project.pad that denies it.
Fix: Write the construct in plain Froglet, or remove the name from syntax.deny.
Its programs are built by C# code in the catalogue; `frog explain FLET1759` prints them.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1760

Explanation (Froglet.Packages/FrogDiagnosticCatalog.cs, line 780): Packages and language extensions, compile time.
Cause: A file asks for a syntax that project.pad denies, with 'use' or with 'import x with syntax'. The project has the last word: the request is refused rather than silently ignored.
Fix: Remove the 'use' line (or 'with syntax'), or remove the name from syntax.deny.
Its programs are built by C# code in the catalogue; `frog explain FLET1760` prints them.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1761

Explanation (Froglet.Packages/FrogDiagnosticCatalog.cs, line 786): Packages and language extensions, compile time.
Cause: An import or include ends in 'with syntax', but the module belongs to no installed library that brings syntax: there is nothing to turn on.
Fix: Remove 'with syntax', or install the library whose syntax you want.

Fails with this code:

```froglet
// file: tools.flet
export fun shown(): Int {
    return 1;
}
// file: main.flet
import tools.{shown} with syntax
print(shown());
```

Fixed:

```froglet
// file: tools.flet
export fun shown(): Int {
    return 1;
}
// file: main.flet
import tools.{shown}
print(shown());
```

Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1762

Explanation (Froglet.Packages/FrogDiagnosticCatalog.cs, line 794): Packages and language extensions, compile time.
Cause: A warning: the same name is in both 'syntax' and 'syntax.deny'. The deny wins, so the syntax stays off.
Fix: Keep the name in one list only.
Its programs are built by C# code in the catalogue; `frog explain FLET1762` prints them.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1801

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1801` gives its family.

## FLET1850

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1850` gives its family.

## FLET1851

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1851` gives its family.

## FLET1852

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1852` gives its family.

## FLET1853

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1853` gives its family.

## FLET1854

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1854` gives its family.

## FLET1855

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1855` gives its family.

## FLET1856

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1856` gives its family.

## FLET1857

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1857` gives its family.

## FLET1858

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1858` gives its family.

## FLET1859

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1859` gives its family.

## FLET1860

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1860` gives its family.

## FLET1861

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1861` gives its family.

## FLET1870

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1870` gives its family.

## FLET1871

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1871` gives its family.

## FLET1872

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1872` gives its family.

## FLET1873

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1873` gives its family.

## FLET1874

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1874` gives its family.

## FLET1875

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1875` gives its family.

## FLET1876

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1876` gives its family.

## FLET1901

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1901` gives its family.

## FLET1902

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1902` gives its family.

## FLET1910

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1910` gives its family.

## FLET1911

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1911` gives its family.

## FLET1912

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1912` gives its family.

## FLET1913

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1913` gives its family.

## FLET1914

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1914` gives its family.

## FLET1915

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1915` gives its family.

## FLET1916

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1916` gives its family.

## FLET1917

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1917` gives its family.

## FLET1918

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1918` gives its family.

## FLET1919

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1919` gives its family.

## FLET1920

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1920` gives its family.

## FLET1921

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1921` gives its family.

## FLET1922

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1922` gives its family.

## FLET1931

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1931` gives its family.

## FLET1932

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1932` gives its family.

## FLET1933

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1933` gives its family.

## FLET1934

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1934` gives its family.

## FLET1935

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1935` gives its family.

## FLET1945

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1945` gives its family.

## FLET1960

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1960` gives its family.

## FLET1961

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1961` gives its family.

## FLET1962

Usage examples whose prompt.md names it (the right form is their solution.flet; the wrong form and the message there were measured when written and are not re-checked): `async-entry-point`.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1963

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1963` gives its family.

## FLET1965

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1965` gives its family.

## FLET1966

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1966` gives its family.

## FLET1967

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1967` gives its family.

## FLET1970

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1970` gives its family.

## FLET1971

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1971` gives its family.

## FLET1972

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1972` gives its family.

## FLET1980

Explanation (Froglet.Packages/FrogDiagnosticCatalog.cs, line 609): Workers and move, compile time.
Cause: A mutable value — a List, a Map, a class instance — was given to a worker by copy. Workers share no mutable memory, so only immutable values (numbers, strings, records, enums, persistent collections) are copied.
Fix: Give the value up with 'move' (the worker then owns it, without a copy), or send an immutable value.

Fails with this code:

```froglet
fun total(values: List<Float>): Float {
    var sum = 0.0;
    for (v in values) { sum = sum + v; }
    return sum;
}
fun main() {
    List<Float> values = [1.0, 2.0];
    print(await Worker.spawn(total, values).join());
}
main().detach();
```

Fixed:

```froglet
fun total(values: List<Float>): Float {
    var sum = 0.0;
    for (v in values) { sum = sum + v; }
    return sum;
}
fun main() {
    List<Float> values = [1.0, 2.0];
    print(await Worker.spawn(total, move values).join());
}
main().detach();
```

Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1981

Explanation (Froglet.Packages/FrogDiagnosticCatalog.cs, line 657): Workers and move, compile time.
Cause: A function given to Worker.spawn, or to a 'worker fun' parameter, is a function value from a variable or a method. A worker runs it on its own runtime, so the compiler checks, where the function is written, what it captures and which statics it reaches; a function value could carry anything.
Fix: Pass a function declared at module scope or write a lambda in the call; a library forwards its own 'worker fun' parameter as it is.

Fails with this code:

```froglet
fun apply(f: worker fun(Int): Int, x: Int): Int { return f(x); }
fun onWorker(f: worker fun(Int): Int, x: Int): Int {
    return Worker.spawn(apply, f, x).joinBlocking();
}
fun main() {
    var double = fun(n: Int): Int { return n * 2; };
    print(onWorker(double, 21));
}
main();
```

Fixed:

```froglet
fun apply(f: worker fun(Int): Int, x: Int): Int { return f(x); }
fun onWorker(f: worker fun(Int): Int, x: Int): Int {
    return Worker.spawn(apply, f, x).joinBlocking();
}
fun main() {
    print(onWorker(fun(n: Int): Int { return n * 2; }, 21));
}
main();
```

Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1982

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1982` gives its family.

## FLET1983

Explanation (Froglet.Packages/FrogDiagnosticCatalog.cs, line 617): Workers and move, compile time.
Cause: Code a worker runs reads or writes a mutable static of the program. A worker has statics of its own and sees none of its parent's mutable ones: it would read a copy, or write one nobody else sees.
Fix: Pass the value as an argument, and send results back as the worker's result or on a WorkerChannel; a const holding an immutable value may be read.

Fails with this code:

```froglet
var calls = 0;
fun work(n: Int): Int {
    calls = calls + 1;
    return n * 2;
}
fun main() { print(await Worker.spawn(work, 21).join()); }
main().detach();
```

Fixed:

```froglet
const FACTOR = 2;
fun work(n: Int): Int { return n * FACTOR; }
fun main() { print(await Worker.spawn(work, 21).join()); }
main().detach();
```

Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1984

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1984` gives its family.

## FLET1985

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1985` gives its family.

## FLET1986

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1986` gives its family.

## FLET1987

Explanation (Froglet.Packages/FrogDiagnosticCatalog.cs, line 626): Workers and move, compile time.
Cause: A value given up with 'move' may still be referenced elsewhere: it was stored, passed, captured or assigned to another variable since it was created, or it was not created in this function. A move hands over the only reference, without a copy; with a second one, two workers would share it.
Fix: Move a value this function created and has not shared, or move a copy: 'var copy = values[:];', then 'move copy'.

Fails with this code:

```froglet
fun total(values: List<Float>): Float {
    var sum = 0.0;
    for (v in values) { sum = sum + v; }
    return sum;
}
fun main() {
    List<Float> values = [1.0, 2.0];
    var kept = values;
    print(await Worker.spawn(total, move values).join(), kept.length);
}
main().detach();
```

Fixed:

```froglet
fun total(values: List<Float>): Float {
    var sum = 0.0;
    for (v in values) { sum = sum + v; }
    return sum;
}
fun main() {
    List<Float> values = [1.0, 2.0];
    var kept = values;
    var copy = values[:];
    print(await Worker.spawn(total, move copy).join(), kept.length);
}
main().detach();
```

Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1988

Explanation (Froglet.Packages/FrogDiagnosticCatalog.cs, line 637): Workers and move, compile time.
Cause: A variable is used after its value was moved to another worker: after 'move' it holds nothing until it is assigned again.
Fix: Read what you need before the move, or assign the variable a new value.

Fails with this code:

```froglet
fun total(values: List<Float>): Float {
    var sum = 0.0;
    for (v in values) { sum = sum + v; }
    return sum;
}
fun main() {
    List<Float> values = [1.0, 2.0];
    var worker = Worker.spawn(total, move values);
    print(values.length, await worker.join());
}
main().detach();
```

Fixed:

```froglet
fun total(values: List<Float>): Float {
    var sum = 0.0;
    for (v in values) { sum = sum + v; }
    return sum;
}
fun main() {
    List<Float> values = [1.0, 2.0];
    var count = values.length;
    var worker = Worker.spawn(total, move values);
    print(count, await worker.join());
}
main().detach();
```

Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET1989

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1989` gives its family.

## FLET1991

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET1991` gives its family.

## FLET1992

Explanation (Froglet.Packages/FrogDiagnosticCatalog.cs, line 666): Workers and move, compile time.
Cause: 'worker' marks the type of a parameter that takes a function another worker may run: 'f: worker fun(T): R' or 'tasks: List<worker fun(): R>'. A variable, a field, a result or another type argument cannot hold one: the compiler would lose track of where the function was written.
Fix: Declare the parameter with it, and pass the function down as an argument; inside, the parameter may be Worker.spawn's entry or argument, or a value sent on a WorkerChannel.

Fails with this code:

```froglet
record Job { run: worker fun(Int): Int }
print(Job(run: fun(n: Int): Int { return n; }).run(1));
```

Fixed:

```froglet
fun apply(f: worker fun(Int): Int, x: Int): Int { return f(x); }
fun onWorker(f: worker fun(Int): Int, x: Int): Int {
    return Worker.spawn(apply, f, x).joinBlocking();
}
print(onWorker(fun(n: Int): Int { return n; }, 1));
```

Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET2001

Summary (Editors/Language/froglet-language.json): Runtime operator operand type mismatch.
Usage examples whose prompt.md names it (the right form is their solution.flet; the wrong form and the message there were measured when written and are not re-checked): `list-sort-strings-ignore-case`, `text-compare-order`, `text-concatenate`, `text-number-to-string`.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET2002

Usage examples whose prompt.md names it (the right form is their solution.flet; the wrong form and the message there were measured when written and are not re-checked): `error-result`, `error-runtime-errors`, `num-division-by-zero`, `std-streams-collect`, `text-parse-float`.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET2003

Usage examples whose prompt.md names it (the right form is their solution.flet; the wrong form and the message there were measured when written and are not re-checked): `num-overflow`.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET2005

Summary (Editors/Language/froglet-language.json): Runtime annotated variable or parameter type mismatch.
Usage examples whose prompt.md names it (the right form is their solution.flet; the wrong form and the message there were measured when written and are not re-checked): `fn-function-type`, `fn-lambda`, `null-optional-type`, `null-typed-safe-call`, `num-byte-overflow`.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET2006

Summary (Editors/Language/froglet-language.json): Runtime annotated return type mismatch.
Usage examples whose prompt.md names it (the right form is their solution.flet; the wrong form and the message there were measured when written and are not re-checked): `enum-match-block`, `fn-declare`, `fn-return-function`.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET2007

Summary (Editors/Language/froglet-language.json): Runtime call expected or rejected a ref argument.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET2008

Summary (Editors/Language/froglet-language.json): Runtime reference target is stale.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET2009

Summary (Editors/Language/froglet-language.json): A number has no Int value: Int() of NaN, an infinity or a value outside the Int range.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET2010

Summary (Editors/Language/froglet-language.json): The program called panic(message).
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET2011

Summary (Editors/Language/froglet-language.json): An assert(condition, message) condition was false.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET2012

Summary (Editors/Language/froglet-language.json): A checked cast 'value as T' met a value that is not a T at run time.
Explanation (Froglet.Packages/FrogDiagnosticCatalog.cs, line 558): Casts and type patterns, run time.
Cause: A checked cast 'value as T' met a value that is not a T at run time. The message names the value's type and T. It never gives a wrong value instead: a cast either succeeds or stops here.
Fix: Test first with 'if (value is T t)' or a match arm 'T t =>', or use 'value as? T', which gives null when the value is not a T.

Fails with this code:

```froglet
class Enemy { var damage: Int = 7; }
class Player { }
Any thing = Player();
var enemy = thing as Enemy;
```

Fixed:

```froglet
class Enemy { var damage: Int = 7; }
class Player { }
Any thing = Player();
var damage = (thing as? Enemy)?.damage ?? 0;
print(damage);
```

Usage examples whose prompt.md names it (the right form is their solution.flet; the wrong form and the message there were measured when written and are not re-checked): `iface-type-test`, `null-require`, `null-safe-cast`, `std-store-fields`.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET2013

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET2013` gives its family.

## FLET2027

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET2027` gives its family.

## FLET2028

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET2028` gives its family.

## FLET2029

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET2029` gives its family.

## FLET2030

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET2030` gives its family.

## FLET2031

Usage examples whose prompt.md names it (the right form is their solution.flet; the wrong form and the message there were measured when written and are not re-checked): `async-future-from`.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET2032

Usage examples whose prompt.md names it (the right form is their solution.flet; the wrong form and the message there were measured when written and are not re-checked): `async-future-from`, `async-future-resolved`, `async-try-catch`, `async-unobserved-error`, `std-actors-call`, `std-actors-exited`, `std-actors-gave-up`, `std-actors-supervisor` and 11 more.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET2033

Usage examples whose prompt.md names it (the right form is their solution.flet; the wrong form and the message there were measured when written and are not re-checked): `std-streams-foreach`.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET2040

Usage examples whose prompt.md names it (the right form is their solution.flet; the wrong form and the message there were measured when written and are not re-checked): `std-parallel-immutable-results`.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET2041

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET2041` gives its family.

## FLET2042

Usage examples whose prompt.md names it (the right form is their solution.flet; the wrong form and the message there were measured when written and are not re-checked): `std-workers-channel`.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET2043

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET2043` gives its family.

## FLET2044

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET2044` gives its family.

## FLET2045

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET2045` gives its family.

## FLET2046

Explanation (Froglet.Packages/FrogDiagnosticCatalog.cs, line 674): Workers and move, run time.
Cause: A worker function could not cross to another worker: something it captured turned out, at run time, to be mutable — a const typed Any that holds a List, for one. Its captures cross as they are, so they must be immutable values.
Fix: Capture an immutable value (a PersistentList, a record), or pass the value as an argument.

Fails with this code:

```froglet
fun apply(f: worker fun(Int): Int, x: Int): Int { return f(x); }
fun onWorker(f: worker fun(Int): Int, x: Int): Int {
    return Worker.spawn(apply, f, x).joinBlocking();
}
fun main() {
    const table: Any = [10, 20, 30];
    print(onWorker(fun(i: Int): Int { List<Int> values = table; return values[i]; }, 1));
}
main();
```

Fixed:

```froglet
fun apply(f: worker fun(Int): Int, x: Int): Int { return f(x); }
fun onWorker(f: worker fun(Int): Int, x: Int): Int {
    return Worker.spawn(apply, f, x).joinBlocking();
}
fun main() {
    const table = PersistentList<Int>([10, 20, 30]);
    print(onWorker(fun(i: Int): Int { return table[i]; }, 1));
}
main();
```

Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET2401

Summary (Editors/Language/froglet-language.json): Invalid runtime object or field access.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET2402

Summary (Editors/Language/froglet-language.json): Runtime assignment to a constant field.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET2403

Summary (Editors/Language/froglet-language.json): Runtime typed-field mismatch.
Usage examples whose prompt.md names it (the right form is their solution.flet; the wrong form and the message there were measured when written and are not re-checked): `class-function-field`.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET2404

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET2404` gives its family.

## FLET2405

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET2405` gives its family.

## FLET2501

Summary (Editors/Language/froglet-language.json): Invalid or out-of-bounds List index.
Explanation (Froglet.Packages/FrogDiagnosticCatalog.cs, line 566): Collections at run time, run time.
Cause: A List, Deque or slice was read with an index outside 0 .. length - 1.
Fix: Check the index against length before reading.

Fails with this code:

```froglet
List<Int> scores = [10, 20];
print(scores[5]);
```

Fixed:

```froglet
List<Int> scores = [10, 20];
if (5 < scores.length) {
    print(scores[5]);
} else {
    print("no score 5");
}
```

Usage examples whose prompt.md names it (the right form is their solution.flet; the wrong form and the message there were measured when written and are not re-checked): `error-runtime-errors`, `error-throw-to-result`, `fn-varargs`, `generic-function`, `list-create-typed`, `list-find-first`, `list-negative-index`, `list-safe-index` and 5 more.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET2502

Summary (Editors/Language/froglet-language.json): Missing Map key during direct indexed access.
Explanation (Froglet.Packages/FrogDiagnosticCatalog.cs, line 571): Collections at run time, run time.
Cause: A Map was read with [key] for a key it does not contain.
Fix: Read it with get(key, fallback), or check contains first.

Fails with this code:

```froglet
Map ages = { ada: 36 };
print(ages["bob"]);
```

Fixed:

```froglet
Map ages = { ada: 36 };
print(ages.get("bob", 0));
```

Usage examples whose prompt.md names it (the right form is their solution.flet; the wrong form and the message there were measured when written and are not re-checked): `async-future-resolved`, `class-map-field`, `enum-collections`, `enum-no-methods`, `error-enum-errors`, `error-runtime-errors`, `fn-map-of-functions`, `map-counter` and 5 more.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET2503

Summary (Editors/Language/froglet-language.json): Value is not indexable or iterable as a List or Map.
Usage examples whose prompt.md names it (the right form is their solution.flet; the wrong form and the message there were measured when written and are not re-checked): `loop-string-chars`, `text-char-at`, `text-reverse`, `text-substring-from`.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET2504

Summary (Editors/Language/froglet-language.json): Collection mutation was detected during iteration.
Usage examples whose prompt.md names it (the right form is their solution.flet; the wrong form and the message there were measured when written and are not re-checked): `list-remove-matching`, `loop-growing-list`, `map-filter`, `map-update-all`, `set-difference`.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET2505

Summary (Editors/Language/froglet-language.json): Dynamic range step is zero.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET2506

Summary (Editors/Language/froglet-language.json): Dynamic List slice step is zero.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET2507

Summary (Editors/Language/froglet-language.json): An end of an empty List, Deque or PriorityQueue was read or removed.
Usage examples whose prompt.md names it (the right form is their solution.flet; the wrong form and the message there were measured when written and are not re-checked): `list-min-max`, `list-stack-pop`, `num-min-max`.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET2508

Summary (Editors/Language/froglet-language.json): A SortedSet or SortedMap was given a key it cannot order: not a number or String, NaN, or the other kind.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET2509

Summary (Editors/Language/froglet-language.json): A SlotMap was indexed with a stale handle: its value was removed, or it was never issued.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET2601

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET2601` gives its family.

## FLET2700

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET2700` gives its family.

## FLET2720

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET2720` gives its family.

## FLET2721

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET2721` gives its family.

## FLET2722

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET2722` gives its family.

## FLET3001

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET3001` gives its family.

## FLET3002

Summary (Editors/Language/froglet-language.json): Invalid native function or member arguments, including String bounds.
Usage examples whose prompt.md names it (the right form is their solution.flet; the wrong form and the message there were measured when written and are not re-checked): `list-join-numbers`, `list-sort-descending`, `loop-string-chars`, `num-clamp`, `text-capitalize`, `text-first-n`, `text-join-numbers`, `text-last-n` and 4 more.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET3003

Summary (Editors/Language/froglet-language.json): Unknown legacy Sprite handle.
Code not listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET3004

Summary (Editors/Language/froglet-language.json): Receiver type does not expose the requested property or method.
Usage examples whose prompt.md names it (the right form is their solution.flet; the wrong form and the message there were measured when written and are not re-checked): `async-entry-point`, `null-declare`.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET3005

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET3005` gives its family.

## FLET3006

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET3006` gives its family.

## FLET3007

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET3007` gives its family.

## FLET3101

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET3101` gives its family.

## FLET3102

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET3102` gives its family.

## FLET3103

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET3103` gives its family.

## FLET3104

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET3104` gives its family.

## FLET3105

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET3105` gives its family.

## FLET3106

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET3106` gives its family.

## FLET3107

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET3107` gives its family.

## FLET3110

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET3110` gives its family.

## FLET3111

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET3111` gives its family.

## FLET3112

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET3112` gives its family.

## FLET3113

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET3113` gives its family.

## FLET3114

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET3114` gives its family.

## FLET3115

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET3115` gives its family.

## FLET3116

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET3116` gives its family.

## FLET3201

Summary (Editors/Language/froglet-language.json): An http server could not listen on the requested address and port.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET3202

Summary (Editors/Language/froglet-language.json): An HttpRequest or HttpResponse was used after its handler returned.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET3301

Summary (Editors/Language/froglet-language.json): A value has no Apache Fory XLang form, or a fory registration was refused.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET3302

Summary (Editors/Language/froglet-language.json): Bytes are not a valid message of the requested type (returned as Err by fory.decode and codec.fromBytes).
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET3303

Summary (Editors/Language/froglet-language.json): Unknown codec name; the codecs are Json, Binary and Raw.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET3304

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET3304` gives its family.

## FLET3305

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET3305` gives its family.

## FLET3306

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET3306` gives its family.

## FLET3307

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET3307` gives its family.

## FLET3308

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET3308` gives its family.

## FLET4000

Explanation (Froglet.Packages/FrogDiagnosticCatalog.cs, line 576): Errors raised by the program, run time.
Cause: The program threw a value and nothing caught it, so it stopped. A failing test reports this code too: a test fails by throwing.
Fix: Catch the error where it can be handled, or fix what made it throw.

Fails with this code:

```froglet
throw "out of lives";
```

Fixed:

```froglet
try {
    throw "out of lives";
} catch (error) {
    print("caught:", error.message);
}
```

Usage examples whose prompt.md names it (the right form is their solution.flet; the wrong form and the message there were measured when written and are not re-checked): `error-throw-catch`.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET4001

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET4001` gives its family.

## FLET4002

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET4002` gives its family.

## FLET4005

Summary (Editors/Language/froglet-language.json): C# used an invalid or stale Froglet object handle.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET4006

Summary (Editors/Language/froglet-language.json): C# method invocation has the wrong argument count.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET4007

Summary (Editors/Language/froglet-language.json): C# attempted to invoke a Froglet VM that is already executing.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET4008

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET4008` gives its family.

## FLET4009

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET4009` gives its family.

## FLET4010

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET4010` gives its family.

## FLET4011

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET4011` gives its family.

## FLET4012

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET4012` gives its family.

## FLET4013

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET4013` gives its family.

## FLET4101

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET4101` gives its family.

## FLET4102

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET4102` gives its family.

## FLET4103

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET4103` gives its family.

## FLET4110

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET4110` gives its family.

## FLET4111

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET4111` gives its family.

## FLET4120

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET4120` gives its family.

## FLET4121

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET4121` gives its family.

## FLET4122

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET4122` gives its family.

## FLET4123

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET4123` gives its family.

## FLET4124

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET4124` gives its family.

## FLET4125

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET4125` gives its family.

## FLET4126

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET4126` gives its family.

## FLET4127

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET4127` gives its family.

## FLET4128

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET4128` gives its family.

## FLET4129

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET4129` gives its family.

## FLET4130

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET4130` gives its family.

## FLET4131

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET4131` gives its family.

## FLET4140

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET4140` gives its family.

## FLET4141

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET4141` gives its family.

## FLET4142

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET4142` gives its family.

## FLET4201

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET4201` gives its family.

## FLET4202

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET4202` gives its family.

## FLET4203

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET4203` gives its family.

## FLET4204

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET4204` gives its family.

## FLET4205

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET4205` gives its family.

## FLET4206

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET4206` gives its family.

## FLET4207

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET4207` gives its family.

## FLET4210

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET4210` gives its family.

## FLET4211

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET4211` gives its family.

## FLET4212

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET4212` gives its family.

## FLET4214

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET4214` gives its family.

## FLET4220

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET4220` gives its family.

## FLET4221

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET4221` gives its family.

## FLET4222

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET4222` gives its family.

## FLET4223

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET4223` gives its family.

## FLET5001

Explanation (Froglet.Packages/FrogDiagnosticCatalog.cs, line 582): Budgets and real-time rules, run time.
Cause: The program ran more instructions than its budget allows. frog run has no budget unless --max-instructions sets one; frog test gives each test a large one, and game hosts set their own.
Fix: Make the loop end, or raise the budget.

Fails with this code:

```froglet
while (true) {
}
```

Fixed:

```froglet
var i = 0;
while (i < 10) {
    i += 1;
}
print(i);
```

Usage examples whose prompt.md names it (the right form is their solution.flet; the wrong form and the message there were measured when written and are not re-checked): `fn-recursion`.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET5002

Explanation (Froglet.Packages/FrogDiagnosticCatalog.cs, line 590): Budgets and real-time rules, compile time.
Cause: The program nested its calls until the thread's stack was nearly spent: a function that calls itself without end, or calls nested too deep. Code compiled to IL stops there, before the stack overflows and ends the program running it (the Studio, a game).
Fix: Give the recursion a case that ends it, or turn it into a loop.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET5004

Summary (Editors/Language/froglet-language.json): Operation is not allowed in a real-time callback.
Code listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FLET6001

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET6001` gives its family.

## FLET6002

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET6002` gives its family.

## FLET6003

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET6003` gives its family.

## FLET6004

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET6004` gives its family.

## FLET6010

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET6010` gives its family.

## FLET6011

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET6011` gives its family.

## FLET6012

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET6012` gives its family.

## FLET9001

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET9001` gives its family.

## FLET9002

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET9002` gives its family.

## FLET9003

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET9003` gives its family.

## FLET9004

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET9004` gives its family.

## FLET9005

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET9005` gives its family.

## FLET9006

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET9006` gives its family.

## FLET9007

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET9007` gives its family.

## FLET9008

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET9008` gives its family.

## FLET9009

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET9009` gives its family.

## FLET9010

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET9010` gives its family.

## FLET9011

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET9011` gives its family.

## FLET9012

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET9012` gives its family.

## FLET9013

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET9013` gives its family.

## FLET9014

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET9014` gives its family.

## FLET9015

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET9015` gives its family.

## FLET9016

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET9016` gives its family.

## FLET9017

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET9017` gives its family.

## FLET9020

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET9020` gives its family.

## FLET9021

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET9021` gives its family.

## FLET9022

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET9022` gives its family.

## FLET9023

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET9023` gives its family.

## FLET9024

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET9024` gives its family.

## FLET9025

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET9025` gives its family.

## FLET9026

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET9026` gives its family.

## FLET9027

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET9027` gives its family.

## FLET9028

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET9028` gives its family.

## FLET9032

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET9032` gives its family.

## FLET9033

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET9033` gives its family.

## FLET9040

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET9040` gives its family.

## FLET9041

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLET9041` gives its family.

## FLETC1501

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLETC1501` gives its family.

## FLETC1502

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLETC1502` gives its family.

## FLETC1503

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLETC1503` gives its family.

## FLETC1504

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLETC1504` gives its family.

## FLETC1505

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLETC1505` gives its family.

## FLETC1506

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLETC1506` gives its family.

## FLETC1507

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLETC1507` gives its family.

## FLETC1508

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLETC1508` gives its family.

## FLETC1509

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLETC1509` gives its family.

## FLETC1510

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLETC1510` gives its family.

## FLETC1511

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLETC1511` gives its family.

## FLETC1512

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLETC1512` gives its family.

## FLETC1513

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLETC1513` gives its family.

## FLETC1514

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLETC1514` gives its family.

## FLETC1515

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLETC1515` gives its family.

## FLETC1516

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLETC1516` gives its family.

## FLETC1517

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLETC1517` gives its family.

## FLETC1518

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLETC1518` gives its family.

## FLETC1530

No summary, explanation or example in the sources (listed in Froglet.Packages/FrogDiagnosticCodes.cs). `frog explain FLETC1530` gives its family.

## FROGGEN101

Summary (Editors/Language/froglet-language.json): Invalid Froglet native module declaration.
Code not listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FROGGEN102

Summary (Editors/Language/froglet-language.json): Invalid Froglet native module metadata.
Code not listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FROGGEN103

Summary (Editors/Language/froglet-language.json): Invalid Froglet native function declaration.
Code not listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FROGGEN104

Summary (Editors/Language/froglet-language.json): Duplicate Froglet native function.
Code not listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FROGGEN105

Summary (Editors/Language/froglet-language.json): Duplicate Froglet native module.
Code not listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FROGGEN106

Summary (Editors/Language/froglet-language.json): Generated Froglet interface output is malformed, conflicting, or could not be written.
Code not listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FROGGEN107

Summary (Editors/Language/froglet-language.json): Invalid Froglet native type.
Code not listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FROGGEN108

Summary (Editors/Language/froglet-language.json): Duplicate Froglet native type.
Code not listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FROGGEN109

Summary (Editors/Language/froglet-language.json): Invalid Froglet native constructor.
Code not listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FROGGEN110

Summary (Editors/Language/froglet-language.json): Duplicate Froglet native constructor.
Code not listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FROGGEN111

Summary (Editors/Language/froglet-language.json): Invalid Froglet native member.
Code not listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FROGGEN112

Summary (Editors/Language/froglet-language.json): Duplicate Froglet native member.
Code not listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FROGGEN113

Summary (Editors/Language/froglet-language.json): Invalid Froglet native event.
Code not listed in Froglet.Packages/FrogDiagnosticCodes.cs.

## FROGGEN114

Summary (Editors/Language/froglet-language.json): Duplicate Froglet native event.
Code not listed in Froglet.Packages/FrogDiagnosticCodes.cs.
