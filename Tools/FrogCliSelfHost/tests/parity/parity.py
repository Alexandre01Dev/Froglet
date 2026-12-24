#!/usr/bin/env python3
"""The frog written in Froglet against the C# frog, on every program of the repository that has a known answer.

  parity.py run   --frog cs|new|node [--set site,examples,conformance,evals] [--match TEXT] [--jobs 2] [--seconds 55] [--again]
  parity.py table [--write]      # the counts and the differences by cause; --write: Docs/design/frog-parity.{md,tsv}
  parity.py table --before NAME  # keeps the counts in before.tsv: `table` shows them beside the new ones
  parity.py show  <case id>      # both answers of one case
  parity.py import <report>...   # the C# frog's answers for `site`, `evals` and `tests`, from `frog examples check <folder> --json --output`

  CSFROG  the C# frog (the reference)      NEWFROG  the frog written in Froglet
  NODEFROG  the folder node/build.sh made: the frog written in Froglet, run by Node
  PARITY  the work folder (answers, caches; default ~/build/frog-parity)
  FROG_REPO_ROOT  the tree whose runtimes NEWFROG builds with (default this one: another while this one changes)

`run` keeps each answer under $PARITY/answers/<frog>/, keyed by the frog and the case's files, and stops starting cases
after --seconds: run it again until it says 0 left. A case past its time limit is kept as `timeout` and tried again,
alone, by the next run with --again: a slow machine is not a difference. `run --frog new --stops` runs the programs that
stop with an error, whose place in the source `table` compares.

`run --frog node` needs no native build, of frog nor of the programs: one process checks hundreds of programs, builds each
for the web, and Node runs it. The table takes a case's native answer when there is one, else Node's; a program that a page
cannot run (native code, files, threads) is only checked there, and waits for a native answer.

Cases: `programs`, those a difference was once found on, kept beside this script; `site`, Site/examples/** with what example.json and expected.txt say; `examples`, each program of Examples/;
`conformance`, Tests/Froglet.Conformance; `platforms`, its platform cases, held to the diagnostics they write; `evals`, the solutions of the suites Parity.sh compares; `probes`, the
programs kept beside what the C# virtual machine printed (Tools/FletSelfHost/tests/backends and qwen_audit, Tools/FletLlvm/probes); `tests`, the programs
written in the C# tests. A case is the same when
the exit code, the first diagnostic code and, for a program that ends well, the output are the C# frog's. `causes.tsv`
beside this script names the cause of a difference by what the new frog says.
"""
import argparse, collections, concurrent.futures, glob, hashlib, json, os, re, shutil, subprocess, sys, threading, time

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, "../../../.."))
WORK = os.path.expanduser(os.environ.get("PARITY", "~/build/frog-parity"))
SUITES = ["froglet-usage", "froglet-core", "froglet-wide", "froglet-exam"]
CODE = re.compile(r"\b((?:FLET|FLW|FLETPG|FLETSH|CCMEL|FLETJS|FLETC|FLETVM|LF|FROG)[0-9]{2,5})\b")


def read(path):
    with open(path, encoding="utf-8", errors="replace") as f:
        return f.read()


def write_answer(p, a):
    """Whole or not at all: a run may be stopped. A program may print half a surrogate pair, which UTF-8 has no bytes for."""
    os.makedirs(os.path.dirname(p), exist_ok=True)
    with open(p + ".new", "w", encoding="utf-8", errors="backslashreplace") as f:
        json.dump(a, f, ensure_ascii=False)
    os.replace(p + ".new", p)


def files_of(folder):
    found = []
    for d, dirs, names in os.walk(folder):
        dirs[:] = sorted(x for x in dirs if x not in ("build", "bin", "obj", ".git"))
        found += [os.path.join(d, n) for n in sorted(names)]
    return found


class Case:
    def __init__(self, group, id, folder, entry, expected=None, exit=None, codes=None, tier="vm", skip="", platform="", known=None, machine=False):
        self.platform, self.known, self.machine = platform, known, machine
        self.group, self.id, self.folder, self.entry = group, id, folder, entry
        self.expected, self.exit, self.codes, self.tier, self.skip = expected, exit, codes, tier, skip

    def key(self, frog):
        h = hashlib.sha256(frog.encode())
        for p in files_of(self.folder) if self.group not in ("evals", "probes") else [os.path.join(self.folder, self.entry)]:
            if os.path.getsize(p) < 1 << 20:
                h.update(os.path.relpath(p, self.folder).encode() + b"\0" + open(p, "rb").read())
        return h.hexdigest()[:24]


