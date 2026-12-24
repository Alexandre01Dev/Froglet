"""A small registry on this machine, for the folders packages-*: what crates.io, PyPI, Maven Central, NuGet and Homebrew's site answer, about packages
made on the spot. The first part of an address says how it behaves, so that one server is honest and hostile at once:

    /good/...       everything is right
    /corrupt/...    the archives are not the ones whose hash the index gives
    /changed/...    the same versions, with other archives and their right hashes
    /yanked/...     the last version of each package is withdrawn
    /other/...      an archive holds another package than the one asked for
    /huge/...       every answer is 40 MB;    /endless/...  never ends;    /error/...  is the error 500
    /hostile/...    answers of a search: names and texts made to do harm
    /elsewhere/...  what nothing should ask: each request is a line of the file `asked` of the folder

registry.py <folder> <command...>: serves, runs the command with FROG_CRATES_URL and the others at /good, and stops with it. In the
command, $REGISTRY is the address of the server, to which one of the words above is added.
"""
import base64, gzip, hashlib, http.server, io, json, os, re, subprocess, sys, tarfile, threading, zipfile

ESCAPE = "\x1b[2J\x1b[31m"
hex256 = lambda data: hashlib.sha256(data).hexdigest()


def crate(name, version, needs, source, build="", inside=None, more={}, written=None):
    """A .crate: a tar.gz of <name>-<version>/, with the Cargo.toml that a registry has. `written`: other lines than its own for [package] and [lib]."""
    lines = ["[package]", 'edition = "2021"', f'name = "{inside or name}"', f'version = "{version}"', "build = " + ('"build.rs"' if build else "false"),
             "autobins = false", "", "[lib]", f'name = "{name.replace("-", "_")}"', 'path = "src/lib.rs"', "", "[features]", 'default = []', 'loud = []', ""]
    for need, wanted in needs.items():
        lines += [f"[dependencies.{need}]", f'version = "{wanted}"', ""]
    if written is not None:
        lines = ["[package]", 'edition = "2021"', f'name = "{name}"', f'version = "{version}"', *written]
    files = {"Cargo.toml": "\n".join(lines), "src/lib.rs": source, **more}
    if build:
        files["build.rs"] = build
    out = io.BytesIO()
    with gzip.GzipFile(fileobj=out, mode="wb", mtime=0) as packed, tarfile.open(fileobj=packed, mode="w") as tar:
        for path, text in files.items():
            entry = tarfile.TarInfo(f"{inside or name}-{version}/{path}")
            entry.size = len(text.encode())
            tar.addfile(entry, io.BytesIO(text.encode()))
    return out.getvalue()


SMALL = '''//! Numbers.
/// Twice `n`.
pub fn twice(n: i64) -> i64 { n * 2 }
'''
TINY = '''//! Words, and what is in them.
mod words;
pub mod inner { /// Backwards.
    pub fn backwards(text: &str) -> String { text.chars().rev().collect() } }
pub use words::{Word, Bag, Error as BagError};
pub use words::*;
/// `text`, louder.
pub fn shout(text: &str) -> String { if cfg!(feature = "loud") { format!("{}!!!", text.to_uppercase()) } else { format!("{}!", text.to_uppercase()) } }
/// Twice `n`, by another crate.
pub fn twice(n: i64) -> i64 { small_numbers::twice(n) }
pub fn largest<T: PartialOrd + Copy>(items: &[T]) -> T { let mut best = items[0]; for item in items { if *item > best { best = *item } } best }
#[doc(hidden)] pub fn not_for_you() {}
'''
WORDS = '''/// A word of a text, and where it starts.
#[derive(Debug)] pub struct Word<'t> { text: &'t str, at: usize }
impl<'t> Word<'t> {
    pub fn text(&self) -> &'t str { self.text }
    pub fn at(&self) -> usize { self.at }
}
pub struct Words<'t> { rest: &'t str, at: usize }
impl<'t> Iterator for Words<'t> {
    type Item = Word<'t>;
    fn next(&mut self) -> Option<Word<'t>> {
        let skipped = self.rest.len() - self.rest.trim_start().len();
        let start = self.at + skipped;
        let rest = &self.rest[skipped..];
        if rest.is_empty() { return None }
        let end = rest.find(' ').unwrap_or(rest.len());
        self.rest = &rest[end..];
        self.at = start + end;
        Some(Word { text: &rest[..end], at: start })
    }
}
/// The words of `text`.
pub fn words(text: &str) -> Words<'_> { Words { rest: text, at: 0 } }
/// What a bag refuses.
#[derive(Debug, Clone)] pub enum Error { Empty, TooLong(usize) }
impl std::fmt::Display for Error { fn fmt(&self, f: &mut std::fmt::Formatter) -> std::fmt::Result { write!(f, "{self:?}") } }
/// A bag of words.
#[derive(Default)] pub struct Bag { words: Vec<String> }
impl Bag {
    pub fn new() -> Bag { Bag::default() }
    /// Puts a word in.
    pub fn add(&mut self, word: &str) -> Result<usize, Error> {
        if word.is_empty() { return Err(Error::Empty) }
        if word.len() > 12 { return Err(Error::TooLong(word.len())) }
        self.words.push(word.to_string());
        Ok(self.words.len())
    }
    pub fn all<I, S>(words: I) -> Bag where I: IntoIterator<Item = S>, S: AsRef<str> { Bag { words: words.into_iter().map(|w| w.as_ref().to_string()).collect() } }
    pub fn joined(&self, between: &str) -> String { self.words.join(between) }
}
'''


