# Guide

## Fields

A field is a name and a value, both quoted by [`json.quote`]:

```froglet run
import json.{field, quote};
print(field("city", "Lyon"));
print(quote("frog"));
```

```output
"city": "Lyon"
"frog"
```

## Objects

[`json.format.object`] puts two fields between braces. Back to the [overview](index.md).
