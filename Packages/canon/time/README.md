# canon.time

Instants, exact durations, the calendar and the clock, offsets from UTC, ISO 8601.

- `Instant`: a point in UTC time (seconds and nanoseconds since 1970). `Instant.now()`, `plus`, `since`,
  `toUtc`, `toLocal`, `parse`.
- `TimeSpan`: an exact length in nanoseconds, ISO 8601 durations (`PT1H30M`), and the bridge to Froglet's own
  `Duration` (`TimeSpan.ofDuration(250ms)`, `toDuration()`).
- `Date`, `TimeOfDay`: the proleptic Gregorian calendar (`plusMonths` keeps to the month's last day, `weekday`,
  `dayOfYear`) and the 24-hour clock.
- `DateTime`: a date and a time at a fixed UTC offset; `format("EEE d MMM yyyy HH:mm")`, ISO 8601 / RFC 3339 and
  HTTP dates both ways; `DateTime.nowLocal()` takes the system's offset, daylight saving included.
- `Stopwatch`: elapsed time on the monotonic clock.

```froglet
include canon.time as time;
import canon.time.{DateTime, TimeSpan, Stopwatch};

DateTime meeting = time.parseDateTimeOrNull("2024-12-10T09:30:00+01:00") ?? DateTime.epoch();
print(meeting.plus(TimeSpan.ofMinutes(90)).toString());
print(meeting.toUtc().format("EEEE d MMMM yyyy 'at' HH:mm"));
var watch = Stopwatch.start();
// The time a program takes differs from run to run: shown here only as not negative.
print(watch.elapsed().toMillis() >= 0);
```

```output
2024-12-10T11:00:00+01:00
Tuesday 10 December 2024 at 08:30
true
```

Named time zones (`Europe/Paris`) and their rules are not here: a `DateTime` holds an offset, and the local one
comes from the system. There are no leap seconds, as in Unix time. A program using this package is granted `ffi`
(the clocks and the local offset come from frogsys).
