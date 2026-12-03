# Mutation pass

Run of 2026-12-03 19:34.

## lz4_block/lz4_block.flet: decompress

114 mutants, 111 killed, 3 survived (tests: 1 s per run).

- `decompress`, line 158, relational: `>` -> `>=` in `if (literalLength > end - start) {`
- `decompress`, line 218, constant: `1` -> `2` in `return -1;`
- `decompress`, line 218, error return: `-1` -> `0` in `return -1;`

## append_log/append_log.flet: parse, loadBlock, blockOf, seekKey, scanSegment, fetch, fetchKey

331 mutants, 308 killed, 23 survived (tests: 6 s per run).

- `scanSegment`, line 238, constant: `0` -> `1` in `Int offset = 0;`
- `scanSegment`, line 242, relational: `<` -> `<=` in `if (code < 0) {`
- `scanSegment`, line 242, constant: `0` -> `1` in `if (code < 0) {`
- `scanSegment`, line 257, relational: `<` -> `<=` in `if (code < 0) {`
- `scanSegment`, line 257, constant: `0` -> `1` in `if (code < 0) {`
- `scanSegment`, line 261, constant: `0` -> `1` in `return 0;`
- `scanSegment`, line 265, relational: `<` -> `<=` in `while (trusted && offset < size) {`
- `scanSegment`, line 267, constant: `61` -> `62` in `Int want = 61;`
- `scanSegment`, line 268, relational: `>` -> `>=` in `if (want > size - offset) {`
- `scanSegment`, line 273, relational: `<` -> `<=` in `if (code < 0) {`
- `scanSegment`, line 273, constant: `0` -> `1` in `if (code < 0) {`
- `scanSegment`, line 281, relational: `<` -> `<=` in `trusted = total <= size - offset && (next < 0 || header.firstRecord >= next);`
- `scanSegment`, line 281, constant: `0` -> `1` in `trusted = total <= size - offset && (next < 0 || header.firstRecord >= next);`
- `scanSegment`, line 283, relational: `>` -> `>=` in `if (next >= 0 && header.firstRecord > next) {`
- `scanSegment`, line 299, relational: `<` -> `<=` in `if (offset < size && last) {`
- `scanSegment`, line 303, relational: `<` -> `<=` in `if (code < 0) {`
- `scanSegment`, line 303, constant: `0` -> `1` in `if (code < 0) {`
- `scanSegment`, line 310, constant: `0` -> `1` in `return 0;`
- `loadBlock`, line 471, constant: `0` -> `1` in `return 0;`
- `loadBlock`, line 482, relational: `<` -> `<=` in `if (code < 0) {`
- `loadBlock`, line 482, constant: `0` -> `1` in `if (code < 0) {`
- `loadBlock`, line 518, condition off: `reader.failed` -> `false` in `if (reader.failed) {`
- `loadBlock`, line 528, constant: `0` -> `1` in `return 0;`

