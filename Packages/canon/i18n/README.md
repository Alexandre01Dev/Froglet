# canon.i18n

Localization for Froglet programs, after CLDR, for French, English, Russian and Arabic. `Locale.of("fr-CA")` gives the
French data (a region falls back to its language, except `en-GB`, which has its own dates, 24-hour times, "am"/"pm"
and lists; another language is `I18nError.UnknownLocale`). English times put a narrow no-break space (U+202F) before
the day period, "9:05 PM", as CLDR 42 and later do.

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
import canon.i18n.{Locale, I18nError, DateStyle, categoryName, describeError};
import canon.time.{Date, TimeOfDay};

fun frogs(count: String): Result<String, I18nError> {
    Locale russian = Locale.of("ru")?;
    Map<String, String> values = {"count": count};
    return russian.format("{count, plural, one {# лягушка} few {# лягушки} many {# лягушек} other {# лягушки}}", values);
}

fun tour(): Result<Bool, I18nError> {
    for (count in ["1", "3", "5", "21", "1.5"]) {
        print(frogs(count)?);
    }
    Locale english = Locale.of("en-GB")?;
    Locale french = Locale.of("fr")?;
    print(categoryName(english.plural(1)), categoryName(english.ordinal(22)), english.formatInt(1234567));
    print(french.formatList(["Kassina", "Pipa", "Hyla"]), "|", english.formatList(["tea", "coffee"], true));
    print(french.formatDate(Date(2024, 12, 10), DateStyle.Full), "|", english.formatDate(Date(2024, 12, 10), DateStyle.Full));
    // en-GB writes a 24-hour clock, en-US a 12-hour one; a pattern with "a" shows each one's day period.
    Locale american = Locale.of("en-US")?;
    TimeOfDay evening = TimeOfDay(21, 5, 0, 0);
    print(english.formatTime(evening, DateStyle.Short), "|", american.formatTime(evening, DateStyle.Short), "|", english.render("h:mm a", Date(1970, 1, 1), evening));
    return Ok(true);
}

match (tour()) {
    Ok(_) => {},
    Err(error) => print(describeError(error))
}
match (Locale.of("de")) {
    Ok(_) => print("German?"),
    Err(error) => print(describeError(error))
}
```

```output
1 лягушка
3 лягушки
5 лягушек
21 лягушка
1,5 лягушки
one two 1,234,567
Kassina, Pipa et Hyla | tea or coffee
mardi 10 décembre 2024 | Tuesday 10 December 2024
21:05 | 9:05 PM | 9:05 pm
no locale data for 'de' (fr, en, ru and ar are known)
```

The test compares every number, list, date and plural with Node's Intl (ICU): they agree character for character.
Digits are Latin in Arabic, as CLDR 44 and later write them by default.
