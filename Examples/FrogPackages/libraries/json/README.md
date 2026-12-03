# json

Write simple JSON objects from Froglet.

```froglet run
import json.{field, decoratedField};
import json.format.{object};

var report = object(field("city", "Lyon"), decoratedField("sky", "sunny"));
print(report);
```

```output
{ "city": "Lyon", "sky": "[sunny]" }
```

## Install

```sh
frog add json
```

## What it gives

| Function | Module | Does |
|---|---|---|
| `quote` | `json` | puts a value between double quotes |
| `field` | `json` | makes a `"name": "value"` field |
| `object` | `json.format` | assembles two fields |

Read the [guide](docs/guide.md) for more, and the API reference for every function: [`json.field`].
