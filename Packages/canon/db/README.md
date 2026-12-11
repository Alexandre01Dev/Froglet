# canon.db

SQLite databases for Froglet programs. SQLite is compiled into frogsys: there is nothing to install. Errors are
`Result<_, DbError>` values: `Sql`, `Constraint`, `Busy`, `CannotOpen`, `ReadOnly`, `Corrupt`, `Type`, `Other`.

- `Database.open(path)` (created when missing), `Database.openReadOnly(path)`, `Database.memory()`.
- `execute(sql, values)` gives the rows changed, `query(sql, values)` the rows, `queryOne` the first or null;
  `executeScript` runs a schema of several statements without parameters.
- Values are `DbValue`s (`DbValue.integer(7)`, `real`, `text`, `blob`, `none()`), always bound as parameters
  (`?`, `?1`, `:name`): a value never becomes SQL. A `Row` reads its columns by name (`integer`, `real`, `text`,
  `blob`, `isNull`).
- `prepare(sql)` gives a `Statement` to bind, step through and reset many times.
- `transaction(work)` commits when `work` returns `Ok` and rolls back when it returns `Err`.

```froglet
import canon.db.{Database, DbValue, DbError, Row, describeError};

fun names(): Result<List<String>, DbError> {
    using var db = Database.memory()? {
        db.executeScript("CREATE TABLE frog (name TEXT NOT NULL UNIQUE, jumps INTEGER)")?;
        db.execute("INSERT INTO frog VALUES (?, ?)", [DbValue.text("Pipa"), DbValue.integer(12)])?;
        // A transaction that fails rolls back: Kassina is not kept.
        var added = db.transaction(fun(inside: Database): Result<Bool, DbError> {
            inside.execute("INSERT INTO frog VALUES (?, ?)", [DbValue.text("Kassina"), DbValue.integer(30)])?;
            inside.execute("INSERT INTO frog VALUES (?, ?)", [DbValue.text("Pipa"), DbValue.integer(1)])?;
            return Ok(true);
        });
        match (added) {
            Ok(_) => print("added"),
            Err(error) => print(describeError(error))
        }
        List<String> found = [];
        for (row in db.query("SELECT name FROM frog WHERE jumps > ?", [DbValue.integer(3)])?) {
            found.add(row.text("name"));
        }
        return Ok(found);
    }
}

print(names());
```

```output
constraint failed: UNIQUE constraint failed: frog.name
Ok([Pipa])
```

`DbValue` is a class with a type and one field per storage class, not an enum with payloads: the native tier does not
carry a list inside an enum yet.
