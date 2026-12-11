# canon.regex

Regular expressions in plain Froglet that never backtrack: a pattern is compiled to a small program run by a Pike
virtual machine, which follows every way the pattern can match at once. A search takes time proportional to the
length of the text times the size of the pattern, so no input can make it run for ages (no ReDoS):
`(a+)+$` against thirty `a` and a `!` answers at once.

```froglet run
import canon.regex.{Regex, Match, describeError, escape, compileOrNull};

match (Regex.compile("(?<year>\\d{4})-(?<month>\\d{2})", "")) {
    Ok(date) => {
        Match? found = date.find("paid 2025-01", 0);
        print(found?.named("month") ?? "");
        print(date.replace("2024-12", "\${month}/\${year}"));
    }
    Err(error) => print(describeError(error))
}
List<String> none = [];
print(compileOrNull("\\s*[,;]\\s*")?.split("frog , toad;newt") ?? none);
print(compileOrNull("^KASSINA$", "i")?.isMatch("kassina") ?? false, escape("1+1=2?"));
```

```output
01
12/2024
[frog, toad, newt]
true 1\+1=2\?
```

- Syntax: `.`, classes `[a-z]` `[^…]`, `\d \w \s` and their capitals, `\b \B`, `^ $ \A \z`, `* + ? {n} {n,} {n,m}`
  (followed by `?` to be lazy), `(…)`, `(?:…)`, `(?<name>…)`, `|`, escapes `\n \t \xHH \u{…}`.
- Flags: `i` (case of ASCII, Latin-1, Greek and Cyrillic letters), `m` (`^ $` at lines), `s` (`.` takes `\n`),
  `x` (spaces and `#` comments ignored).
- `isMatch`, `matchesAll`, `find(text, from)`, `findAll`, `replace` and `replaceFirst` (`$1`, `${name}`, `$$`),
  `split`, `escape`. Places are String indexes, as `substring` counts them.
- Refused with `RegexError.Unsupported`: backreferences and lookaround, which need backtracking.