def site():
    for path in sorted(glob.glob(ROOT + "/Site/examples/**/example.json", recursive=True)):
        folder = os.path.dirname(path)
        j = json.loads(read(path))
        text = folder + "/expected.txt"
        expected = read(text) if os.path.exists(text) else j.get("expected")
        codes, exit = j.get("expectCodes") or [], j.get("expectExit", 0)
        said = re.search(r"/diagnostics/([a-z]+[0-9]+)/(wrong|fixed)$", j["id"])
        if said and not codes and not expected and exit == 0:  # the page of an error code: its folder names the code
            codes, exit, expected = ([said.group(1).upper()], 1, None) if said.group(2) == "wrong" else ([], 0, None)
        # What the site does not run, as it starts programs or writes files, shows the output of one machine: the two frogs
        # are compared with each other. A server runs until it is stopped: tests/HttpServer.sh.
        machine, reason = j.get("run") is False, j.get("reason", "")
        yield Case("site", "site/" + j["id"], folder, "main.flet", expected, exit, codes, (j.get("tiers") or ["vm"])[0],
                   reason if machine and re.match("listens on a TCP port|a server runs until", reason) else "", machine=machine)


def examples():
    """A program of Examples/: the `startup` of a project.pad, else main.flet, else each .flet file beside the manifest
    that is no module of another; a file of Examples/Froglet itself."""
    for path in sorted(glob.glob(ROOT + "/Examples/Froglet/*.flet")):
        yield Case("examples", "examples/Froglet/" + os.path.basename(path), os.path.dirname(path), os.path.basename(path))
    for pad in sorted(glob.glob(ROOT + "/Examples/**/project.pad", recursive=True)):
        folder = os.path.dirname(pad)
        rel = os.path.relpath(folder, ROOT + "/Examples")
        if rel == "Froglet":
            continue
        start = re.search(r'(?m)^\s*startup\s*=\s*"([^"]+\.fletx?)"', read(pad))
        entries = [start.group(1)] if start else [n for n in ("main.flet", "main.fletx", "app.fletx", "App.fletx") if os.path.exists(folder + "/" + n)]
        if not entries:
            entries = [os.path.basename(p) for p in sorted(glob.glob(folder + "/*.flet")) if not p.endswith("_test.flet")]
        for entry in entries[:1] if start or entries[0:1] == ["main.flet"] else entries:
            yield Case("examples", "examples/" + rel + ("" if entry == "main.flet" else "/" + entry), folder, entry)


def conformance():
    for main in sorted(glob.glob(ROOT + "/Tests/Froglet.Conformance/**/main.flet", recursive=True)):
        folder = os.path.dirname(main)
        if "/platforms/cases/" in folder:
            continue
        yield Case("conformance", "conformance/" + os.path.relpath(folder, ROOT + "/Tests/Froglet.Conformance"), folder, "main.flet")


def platforms():
    """The cases of FROGLET_SPEC.md §15.4 (Tests/Froglet.Conformance/platforms/README.md), each compiled for every platform
    its project targets, as PlatformConformanceTests.cs does: every diagnostic, with its place, as the case writes it. The
    C# frog is not asked: the cases are its own tests. A native frog compiles for the machine it is on; `--frog node` for all."""
    base = ROOT + "/Tests/Froglet.Conformance/platforms/"
    all_platforms = ["windows", "macos", "linux", "android", "ios", "web"]
    families = {"desktop": all_platforms[:3], "mobile": all_platforms[3:5], "native": all_platforms[:5]}
    for j in json.loads(read(base + "cases.json"))["cases"]:
        if j["kind"] != "check":
            continue
        folder, wanted = base + j["path"], [" ".join(l.split()[1:4]) for l in read(base + j["expected"]).splitlines() if l.startswith("diagnostic ")]
        named = re.search(r"(?m)^\s*platforms\b([^\n/]*)", read(folder + "/project.pad")) if os.path.exists(folder + "/project.pad") else None
        targets = j["compileFor"]
        if targets == "targeted":
            targets = [p for w in re.split(r"[ ,]+", named[1].strip()) for p in families.get(w.lower(), [w.lower()])] if named else [this_platform()]
        uses_host = any(w in read(f) for f in files_of(folder) if f.endswith(".flet") for w in ("testcamera", "testhaptics"))
        for platform in dict.fromkeys(p for p in targets if p in all_platforms):
            yield Case("platforms", f"platforms/{j['id']}@{platform}", folder, "main.flet", "\n".join(sorted(wanted)), platform=platform,
                       skip="needs the modules the C# tests register in their host" if uses_host else "")


