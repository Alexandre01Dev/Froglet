// rt_parts.mjs <froglet-vm.js> [analysis.json]: the page runtime cut into its top-level statements, grouped by what
// they do; per group the bytes raw, gzip -9 and brotli 11, and (with analyze.py's output) the share V8 saw run.
// Scratch analysis for the web-weight handover.
import { readFileSync } from "node:fs";
import { gzipSync, brotliCompressSync, constants } from "node:zlib";

const sz = (s) => {
    const b = Buffer.from(s);
    return [b.length, gzipSync(b, { level: 9 }).length,
        brotliCompressSync(b, { params: { [constants.BROTLI_PARAM_QUALITY]: 11, [constants.BROTLI_PARAM_SIZE_HINT]: b.length } }).length];
};
const src = readFileSync(process.argv[2], "utf8");
const analysis = process.argv[3] ? JSON.parse(readFileSync(process.argv[3], "utf8")) : null;

// Statements: a line that starts a declaration at bracket depth 0 begins one. The depth is followed through strings,
// template literals (with their ${…}) and regular expressions (a / after an operator or an opening bracket).
const depthAt = new Int32Array(src.length + 1);
{
    let d = 0, i = 0, prev = ";";
    const tpl = [];
    while (i < src.length) {
        depthAt[i] = d;
        const c = src[i];
        if (c == '"' || c == "'") {
            const q = c; i++;
            while (i < src.length && src[i] != q) { if (src[i] == "\\") i++; depthAt[i] = d; i++; }
            i++; prev = "a"; continue;
        }
        if (c == "`" || (c == "}" && tpl.length && tpl[tpl.length - 1] == d)) {
            if (c == "}") { tpl.pop(); d--; }
            i++;
            while (i < src.length && src[i] != "`") {
                if (src[i] == "\\") { i += 2; continue; }
                if (src[i] == "$" && src[i + 1] == "{") { d++; tpl.push(d); i += 2; break; }
                depthAt[i] = d; i++;
            }
            if (src[i] == "`") { i++; prev = "a"; }
            continue;
        }
        if (c == "/" && "(,=:[!&|?{};+-*%<>~^\n".includes(prev)) {
            i++; let cls = false;
            while (i < src.length && (src[i] != "/" || cls)) { if (src[i] == "\\") i++; else if (src[i] == "[") cls = true; else if (src[i] == "]") cls = false; i++; }
            i++; while (/[a-z]/.test(src[i] || "")) i++;
            prev = "a"; continue;
        }
        if ("([{".includes(c)) d++;
        else if (")]}".includes(c)) d--;
        if (!/\s/.test(c)) prev = c; else if (c == "\n") prev = prev;
        i++;
    }
}
const starts = [0];
const re = /^(const |let |class |export function |for\(|function )/gm;
let m;
while ((m = re.exec(src))) if (m.index > 0 && depthAt[m.index] == 0) starts.push(m.index);
const stmts = starts.map((s, i) => {
    const e = i + 1 < starts.length ? starts[i + 1] : src.length;
    const t = src.slice(s, e);
    const nm = (/^(?:const|let|class|export function|function)\s+([$\w]+)/.exec(t) || [, t.slice(0, 12)])[1];
    return { s, e, t, nm };
});

const G = {
    "numbers: Int (53-bit, BigInt past it) and Float arithmetic, comparison, formatting":
        "$B $a $s $m $d $r $n $I $fn $fb $fu $fF $fi $fd $fr $fq $fs $fI $fc $rn $pw $tf $X $C $N0 $mn $mx $cl $nw",
    "values: errors, type names, truthiness, equality, str, print, len": "$E $F $tn $t $q $S $P $L $ck $th $as $er",
    "collections: List and Map helpers, iteration versions, sort, slices, ranges":
        "$V $K $ix $M $gi $si $xr $la $lr $lc $lx $lk $lt $lp $lo $ll $mh $mg $ms $mr $mk $iv $ic $ii $iw $rs $rg $ls",
    "strings: replace, substring, trim, case": "$sa $sr $ss $st $su $sl",
    "records, objects, enums": "$R $O $sv $or $mc $ru $N $ne $np",
    "function values ($cv: arity check)": "$cv",
    "trace (performance marks)": "$tr",
    "JSON (std.json's parser and writer, dom.bind's data-* binding)": "$fg $J $Jn $fj",
    "page safety and DOM helpers ($fl: refused elements, URLs, attributes; timers, messages, keys)": "$fl $nn $pf",
    "vm: operation names (OPS)": "$Thr OPS",
    "vm: run-time type checks ($is, DOM types, Float places, error values)": "$te $msg DOMT $is R_NAMES $fa",
    "vm: std.dom and std natives table (NATIVE)": "$tog $sat D NATIVE FORLISTENERS",
    "vm: members of String, List, Map, numbers, records, objects ($mem)": "$cmp $mem $kids",
    "vm: the interpreter (run: loading the module, frames, the switch of operations)": "run",
};
const groupOf = {};
for (const [g, names] of Object.entries(G)) for (const n of names.split(" ")) groupOf[n] = g;
const byGroup = {};
for (const st of stmts) {
    let g = groupOf[st.nm] || (st.t.startsWith("for(const t") ? groupOf["FORLISTENERS"] : null) ||
        (st.t.trim() == "" ? groupOf["run"] : null) || "other: " + st.nm;
    (byGroup[g] ||= []).push(st);
}

// Executed characters, from V8's block coverage: innermost range wins.
let count = null;
if (analysis) {
    const scripts = analysis.plain.coverage.filter((s) => s.url.endsWith("froglet-vm.js"));
    count = new Int32Array(src.length).fill(-1);
    const ranges = [];
    for (const s of scripts) for (const f of s.functions) for (const r of f.ranges) ranges.push(r);
    ranges.sort((a, b) => (b.endOffset - b.startOffset) - (a.endOffset - a.startOffset));
    for (const r of ranges) count.fill(r.count, r.startOffset, Math.min(r.endOffset, src.length));
}
const ran = (st) => { if (!count) return 0; let n = 0; for (let i = st.s; i < st.e; i++) if (count[i] > 0) n++; return n; };

const row = (name, s, extra) => console.log(
    "  " + String(s[0]).padStart(7) + String(s[1]).padStart(7) + String(s[2]).padStart(7) + extra + "  " + name);
console.log("  " + "raw".padStart(7) + "gzip".padStart(7) + "br".padStart(7) + (count ? "  run(chars)" : "") + "  part");
const whole = sz(src);
row("whole froglet-vm.js", whole, count ? String(ran({ s: 0, e: src.length })).padStart(11) : "");
const groups = Object.entries(byGroup).map(([g, list]) => [g, list, sz(list.map((x) => x.t).join(""))]).sort((a, b) => b[2][0] - a[2][0]);
for (const [g, list, s] of groups) {
    const r = list.reduce((n, st) => n + ran(st), 0);
    row(g + ` (${list.length} statements)`, s, count ? (String(r).padStart(11)) : "");
}
