# The paged collections, together

`block_storage` is one of nine packages that build on each other. This page says which rests on which and which to pick;
each package's own pages say how it works.

## The family

| Package | Is | Built on |
|---|---|---|
| `byte_buffer` | bytes in and out of a `List<UInt8>`, Adler-32 | nothing |
| `lz4_block` | LZ4 block compression | nothing |
| `block_storage` | the storage interface, and storage in memory | nothing |
| `file_storage` | the storage interface on real files | `block_storage` |
| `append_log` | an append-only log of byte records in checked blocks | `byte_buffer`, `lz4_block`, `block_storage` |
| `bounded_cache` | a folder bounded in size and age | `block_storage` |
| `paged_list` | a list paged to storage under a memory ceiling | `append_log` |
| `paged_queue` | a first-in first-out queue paged to storage | `paged_list` |
| `paged_map` | a map with its values paged to storage | `paged_list` |

**Which one.** A history or a time series you append to and scroll back through: `paged_list`. Work to hand
over in order, with a backlog that may grow large: `paged_queue`. Values looked up by key, too many or too large
to keep in memory: `paged_map`. Your own record format, or a journal of events: `append_log` directly. Files
that are only worth keeping while they are recent or small: `bounded_cache`, around any of the others. Each of
them writes through a `block_storage.Storage`: `file_storage.FileStorage` for a real folder, `MemoryStorage`
where there is no disk.