def this_platform():
    return {"darwin": "macos", "win32": "windows"}.get(sys.platform, "linux")

def evals():
    for suite in SUITES:
        base = f"{ROOT}/Tools/FrogletEvals/suites/{suite}/tasks"
        for task in sorted(os.listdir(base)) if os.path.isdir(base) else []:
            source = f"{base}/{task}/solution.flet"
            if not os.path.exists(source):
                continue
            folder = f"{WORK}/evals/{suite}/{task}"
            os.makedirs(folder, exist_ok=True)
            entry = task.replace("-", "_") + ".flet"
            text = read(source)
            if os.path.exists(f"{base}/{task}/driver.flet"):
                text += '\nprint("==== checks ====")\n' + read(f"{base}/{task}/driver.flet") + "\n"
            if not os.path.exists(f"{folder}/{entry}") or read(f"{folder}/{entry}") != text:
                open(f"{folder}/{entry}", "w", encoding="utf-8").write(text)
            yield Case("evals", f"evals/{suite}/{task}", folder, entry)


def probes():
    """The programs kept with what the C# virtual machine printed: those of tests/backends and tests/qwen_audit, which end
    with `[exit N]` and `[error CODE]`; and those of the native generator, whose own output is what is kept."""
    for folder in ("FletSelfHost/tests/backends/probes", "FletSelfHost/tests/qwen_audit/cases", "FletLlvm/probes"):
        for path in sorted(glob.glob(f"{ROOT}/Tools/{folder}/*.expected")):
            entry = os.path.basename(path)[:-len(".expected")] + ".flet"
            said = re.match(r"(?s)(.*?)\n?\[exit (\d+)\]\n(?:\[error (\w+)\]\n?)?$", read(path))
            out, code, error = said.groups() if said else (read(path), 0, None)
            known = {"exit": int(code), "codes": [error] if error else [], "stdout": out.strip("\n"), "stderr": "", "seconds": 0}
            if folder == "FletLlvm/probes":
                known = None
            yield Case("probes", f"probes/{folder.split('/')[-2 if folder.count('/') > 1 else 0]}/{entry[:-5]}", os.path.dirname(path), entry, known=known)


def tests():
    '''The programs written in the C# tests (Tests/**/*.cs, texts between """ that read as Froglet), each as a file of its own.
    What the test does with one is not known here: both frogs are given the same file and must say the same of it.'''
    program = re.compile(r"\bprint\(|\bfun \w+|\bclass \w+|\brecord \w+|\bvar \w+ =|\b(Int|String|Float|Bool) \w+ =|\benum \w+")
    # Left out: what would write files, start programs or wait for a caller, on whoever's machine runs this.
    other = re.compile(r"^\s*[<{\[]|using System|namespace |^#include|public static|std\.process|writeText|writeBytes|createFolder|HttpServer|listen\(")
    seen = set()
    for path in sorted(glob.glob(ROOT + "/Tests/**/*.cs", recursive=True)):
        text, n = read(path).lstrip("\ufeff").replace("\r\n", "\n"), 0
        for m in re.finditer(r'(?<![$"])"""(?!")[^\n]*\n(.*?)\n([ \t]*)"""(?!")', text, re.S):
            source = "\n".join(l[len(m[2]):] if not l[:len(m[2])].strip() else l for l in m[1].split("\n")) + "\n"
            if not program.search(source) or other.search(source) or source in seen:
                continue
            seen.add(source)
            n += 1
            name = os.path.basename(path)[:-3]
            folder = f"{WORK}/tests/{name}/{n:03}"
            if not os.path.exists(folder + "/main.flet") or read(folder + "/main.flet") != source:
                os.makedirs(folder, exist_ok=True)
                open(folder + "/main.flet", "w", encoding="utf-8").write(source)
                open(folder + "/expected.txt", "w").write("?\n")
                json.dump({"id": f"tests/{name}/{n:03}"}, open(folder + "/example.json", "w"))
            yield Case("tests", f"tests/{name}/{n:03}", folder, "main.flet")


def programs():
    """What a difference was once found on: each folder of programs/ beside this script."""
    for entry in sorted(glob.glob(HERE + "/programs/*/main.flet")):
        yield Case("programs", "programs/" + os.path.basename(os.path.dirname(entry)), os.path.dirname(entry), "main.flet")


GROUPS = {"programs": programs, "site": site, "examples": examples, "conformance": conformance, "platforms": platforms, "evals": evals, "probes": probes, "tests": tests}


def cases(names, match=""):
    return [c for n in names for c in GROUPS[n]() if match in c.id]