def crates(changed, other):
    """name: [(version, needs, archive)]"""
    mark = "\n// changed\n" if changed else ""
    tiny = lambda version: crate("tiny-words", version, {"small-numbers": "0.3"}, TINY + mark, inside="other-crate" if other else None, more={"src/words.rs": WORDS})
    return {
        "small-numbers": [(v, {}, crate("small-numbers", v, {}, SMALL + mark)) for v in ("0.3.0", "0.3.1")],
        "tiny-words": [(v, {"small-numbers": "^0.3"}, tiny(v)) for v in ("1.0.0", "1.1.0", "1.2.0")],
        "built": [("1.0.0", {}, crate("built", "1.0.0", {}, "pub fn one() -> i32 { 1 }", "fn main() {}"))],
        # What runs when a program is built, in other words than `cargo publish` writes.
        "script-named": [("1.0.0", {}, crate("script-named", "1.0.0", {}, "pub fn one() -> i32 { 1 }", more={"other.rs": "fn main() {}"}, written=["build = 'other.rs'"]))],
        "script-tight": [("1.0.0", {}, crate("script-tight", "1.0.0", {}, "pub fn one() -> i32 { 1 }", more={"other.rs": "fn main() {}"}, written=['"build"="other.rs"']))],
        "macro-usual": [("1.0.0", {}, crate("macro-usual", "1.0.0", {}, "", written=["[lib]", "proc-macro = true"]))],
        "macro-tight": [("1.0.0", {}, crate("macro-tight", "1.0.0", {}, "", written=["[lib]", "proc-macro=true"]))],
        "macro-typed": [("1.0.0", {}, crate("macro-typed", "1.0.0", {}, "", written=["[lib]", 'crate-type = ["proc-macro"]']))],
        "without": [("1.0.0", {}, crate("without", "1.0.0", {}, "pub fn one() -> i32 { 1 }", written=['description = """', 'build = "other.rs"', '"""']))],
        # A module that is the file it is in: rustc refuses it, and a reader must not follow it for ever.
        "looped": [("1.0.0", {}, crate("looped", "1.0.0", {}, "#[path = \"lib.rs\"] pub mod again;\n#[path = \"lib.rs\"] pub mod more;\npub fn one() -> i32 { 1 }\n"))],
    }


