# Size of a realistic process history

`main.flet` simulates what a process inspector records (one sample per process every 5 seconds: pid, name,
resident memory, CPU percentage, timestamp in milliseconds), stores it in a `paged_list` with each combination of
layers, checks that it reads back, and prints the bytes written to storage, block headers and checksums included.

Run it with `MEASURE=1 Packages/run-tests.sh none` (about two minutes on the virtual machine).

Result of 2026-12-03 (150 processes, 2 hours, 216 000 samples):

| Layout and layers | Bytes | Bytes per sample | Of raw |
|---|---:|---:|---:|
| raw fixed-width fields | 8725993 | 40.3 | 100.0 % |
| flat list, Fory | 7090157 | 32.8 | 81.2 % |
| flat list, Fory + delta | 6012649 | 27.8 | 68.9 % |
| flat list, Fory + LZ4 | 2200894 | 10.1 | 25.2 % |
| flat list, Fory + delta + LZ4 | 1212195 | 5.6 | 13.8 % |
| snapshots, Fory | 7098350 | 32.8 | 81.3 % |
| snapshots, Fory + delta | 5638477 | 26.1 | 64.6 % |
| snapshots, Fory + LZ4 | 2107898 | 9.7 | 24.1 % |
| snapshots, Fory + delta + LZ4 | 1283346 | 5.9 | 14.7 % |

What the rows are:

- **raw**: 4 bytes of pid, a length byte and the name, 8 bytes each for memory, CPU and time. No format, no saving.
- **flat list**: a `PagedList` of samples, 1024 per page. Its delta stores each sample's time as the difference
  from the previous sample (zero inside one instant).
- **snapshots**: a `PagedList` of snapshots (the samples of one instant), 16 per page. Its delta stores each
  process's memory as the difference from the same process one snapshot earlier, when the set of processes did
  not change.
- **Fory**: `fory.encode` of a page (a `List` of records), type names once per page.
- **LZ4**: the log's block compression.

Reading the numbers: Fory alone removes a fifth (variable-length integers); the names and the 8-byte floats stay,
and those are what LZ4 removes, since the same names and many identical CPU values repeat within a page. Deltas
alone help little, and help LZ4 a lot: long runs of zeros and small numbers. Two hours of 150 processes take
1.2 MB with every layer, against 8.7 MB raw; a day would take about 15 MB.

The simulation is a model, not a recording: two thirds of the processes keep their memory between two samples,
most are idle, one process in forty instants is replaced. A machine that behaves differently will compress
differently.