def frog_of(which):
    name = {"cs": "CSFROG", "new": "NEWFROG", "node": "NODEFROG"}[which]
    path = os.environ.get(name, "")
    if not os.path.exists(path):
        sys.exit(f"set {name} to the frog to run")
    s = os.stat(path + "/out/frogjs.js" if which == "node" else path)
    return path, f"{which}:{s.st_size}:{int(s.st_mtime)}"


def clean(text, folder):
    text = text.replace(os.path.realpath(folder) + "/", "").replace(folder + "/", "").replace("\r\n", "\n")
    return "\n".join(l.rstrip() for l in text.split("\n")).strip("\n")


def codes_in(out, err, code):
    said = (err + "\n" + out) if code != 0 else err
    errors = [m.group(1) for m in re.finditer(r"(?m)^(?:error|runtime error|panic)?\s*(?:error )?((?:FLET|FLW|CCMEL|FLETSH|FLETJS|LF)[A-Z]*[0-9]+)", said)]
    if code != 0:  # the program's own codes: `throw Error("E9", "...")`
        errors += [m.group(1) for m in re.finditer(r"(?m)^(?:error )?([A-Za-z_]\w*)(?:#\d+)?: ", err) if m.group(1) not in errors + ["error"]]
    return list(dict.fromkeys(errors or (CODE.findall(said) if code != 0 else [])))[:8]


def answer(case, which, path, limit):
    env = dict(os.environ, NO_COLOR="1", FROG_REPO_ROOT=os.environ.get("FROG_REPO_ROOT", ROOT))
    if which == "new":
        env["USERPROFILE"] = WORK + "/home"
        # A program that must not compile needs no machine code: the check says the same.
        checked = case.group == "platforms" or (case.exit == 1 and case.codes and not case.machine)
        words = ["check", "--no-fix", "--warnings", case.entry] if checked else ["run", case.entry]
    else:
        words = ["run", "--" + case.tier, case.entry]
    folder = case.folder
    if case.machine:  # it may write files
        folder = f"{WORK}/machine/{which}/{case.id}"
        shutil.rmtree(folder, ignore_errors=True)
        shutil.copytree(case.folder, folder)
    start = time.time()
    process = subprocess.Popen([path] + words, cwd=folder, env=env, stdin=subprocess.DEVNULL, stdout=subprocess.PIPE,
                               stderr=subprocess.PIPE, start_new_session=True)
    try:
        out, err = process.communicate(timeout=limit)
        code = process.returncode
    except subprocess.TimeoutExpired:
        os.killpg(process.pid, 9)
        out, err = process.communicate()
        code = "timeout"
    out, err = (clean(x.decode("utf-8", "replace"), folder) for x in (out, err))
    if case.machine:
        shutil.rmtree(folder)
        out, err = (re.sub(re.escape(os.path.realpath(folder)) + r"\b", "<here>", x) for x in (out, err))
    return {"id": case.id, "exit": code, "codes": codes_in(out, err, code), "stdout": out[:20000], "stderr": err[:6000], "seconds": round(time.time() - start, 1)}