def wheel(name, version, needs, files, inside=None):
    """A wheel of plain Python: <name>-<version>-py3-none-any.whl."""
    module = name.replace("-", "_")
    info = f"{(inside or name).replace('-', '_')}-{version}.dist-info"
    held = {f"{module}/{path}": text for path, text in files.items()}
    held[f"{info}/METADATA"] = f"Metadata-Version: 2.1\nName: {inside or name}\nVersion: {version}\nSummary: Words\n" + "".join(f"Requires-Dist: {need}\n" for need in needs)
    held[f"{info}/WHEEL"] = "Wheel-Version: 1.0\nGenerator: registry\nRoot-Is-Purelib: true\nTag: py3-none-any\n"
    rows = []
    out = io.BytesIO()
    with zipfile.ZipFile(out, "w") as archive:
        for path, text in held.items():
            archive.writestr(zipfile.ZipInfo(path, (2026, 1, 1, 0, 0, 0)), text)
            rows.append(f"{path},sha256={base64.urlsafe_b64encode(hashlib.sha256(text.encode()).digest()).rstrip(b'=').decode()},{len(text.encode())}")
        archive.writestr(zipfile.ZipInfo(f"{info}/RECORD", (2026, 1, 1, 0, 0, 0)), "\n".join(rows + [f"{info}/RECORD,,"]) + "\n")
    return out.getvalue()


BACKEND = '''"""Builds the package that it is in. What it prints shows that it ran."""
import sys, zipfile
def build_wheel(folder, config_settings=None, metadata_directory=None):
    name = "source_only-1.0.0-py3-none-any.whl"
    with zipfile.ZipFile(folder + "/" + name, "w") as wheel:
        wheel.writestr("source_only.py", "def built() -> str:\\n    return 'built here'\\n")
        wheel.writestr("source_only-1.0.0.dist-info/METADATA", "Metadata-Version: 2.1\\nName: source-only\\nVersion: 1.0.0\\n")
        wheel.writestr("source_only-1.0.0.dist-info/WHEEL", "Wheel-Version: 1.0\\nGenerator: backend\\nRoot-Is-Purelib: true\\nTag: py3-none-any\\n")
        wheel.writestr("source_only-1.0.0.dist-info/RECORD", "source_only.py,,\\nsource_only-1.0.0.dist-info/METADATA,,\\nsource_only-1.0.0.dist-info/WHEEL,,\\nsource_only-1.0.0.dist-info/RECORD,,\\n")
    return name
'''


def sdist():
    """source-only 1.0.0, a package that has no wheel: its own backend builds it, and needs nothing else."""
    files = {"PKG-INFO": "Metadata-Version: 2.1\nName: source-only\nVersion: 1.0.0\n", "backend.py": BACKEND,
             "pyproject.toml": '[build-system]\nrequires = []\nbuild-backend = "backend"\nbackend-path = ["."]\n'}
    out = io.BytesIO()
    with gzip.GzipFile(fileobj=out, mode="wb", mtime=0) as packed, tarfile.open(fileobj=packed, mode="w") as tar:
        for path, text in files.items():
            entry = tarfile.TarInfo(f"source_only-1.0.0/{path}")
            entry.size = len(text.encode())
            tar.addfile(entry, io.BytesIO(text.encode()))
    return out.getvalue()


def wheels(changed, other):
    mark = "\n# changed\n" if changed else ""
    tiny = {"__init__.py": '"""Words."""\nfrom small_numbers import twice\n\n\ndef shout(text: str) -> str:\n    """`text`, louder."""\n    return text.upper() + "!"\n' + mark, "py.typed": ""}
    small = {"__init__.py": "def twice(n: int) -> int:\n    return n * 2\n" + mark, "py.typed": ""}
    return {
        "small-numbers": [(v, wheel("small-numbers", v, [], small)) for v in ("0.3.0", "0.3.1")],
        "tiny-words": [(v, wheel("tiny-words", v, ["small-numbers>=0.3", 'nothing-here; extra == "more"'], tiny, "other-package" if other else None)) for v in ("1.0.0", "1.1.0", "1.2.0")],
    }


