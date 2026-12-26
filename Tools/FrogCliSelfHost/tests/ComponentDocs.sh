#!/usr/bin/env bash
# ComponentDocs.sh <frog> <scratch directory> — frog doc on a library with screens.
# A standalone componentPages driver (COMPONENT_DOCS_PILOT=1) writes only the generated pages.
set -eu
frog=$1
mkdir -p "$2"
root=$(mktemp -d "$2/component-docs.XXXXXX")
src=$root/src/widgets
mkdir -p "$src/subproject" "$root/docs/components" "$root/widgets"
cat > "$root/project.pad" <<'PAD'
project ada.widgets {
    version = "1.0.0"
    sources = "src"
    include std
    api { modules = ["widgets", "widgets.views", "ada.widgets.controls", "widgets.numbers", "widgets.subproject.other", "widgets.bad", "widgets.large"] }
}
PAD
cat > "$root/src/widgets.flet" <<'FLET'
/// A library for the inbox.

/// Formats the unread count.
///
/// Pass <count> in [messages](javascript:bad).
export fun label(count: Int, suffix: String = ""): String {
    return "DO_NOT_COPY";
}
/// DO_NOT_COPY
internal fun detail() {}
fun DO_NOT_COPY() {}
export class Inbox {
    private var DO_NOT_COPY: Int = 0;
    var status: String="DO_NOT_COPY";
    /// Fetches the next item.
    fun next(): String? { return null; }
}
export enum Sort { Newest, Oldest }
export record Entry { title: String, read: Bool }
export fun first<T>(items: List<T>): T { return items[0]; }
FLET
cat > "$src/numbers.flet" <<'FLET'
export fun add(a: Int, b: Int): Int { return a + b; }
export fun add(a: Float, b: Float): Float { return a + b; }
FLET
cat > "$src/views.fletx" <<'FLETX'
include std.dom;
/// An unread <badge> & count.
/// ```froglet run
/// # No heading
/// ![image](javascript:bad)
/// /Users/DO_NOT_COPY/file
export fun Badge(text: String, count: Int = 1, muted: Bool = false): Node {
    return <span title="DO_NOT_COPY">{text} ({count})</span>;
}
/// DO_NOT_COPY
internal fun PrivateView(): Node { return <p>Hidden</p>; }
fun Local(): Node { return <p>Hidden</p>; }
export fun Helper(): String { return "DO_NOT_COPY"; }
export fun lower(): Node { return <p>Helper</p>; }
// export fun Fake(): Node {}
export fun Empty(): Element { return <div/>; }
FLETX
cat > "$src/controls.fletx" <<'FLETX'
include std.dom;
/// A second badge.
export fun Badge(items: List<String>, onClick: fun(Int): Void): Node {
    return <span/>;
}
FLETX
for path in "$src/hidden" "$root/widgets/views" "$src/subproject/other" "$src/views.mobile" "$src/views_test"; do
    printf 'export fun DO_NOT_COPY(): Node { return <div/>; }\n' > "$path.fletx"
done
printf 'project other { version = "1.0.0" }\n' > "$src/subproject/project.pad"
printf 'export fun DO_NOT_COPY() {}\n' > "$src/hidden.flet"
printf 'export fun DO_NOT_COPY(): Node { return <div>; }\n' > "$src/bad.fletx"
printf 'export fun DO_NOT_COPY(): Node { return <div/>; }\n//%270000s\n' ' ' > "$src/large.fletx"
printf '# Author page\n' > "$root/docs/components/Badge.md"

"$frog" doc "$root"
out=$root/.frog/doc
views=$out/components/Badge-3.md
controls=$out/components/Badge-2.md
module=$out/library/ada.widgets.md
numbers=$out/library/ada.widgets.numbers.md
has() { grep -Fq -- "$2" "$1" || { echo "Missing '$2' in $1" >&2; exit 1; }; }
has "$views" '# Badge'
has "$views" 'An unread &lt;badge&gt; &amp; count.'
has "$views" '\!\[image\](javascript:bad)'
has "$views" '\`\`\`froglet run \# No heading'
has "$views" 'src/widgets/views.fletx:'
has "$views" 'export fun Badge(text: String, count: Int = 1, muted: Bool = false): Node'
has "$views" '`count: Int` — optional, default `1`'
has "$views" 'import ada.widgets.views.{Badge};'
has "$views" '<Badge text="Example" />'
has "$controls" 'A second badge.'
has "$controls" '<Badge items={items} onClick={onClick} />'
has "$out/components/Empty.md" '<Empty />'
has "$module" 'A library for the inbox.'
has "$module" 'import ada.widgets.{label, Inbox, Sort, Entry, first};'
has "$module" 'Formats the unread count.'
has "$module" 'Pass &lt;count&gt;'
has "$module" 'Call: `label(count, suffix)`'
has "$module" 'Inbox.next (method)'
has "$module" 'Fetches the next item.'
has "$module" 'Returns: `String?`'
has "$module" 'Sort.Oldest (variant)'
has "$module" 'Entry.title (field)'
has "$module" 'fun first<T>(items: List<T>): T'
has "$numbers" 'import ada.widgets.numbers.{add};'
has "$numbers" 'fun add(a: Int, b: Int): Int'
has "$numbers" 'fun add(a: Float, b: Float): Float'
if grep -En 'DO_NOT_COPY|PrivateView|Local|Helper|lower\(|Fake|^```froglet run|^# No heading|[^\\]\]\(javascript:|<badge>' "$out"/{components,library}/*.md; then
    echo "Leaked private or active content" >&2
    exit 1
fi
if [[ ${COMPONENT_DOCS_PILOT:-0} != 1 ]]; then
    has "$out/components/Badge.md" '# Author page'
    has "$out/frogdoc.json" 'components/Badge-3.md'
    has "$out/frogdoc.json" 'library/ada.widgets.numbers.md'
fi

# No api block: the package's short name determines which files can be imported.
# The component page budget must leave room for a library page.
many=$(mktemp -d "$2/component-limit.XXXXXX")
mkdir -p "$many/kit"
printf 'project ada.kit {\n    version = "1.0.0"\n    include std\n}\n' > "$many/project.pad"
printf 'export fun title(): String { return "welcome"; }\n' > "$many/kit.flet"
printf 'export fun Outside(): Node { return <div/>; }\n' > "$many/other.fletx"
{
    echo 'include std.dom;'
    for ((i=1; i<=101; ++i)); do
        printf 'export fun View%s(): Node { return <div/>; }\n' "$i"
    done
} > "$many/kit/views.fletx"
"$frog" doc "$many"
out=$many/.frog/doc
has "$out/library/ada.kit.md" 'Call: `title()`'
has "$out/components/View100.md" '<View100 />'
[[ ! -e $out/components/View101.md && ! -e $out/components/Outside.md ]]
echo 'Component and library documentation passed.'