def node_answers(todo, args, keep):
    """Every case of `todo` through the frog on Node: checked, or built for the web and run (node/frog.mjs --serve)."""
    folder = os.environ["NODEFROG"]
    work = f"{WORK}/node"
    os.makedirs(work, exist_ok=True)
    env = dict(os.environ, NO_COLOR="1", FROG_REPO_ROOT=os.environ.get("FROG_REPO_ROOT", ROOT), USERPROFILE=WORK + "/home")
    by_id = {c.id: c for c in todo}
    must_fail = lambda c: c.group == "platforms" or (c.exit == 1 and c.codes)
    job = lambda c, words: json.dumps({"id": c.id, "cwd": c.folder, "args": words + [os.path.join(c.folder, c.entry)]})

    def serve(cases, words, name, seconds):
        # A process compiles for one platform.
        shares, said = [], []
        for platform in sorted({c.platform for c in cases}):
            own = [c for c in cases if c.platform == platform]
            shares += [own] if platform else [own[i::args.jobs] for i in range(args.jobs)]
        for i, share in enumerate(shares):
            if share:
                jobs, results = f"{work}/{name}-{i}.jobs", f"{work}/{name}-{i}.out"
                open(jobs, "w", encoding="utf-8").write("\n".join(job(c, words(c)) for c in share))
                open(results, "w").close()
                own = dict(env, PLATFORM=share[0].platform) if share[0].platform else env
                command = ["node", "--stack-size=60000", folder + "/frog.mjs", "--serve", jobs, results, str(seconds)]
                said.append((subprocess.Popen(command, env=own, cwd=ROOT, stderr=subprocess.DEVNULL), results))
        for process, results in said:
            process.wait()
        return {x["id"]: x for _, results in said for x in map(json.loads, open(results, encoding="utf-8"))}

    page = lambda c: f"{work}/pages/{c.id}"
    checks = [c for c in todo if must_fail(c)]
    programs = [c for c in todo if not must_fail(c)]
    got = serve(checks, lambda c: ["check", "--no-fix", "--warnings"], "check", args.seconds / 2)
    built = serve(programs, lambda c: ["build", "--target", "web", "--keep-all", "-o", page(c)], "build", args.seconds)

    def run_page(c):
        x = built[c.id]
        scripts = [p for p in glob.glob(page(c) + "/*.js") if not p.endswith("/froglet-vm.js")]
        if x["exit"] == 0 and scripts:
            shutil.copy(folder + "/runtime.js", page(c) + "/froglet-vm.js")
            open(page(c) + "/package.json", "w").write('{"type":"module"}')
            try:
                p = subprocess.run(["node", "--stack-size=8000", ROOT + "/Tools/FrogCliSelfHost/tests/page_values.mjs", scripts[0]],
                                   cwd=c.folder, capture_output=True, text=True, timeout=args.limit)
                x = dict(x, exit=p.returncode, stdout=p.stdout, stderr=re.sub(r"(?m)^froglet: ", "error ", p.stderr))
            except subprocess.TimeoutExpired:
                x = dict(x, exit="timeout", stdout="", stderr="")
            shutil.rmtree(page(c))
        elif re.search(PAGE_LACKS, x["stderr"] + x["stdout"]):
            x = dict(x, exit="page")
        return c, x

    with concurrent.futures.ThreadPoolExecutor(args.jobs) as pool:
        for c, x in list(pool.map(run_page, [by_id[i] for i in built])) + [(by_id[i], got[i]) for i in got]:
            out, err = clean(x["stdout"], c.folder), clean(x["stderr"], c.folder)
            if re.search(PAGE_LACKS, err):
                x["exit"] = "page"
            keep(c, {"id": c.id, "exit": x["exit"], "codes": codes_in(out, err, x["exit"]), "stdout": out[:20000], "stderr": err[:6000], "seconds": x["seconds"]})


# What a page says of a program that needs a machine: native code, a module or a platform the web does not have, threads.
PAGE_LACKS = r"CCMEL04|does not provide it \(a web build|This compilation is for web|has no implementation for web|is not in the page written by this frog"


def saved(which, case, frog):
    p = f"{WORK}/answers/{which}/{case.id}.json"
    if os.path.exists(p):
        j = json.loads(read(p))
        if j["key"] == case.key(frog):
            return j
    return None


def latest(which, case):
    if which == "cs" and case.known:
        return case.known
    p = f"{WORK}/answers/{which}/{case.id}.json"
    return json.loads(read(p)) if os.path.exists(p) else None


def run(args):
    path, frog = frog_of(args.frog)
    todo = []
    for c in cases(args.set.split(","), args.match):
        if c.skip or (c.machine and args.frog == "node") or (c.known and args.frog == "cs") or (c.group == "platforms" and (args.frog == "cs" or (args.frog == "new" and c.platform != this_platform()))):
            continue
        a = saved(args.frog, c, frog)
        if args.checks and not (c.exit == 1 and c.codes):
            continue
        if args.machine and not c.machine:
            continue
        if args.waiting and verdict(c, latest("cs", c), latest("new", c) or latest("node", c))[0] != "waiting":
            continue
        if args.stops and (latest("cs", c) or {"exit": 0})["exit"] != 2:
            continue
        if a is None or (args.again and a["exit"] == "timeout") or args.force:
            todo.append(c)
    stop = time.time() + args.seconds
    done = collections.Counter()
    lock = threading.Lock()

    def one(c):
        if time.time() > stop:
            return
        keep(c, answer(c, args.frog, path, args.limit))

    def keep(c, a):
        a["key"] = c.key(frog)
        p = f"{WORK}/answers/{args.frog}/{c.id}.json"
        write_answer(p, a)
        with lock:
            done["timeout" if a["exit"] == "timeout" else "answered"] += 1

    if args.frog == "node":
        node_answers(todo, args, keep)
    else:
        with concurrent.futures.ThreadPoolExecutor(1 if args.again else args.jobs) as pool:
            list(pool.map(one, todo))
    print(f"{args.frog}: {sum(done.values())} run ({done['timeout']} past the limit), {len(todo) - sum(done.values())} left")


