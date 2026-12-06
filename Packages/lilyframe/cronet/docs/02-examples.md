# Examples

One example per public declaration of `lilyframe.cronet`. They call the native library, so frogpkg shows them
without a Run button; `Packages/lilyframe/run-tests.sh` runs each on every Froglet tier, against LilyFrame's stand-in
until Chromium's library is built, and compares what it prints with the output shown.

## `startEngine`, `Engine.dispose`

```froglet run
import lilyframe.cronet.{Engine, startEngine};

match (startEngine()) {
    Ok(started) => {
        using var engine = started {
            print("an engine runs");
        }
        print("and stopped");
    },
    Err(message) => { print(message); }
}
```

```output
an engine runs
and stopped
```

## `errorName`

```froglet run
import lilyframe.cronet.{errorName};

print(errorName(-102) ?? "not a net error");
print(errorName(-105) ?? "not a net error");
print(errorName(-999999) ?? "not a net error");
```

```output
ERR_CONNECTION_REFUSED
ERR_NAME_NOT_RESOLVED
not a net error
```

## `chromiumVersion`, `abiVersion`

```froglet run
import lilyframe.cronet.{chromiumVersion, abiVersion};

print(chromiumVersion().indexOf(".") > 0);   // "159.0.8154.34", for example
print(abiVersion());
```

```output
true
1
```
