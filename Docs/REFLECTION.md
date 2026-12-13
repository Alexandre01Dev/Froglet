# Type descriptors

Run the example from the repository root with the Froglet CLI.

```powershell
dotnet run --project Tools/FrogCli -- run Examples/modular/reflection/main.flet
```

```froglet
record Player { name: String, score: Int }
var players = typeOf<List<Player>>();
var player = players.arguments[0];
print(player.name);
for (field in player.fields) {
    print(field.name + " = " + field.typeName);
}
print(typeByName("Player")?.kind ?? "missing");
print(typeOf(42));
```

The example prints `Player`, its two field names and types, `record`, and `Int`.
Use `typeOf(value)` for the runtime name as a string. Use `typeOf<T>()` for the declared type,
including nullable markers and nested type arguments. No value or type token subclass is required.

| TypeInfo member | Meaning |
| --- | --- |
| name, fullName | Base name and canonical spelling for lookup |
| kind, isNullable | Declaration category and outer nullability |
| arguments | Ordered list of TypeInfo descriptors |
| fields | Ordered FieldInfo records with name, typeName and isReadOnly |
| methods | Distinct declared instance method names |
| variants | Enum case names |

The compiler adds ordinary Froglet records and factories only in modules that request descriptors.
`typeByName(fullName)` looks up exactly the requested types and their type arguments in that module.
It returns null for other strings. Field type names do not expand the registry. Descriptors are fresh values.
The names `TypeInfo`, `FieldInfo`, `typeByName` and generated helpers beginning with `__typeInfo_`
are reserved in such modules.

Member information covers declarations in the same file. Records substitute their generic parameters.
Classes and structs list directly declared public instance fields, using Any for unannotated fields.
Newtypes expose their underlying type as value. Imported types retain their names and type arguments
without a member list. There is no assembly scanning, dynamic loading, invocation or field access.

A type argument must be closed. An erased type parameter inside a generic function causes FLET3310.
Pass a descriptor from the caller instead.

```froglet
fun show(info: TypeInfo): String { return info.fullName; }
print(show(typeOf<List<Int?>>()));
```
