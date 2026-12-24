# `frog search`, of a registry that answers, of one that means harm, and of none.
source "$FROG_REPO_ROOT/Tools/FrogCliSelfHost/tests/foreign/packages.sh"
mkdir -p empty && cd empty
say search rust words
say search python tiny-words
say search csharp words
say search java words
say search rust nothing-like-it
say search
# Without a language, a few of each. Who knows the libraries of C is the machine's own: not looked at here.
say search words | grep -E '^(Rust|Python|Java|C#), from'
echo "== names and texts made to do harm: what is no name is left out, and no control character is printed"
at hostile
say search rust words | LC_ALL=C cat -v
echo "== an answer of 40 MB, one without an end, an error, nobody"
for way in huge endless error; do at $way; say search rust words; done
REGISTRY=http://127.0.0.1:9 at good
say search rust words | sed -E 's/ after [0-9]+ ms.*//'
echo "== a search changes nothing here"
ls -A
