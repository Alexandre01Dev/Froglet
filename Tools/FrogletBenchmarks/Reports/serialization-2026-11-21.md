# Serialization: Binary (Fory XLang) against Json — 2026-11-21

Machine: macbook-pro-de-alexandre, 8 logical cores, .NET 10.0.3.

| Value | Codec | Size | Encode | Encode allocates | Decode | Decode allocates |
|---|---|---:|---:|---:|---:|---:|
| one record | Binary, named types | 56 B | 185 ns | 288 B | 265 ns | 544 B |
| one record | Binary, registered ids | 49 B | 92 ns | 48 B | 197 ns | 488 B |
| one record | Json | 108 B | 538 ns | 928 B | 1.06 µs | 992 B |
| 1000 records | Binary, named types | 38.8 kB | 76.7 µs | 288 B | 134 µs | 368.3 kB |
| 1000 records | Binary, registered ids | 38.8 kB | 80.1 µs | 48 B | 127 µs | 368.2 kB |
| 1000 records | Json | 101.1 kB | 463 µs | 445.7 kB | 909 µs | 908.3 kB |
| 100000 floats | Binary, named types | 800 kB | 122 µs | 48 B | 253 µs | 2401 kB |
| 100000 floats | Binary, registered ids | 800 kB | 126 µs | 48 B | 291 µs | 2400.8 kB |
| 100000 floats | Json | 1361.5 kB | 9.87 ms | 7008.9 kB | 13.2 ms | 7760.9 kB |

