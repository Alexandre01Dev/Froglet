# canon.i18n

Localization for Froglet programs, after CLDR, for French, English, Russian and Arabic. `Locale.of("fr-CA")` gives the
French data (a region falls back to its language; another language is `I18nError.UnknownLocale`).

- Plurals: `plural(count)`, `pluralOf(decimal)` (visible fraction digits count: "1" and "1.0" differ in English),
  `ordinal(n)`; `PluralCategory` and `categoryName`.
- Numbers: `formatInt`, `formatDecimal(value, minFraction, maxFraction)` (half away from zero), `formatFloat`,
  `formatPercent`, with each language's separators (a narrow no-break space groups French digits).
- Lists: `formatList(items)`, "a, b et c"; `formatList(items, true)`, "a, b ou c".
- Dates and times: `formatDate`, `formatTime`, `formatDateTime` in the `Full`, `Long`, `Medium` and `Short` styles;
  `monthName`, `monthTitle` (Russian declines a month inside a date), `weekdayName`.
- Messages, a subset of ICU MessageFormat: `{name}`, `plural` (with `=N`, `offset:` and `#`), `selectordinal`,
  `select`, `''` for a quote.

```froglet
import canon.i18n.{Locale, I18nError};

fun frogs(count: String): Result<String, I18nError> {
    Locale russian = Locale.of("ru")?;
    Map<String, String> values = {"count": count};
    return russian.format("{count, plural, one {# лягушка} few {# лягушки} many {# лягушек} other {# лягушки}}", values);
}
```

The test compares every number, list, date and plural with Node's Intl (ICU): they agree character for character.
Digits are Latin in Arabic, as CLDR 44 and later write them by default.