def nupkg(name, version, needs, folder, inside=None, about="Words"):
    """A NuGet package; its library is the file <folder>/<name>.dll, when a test made one."""
    groups = "".join(f'<dependency id="{need}" version="{wanted}" />' for need, wanted in needs.items())
    nuspec = f'<?xml version="1.0"?><package xmlns="http://schemas.microsoft.com/packaging/2013/05/nuspec.xsd"><metadata><id>{inside or name}</id><version>{version}</version>' \
             f'<authors>registry</authors><description>{about}</description><dependencies><group targetFramework="net8.0">{groups}</group></dependencies></metadata></package>'
    out = io.BytesIO()
    with zipfile.ZipFile(out, "w") as archive:
        held = [(f"{inside or name}.nuspec", nuspec.encode()), ("[Content_Types].xml", b'<?xml version="1.0"?><Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">'
                 b'<Default Extension="nuspec" ContentType="application/octet" /><Default Extension="dll" ContentType="application/octet" /></Types>')]
        library = os.path.join(folder, name + ".dll")
        held.append((f"lib/net8.0/{name}.dll", open(library, "rb").read() if os.path.exists(library) else b"no library"))
        for path, data in held:
            archive.writestr(zipfile.ZipInfo(path, (2026, 1, 1, 0, 0, 0)), data)
    return out.getvalue(), nuspec.encode()


def library(name, version, needs, folder, mark):
    """A library of Maven, its POM and its jar; the classes are those of the folder <folder>/jars/<name>, when a test made one."""
    needed = "".join(f"<dependency><groupId>org.example</groupId><artifactId>{need}</artifactId><version>{wanted}</version></dependency>" for need, wanted in needs.items())
    pom = f'<?xml version="1.0"?><project xmlns="http://maven.apache.org/POM/4.0.0"><modelVersion>4.0.0</modelVersion><groupId>org.example</groupId><artifactId>{name}</artifactId>' \
          f"<version>{version}</version><dependencies>{needed}</dependencies></project>"
    out = io.BytesIO()
    with zipfile.ZipFile(out, "w") as archive:
        archive.writestr(zipfile.ZipInfo("META-INF/MANIFEST.MF", (2026, 1, 1, 0, 0, 0)), f"Manifest-Version: 1.0\r\nMade-By: registry{mark}\r\n\r\n")
        made = os.path.join(folder, "jars", name)
        for place, _, files in sorted(os.walk(made)):
            for file in sorted(files):
                path = os.path.join(place, file)
                archive.writestr(zipfile.ZipInfo(os.path.relpath(path, made).replace(os.sep, "/"), (2026, 1, 1, 0, 0, 0)), open(path, "rb").read())
    return {"pom": pom.encode(), "jar": out.getvalue()}


