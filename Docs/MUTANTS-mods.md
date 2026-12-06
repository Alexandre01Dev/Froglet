# Mutation testing of the mods

Tool: Stryker.NET 5.2.0 on the Linux agents VM, per-test coverage, concurrency 4, whole files mutated (they are all
new with this work). Three runs, one per project:

- `Froglet.Packages`: `Mods/FrogModArchive.cs`, `FrogModLoader.cs`, `FrogModPolicy.cs`, `FrogModProject.cs` (the last
  from pass 4), tests filtered on `FrogModTests` and `FrogModRefusalTests`. About 7 minutes.
- `Froglet`: `Bytecode/Serialization/FletBytecodeReader.cs` and `Mods/FletBytecodeVerifier.cs`, tests filtered on
  `FletBytecode`, `FrogModTests` and `FrogModRefusalTests`. About 25 minutes.
- `Froglet.Packages.Native`: `Mods/FrogModHostChannel.cs`, tests filtered on `FrogModHostChannelTests`. About
  2 minutes.

The score is `(killed + timeout) / (killed + timeout + survived + not covered)`; mutants that do not compile are not
counted.

| Pass | Froglet.Packages | Froglet (reader, verifier) | Froglet.Packages.Native (channel) |
|---|---|---|---|
| 1 | 63.9 % | 64.7 %: reader 349 killed, 98 survived, 28 not covered; verifier 292, 172, 53 | 76.2 % (23 survived) |
| 2 (43d01bf, 409e1fc) | 92.3 % | — | — |
| 3 (8d073ad) | — | 85.6 %: reader unchanged; verifier 501 killed, 16 survived, 1 not covered | 87.8 % (18 survived) |
| 4 (643a789, the block form of the settings) | 91.1 %: the new block code of `FrogModPolicy` and `FrogModProject` brought 26 and 13 survivors | 94.7 %: reader 441 killed, 34 survived, 2 not covered; verifier as pass 3 | 88.4 % (17 survived) |
| 5 (63c6113) | 93.4 %: archive 295, 20, 4; loader 53, 8, 1; policy 316, 10, 0; mod project 91, 10, 0 | — | — |

The tests each pass led to:

- Pass 1 → 2: `FrogModRefusalTests` (every refusal of the archive and of the policy, at its boundary) and
  `FrogModHostChannelTests` (each malformed frame kills the mod and runs nothing).
- Pass 2 → 3: `FletBytecodeVerifierRefusalTests`, on a module built by hand so that each check is reached alone: each
  opcode's stack effect pinned by a join, bad operands, initializer-only opcodes, counts at their limits, natives'
  argument counts, refused imports, jumps, loops, try handlers, the stack bound, the error cap, 34 malformed tables.
  The channel: every kind of value through a waited call, the shortest call frame, the text after the frames cut at
  exactly one mebibyte.
- Pass 3 → 4: `FletBytecodeReaderRefusalTests`: `ByteSource`'s primitives at their bounds, and files cut into sections,
  edited and put together again to reach each check of the reader alone. The channel: each reply flushed.
- Pass 4 → 5: each limit and each of a mod's settings refused when said twice, the first value kept, `all` marking
  the server, sizes past 64 bits, a duration without its unit, a key id with a non-hex digit, and the span an error
  of the block form points at.

After pass 5, `AValidInstructionLetsItsPathBeCheckedOn` targets the verifier's `return true` turned to `false` after
a valid CreateFuture, LeaveTry, LeaveCatch, CreateObject or FreshLocalCell. That mutation stops checking the
instruction's path in silence; the test puts a jump outside the function right after the instruction and expects it
reported. `TheBodyOfATryIsCheckedAsWellAsItsHandler` does the same for the path into a try's body, which the removal
of `Enter(index + 1, …)` after EnterTry would leave unchecked. Neither was measured again.

Not yet tested: the verifier's search for where a path joins another. That covers `Enter`'s first call and its
predecessor, the size of the depth array, `seen < 0`, the `continue` after the stack bound, and the order of
constructors. These mutants change which error is reported first, or stop reporting a second one, in modules that the
tests do not build.

What pass 5 still leaves, and why it stays:

- Equivalent mutants.
  - The channel: `ConfigureAwait(true)` for `false` (13: no synchronization context in the game's host either); the
    UTF-8 decoder's preamble flag (decoding ignores it); `> 65536` against `>= 65536` where a message is cut (both cut
    to the same text); the empty `catch` of `WriteAsync` (the mod has ended; nothing reads the reply).
  - The reader: in `ULong`, `|=` against `^=` (the 7-bit groups never overlap), `shift < 64` against `<= 64` (the
    tenth byte always ends the loop), `>>` against `>>>` on an unsigned value; the strict decoder's preamble flag.
  - The verifier: `ClosureCaptures`' check of a global slot, which the table check before it makes unreachable; the
    results of `Throw` and `Halt`, whose path stops whatever they return.
  - The policy and a mod's own settings, line form: the spans of a line's words. `Parse` gives messages only, and the
    block form, whose spans the tests check, does not use them. Also, after the line is trimmed, `comment >= 0`
    against `> 0`, and `<` against `<=` and `>` against `>=` in the tokenizer change nothing.
  - `ThrowIfNull` on `Parse`'s text: the manifest reader throws the same `ArgumentNullException` first.
- Messages: the labels of `Tag(…, "opcode")` and its kin, and some clauses of the archive's, the loader's and the
  reader's refusals replaced by `""`. The refusal itself is tested; the tests assert the sentences people act on.
- The reader's fields that a read-back does not show (object initializers of methods, fields, static fields and
  enum variants, the exported globals' loop): the corpus round trip writes them again from the same read, so a lost
  field is lost on both sides. The verifier and the VM check what they use.
- `FrogModArchive`: the zip's `leaveOpen` and read-only flags, the output buffer's initial capacity
  (`Math.Min(entry.Length, 1 << 20)`), the order of `Rights`, a manifest's default description.
- `ReadBounded`'s streamed check (not covered): .NET's zip reader stops at the declared size, so an entry that lies
  downwards comes out truncated and its SHA-256 refuses it first. The check stays as a second guard.

The Linux and Windows runs of the whole suites are in the branch's reports; the Windows-only sandbox
(AppContainer, job object) and Linux confinement (Landlock, seccomp) are tested by `FrogModRunnerTests` on each system
with positive witnesses, outside these mutation runs.