def verdict(case, cs, new):
    """('same' | 'beyond' | 'differs' | 'waiting', detail). For a site example the C# frog must first give what the
    example expects: where it does not, the example is newer than it, and the new frog is held to the example, unless the
    two frogs answer alike: then the example is what is out of date (page_is_wrong counts those)."""
    if case.group == "platforms":
        if new is None:
            return "waiting", ""
        said = re.findall(r"(?m)^(error|warning) (FLET[0-9]+): .*\n\s*--> (\S+?:[0-9]+:[0-9]+)", new["stderr"] + "\n" + new["stdout"])
        found = "\n".join(sorted({f"{severity} {code} {place}" for severity, code, place in said}))
        return ("same", "") if found == case.expected else ("differs", "other diagnostics")
    if new is None or cs is None:
        return "waiting", ""
    if new["exit"] == "timeout" and (cs["codes"][:1] == ["FLET5001"] or case.id.startswith("tests/HostClockTests/")):
        return "differs", "no end" + "".join(f" for {code}" for code in cs["codes"][:1])  # never, however long the limit
    if "timeout" in (new["exit"], cs["exit"]):
        return "waiting", "past the time limit"
    if new["exit"] == "page":
        return "waiting", "needs a machine"
    want_exit, want_codes, want_out = cs["exit"], cs["codes"][:1], cs["stdout"]
    if case.group == "site" and not case.machine:
        good = cs["exit"] == case.exit and set(case.codes) <= set(cs["codes"]) and (case.exit != 0 or as_expected(case, cs))
        if not good and answers_alike(cs, new):
            return "same", ""
        if not good:
            want_exit, want_codes, want_out = case.exit, case.codes[:1], case.expected
    if case.group == "site" and not case.machine and (new["exit"] == 0) == (case.exit == 0) and (
            set(case.codes) & set(new["codes"]) if case.codes else case.exit != 0 or case.expected is not None and as_expected(case, new)):
        return "same", ""  # what the page says: its runner allows no native code, which the C# frog itself runs
    if case.group in ("examples", "conformance", "tests") and want_exit != 0 and new["exit"] == 0:
        return "beyond", ""  # the C# frog refuses it or has not what it needs; the new one runs it
    problems = []
    if (new["exit"] == 0) != (want_exit == 0):
        problems.append(f"exit {new['exit']} for {want_exit}")
    elif want_exit != 0 and want_codes and not set(want_codes) & set(new["codes"]):
        problems.append(f"{(new['codes'] or ['no code'])[0]} for {want_codes[0]}")
    elif want_exit == 0 and want_out is not None and not same_text(new["stdout"], want_out):
        problems.append("another output")
    return ("differs", problems[0]) if problems else ("same", "")


def as_expected(case, answer):
    """Whether a site example that runs prints what its expected.txt says; one without it says nothing."""
    return case.expected is None or same_text(answer["stdout"], case.expected)


def answers_alike(cs, new):
    if (cs["exit"] == 0) != (new["exit"] == 0):
        return False
    return same_text(cs["stdout"], new["stdout"]) if cs["exit"] == 0 else cs["codes"][:1] == new["codes"][:1] != []


def page_is_wrong(case, cs, new):
    """A site example that neither frog answers as its expected.txt and example.json say."""
    if case.group != "site" or case.machine or cs is None or new is None or not answers_alike(cs, new):
        return False
    return (cs["exit"] == 0) != (case.exit == 0) or not set(case.codes) <= set(cs["codes"]) or (
        case.exit == 0 and not as_expected(case, cs))


def same_text(a, b):
    # An answer keeps the first 20,000 characters of an output.
    a, b = ((t or "").strip() for t in (a, b))
    if max(len(a), len(b)) > 19900:
        a, b = a[:19900], b[:19900]
    strip = lambda t: "\n".join(l.rstrip() for l in t.split("\n"))
    return strip(a) == strip(b)


def first_error(a):
    for line in (a["stderr"] + "\n" + a["stdout"]).split("\n"):
        if CODE.search(line) or line.startswith(("error", "Segmentation", "froglet:")):
            return line.strip()[:240]
    return (a["stderr"] or a["stdout"]).strip().split("\n")[0][:240]


