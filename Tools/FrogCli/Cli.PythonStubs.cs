using System.Diagnostics;
using Froglet.Interop.Python;
using Froglet.Packages;

namespace Froglet.Cli;

internal sealed partial class Cli
{
    /// <summary>
    /// The script that reads a Python module's types (Docs/froglet/python.md, "Types"): its <c>.pyi</c> stub when one
    /// is beside the module (a package's own, or <c>foo-stubs</c>), else the signatures <c>inspect</c> reads from the
    /// imported module, and prints the <c>.fleti</c>. A type it cannot convert is <c>PyObject</c>; a function it
    /// cannot read is a comment line, for the author to declare.
    /// </summary>
    private const string PythonStubsProbe = """
        import ast, importlib, importlib.util, inspect, keyword, os, sys

        name = sys.argv[1]
        SCALARS = {"int": "Int", "float": "Float", "bool": "Bool", "str": "String"}
        RESERVED = {"pyModule", "pyAttr", "pyCall", "cachedModule"}
        FROGLET_WORDS = {"fun", "var", "let", "class", "interface", "enum", "record", "match", "when", "in", "is", "as",
                         "include", "import", "export", "native", "module", "init", "this", "null", "true", "false",
                         "return", "if", "else", "for", "while", "break", "continue", "try", "catch", "finally",
                         "throw", "using", "static", "readonly", "struct", "type", "const", "extern", "ref", "internal"}

        def text(node):
            return ast.unparse(node) if node is not None else None

        def froglet(annotation, result=False):
            if annotation is None:
                return "PyObject"
            a = annotation.replace("typing.", "").replace("builtins.", "").replace(" ", "")
            if a in ("None", "NoReturn") and result:
                return "Void"
            optional = False
            for suffix in ("|None",):
                if a.endswith(suffix):
                    a, optional = a[: -len(suffix)], True
            if a.startswith("None|"):
                a, optional = a[5:], True
            if a.startswith("Optional[") and a.endswith("]"):
                a, optional = a[9:-1], True
            if a in SCALARS:
                t = SCALARS[a]
            elif a.startswith(("list[", "List[", "Sequence[", "Iterable[")) and a.endswith("]"):
                inner = a[a.index("[") + 1 : -1]
                if inner not in SCALARS or (optional and result):
                    return "PyObject?" if optional else "PyObject"
                t = "List<" + SCALARS[inner] + ">"
            else:
                t = "PyObject"
            return t + "?" if optional else t

        def declare(lines, fname, params, returns, doc):
            local = fname
            if fname in RESERVED or fname in FROGLET_WORDS or keyword.iskeyword(fname):
                local = fname + "_"
            if doc:
                first = doc.strip().splitlines()[0].strip()
                if first:
                    lines.append("/// " + first)
            if local != fname:
                lines.append("/// @python " + fname)
            ps = []
            for p, a in params:
                pn = p + "_" if p in FROGLET_WORDS else p
                ps.append(pn + ": " + froglet(a))
            r = froglet(returns, result=True)
            lines.append("native fun " + local + "(" + ", ".join(ps) + ")" + ("" if r == "Void" else ": " + r) + ";")
            lines.append("")

        def from_stub(path, lines):
            tree = ast.parse(open(path, encoding="utf-8").read())
            seen = set()
            for node in tree.body:
                if isinstance(node, (ast.FunctionDef, ast.AsyncFunctionDef)) and not node.name.startswith("_"):
                    if node.name in seen:
                        lines.append("// " + node.name + ": overloaded in the stub; declare the form you call")
                        continue
                    seen.add(node.name)
                    args = node.args
                    if any(d is None for d in args.kw_defaults):
                        lines.append("// " + node.name + ": needs a keyword-only argument; call it with pyCall")
                        continue
                    positional = args.posonlyargs + args.args
                    # What has a default is left out: the call passes the arguments before it, Python fills the rest.
                    required = positional[: len(positional) - len(args.defaults)]
                    if required and required[0].arg in ("self", "cls"):
                        required = required[1:]
                    params = [(a.arg, text(a.annotation)) for a in required]
                    declare(lines, node.name, params, text(node.returns), ast.get_docstring(node))
                elif isinstance(node, ast.AnnAssign) and isinstance(node.target, ast.Name) and not node.target.id.startswith("_"):
                    t = froglet(text(node.annotation), result=True)
                    if t != "Void":
                        lines.append("native let " + node.target.id + ": " + t + ";")
                        lines.append("")

        def from_module(module, lines):
            for fname, value in sorted(vars(module).items()):
                if fname.startswith("_"):
                    continue
                if callable(value) and not inspect.isclass(value):
                    owner = getattr(value, "__module__", None) or ""
                    if owner and owner != name and not owner.startswith(name + ".") and owner.lstrip("_") != name:
                        continue  # imported from another module (statistics' math functions)
                    try:
                        sig = inspect.signature(value)
                    except (TypeError, ValueError):
                        lines.append("// " + fname + ": no signature Python can read; declare it")
                        continue
                    P = inspect.Parameter
                    if any(p.kind == P.KEYWORD_ONLY and p.default is P.empty for p in sig.parameters.values()):
                        lines.append("// " + fname + ": needs a keyword-only argument; call it with pyCall")
                        continue
                    # What has a default, *args and **kwargs are left out: Python fills them.
                    required = [p for p in sig.parameters.values()
                                if p.kind in (P.POSITIONAL_ONLY, P.POSITIONAL_OR_KEYWORD) and p.default is P.empty]
                    def ann(a):
                        if a is inspect.Parameter.empty or a is inspect.Signature.empty:
                            return None
                        return a if isinstance(a, str) else getattr(a, "__name__", None) if isinstance(a, type) else str(a)
                    params = [(p.name, ann(p.annotation)) for p in required]
                    declare(lines, fname, params, ann(sig.return_annotation), inspect.getdoc(value))
                elif isinstance(value, (bool, int, float, str)):
                    lines.append("native let " + fname + ": " + SCALARS[type(value).__name__] + ";")
                    lines.append("")

        spec = importlib.util.find_spec(name)
        if spec is None:
            print("no Python module named '%s'" % name, file=sys.stderr)
            sys.exit(2)
        stub = None
        for origin in filter(None, [spec.origin] + list(spec.submodule_search_locations or [])):
            base = origin[:-3] if origin.endswith(".py") else origin
            for candidate in (base + ".pyi", os.path.join(origin, "__init__.pyi") if os.path.isdir(origin) else ""):
                if candidate and os.path.isfile(candidate):
                    stub = candidate
        lines = ["module " + name + ";", "", "// Written by frog python stubs from " + (("the stub " + os.path.basename(stub)) if stub else "the module's signatures") + ": PyObject where it found no type.", ""]
        if stub:
            from_stub(stub, lines)
        else:
            from_module(importlib.import_module(name), lines)
        sys.stdout.write("\n".join(lines).rstrip() + "\n")
        """;

