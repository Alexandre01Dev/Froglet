# Directed links

Run `frog run demo.links` in this folder. It prints `42` and `31`.
`frog lower demo.links` shows how `node`, `link` and `read` become ordinary
Froglet operations. Each form lives in a separate grammar piece.

The first graph connects two vertices in both directions. Starting from the
right vertex, `read` follows the link to the input value. The second graph
replaces the middle vertex's link, so `read` follows the new link to `31`.
Reading an unset link still fails the cast.

The grammar has no special authority over memory. The native compiler can
replace a local graph with its integer computations when it proves the graph
stays inside a straight-line function. A returned vertex, a captured object,
or an observable allocation requires the ordinary representation. These rules
also apply to the equivalent `.flet` source.