def errors_of(answer):
    """Every error a refusal lists: its code, its place and its words, in either form the frogs write them."""
    lines = (answer["stderr"] + "\n" + answer["stdout"]).splitlines()
    found = []
    for i, line in enumerate(lines):
        long = re.match(r"error ([A-Z]+[0-9]+): ?(.*)", line)
        short = re.match(r"\S+?:(\d+:\d+) ([A-Z]+[0-9]+):? ?(.*)", line)
        if long:
            place = re.search(r"-->\s*.*?:(\d+:\d+)", "\n".join(lines[i + 1:i + 3]))  # a message may show a line break
            if place:  # none: the answer kept is cut there
                found.append((long[1], place[1], long[2]))
        elif short:
            found.append((short[2], short[1], short[3]))
    return found


def refusals_alike(cs, new):
    """For a program both refuse with the same first code: whether the lists are the same, the new one leaves out what
    follows from an error it lists, or they are others."""
    a, b = errors_of(cs), errors_of(new)
    if not a or not b or a[0][0] != b[0][0]:
        return None
    a, b = [x[:2] for x in a], [x[:2] for x in b]
    if len(new["stderr"]) >= 6000:
        a, b = a[:len(b) - 1], b[:-1]
    return "same" if a == b else "fewer" if set(b) <= set(a) else "other"


def failure_places(cs, new):
    """For a program that stops with the same error in both: whether they say the same place of it, or the new one says none
    (a page never does)."""
    a, b = errors_of(cs), errors_of(new)
    if not a or cs["codes"] != new["codes"]:
        return None
    return "none" if not b else "same" if a[-1][:2] == b[-1][:2] else "other"


def cause_of(case, new, detail):
    for line in read(HERE + "/causes.tsv").splitlines():
        if line and not line.startswith("#"):
            pattern, name = line.split("\t")[:2]
            if re.search(pattern, f"{case.id}\t{detail}\t{first_error(new)}\t{new['stderr'][:1500]}"):
                return name
    code = (new["codes"] or [""])[0]
    return f"not sorted: {code or detail}"


STATES = ("same", "beyond", "differs", "waiting", "not run")


def table(args):
    native, refused, failed = 0, collections.Counter(), collections.Counter()
    wrong_pages = []
    rows, by_group, by_cause = [], collections.defaultdict(collections.Counter), collections.defaultdict(list)
    for c in cases(list(GROUPS)):
        if c.skip:
            by_group[c.group]["not run"] += 1
            continue
        cs, native_answer = latest("cs", c), latest("new", c)
        new = native_answer or latest("node", c)
        state, detail = verdict(c, cs, new)
        native += native_answer is not None
        if cs and new and cs["exit"] == 1 and new["exit"] == 1:
            refused[refusals_alike(cs, new)] += 1
        if cs and native_answer and cs["exit"] == 2 and native_answer["exit"] == 2:
            failed[failure_places(cs, native_answer)] += 1
        if page_is_wrong(c, cs, new):
            wrong_pages.append(c.id)
        by_group[c.group][state] += 1
        if state == "differs":
            cause = cause_of(c, new, detail)
            by_cause[cause].append(c.id)
            rows.append((c.id, cause, detail, first_error(new)))
    lines = ["| Programs | Same | New frog only | Different | Waiting | Not run by either |", "|---|---:|---:|---:|---:|---:|"]
    total = collections.Counter()
    for g in GROUPS:
        n = by_group[g]
        total.update(n)
        lines.append(f"| {g} | {n['same']} | {n['beyond']} | {n['differs']} | {n['waiting']} | {n['not run']} |")
    lines.append(f"| **all** | **{total['same']}** | {total['beyond']} | **{total['differs']}** | {total['waiting']} | {total['not run']} |")
    lines += ["", f"{native} answers of the frog written in Froglet are those of native programs; the others are those of pages that Node ran (`run --frog node`)."]
    lines += ["", f"Of the programs both frogs refuse for the same first error, {refused['same']} get the same whole list, codes and places; for {refused['fewer']} "
              f"the frog written in Froglet leaves out errors that follow from one it lists; {refused['other']} lists differ otherwise."]
    lines += ["", f"Of the programs that stop with the same error when they run natively, {failed['same']} show the same place in their source, "
              f"{failed['other']} another one, {failed['none']} none."]
    if wrong_pages:
        lines += ["", f"{len(wrong_pages)} examples of the site expect what neither frog gives, both answering alike (counted as the same): `{'`, `'.join(wrong_pages[:3])}`."]
    lines += ["", "| Cause | Programs | For example |", "|---|---:|---|"]
    for cause, ids in sorted(by_cause.items(), key=lambda x: (-len(x[1]), x[0])):
        lines.append(f"| {cause} | {len(ids)} | `{'`, `'.join(ids[:3])}` |")
    before = HERE + "/before.tsv"
    counts = {g: [by_group[g][k] for k in STATES] for g in GROUPS} | {"all": [total[k] for k in STATES]}
    if args.before:
        with open(before, "w", encoding="utf-8") as f:
            f.write(f"# {args.before}\n" + "".join("\t".join([g] + [str(x) for x in n]) + "\n" for g, n in counts.items()))
    elif os.path.exists(before):
        said = read(before).splitlines()
        lines += ["", f"Before, with {said[0][2:]}:", "", "| Programs | Same before | Same now | Different before | Different now | Waiting before | Waiting now |", "|---|---:|---:|---:|---:|---:|---:|"]
        for row in said[1:]:
            g, *old = row.split("\t")
            old, new = dict(zip(STATES, old)), dict(zip(STATES, counts.get(g, [0] * len(STATES))))
            lines.append(f"| {g} | " + " | ".join(f"{old[k]} | {new[k]}" for k in ("same", "differs", "waiting")) + " |")
    print("\n".join(lines))
    if args.write:
        base = ROOT + "/Docs/design/frog-parity"
        head = ("# The frog written in Froglet against the C# frog\n\nWritten by `python3 Tools/FrogCliSelfHost/tests/parity/parity.py table "
                "--write`, whose first lines say how a case is run and compared. The rows are in `frog-parity.tsv`.\n\n")
        open(base + ".md", "w", encoding="utf-8").write(head + "\n".join(lines) + "\n")
        open(base + ".tsv", "w", encoding="utf-8").write("case\tcause\tdifference\tthe new frog says\n" + "".join("\t".join(x.replace("\t", " ") for x in r) + "\n" for r in rows))