class Registry(http.server.BaseHTTPRequestHandler):
    protocol_version = "HTTP/1.1"
    folder = "."
    made = {}

    def log_message(self, *_):
        pass

    def answer(self, data, kind="application/json", status=200):
        data = data if isinstance(data, bytes) else (data if isinstance(data, str) else json.dumps(data)).encode()
        self.send_response(status)
        self.send_header("Content-Type", kind)
        self.send_header("Content-Length", str(len(data)))
        self.end_headers()
        self.wfile.write(data)

    def do_GET(self):
        try:
            self.route()
        except (BrokenPipeError, ConnectionResetError):
            pass

    def route(self):
        path, _, query = self.path.partition("?")
        _, way, *rest = path.split("/")
        base = f"http://127.0.0.1:{self.server.server_address[1]}/{way}"
        if way in ("huge", "endless"):
            self.send_response(200)
            self.send_header("Content-Type", "application/json")
            self.end_headers()
            self.close_connection = True
            sent = 0
            while way == "endless" or sent < 40_000_000:
                self.wfile.write(b'{"crates": [ ' + b" " * 100_000)
                sent += 100_000
            return
        if way == "elsewhere":
            with open(os.path.join(self.folder, "asked"), "a") as asked:
                asked.write(self.path + "\n")
            return self.answer("", status=404)
        if way == "error":
            return self.answer({"errors": []}, status=500)
        if way not in self.made:
            self.made[way] = (crates(way == "changed", way == "other"), wheels(way == "changed", way == "other"))
        held, python = self.made[way]
        corrupt = (lambda data: data[:-1] + bytes([data[-1] ^ 1])) if way == "corrupt" else (lambda data: data)
        last = lambda versions, version: way == "yanked" and version == versions[-1][0]

        # crates.io: the search, the sparse index of cargo, the archives.
        if rest[:3] == ["api", "v1", "crates"]:
            if way == "hostile":
                rows = [{"name": "evil; touch pwned", "max_stable_version": "1.0.0", "description": "x"}, {"name": "../../etc", "max_stable_version": "1.0.0", "description": "x"},
                        {"name": "fine", "max_stable_version": "1.0.0\n$(id)", "description": "x"}, {"name": "tiny-words", "max_stable_version": "1.2.0", "downloads": 1234567,
                         "description": f"{ESCAPE}Words\u202e that\u200b hide\r\n    lines" + " and are long" * 40}, {"max_stable_version": 3}, "no object"]
                return self.answer({"crates": rows})
            if rest[3:]:
                found = [name for name in held if name.replace("-", "_") == rest[3].replace("-", "_")]
                return self.answer({"crate": {"id": found[0], "name": found[0]}}) if found else self.answer({"errors": []}, status=404)
            word = query.split("q=")[-1]
            return self.answer({"crates": [{"name": name, "max_stable_version": versions[-1][0], "downloads": 1234567, "description": "Words, and what is in them."} for name, versions in held.items() if word in name]})
        if rest == ["index", "config.json"]:
            return self.answer({"dl": base + "/crate/{crate}/{version}", "api": base})
        if rest[:1] == ["index"]:
            versions = held.get(rest[-1])
            if versions is None:
                return self.answer("", status=404)
            rows = [{"name": rest[-1], "vers": v, "deps": [{"name": n, "req": r, "features": [], "optional": False, "default_features": True, "target": None, "kind": "normal"} for n, r in needs.items()],
                     "cksum": hex256(data), "features": {"loud": []}, "yanked": last(versions, v)} for v, needs, data in versions]
            return self.answer("\n".join(json.dumps(row) for row in rows) + "\n", "text/plain")
        if rest[:1] == ["crate"]:
            return self.answer(corrupt(next(data for v, _, data in held[rest[1]] if v == rest[2])), "application/gzip")

        # PyPI: what a package is, and pip's index.
        if rest == ["simple", "source-only", ""] or rest == ["simple", "source-only"]:
            return self.answer(f'<!DOCTYPE html><html><body><a href="{base}/sdist/source_only-1.0.0.tar.gz#sha256={hex256(sdist())}">source_only-1.0.0.tar.gz</a></body></html>', "text/html")
        if rest[:1] == ["sdist"]:
            return self.answer(sdist(), "application/gzip")
        if rest[:2] == ["pypi", "source-only"]:
            return self.answer({"info": {"name": "source-only", "version": "1.0.0", "summary": "A package without a wheel."},
                                "urls": [{"packagetype": "sdist", "filename": "source_only-1.0.0.tar.gz", "digests": {"sha256": hex256(sdist())}}]})
        if rest[:1] == ["pypi"]:
            versions = python.get(re.sub("[-_.]+", "-", rest[1].lower()))
            if versions is None:
                return self.answer({"message": "Not Found"}, status=404)
            asked = [(v, data) for v, data in versions if len(rest) < 4 or v == rest[2]][-1:]
            return self.answer({"info": {"name": rest[1], "version": asked[0][0], "summary": "Words, and what is in them."},
                                "urls": [{"packagetype": "bdist_wheel", "filename": f"{rest[1].replace('-', '_')}-{v}-py3-none-any.whl", "digests": {"sha256": hex256(data) if way != "twice" else "0" * 64}} for v, data in asked]})
        if rest[:1] == ["simple"]:
            versions = python.get(rest[1])
            if versions is None:
                return self.answer("", status=404)
            links = "".join(f'<a href="{base}/wheel/{rest[1].replace("-", "_")}-{v}-py3-none-any.whl#sha256={hex256(data)}"{' data-yanked="withdrawn"' if last(versions, v) else ""}>{rest[1].replace("-", "_")}-{v}-py3-none-any.whl</a>\n' for v, data in versions)
            return self.answer(f"<!DOCTYPE html><html><body>{links}</body></html>", "text/html")
        if rest[:1] == ["wheel"]:
            name, version = rest[1].split("-")[:2]
            return self.answer(corrupt(next(data for v, data in python[name.replace("_", "-")] if v == version)), "application/zip")

        # NuGet: the search, the index of its services, the packages.
        packages = {"Tiny.Words": ("1.0.0", "1.2.0"), "Small.Numbers": ("0.3.1",)}
        if rest == ["query"]:
            word = query.split("q=")[-1].lower()
            return self.answer({"totalHits": 1, "data": [{"id": name, "version": versions[-1], "description": "Words, and what is in them.", "totalDownloads": 1234567} for name, versions in packages.items() if word in name.lower()]})
        if rest == ["v3", "index.json"]:
            return self.answer({"version": "3.0.0", "resources": [{"@id": base + "/flat/", "@type": "PackageBaseAddress/3.0.0"}]})
        if rest[:1] == ["flat"]:
            name = next((one for one in packages if one.lower() == rest[1]), None)
            if name is None:
                return self.answer("", status=404)
            if rest[2] == "index.json":
                return self.answer({"versions": list(packages[name])})
            data, nuspec = nupkg(name, rest[2], {"Small.Numbers": "0.3.1"} if name == "Tiny.Words" else {}, self.folder, "Other.Package" if way == "other" else None, "Changed" if way == "changed" else "Words")
            return self.answer(nuspec, "application/xml") if rest[3].endswith(".nuspec") else self.answer(data, "application/octet-stream")

        # Maven Central: the search, and the repository.
        libraries = {"tiny-words": ("1.0.0", "1.2.0"), "small-numbers": ("0.3.1",)}
        if rest == ["solrsearch", "select"]:
            word = query.split("q=")[-1].lower()
            return self.answer({"response": {"docs": [{"id": f"org.example:{name}", "g": "org.example", "a": name, "latestVersion": versions[-1], "versionCount": len(versions)}
                                                      for name, versions in libraries.items() if word in name]}})
        if rest[:3] == ["maven", "org", "example"] and rest[3] in libraries:
            name, versions = rest[3], libraries[rest[3]]
            if rest[4].startswith("maven-metadata.xml"):
                data = (f"<metadata><groupId>org.example</groupId><artifactId>{name}</artifactId><versioning><latest>{versions[-1]}</latest><release>{versions[-1]}</release>"
                        f"<versions>{''.join(f'<version>{v}</version>' for v in versions)}</versions></versioning></metadata>").encode()
                file = rest[4]
            elif rest[4] in versions:
                made = library(name, rest[4], {"small-numbers": "0.3.1"} if name == "tiny-words" else {}, self.folder, " again" if way == "changed" else "")
                file = rest[5]
                kind = file.removeprefix(f"{name}-{rest[4]}.").split(".")[0]
                if kind not in made:
                    return self.answer("", status=404)
                data = made[kind]
            else:
                return self.answer("", status=404)
            for sum_, digest in ((".sha1", hashlib.sha1), (".md5", hashlib.md5), (".sha256", hashlib.sha256)):
                if file.endswith(sum_):
                    return self.answer(digest(data).hexdigest(), "text/plain")
            return self.answer(corrupt(data) if file.endswith(".jar") else data, "application/octet-stream")

        # Homebrew's site: what a formula is.
        if rest[:2] == ["api", "formula"]:
            return self.answer({"name": rest[2][:-5], "desc": "Words, and what is in them.", "versions": {"stable": "1.2.0"}}) if "nothing" not in rest[2] else self.answer("", status=404)
        self.answer({"error": "not found"}, status=404)


class Server(http.server.ThreadingHTTPServer):
    daemon_threads = True

    def handle_error(self, request, client_address):
        """A tool that hangs up before the end is no failure of the test."""


def main():
    Registry.folder = os.path.abspath(sys.argv[1])
    server = Server(("127.0.0.1", 0), Registry)
    threading.Thread(target=server.serve_forever, daemon=True).start()
    address = f"http://127.0.0.1:{server.server_address[1]}"
    good = address + "/good"
    environment = dict(os.environ, REGISTRY=address, FROG_CRATES_URL=good, FROG_CRATES_INDEX=good + "/index", FROG_PYPI_URL=good, FROG_NUGET_SEARCH=good,
                       FROG_NUGET_URL=good + "/v3/index.json", FROG_MAVEN_SEARCH=good, FROG_MAVEN_URL=good + "/maven", FROG_BREW_URL=good)
    done = subprocess.run(sys.argv[2:], env=environment, stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
    sys.stdout.buffer.write(done.stdout.replace(address.encode(), b"<registry>"))
    sys.exit(done.returncode)


if __name__ == "__main__":
    main()
