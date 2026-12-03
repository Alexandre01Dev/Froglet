# Guide

## Fields

A field is a name and a value, both quoted by [`json.quote`]:

```froglet
import json.{field};
print(field("city", "Lyon")); // "city": "Lyon"
```

## Objects

[`json.format.object`] puts two fields between braces. Back to the [overview](index.md).
