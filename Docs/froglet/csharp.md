# Calling C# from Froglet

Put a C# file beside a program, say `using interop.csharp;` ([why](interop.md#saying-which-language)), and import from it. There is no project file to write.

```csharp
// Tools.cs
public static class Tools
{
    /// <summary>The port a text says.</summary>
    public static int ParsePort(string text) => int.Parse(text);
}
```

```froglet
// main.flet
using interop.csharp;

import Tools.{ParsePort}

print(ParsePort("8080") + 1);
try {
    ParsePort("80a");
} catch (error: Error) {
    print("${error.code}: ${error.message}");
}
```

```text
$ frog run main.flet
8081
FormatException: The input string '80a' was not in a correct format.
```

A type of .NET itself is named by its whole name:

```froglet
import csharp "System.Text.StringBuilder"
import csharp "System.Math"

StringBuilder text = StringBuilder("a frog");
text.Append(" says ").Append("hello");
print(text, Math.Max(1.0, 2.5));
```

`Examples/Interop/csharp` is a program to start from.

**What it takes.** To build: the [.NET SDK](https://dotnet.microsoft.com/download), version 10 or later. To run what was
built: the .NET runtime, version 10 or later. `frog check` starts nothing: it reads the C# file, and the SDK's own
description of .NET when a program names a type of .NET. A project whose `project.pad` has a `capabilities` line adds `ffi` to it.

## Names

The class that has the file's name is the module: its public static methods, properties, fields and constants are what
`import Tools.{...}` takes. The other public types of the file are classes, records and enums of the module. If the class of
the file's name can be made (`Counter` in `Counter.cs`), it is a class of the module too.

A program imports every class whose methods it calls, `import Shop.{Open, Door}`, or all of them, `import Shop.*`: `Open().Name()`
needs `Door` as well.

Only what C# calls `public` is there: in C#, a method or a class that says nothing is not. Names stay those of C#. A name that is
a word of Froglet gets a `_` (`class_`).

| C# | Froglet |
|---|---|
| `Tools.Add(1, 2)` | `Add(1, 2)` |
| `Tools.Version`, `Tools.Version = "2"` | `Version()`, `set_Version("2")` |
| `const int Limit = 10` | `Limit` |
| `new Counter(5)` | `Counter(5)` |
| `counter.Value`, `counter.Value = 3` | `counter.Value()`, `counter.set_Value(3)` |
| `list[2]`, `list[2] = x` | `list.get_Item(2)`, `list.set_Item(2, x)` |
| `counter.Changed += f` | `counter.add_Changed(f)` |
| `Shop.Open()`, another static class | `Shop.Open()` |

**Several methods of one name** keep it when Froglet can tell them apart, by how many values they take or by their types.
Froglet does not tell two kinds of number apart, nor two lists. The first one written keeps the name, and the next is named
after its types as well:

```csharp
public static int Add(int a, int b) => a + b;                   // Add
public static string Add(string a, string b) => a + b;          // Add
public static double Add(double a, double b) => a + b;          // Add_double_double
```

**Base classes.** Froglet calls the method of the object's own class, whatever the type of the variable; C# does so only for `virtual` ones. A member that
hides one of the class above (`new`, or the same name without a word) is thus another here, named as in the example: for `new string Kind()` in `Dog`,
`dog.Kind()` is that of `Animal` and `dog.Kind_()` that of `Dog`. A default that an `override` changes is used as in C#: by the type of the variable.

A second constructor that Froglet cannot tell apart is `Counter.from_double(2.5)`. When a class has a method of one name on its
objects and on itself, the second is `Regex.IsMatch_static`. The documentation of each shows its C# form. For a type of .NET,
which often has a method for every kind of number, the `double` one has the plain name, the `long` one is `Max_long_long`, and
the narrower ones are not repeated.

## What crosses

Values are copied. What C# does to its copy of a list stays in C#: give the list back, or take it by `ref`.

| C# | Froglet |
|---|---|
| `int`, `long`, `short`, `byte`... | `Int`, held to its width: 300 for a `byte` is an error |
| `double`, `float`, `decimal` | `Float` (a `decimal` keeps 15 digits) |
| `bool`, `string` | `Bool`, `String` |
| `char` | a `String` of one character; an emoji is two for C#, and is refused |
| `T?` | `T?` |
| `T[]`, `List<T>`, `IEnumerable<T>`, `Queue<T>`, `ImmutableArray<T>`... | `List<T>` |
| `byte[]` | `List<UInt8>` |
| `HashSet<T>`, `Dictionary<K, V>`, and their interfaces | `Set<T>`, `Map<K, V>` |
| `(string Name, int Age)` | a record named after the method, `OldestResult`, with these fields |
| a `record`, or a `struct` whose fields are all public | a record |
| an `enum` | an enum; the second name of one value is a function, `Status_RateLimited()`; one marked `[Flags]`, an `Int` and constants, `Access_Read` |
| any other class or struct, an interface | a class, an interface |
| `Func<...>`, `Action<...>`, `Predicate<T>`, a `delegate` | a function |
| `Task<T>`, `ValueTask<T>`, `IAsyncEnumerable<T>` | `T`, or a `List<T>`: the program waits |
| `DateTime`, `DateOnly`, `TimeOnly`, `Guid`, `Uri` | `String`: `2026-12-22T18:00:00`, `2026-12-22`, `18:00:00` |
| `TimeSpan` | `Duration`: `250ms` |
| `Exception` | `Error` |
| `object` | `Any`: numbers, texts, lists, maps, and what the module's own types are; a whole number is an `int` for C# when it fits one, as a number written in C# is, else a `long` |

`ref` and `out` are `ref`:

```froglet
Int value = 0;
if (TryParse("42", ref value)) { print(value); }
```

A parameter with a default may be left out, and so may a `params` one, which is a list; not when another method of that name takes the
same without it, since C# then calls that one. A `CancellationToken` is not asked for.

**Records.** The methods of a C# record are functions of the module that take it first: `point.Distance(other)` is
`Point_Distance(point, other)`. A record that has an interface or a base class from the files is a class instead, since it is
used through them. So is one that is `IDisposable`, and a record or a struct that makes another value of what it is given, in a constructor that does more than put each
parameter in its field and refuse some, in a `set` or an `init` with a body, or in `public double Amount { get; init; } = Amount * 1.2;`: copied, it would be changed twice.

**Classes.** Base classes and interfaces of the files are those of Froglet: a `Diesel` goes where an `Engine` is asked for,
and `engine is Diesel` works on what C# gives. Two instances that hold one object of C# are equal, and `print` shows what
`ToString()` gives.

## Functions and tasks

A function given to C# may be kept: it lives as long as C# holds it.

```froglet
clock.OnTick(fun(now: Int) { print(now); });
```

A method that gives a `Task` is waited for. When C# has functions of the program, the method runs on .NET's threads and calls
them on the program's, one at a time, so that progress and events arrive while the program waits:

```froglet
Download("https://example.org", fun(percent: Int) { print("${percent}%"); });
```

To go on meanwhile, call it in a worker.

Any other method must call from the thread it was called on: from another, the call is refused with `FLET3108`, as an
exception that C# sees. A timer that calls a function of the program while it is not waiting ends the program so, as any
exception does that nothing catches on a thread of .NET.

Workers may call C# too, all at once. An object of C# stays on the worker that has it: like any instance of a class, it cannot
be passed to another.

## Errors

An exception is an `Error` whose code is the name of its type, `ArgumentException`, and whose message is .NET's. An error
thrown by a function of the program passes through C# as an exception. C# may catch it; if it does not, it comes out as the
error it was, of its own class.

| Code | When |
|---|---|
| `FLET3111` | a method gave null, and its type says it never does: write `string?` |
| `FLET2005` | a value is not of the type asked for, or is out of its range; a list given as an `object` holds itself; a text of C# holds half of a character |
| `FLET3107` | an object was used after `dispose()` |
| `FLET3109` | `dispose()` was called inside a call that uses the object, which is left as it was |
| `FLET3108` | a function of the program was called from another thread |
| `FLET3110` | .NET was not found, or does not start: the message says where it looked |
| `FLET1391` | a name that the file has and Froglet cannot use, and why: it is generic, or it is not `public` |
| `FLET1392` | the SDK is missing, or a package is not on this machine |

An error in the C# file is shown by the C# compiler when the program is built, with its line. To see where an exception comes
from when the program runs, set `FROGLET_CSHARP_TRACE=1`: each is printed with the lines of the C# files it went through.

## Memory

An object of C# is let go when the program's last use of it is gone. `dispose()` lets it go at once, and calls its own
`Dispose()` if it has one, so `using` works. Without `dispose()`, `Dispose()` is not called: C# may still use the object.

An object of C# that holds a function of the program, which itself holds that object, is never let go. Call `dispose()`, or
have C# drop the function.

## Several files and packages

A C# file may use the others of its folder. Those it uses, and only those, are compiled with it, all as one assembly:
`Render.cs` may take a `Canvas` that `Shapes.cs` declares, and a program imports each name from the file that declares it.

A file is found by its path too, `import csharp "Shapes.cs" as shapes`.

`frog add csharp Humanizer.Core` adds a package of NuGet to the project: its C# files then use it, and so does a program, by the names of its types
([packages of other languages](foreign-packages.md)). A file that names its packages itself, as `dotnet run Tools.cs` reads them, keeps them:

```csharp
#:package YamlDotNet@18.1.1
```

Such a one must be on the machine already, in NuGet's folder: a build downloads nothing. `dotnet restore Tools.cs` puts it there. The
packages go inside the program.

A method, of a C# file or of a type of .NET, may take or give a type of .NET. It is there once that type is imported too, in the
same Froglet file:

```froglet
import csharp "System.Text.RegularExpressions.Regex"
import csharp "System.Text.RegularExpressions.Match"
```

## What is built

The compiled C# is inside the program: one file, which still runs when it is moved. .NET is not, and is looked for at the
first call: in `DOTNET_ROOT` alone when it is set, else where it was when the program was built, then the `dotnet` of the
`PATH`, `/etc/dotnet/install_location` and the usual folders.

The first call starts .NET, once per program: 40 to 100 ms on an Apple M2 busy with much else. Then, on the same machine:

| A call | Time |
|---|---|
| of two numbers, or of a property | 30 to 70 ns |
| back into a function of the program | 0.1 µs |
| that makes an object, or passes a record there and back | 0.1 to 0.3 µs |
| with a text of 20 characters there and back | 0.5 to 1 µs |
| with a list of 1000 numbers | 2 to 3 µs |

The C# compiler is started by the first build and stays two minutes for the next ones, which it makes several times faster.

The files are compiled as `dotnet run` compiles one: with nullable types on, and the usual namespaces open (`System`,
`System.Linq`, `System.Collections.Generic`, `System.IO`, `System.Threading.Tasks`...).

## Limits

- C# writes and reads numbers in the machine's language, `3,5` in French, as it does everywhere: use `CultureInfo.InvariantCulture`
  in the C# file for a text that must not change.
- Once .NET has started, a program whose output is cut short (`| head`) is no longer stopped by it.
- Not carried: generic methods and classes, `Span<T>`, pointers, arrays of several dimensions, methods that give a function,
  operators. `import` of such a name says why.
- An `IEnumerable<T>` is read to its end: one that has none never comes back.
- A function added to an event stays there as long as the object: there is no `-=`.
- All the C# files of a program are one assembly: two classes of one name need two namespaces.
- A folder whose name holds a `"` is refused (`FLET1393`): the C# compiler takes none.
- A `.csproj` is not read. A file whose code starts at its top, without a class, is not a module.
- A class of Froglet cannot take the place of a C# interface: C# takes only objects it made.
- A type of a package stays in the C# file: a method that gives one is left out. Native libraries inside a package are not
  loaded.
- A web page and a bytecode file cannot call C#. A library (`frog build --lib`) can: whoever uses its package needs .NET 10 on their machine.
- Run on macOS (ARM64). The same code is meant for Linux, where it has not been run. On Windows it does not build yet.