    /// <summary>
    /// <c>frog python stubs &lt;module&gt; [-o file] [--force]</c>: writes <c>python/&lt;module&gt;.fleti</c> of the project
    /// (or the folder) from the Python module's own types, read by the interpreter frog embeds.
    /// </summary>
    private int PythonCommand()
    {
        string? action = _args.Positionals.FirstOrDefault();
        if (action != "stubs")
            throw new CliUsageException("frog python stubs <module> [-o python/<module>.fleti] [--force]");
        string module = _args.Positionals.Skip(1).FirstOrDefault()
                        ?? throw new CliUsageException("frog python stubs needs a module: frog python stubs statistics");
        if (FletPythonLanguage.Instance.CheckModuleName(module) is { } problem)
            throw new CliUsageException(problem);

        string root = FrogProject.FindRoot(Environment.CurrentDirectory) ?? Environment.CurrentDirectory;
        string output = Path.GetFullPath(_args.Value("output") ?? Path.Combine(root, "python", module + ".fleti"));
        if (File.Exists(output) && !_args.Flag("force"))
            throw new FrogPackageException($"'{DisplayPath(output)}' exists: --force writes over it.");

        string? named = Environment.GetEnvironmentVariable("FROGLET_PYTHON");
        ProcessStartInfo start = new(named is { Length: > 0 } ? named : OperatingSystem.IsWindows() ? "py" : "python3")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        if (named is not { Length: > 0 } && OperatingSystem.IsWindows())
            start.ArgumentList.Add("-3");
        start.ArgumentList.Add("-c");
        start.ArgumentList.Add(PythonStubsProbe);
        start.ArgumentList.Add(module);
        string text;
        try
        {
            using Process process = Process.Start(start)
                                    ?? throw new FrogPackageException("Python did not start.");
            Task<string> error = process.StandardError.ReadToEndAsync();
            text = process.StandardOutput.ReadToEnd();
            process.WaitForExit();
            if (process.ExitCode != 0)
                throw new FrogPackageException($"Python could not read '{module}': {error.Result.Trim()}");
        }
        catch (System.ComponentModel.Win32Exception exception)
        {
            throw new FrogPackageException(
                $"No Python to read '{module}' with ({exception.Message}): install Python 3, or name one with FROGLET_PYTHON.");
        }

        // What it wrote must read back as python/<module>.fleti does.
        FletPythonInterface declared = FletPythonInterface.Read(Froglet.Text.SourceText.From(text, output), module);
        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        File.WriteAllText(output, text.Replace("\r\n", "\n"));
        _out.Line($"Wrote {DisplayPath(output)}: {declared.Declarations.Count} declarations" +
                  (declared.Diagnostics.Count > 0 ? $", {declared.Diagnostics.Count} lines to fix (frog check shows them)" : ""));
        return 0;
    }
}