def import_reports(args):
    """One process of the C# frog runs a whole folder of examples: far cheaper than one a case."""
    known = {c.id: c for c in cases(["site", "evals", "tests"])}
    _, frog = frog_of("cs")
    n = 0
    for report in args.reports:
        for e in json.loads(read(report))["examples"]:
            c, r = known.get("site/" + e["id"]) or known.get(e["id"]), e.get("result")
            # `frog examples check` has fewer modules than `frog run`: such a refusal is not what the program does.
            if c is None or not r or "does not provide it" in r["stderr"] + str(r["diagnostics"]):
                continue
            codes = list(dict.fromkeys(d["code"] for d in r["diagnostics"] if d["severity"] == "error"))
            a = {"id": c.id, "exit": r["exitCode"], "codes": codes[:8], "stdout": clean(r["stdout"], c.folder),
                 "stderr": clean(r["stderr"], c.folder)[:6000], "seconds": 0, "key": c.key(frog)}
            p = f"{WORK}/answers/cs/{c.id}.json"
            write_answer(p, a)
            n += 1
    print(f"cs: {n} answers read")


def show(args):
    for c in cases(list(GROUPS)):
        if c.id == args.id:
            for w in ("cs", "new", "node"):
                a = latest(w, c)
                print(f"== {w}: " + (f"exit {a['exit']} {a['codes']} {a['seconds']} s\n{a['stdout'][:3000]}\n-- stderr\n{a['stderr'][:3000]}" if a else "no answer"))
            print("== expected:", c.exit, c.codes, "\n" + (c.expected or "")[:1500])


def main():
    p = argparse.ArgumentParser()
    s = p.add_subparsers(dest="what", required=True)
    r = s.add_parser("run")
    r.add_argument("--frog", choices=["cs", "new", "node"], required=True)
    r.add_argument("--set", default=",".join(GROUPS))
    r.add_argument("--match", default="")
    r.add_argument("--jobs", type=int, default=2)
    r.add_argument("--seconds", type=float, default=55)
    r.add_argument("--limit", type=float, default=60)
    r.add_argument("--again", action="store_true")
    r.add_argument("--force", action="store_true")
    r.add_argument("--checks", action="store_true", help="only the site's programs that must not compile")
    r.add_argument("--machine", action="store_true", help="only the examples the site itself does not run")
    r.add_argument("--waiting", action="store_true", help="only the programs the table counts as waiting")
    r.add_argument("--stops", action="store_true", help="only the programs that stop with an error in the C# frog")
    t = s.add_parser("table")
    t.add_argument("--write", action="store_true")
    t.add_argument("--before", default="", metavar="NAME")
    w = s.add_parser("show")
    w.add_argument("id")
    m = s.add_parser("import")
    m.add_argument("reports", nargs="+")
    a = p.parse_args()
    {"import": import_reports, "run": run, "table": table, "show": show}[a.what](a)


main()
