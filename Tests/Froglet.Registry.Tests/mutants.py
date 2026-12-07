#!/usr/bin/env python3
"""Named mutants of frogpkg's security guards (CONSIGNES §5, class A).

Each mutant removes or weakens one guard; the registry's tests must fail for every one ("killed"). A mutant that
survives is a guard no test holds. Run from the repository root:

    python3 -I Tests/Froglet.Registry.Tests/mutants.py            # all
    python3 -I Tests/Froglet.Registry.Tests/mutants.py M3 M7      # some

Each file is restored after its mutant, whatever happens. The report goes to stdout and mutants-report.txt.
"""
import os
import pathlib
import shutil
import subprocess
import sys
import time

ROOT = pathlib.Path.cwd()
TESTS = "Tests/Froglet.Registry.Tests/Froglet.Registry.Tests.csproj"
# The component's protocol is tested in Node too: a mutant of a script is first tried against these (no build).
NODE_TESTS = ["Web/Froglet.Playground.Wasm/test/embed-protocol.mjs", "Web/Froglet.Playground.Wasm/test/froglet-code.mjs"]
# A mutant of Froglet itself (the trace of values) is judged by Froglet's own tests of it; one of the server renderer
# the registry's pages go through (SERVER), by the registry's tests.
SERVER = "Froglet/StandardLibrary/Dom/Server/"
CORE = ("Froglet/", "Tests/Froglet.Tests/Froglet.Tests.csproj", "FullyQualifiedName~ValueTraceTests|FullyQualifiedName~DebuggerTests")
# A mutant of the resolver is judged by Froglet's package tests (resolver, end to end).
RESOLVER = ("Froglet.Packages/FrogResolver.cs", "Tests/Froglet.Tests/Froglet.Tests.csproj",
            "FullyQualifiedName~FrogPackageResolverTests|FullyQualifiedName~FrogPackageEndToEndTests|FullyQualifiedName~FrogOwnerNameTests|FullyQualifiedName~FrogPrivateDependencyTests")
# A mutant of package names, of frog.lock's aliases or of the folder registry is judged by the same package tests.
NAMES = (("Froglet/ProjectSystem/FletPackageNaming.cs", "Froglet/ProjectSystem/FletDependencyLock.cs", "Froglet.Packages/FrogRegistry.cs"),
         RESOLVER[1], RESOLVER[2])
# A mutant of private libraries' client side (tokens, transports, sources, lock, git) is judged by Froglet's tests of them.
PRIVATE = (("Froglet.Packages/FrogCredentials.cs", "Froglet.Packages/FrogHttpRegistry.cs", "Froglet.Packages/FrogRegistryAddress.cs",
            "Froglet.Packages/FrogSourceRouter.cs", "Froglet.Packages/FrogRegistryModels.cs", "Froglet.Packages/FrogRegistryTokens.cs",
            "Froglet.Packages/FrogRegistryServer.cs", "Froglet.Packages.Native/FrogGitFetcher.cs",
            "Froglet/ProjectSystem/FletDependencyLock.cs", "Froglet/ProjectSystem/FletGitSource.cs",
            "Froglet/ProjectSystem/FletRegistryAddress.cs", "Froglet.Packages/FrogProject.cs", "Froglet.Packages/FrogPrivateFile.cs",
            "Froglet/ProjectSystem/FletPathDependencies.cs", "Froglet/ProjectSystem/FletInstalledPackages.cs",
            "Froglet.Packages/FrogInstaller.cs"),
           "Tests/Froglet.Tests/Froglet.Tests.csproj",
           "FullyQualifiedName~FrogPrivateDependencyTests|FullyQualifiedName~FrogPackageResolverTests|FullyQualifiedName~FrogGitSource")
# A mutant of the AI skills (the checks, the guard, the project, the registry) is judged by the AI skill tests: on
# Windows, other tests of the suite fail for reasons of their own (CRLF checkouts, open files) and would kill any mutant.
AI = (("Froglet.Packages/FrogAi", "Froglet.Registry/RegistryService.AiSkills.cs", "Froglet.Registry/RegistryApp.AiSkills.cs",
       "Froglet.Registry/Store/Repository.AiSkills.cs"), TESTS, "FullyQualifiedName~AiSkill")
# With FROGLET_WWWROOT naming a built playground (see runtime-frame.mjs), a mutant of the frame's scripts is copied
# there too and the runtime frame is exercised for real.
WWWROOT = os.environ.get("FROGLET_WWWROOT")
FRAME_TEST = "Web/Froglet.Playground.Wasm/test/runtime-frame.mjs"
# The playground's own C# (its web language server) runs only in the published wasm: a mutant of it is published
# (Release, into a folder of its own) and judged by runnable.mjs, which asks the real runtime.
PLAYGROUND_CS = "Web/Froglet.Playground.Wasm/Lsp/"
RUNNABLE_TEST = "Web/Froglet.Playground.Wasm/test/runnable.mjs"
SCRIPTS = "Web/Froglet.Playground.Wasm/wwwroot/"

MUTANTS = [
    ("M1", "Froglet.Registry/Web/WebAuth.cs", "return Secrets.FixedTimeEquals(formToken, session.Csrf);", "return true;", "CSRF token of a session not checked"),
    ("M2", "Froglet.Registry/Web/WebAuth.cs", 'if (fetchSite is not null && fetchSite is not ("same-origin" or "none"))', "if (false)", "Sec-Fetch-Site ignored"),
    ("M3", "Froglet.Registry/RegistryService.cs", "!pair.Token.IsActive(now) || ", "", "expired or revoked tokens accepted"),
    ("M4", "Froglet.Registry/RegistryService.cs", "if (!caller.May(TokenScopes.Publish))", "if (false)", "publish scope not checked"),
    ("M5", "Froglet.Registry/RegistryService.cs", "else if (keys.Count > 0)", "else if (false)", "unsigned publish accepted from a publisher with keys"),
    ("M6", "Froglet.Registry/RegistryService.cs", "if (key is null || key.PublicKey != signature.PublicKey)", "if (false)", "signature by a key not the publisher's"),
    ("M7", "Froglet.Packages/FrogSignatures.cs", "if (!string.Equals(signature.KeyId, Fingerprint(publicKey), StringComparison.Ordinal))", "if (false)", "key id not bound to the key"),
    ("M8", "Froglet.Packages/FrogInstaller.cs", "if (changed.Count > 0 && !request.AllowSignerChange)", "if (false)", "signer change accepted silently"),
    ("M9", "Froglet.Packages/FrogArchive.cs", ' || !IsPortableSegment(segment)', "", "unportable entry names accepted"),
    ("M10", "Froglet.Packages/FrogArchive.cs", "_ = zip.Entries.Count;", "", "central directory read outside the guard"),
    ("M11", "Froglet.Registry/Security/SafeMarkdown.cs", 'link.Url = links?.Relative?.Invoke(link.Url ?? "") ?? Allowed(link.Url);', 'link.Url = links?.Relative?.Invoke(link.Url ?? "") ?? link.Url;', "Markdown link URLs not filtered"),
    # M12 (raw HTML allowed in the parser) is equivalent and left out: SafeMarkdown.Model maps raw HTML, a block or
    # inline, to text as well, and the components write every text as text (M13).
    ("M13", "Froglet/StandardLibrary/Dom/Server/FletServerNode.cs", "internal static void EscapeText(StringBuilder html, string text)\n    {\n        foreach (char character in text)\n        {\n            switch (character)\n            {\n                case '&': html.Append(\"&amp;\"); break;\n                case '<': html.Append(\"&lt;\"); break;\n", "internal static void EscapeText(StringBuilder html, string text)\n    {\n        foreach (char character in text)\n        {\n            switch (character)\n            {\n                case '&': html.Append(\"&amp;\"); break;\n", "the pages' texts not escaped"),
    ("M14", "Froglet.Registry/RegistryService.cs", "if (builtIn && !user.IsAdmin)", "if (false)", "reserved names free"),
    ("M15", "Froglet.Registry/RegistryService.cs", "if (!FrogNames.AreConfusable(name, other))", "if (true)", "typosquatting not checked"),
    ("M16", "Froglet.Registry/Store/Repository.cs", "if (count <= 1)", "if (false)", "last owner removable"),
    ("M17", "Froglet.Registry/RegistryApp.cs", "if (!limits.Publish.TryAcquire(ip, out TimeSpan wait))", "if (!limits.Publish.TryAcquire(ip, out TimeSpan wait) && false)", "publish rate limit off"),
    ("M18", "Froglet.Registry/Store/Blobs.cs", "        BlobKeys.Check(key);\n        string hash", "        string hash", "file blob keys not validated"),
    # M19 (dropping DocBuilder.IsReserved from the docs route) is equivalent and left out: the files a version's
    # docs serve are those of _files.json, which never lists the registry's own '_' files; the route check is a
    # second layer. PathsCannotLeaveWhatTheyServe asks for _files.json and _body.html and gets 404 either way.
    ("M20", "Froglet.Packages/FrogDocPackage.cs", 'segments.All(segment => Segment().IsMatch(segment) && segment is not ("." or ".."))', "true", "doc package paths not checked"),
    ("M21", "Froglet.Registry/Web/Pages.cs", " && user is { Disabled: false }", " && user is not null", "disabled accounts sign in"),
    ("M22", "Froglet.Registry/Store/Repository.cs", "return count <= limit;", "return true;", "shared rate counters never limit"),
    ("M23", "Froglet.Registry/Web/WebAuth.cs", "found.ExpiresAt > RegistryDb.Now() &&", "", "expired sessions accepted"),
    ("M24", "Froglet.Packages/FrogInstaller.cs", "!FrogSignatures.Verify(signature, package.Name, package.Version, package.Integrity, out string? reason)", "false && !FrogSignatures.Verify(signature, package.Name, package.Version, package.Integrity, out string? reason)", "frog install ignores invalid signatures"),
    ("M26", "Froglet.Registry/Docs/DocBuilder.cs", "return null; // above docs/", "continue;", "relative links may climb above docs/"),
    ("M27", "Froglet.Registry/Security/SafeMarkdownModel.cs", "if (links?.ImagePrefix is { } prefix && url.StartsWith(prefix, StringComparison.Ordinal))", "if (true)", "images from anywhere in docs pages"),
    ("M28", "Froglet.Registry/Docs/DocBuilder.cs", '        return "#";\n    }\n\n    private static (string Path', '        return null;\n    }\n\n    private static (string Path', "unresolved relative links leave the package"),
    ("M29", "Froglet.Registry/RegistryService.cs", "if (FrogDocPackage.FromArchive(archive) is { } docs &&", "if (false && FrogDocPackage.FromArchive(archive) is { } docs &&", "doc package not validated at publish"),
    ("M30", "Froglet.Packages/FrogDocPackage.cs", 'if (bytes.Length > MaxPageBytes)\n                    throw new FrogDocPackageException("FD005", $"docs/{path} is over {MaxPageBytes / 1024} KiB.");', "", "doc pages unbounded"),
    ("M31", "Froglet.Packages/FrogDocPackage.cs", 'if (!seen.Add(path))', "if (!seen.Add(path) && false)", "duplicate doc pages accepted"),
    ("M32", "Froglet.Packages/FrogRunnableWorkspace.cs", "if (!string.Equals(actual, package.Integrity, StringComparison.Ordinal))", "if (false)", "runnable example archives not checked against their integrity"),
    ("M33", "Froglet.Packages/FrogRunnableWorkspace.cs", "if (version.DeclaredCapabilities.Count > 0)", "if (false)", "packages with capabilities run in the browser"),
    ("M34", "Froglet.Packages/FrogRunnableWorkspace.cs", "if (!verified.TryGetValue(dependency, out var resolved) ||", "if (verified.TryGetValue(dependency, out var resolved) && false &&", "a runnable example's closure not checked"),
    ("M35", "Froglet.Registry/Web/WebAuth.cs", '"sandbox allow-scripts; default-src', '"default-src', "the run frame not sandboxed"),
    ("M36", "Web/Froglet.Playground.Wasm/wwwroot/froglet-runnable.js", 'if (origin === location.origin || origin === "null")', "if (false)", "frames accepted on the page's own origin"),
    ("M37", "Web/Froglet.Playground.Wasm/wwwroot/froglet-runnable.js", "if (event.source !== this.frame.contentWindow || event.origin !== this.origin) return;", "", "the page listens to any frame's run events"),
    ("M39", "Web/Froglet.Playground.Wasm/wwwroot/froglet-runnable.js", 'frame.setAttribute("sandbox", "allow-scripts allow-same-origin");', 'frame.setAttribute("sandbox", "allow-scripts allow-same-origin allow-top-navigation allow-popups");', "the frames may navigate the page and open windows"),
    ("M40", "Web/Froglet.Playground.Wasm/wwwroot/froglet-code.js", "chip.textContent = valueLabel(entries);", "chip.innerHTML = valueLabel(entries);", "a run's values put in the page as markup"),
    ("M41", "Web/Froglet.Playground.Wasm/wwwroot/runtime-frame.js", "if (event.source !== window.parent) return;", "", "the runtime frame obeys any window"),
    ("M42", "Web/Froglet.Playground.Wasm/wwwroot/froglet-embed.js", 'if (!FILE.test(name) || name !== "main.flet" || ', "if (", "the protocol takes any file name"),
    ("M43", "Web/Froglet.Playground.Wasm/wwwroot/froglet-embed.js", "return isObject(data) && data.protocol === PROTOCOL && typeof data.type === \"string\";", "return isObject(data) && typeof data.type === \"string\";", "messages of another protocol accepted"),
    ("M44", "Froglet.Registry/Web/Assets/app.js", "framesOrigin && framesOrigin[0] !== location.origin", "framesOrigin", "the page loads frames from its own origin"),
    ("M45", "Froglet.Registry/RegistryApp.cs", "registry.Run is { } run && build == run.Build ? ", "registry.Run is { } run ? ", "any build id served as immutable"),
    ("M46", "Froglet.Registry/Web/SiteUi.cs", 'head.Add(FletServerHeadElement.Of("meta", ("name", "froglet-run")', 'head.Add(FletServerHeadElement.Of("script", ("type", "module"), ("src", "/run/froglet-runnable.js"))); head.Add(FletServerHeadElement.Of("meta", ("name", "froglet-run")', "a page view loads the component"),
    ("M38", "Froglet.Registry/RegistryService.cs", "string? reason = resolution.Packages.Select(", "string? reason = null; _ = resolution.Packages.Select(", "the runnable API ignores why a package cannot run"),
    ("M47", "Web/Froglet.Playground.Wasm/wwwroot/runtime-frame.js", 'else if (hostOrigin === null || (event.origin !== hostOrigin && hostOrigin !== "*")) {', "else if (false) {", "the runtime frame obeys any origin after init"),
    ("M48", "Web/Froglet.Playground.Wasm/wwwroot/runtime-frame.js", ' || !/^\\/v1\\/packages\\/[a-z][a-z0-9_-]*\\/[0-9A-Za-z.+-]+\\.zip$/.test(item.url)', "", "the runtime frame fetches archives wherever the answer says"),
    ("M49", "Web/Froglet.Playground.Wasm/wwwroot/runtime-frame.js", 'credentials: "omit", referrerPolicy: "no-referrer" });\n        if (!archive.ok)', 'credentials: "include", referrerPolicy: "no-referrer" });\n        if (!archive.ok)', "archives fetched with credentials"),
    ("M50", "Froglet.Registry/RegistryApp.cs", "if (RunOrigins.IsRunHost(context, options) && !RunOrigins.ServedOnRunHost(context.Request))", "if (false)", "the run host serves the whole site"),
    ("M51", "Froglet.Registry/Web/RunHost.cs", "if (string.Equals(origin.Host, registryHost, StringComparison.OrdinalIgnoreCase))", "if (false)", "a run origin on the registry's own host accepted"),
    ("M52", "Froglet.Registry/Web/WebAuth.cs", '"sandbox allow-scripts allow-same-origin; default-src', '"default-src', "the run host's frames not sandboxed"),
    ("M53", "Froglet.Registry/Web/WebAuth.cs", '$"frame-src {runOrigin}"', '"frame-src *"', "pages may frame anything"),
    ("M54", "Froglet.Registry/Web/WebAuth.cs", "$\"frame-ancestors {ancestors}; base-uri", "\"frame-ancestors *; base-uri", "anyone may frame the run host"),
    ("M55", "Froglet.Registry/Web/WebAuth.cs", '        Path = "/",\n', '        Path = "/",\n        Domain = context.Request.Host.Host,\n', "registry cookies sent to subdomains (the run origin)"),
    ("M56", "Web/Froglet.Playground.Wasm/wwwroot/froglet-embed.js", 'if (value.name !== null && (typeof value.name !== "string" || !VARIABLE.test(value.name))) return null;', "", "traced values with any name (markup) accepted"),
    ("M57", "Web/Froglet.Playground.Wasm/wwwroot/froglet-embed.js", 'if (typeof value.last !== "string" || value.last.length > LIMITS.maxValueChars) return null;', 'if (typeof value.last !== "string") return null;', "traced values of any length accepted"),
    ("M58", "Web/Froglet.Playground.Wasm/wwwroot/froglet-embed.js", "values: data.values.slice(0, LIMITS.maxTraceEntries).map(tracedValue)", "values: data.values.map(tracedValue)", "any number of traced values accepted"),
    ("M59", "Web/Froglet.Playground.Wasm/wwwroot/froglet-code.js", "label.textContent = item.label.slice(0, MAX_LABEL_CHARS);", "label.innerHTML = item.label;", "completion labels put in the page as markup"),
    ("M60", "Web/Froglet.Playground.Wasm/wwwroot/froglet-code.js", "            line.textContent = label;", "            line.innerHTML = label;", "a signature put in the page as markup"),
    ("M61", "Froglet/Debugging/FletValueTrace.cs", "if (_entries.Count >= Limits.MaxEntries)", "if (false)", "the trace keeps any number of (line, variable) pairs"),
    ("M62", "Froglet/Debugging/FletValueTrace.cs", "if (entry.Values.Count < Limits.MaxValuesPerEntry && _chars < Limits.MaxChars)", "if (true)", "the trace keeps every value of a loop"),
    ("M63", "Froglet/Debugging/FletValueTrace.cs", 'return text.Length <= Limits.ValueChars ? text : text[..(Limits.ValueChars - 1)] + "…";', "return text;", "values of any length"),
    ("M64", "Froglet.Registry/Web/WebAuth.cs", "\"style-src 'none'; font-src 'none'; img-src 'none'; \" +\n        $\"frame-ancestors", "\"style-src 'self' 'unsafe-inline'; font-src 'self' data:; img-src 'self' data:; \" +\n        $\"frame-ancestors", "the run host may load styles, fonts and images again"),
    ("M65", "Froglet.Registry/Web/Ui.cs", "if (kind is SyntaxKind.NumberToken or SyntaxKind.UnitNumberToken)", "if (kind is SyntaxKind.NumberToken)", "unit numbers coloured as punctuation (the block changes colour when edited)"),
    ("M66", "Web/Froglet.Playground.Wasm/wwwroot/froglet-code.js", 'if (char === "\\\\") { position = Math.min(source.length, position + 2); continue; }', 'if (char === "\\\\") { position += 2; continue; }', "a backslash at the end of the source runs past it"),
    ("M67", "Froglet/Runtime/FletVirtualMachine.cs", "if (_valueTrace is not null && IsTraced(instructionPointer))", "if (false)", "the VM never reports to the trace"),
    ("M68", "Froglet/Runtime/FletVirtualMachine.Fast.cs", "fast.Op = IsTraced(index) ? FastOp.Slow : TranslateInstruction(", "fast.Op = TranslateInstruction(", "the fast path runs traced instructions unreported"),
    ("M69", "Web/Froglet.Playground.Wasm/wwwroot/froglet-code.js", "? path : null;\n}", "? path : path;\n}", "the definition link goes wherever the worker says"),
    ("M70", "Web/Froglet.Playground.Wasm/wwwroot/froglet-code.js", "element.textContent = String(part.text).slice(0, 2000);", "element.innerHTML = String(part.text);", "hover text put in the page as markup"),
    ("M71", "Web/Froglet.Playground.Wasm/wwwroot/froglet-code.js", 'element.rel = "noopener noreferrer";', 'element.rel = "";', "the documentation link keeps the opener"),
    ("M72", "Froglet.Registry/Web/Pages.cs", "string chosen = files.Any(file => file.Path == asked) ? asked", "string chosen = asked.Length > 0 ? asked", "the Code tab shows any path asked for"),
    # M73 (the Code tab's text put in the page as markup) has no counterpart any more: the components cannot write a
    # string as markup, and the one place a text is escaped is M13's.
    ("M74", "Web/Froglet.Playground.Wasm/Lsp/WebLanguageServer.cs", "packaged is { Exclusive: true } ? Array.Empty<CompletionEntry>() :", "false ? Array.Empty<CompletionEntry>() :", "after json. the standard library's generic members drown the package's names"),
    ("M75", "Web/Froglet.Playground.Wasm/Lsp/PackageSymbols.cs", "            return (Exports(module).ToArray(), [], true);", "            return null;", "no completion of a package's names after m."),
    ("M76", "Froglet.Packages/FrogResolver.cs", "Available(index),\n                    Yanked: Yanked(index)));", "Available(index)));", "a failed range does not name its yanked versions"),
    ("M77", "Froglet.Packages/FrogResolver.cs", "Available(other), Yanked: Yanked(other)));", "Available(other)));", "a clash on a picked package does not name its yanked versions"),
    ("M78", "Froglet.Packages/FrogResolver.cs", "index.Versions.Where(version => version.Yanked == yanked)", "index.Versions.Where(version => !version.Yanked)", "yanked versions listed as available"),
    ("M79", "Froglet.Packages/FrogResolver.cs", '? "  Every published version is yanked."', '? "  No version is published."', "only yanked versions said to be none published"),
    ("M80", "Froglet.Packages/FrogResolver.cs", "(Yanked is { Count: > 0 }\n                    ? $\"\\n  Yanked", "(false\n                    ? $\"\\n  Yanked", "the yanked versions never listed"),
    ("M81", "Froglet.Packages/FrogResolver.cs", "(Available.Count > 0", "(Available.Count >= 0", "an empty list said to be the published versions"),
    ("M25", "Froglet.Registry/Web/WebAuth.cs", "!remote.MapToIPv6().Equals(proxy.MapToIPv6())", "false", "X-Forwarded-For believed from anyone"),
    ("M82", "Froglet.Registry/Store/Repository.cs", "\"WHERE r.name = @n OR r.name LIKE '%*'\"", "\"WHERE r.name = @n\"", "prefix reservations never found"),
    ("M83", "Froglet.Registry/Store/Repository.cs", "OR r.name LIKE '%*'\"", "OR r.name LIKE '%'\"", "an exact reservation holds longer names as a prefix"),
    ("M84", "Froglet.Registry/Store/Repository.cs", "name.StartsWith(row.Name[..^1], StringComparison.Ordinal) &&", "true &&", "a prefix reservation holds every name"),
    ("M85", "Froglet.Registry/Store/Repository.cs", "(held is null || row.Name.Length > held.Value.Name.Length)", "held is null", "the first prefix found wins over the longest"),
    ("M86", "Froglet.Registry/Store/Repository.cs", "                if (row.Name == name)\n                    return row;\n", "", "an exact reservation loses to a prefix"),
    ("M87", "Froglet.Registry/Program.cs", "return stem.Length is > 0 and <= 64 && stem[0] is >= 'a' and <= 'z' &&", "return stem.Length <= 64 &&", "'*' alone (every name) reservable"),
    ("M88", "Froglet.Registry/Program.cs", "string stem = name.EndsWith('*') ? name[..^1] : name;", "string stem = name.TrimEnd('*');", "'frog**' reservable"),
    # owner.name (owners, organisations, aliases, verified domains)
    ("M89", "Froglet.Registry/RegistryService.cs", "requireOwner: !options.LegacyNames", "requireOwner: false", "new names without an owner accepted"),
    ("M90", "Froglet.Registry/RegistryService.cs", "if (!await MayPublishUnderAsync(user, owner, cancellation).ConfigureAwait(false))\n                return $\"'{name}' is published under", "if (false)\n                return $\"'{name}' is published under", "a new name under someone else's owner"),
    ("M91", "Froglet.Registry/RegistryService.cs", "if (!await MayPublishUnderAsync(caller.User, owner, cancellation).ConfigureAwait(false))", "if (false)", "new versions under someone else's owner"),
    ("M92", "Froglet.Registry/RegistryService.cs", "string.Equals(user.Name, owner, StringComparison.Ordinal) ||", "true ||", "anyone publishes under any owner"),
    ("M93", "Froglet.Registry/RegistryService.cs", "if (FletPackageNaming.IsLanguageOwner(name))", "if (false)", "the language's owners free to accounts"),
    ("M94", "Froglet.Registry/RegistryService.cs", "if (options.ReservedOwners.Contains(name, StringComparer.Ordinal) && !byAdmin)", "if (false)", "reserved owners free"),
    ("M95", "Froglet.Registry/RegistryService.cs", "if (FrogNames.AreConfusable(name, other))", "if (false)", "look-alike owners accepted"),
    ("M96", "Froglet.Registry/RegistryService.cs", "\n            .Concat(byAdmin ? [] : options.ReservedOwners)", "", "look-alikes of reserved owners accepted"),
    ("M97", "Froglet.Registry/RegistryService.cs", "if (await repository.PackageAsync(name, cancellation).ConfigureAwait(false) is not null ||", "if (false ||", "an old package's name becomes an owner"),
    ("M98", "Froglet.Registry/RegistryService.cs", "if (await repository.AliasAsync(name, cancellation).ConfigureAwait(false) is { } moved)", "if (await repository.AliasAsync(name, cancellation).ConfigureAwait(false) is { } moved && false)", "publishing under a moved name"),
    ("M99", "Froglet.Registry/RegistryService.cs", "if (await repository.AliasAsync(dependency, cancellation).ConfigureAwait(false) is { } old)", "if (await repository.AliasAsync(dependency, cancellation).ConfigureAwait(false) is { } old && false)", "new versions depend on old names"),
    ("M100", "Froglet.Registry/RegistryService.cs", "if (await repository.AliasAsync(target, cancellation).ConfigureAwait(false) is { } moved)", "if (await repository.AliasAsync(target, cancellation).ConfigureAwait(false) is { } moved && false)", "an alias to a name that moved (a chain)"),
    ("M101", "Froglet.Registry/RegistryService.cs", "if ((await repository.AliasesOfAsync(alias, cancellation).ConfigureAwait(false)).Count > 0)", "if (false)", "a name others point at moves (a chain)"),
    ("M102", "Froglet.Registry/RegistryService.cs", "string.Equals(value.Trim().Trim('\"'), claim.RecordValue, StringComparison.Ordinal)", "value.Contains(claim.Challenge, StringComparison.Ordinal)", "a TXT record for another owner proves a domain"),
    ("M103", "Froglet.Registry/RegistryService.cs", "domain is { IsVerified: true } ? domain : null", "domain", "an unverified domain shows as a badge"),
    ("M104", "Froglet.Registry/Store/Repository.Owners.cs", "if (role == RoleAdmin && Convert.ToInt64(", "if (false && Convert.ToInt64(", "an organisation's last admin removable"),
    ("M105", "Froglet.Registry/Store/Repository.Owners.cs", "if (current == RoleAdmin && role != RoleAdmin && Convert.ToInt64(", "if (false && Convert.ToInt64(", "an organisation's last admin demotable"),
    ("M106", "Froglet/ProjectSystem/FletPackageNaming.cs", "IsSegment(owner, MaxOwnerLength) && !IsLanguageOwner(owner!)", "IsSegment(owner, MaxOwnerLength)", "std.x and froglet.x valid names"),
    ("M107", "Froglet/ProjectSystem/FletDependencyLock.cs", "Expect(FletPackageNaming.IsQualified(target) && target != alias && names.Contains(target!),", "Expect(target is not null,", "a lock's alias points anywhere"),
    # M108 (dropping the lock reader's "an alias is not also pinned" check) is equivalent and left out: the lock's
    # constructor refuses the same file (IsPinned), so Read returns null either way; the reader's check only words it.
    ("M109", "Froglet/ProjectSystem/FletDependencyLock.cs", "if (IsPinned(alias) || !IsPinned(target))", "if (false)", "a lock built with aliases it does not pin"),
    ("M110", "Froglet.Packages/FrogResolver.cs", "if (moved?.MovedTo is not null)", "if (false)", "frog follows a name that moved twice"),
    ("M111", "Froglet.Packages/FrogRegistry.cs", "FletPackageNaming.OwnerOf(name) is { } owner && owner != publisher)", "FletPackageNaming.OwnerOf(name) is { } owner && false)", "a folder registry's token publishes under another owner"),
    ("M112", "Froglet.Packages/FrogRegistry.cs", "if (index?.MovedTo is { } moved)", "if (index?.MovedTo is { } moved && false)", "a folder registry publishes under a moved name"),
    ("M113", "Froglet.Packages/FrogRegistry.cs", "if (moved.MovedTo is not null)", "if (false)", "a folder registry moves a name to a name that moved"),
    # Private libraries (Docs/PACKAGES.md "Private libraries"): tokens bound to addresses the user chose, transports,
    # one source per name, folder dependencies, git over ssh, reading a private registry.
    ("M114", "Froglet.Packages/FrogCredentials.cs", "if (_userAddress is not null && normal == _userAddress)", "if (true)", "FROG_TOKEN sent to any registry, a project's included"),
    ("M115", "Froglet.Packages/FrogCredentials.cs", "if (normal is null || normal != _userAddress)", "if (false)", "--token sent to a registry the project named"),
    ("M116", "Froglet.Packages/FrogCredentials.cs", "        _loaded ??= _credentials();\n        return _loaded.TokenFor(normal);", "        _loaded ??= _credentials();\n        return _loaded.TokenFor(normal) ?? _environmentToken;", "FROG_TOKEN the fallback of every registry"),
    ("M117", "Froglet.Packages/FrogHttpRegistry.cs", "string? presented = token is not null && FrogRegistryAddress.Origin(target) == origin ? token : null;", "string? presented = token;", "the token follows a redirect to another origin"),
    ("M118", "Froglet.Packages/FrogHttpRegistry.cs", "if (target.Scheme == Uri.UriSchemeHttps && next.Scheme != Uri.UriSchemeHttps)", "if (false)", "an https redirect to plain http followed"),
    ("M119", "Froglet.Packages/FrogHttpRegistry.cs", "            if (presented is not null)\n                CheckTransport(target);\n", "", "the token sent over any transport"),
    ("M120", "Froglet.Packages/FrogHttpRegistry.cs", "if (next is null || redirects >= MaxRedirects)", "if (next is null)", "redirects followed without end"),
    ("M121", "Froglet.Packages/FrogHttpRegistry.cs", "if (next.Scheme != Uri.UriSchemeHttps && next.Scheme != Uri.UriSchemeHttp)", "if (false)", "a redirect to another scheme followed"),
    ("M122", "Froglet.Packages/FrogHttpRegistry.cs", "if (!IsRedirect(response.StatusCode) || (method != HttpMethod.Get && method != HttpMethod.Head))", "if (!IsRedirect(response.StatusCode))", "a publish follows a redirect, its body and token with it"),
    ("M123", "Froglet.Packages/FrogHttpRegistry.cs", "if (first)\n                    _warn?.Invoke(", "if (true)\n                    _warn?.Invoke(", "the plain-HTTP warning repeated at every request"),
    ("M124", "Froglet.Packages/FrogRegistryAddress.cs", "return FrogToolchain.IsLocalNetworkHost(uri) ? FrogTokenTransport.LocalNetwork : FrogTokenTransport.Refused;", "return FrogTokenTransport.LocalNetwork;", "a token over plain HTTP to the internet, with a warning only"),
    ("M125", "Froglet.Packages/FrogRegistryAddress.cs", "        if (uri.IsLoopback)\n            return FrogTokenTransport.Loopback;\n", "", "loopback warned about like a network"),
    ("M126", "Froglet/ProjectSystem/FletRegistryAddress.cs", "if (uri.UserInfo.Length > 0 || text.Contains('@'))", "if (false)", "a registry address carrying credentials accepted"),
    ("M127", "Froglet/ProjectSystem/FletRegistryAddress.cs", "if (uri.Query.Length > 0 || uri.Fragment.Length > 0 || text.Contains('?') || text.Contains('#'))", "if (false)", "a registry address with a query accepted"),
    # M128 and M129 are two layers of one guard (a clash seen while expanding a dependency, then again when the name
    # is picked): each alone survives, the other catching it. They are judged together as M157.
    ("M157", "Froglet.Packages/FrogResolver.cs", ("if (constraints.Any(constraint => constraint.Source != from))", "if (list.Any(constraint => constraint.Source != origin))"), ("if (false)", "if (false)"), "two sources for one name: the first wins"),
    ("M130", "Froglet.Packages/FrogSourceRouter.cs", "if (metadata.Name != name)\n            throw NotThatPackage", "if (false)\n            throw NotThatPackage", "a folder holding another package accepted"),
    ("M131", "Froglet.Packages/FrogSourceRouter.cs", "if (SameAddress(own, wanted))\n            return FrogPackageOrigin.Default;", "if (true)\n            return FrogPackageOrigin.Default;", "a registry the project does not name searched as its default"),
    ("M132", "Froglet.Packages/FrogRegistryModels.cs", "!FletVersionRange.TryParse(pair.Value, out _)))", "false))", "an index dependency that is a path or a source accepted"),
    ("M133", "Froglet.Packages/FrogRegistryModels.cs", "FrogRegistryAddress.Normalize(pair.Value, out _) != pair.Value) == true)", "false) == true)", "an index names any registry address"),
    ("M134", "Froglet/ProjectSystem/FletDependencyLock.cs", 'Expect(path is not null ? !entry.TryGetProperty("integrity", out _) : IsIntegrity(integrity),', "Expect(path is not null ? true : IsIntegrity(integrity),", "a folder entry of the lock carrying an integrity"),
    ("M158", "Froglet/ProjectSystem/FletDependencyLock.cs", "Expect(writtenFormat <= NewestFormatVersion,", "Expect(true,", "a newer lock refused without asking to update frog"),
    ("M159", "Froglet/ProjectSystem/FletDependencyLock.cs", "version > NewestFormatVersion;", "version >= NewestFormatVersion;", "a format 2 lock taken for a newer frog's"),
    ("M160", "Froglet.Packages/FrogProject.cs", "FletDependencyLock.WrittenByNewerFrog(bytes)\n", "false\n", "a newer lock answered with 'delete the lock'"),
    # The independent review of 06/12 (findings 1 to 8).
    ("M161", "Froglet.Packages/FrogPrivateFile.cs", "            UnixCreateMode = OwnerFile\n", "            UnixCreateMode = OwnerFile | UnixFileMode.OtherRead\n", "a secret file created readable by others"),
    ("M162", "Froglet.Packages/FrogPrivateFile.cs", "Directory.CreateDirectory(folder, OwnerFolder);", "Directory.CreateDirectory(folder);", "a new ~/.frog readable by others"),
    ("M163", "Froglet/ProjectSystem/FletRegistryAddress.cs", "bool named = scheme.Length", "bool named = true || scheme.Length", "what stands before :// echoed whatever it is"),
    ("M164", "Froglet.Packages/FrogCredentials.cs", "if (LooksLikeToken(location))", "if (false)", "a token given as frog login's address not recognised"),
    ("M165", "Froglet.Packages/FrogCredentials.cs", "Directory.Exists(location))\n        {", "true)\n        {", "frog login echoes any argument as a folder"),
    ("M166", "Froglet/ProjectSystem/FletPathDependencies.cs", "string.Equals(name, package.Name, StringComparison.Ordinal)", "true", "the compiler takes a package from another package's folder"),
    ("M167", "Froglet/ProjectSystem/FletPathDependencies.cs", "!(reachable.TryGetValue(", "false && !(reachable.TryGetValue(", "the compiler takes a folder the manifests do not name"),
    ("M168", "Froglet/ProjectSystem/FletInstalledPackages.cs", "if (packageLock.Packages.Any(package => package.Path is not null) &&", "if (false &&", "the compiler skips the lock's folder check"),
    # The count and the names of the lock's folders cover each other (a package taken from another's folder makes
    # both differ): judged together.
    ("M169", "Froglet.Packages/FrogSourceRouter.cs", ("folders.Count == _paths.Count &&", "read.Name == package.Name"), ("true &&", "true"), "the installer trusts the lock's folders"),
    ("M170", "Froglet.Packages/FrogInstaller.cs", "!router.LockFoldersMatch(current) ||", "", "an edited lock's folders pass --frozen"),
    ("M171", "Froglet.Packages/FrogInstaller.cs", "        router.PreparePaths(roots);\n        bool mustResolve", "        if (current is null || !current.MatchesManifest(project.Package))\n            router.PreparePaths(roots);\n        bool mustResolve", "folder names checked only when resolving"),
    ("M172", "Froglet.Packages/FrogRegistryAddress.cs", "addresses.All(address =>", "addresses.Any(address =>", "plain http with one local address among public ones"),
    ("M173", "Froglet.Packages/FrogRegistryAddress.cs", 'normal.StartsWith(listed + "/", StringComparison.Ordinal)', "normal.StartsWith(listed, StringComparison.Ordinal)", "an opt-in for one path covers its siblings"),
    ("M174", "Froglet.Packages/FrogRegistryAddress.cs", "(bytes[0] == 100 && bytes[1] is >= 64 and <= 127)", "(bytes[0] == 100)", "all of 100/8 taken for a local network"),
    ("M175", "Froglet.Packages/FrogRegistryAddress.cs", "if (addresses.Length > 0 && addresses.All(System.Net.IPAddress.IsLoopback))", "if (addresses.All(System.Net.IPAddress.IsLoopback))", "a name that does not resolve taken for loopback"),
    ("M176", "Froglet.Packages/FrogHttpRegistry.cs", "target.AbsolutePath.StartsWith(_base.AbsolutePath, StringComparison.Ordinal)", "true", "a token follows a redirect to another path of the server"),
    # --global and the ceiling are two layers of one guard (either alone keeps a parent .git out): judged together.
    ("M177", "Froglet.Packages.Native/FrogGitFetcher.cs", ('"config", "--global", "--get"', 'environment["GIT_CEILING_DIRECTORIES"] = CeilingOf(directory);', '                    ["GIT_CEILING_DIRECTORIES"] = CeilingOf(directory)\n'), ('"config", "--get"', 'environment["GIT_NO_CEILING"] = CeilingOf(directory);', '                    ["GIT_NO_CEILING"] = CeilingOf(directory)\n'), "git takes core.sshCommand from a repository above the checkout"),
    ("M178", "Froglet.Registry/RegistryOptions.cs", "        if (OpenRegistration)\n            throw", "        if (false)\n            throw", "a private registry anyone may sign up to"),
    ("M135", "Froglet/ProjectSystem/FletGitSource.cs", "word.Length is > 0 and <= 253 && word[0] != '-' && word[0] != '.' &&", "word.Length is > 0 and <= 253 &&", "an ssh host or login starting with '-' (ssh options)"),
    ("M136", "Froglet/ProjectSystem/FletGitSource.cs", "segment.Length == 0 || segment[0] == '-' || segment is \".\" or \"..\")", "segment.Length == 0 || segment is \".\" or \"..\")", "an ssh path segment starting with '-'"),
    # M137 (no shell characters), M138 (no password) and M156 (the gate decoding names again) are equivalent and left
    # out: IsSshWord and the path's own character check refuse every one of those characters a second time, and a valid
    # package name has no '%', so decoding it again changes nothing.
    ("M139", "Froglet.Packages.Native/FrogGitFetcher.cs", '"-c", "protocol.allow=never", ', "", "git may use any transport"),
    ("M140", "Froglet.Packages.Native/FrogGitFetcher.cs", '["GIT_ALLOW_PROTOCOL"] = scheme', '["GIT_ALLOW_PROTOCOL"] = "ext:fd:file:ssh:http:https"', "ext:: and fd:: allowed"),
    ("M141", "Froglet.Packages.Native/FrogGitFetcher.cs", '"-c", "fetch.recurseSubmodules=false", ', "", "submodules fetched"),
    ("M142", "Froglet.Packages.Native/FrogGitFetcher.cs", 'command.Trim() + " -o BatchMode=yes"', "command.Trim()", "ssh may prompt"),
    ("M143", "Froglet.Packages/FrogRegistryTokens.cs", "? package.Length > pattern.Length - 1 && package.StartsWith(pattern[..^1], StringComparison.Ordinal)", "? package.StartsWith(pattern[..^2], StringComparison.Ordinal)", "'acme.*' covers acmex.tools"),
    ("M144", "Froglet.Packages/FrogRegistryServer.cs", 'if (request.HttpMethod == "GET" && ReadsArePrivate)', "if (false)", "frog registry serve reads without a token"),
    ("M145", "Froglet.Packages/FrogRegistryServer.cs", "FrogJson.Serialize(hits.Where(hit => MayRead(hit.Name)).ToArray())", "FrogJson.Serialize(hits.ToArray())", "frog registry serve's search lists every name"),
    ("M146", "Froglet.Registry/RegistryApp.cs", "        if (options.Private)\n            app.Use(PrivateGate(app, registry));\n", "", "frogpkg --private reads without a token"),
    ("M147", "Froglet.Registry/RegistryApp.cs", "if (package is not null && !caller.MayRead(package))", "if (false)", "a token reads packages outside its list"),
    ("M148", "Froglet.Registry/RegistryApp.cs", "if (!caller.MayReadAny)", "if (false)", "a token with neither read nor publish reads"),
    ("M149", "Froglet.Registry/RegistryApp.cs", 'if (package is null && caller.Token?.Packages is not null && !IsSearch(path) && path != "/api/v2")', "if (false)", "a listed token reads routes that list names"),
    ("M150", "Froglet.Registry/RegistryApp.cs", "hits.Where(hit => hit.Latest is not null && Visible(context, hit.Name))", "hits.Where(hit => hit.Latest is not null)", "frogpkg's search lists names outside the token's list"),
    ("M151", "Froglet.Registry/RegistryApp.cs", "dependents.Where(d => Visible(context, d.Package)).Select(", "dependents.Select(", "dependents name packages outside the token's list"),
    ("M152", "Froglet.Registry/RegistryApp.cs", "            if (!IsApi(context))\n            {\n                if (await auth.CurrentAsync(context).ConfigureAwait(false) is null)", "            if (!IsApi(context))\n            {\n                if (false)", "the private site open to visitors"),
    ("M153", "Froglet.Registry/RegistryApp.cs", 'path == "/login" || path == "/logout" || path == "/register" || path.StartsWithSegments("/static");', 'path == "/login" || path == "/logout" || path == "/register" || path.StartsWithSegments("/static") || path.StartsWithSegments("/v1");', "protocol v1 open on a private registry"),
    ("M154", "Froglet.Registry/Store/Repository.cs", "(Scopes & (TokenScopes.Read | TokenScopes.Publish)) != 0 && Covers(package);", "(Scopes & (TokenScopes.Read | TokenScopes.Publish)) != 0;", "a listed token reads every package"),
    ("M155", "Froglet.Registry/RegistryOptions.cs", "        if (StaticMirror)\n            throw", "        if (false)\n            throw", "a private registry keeps its public mirror"),
    ("M179", "Froglet.Registry/Security/SafeMarkdownModel.cs", "            if (_depth >= MaxModelDepth)\n                return Text(\"…\");", "            if (false)\n                return Text(\"…\");", "a Markdown model nested without bound"),
    ("M180", "Froglet.Registry/Security/SafeMarkdownModel.cs", "        catch (ArgumentException)\n", "        catch (ArgumentException) when (false)\n", "Markdown nested past Markdig's limit fails the page"),
    ("M181", "Froglet.Registry/Security/SafeMarkdownModel.cs", "private bool Full => _nodes > MaxModelNodes;", "private bool Full => false;", "a Markdown model of any size"),
    ("M182", "Froglet.Registry/Web/WebAuth.cs", "connect-src 'self'; form-action", "connect-src *; form-action", "a page's scripts may send requests anywhere"),
    ("M183", "Froglet.Registry/Web/WebAuth.cs", "font-src 'self'; connect-src 'self'; form-action", "font-src 'self'; form-action", "a page's requests left to default-src (the suggestions refused)"),
    ("M184", "Froglet.Registry/Web/Pages.cs", "        if (query.Length > 200)\n            query = query[..200];\n        List<Suggestion> hits", "        List<Suggestion> hits", "a suggestion query of any length, echoed whole"),
    ("M185", "Froglet.Registry/Web/Pages.cs", "\"application/json; charset=utf-8\"", "\"text/html; charset=utf-8\"", "the suggestions' answer (the query echoed) served as a document"),
    # AI skills in packages (feat/ai-skills): the checks, the guard, the project's acceptance, the registry's reports
    # and quarantine. Judged by the AI skill tests alone (AI below), as the rest of the suite does not exercise them.
    ("M186", "Froglet.Packages/FrogAiRules.cs", "if (despacedText.Length != wordText.Length)", "if (false)", "words spelled one letter at a time not checked"),
    ("M187", "Froglet.Packages/FrogAiRules.cs", "string collapsedText = collapsed.Text.ToString();", "string collapsedText = wordText;", "words split across spaces, punctuation or markup not checked"),
    ("M188", "Froglet.Packages/FrogAiRules.cs", "foreach (string variant in leet)", "foreach (string variant in Array.Empty<string>())", "digits for letters not read"),
    ("M189", "Froglet.Packages/FrogAiRules.cs", "if (StrongCodes.Contains(rule.Code))", "if (false)", "ROT13 not decoded"),
    ("M190", "Froglet.Packages/FrogAiRules.cs", "if (depth < MaxDecodeDepth)", "if (depth < 1)", "nested encodings decoded one level only"),
    ("M191", "Froglet.Packages/FrogAiRules.cs", "string inPlace = InlineEscape().Replace(text, group => DecodeInPlace(group.Value));", "string inPlace = text;", "escapes inside a line not decoded in place"),
    ("M192", "Froglet.Packages/FrogAiRules.cs", "if (IpLiteral().IsMatch(host))", "if (false)", "addresses to IP numbers accepted"),
    ("M193", "Froglet.Packages/FrogAiRules.cs", "if (template && !allowed)", "if (false)", "an address to another host with a part to fill in accepted"),
    ("M194", "Froglet.Packages/FrogAiRules.cs", "foreach (char c in Fold(rune))", "foreach (char c in rune.ToString())", "look-alike letters not folded"),
    ("M195", "Froglet.Packages/FrogAiRules.cs", '@"|--allow-[a-z]|--accept-findings"),', '@""),', "a skill passing frog's --allow-* or --accept-findings"),
    ("M196", "Froglet.Packages/FrogAiRules.cs", 'new("FAI012", FrogAiSeverity.Refused,', 'new("FAI012", FrogAiSeverity.Flagged,', "reading credential stores only flagged"),
    ("M197", "Froglet.Packages/FrogAiRules.cs", 'new("FAI011", FrogAiSeverity.Refused,', 'new("FAI011", FrogAiSeverity.Flagged,', "download-and-run and skipped confirmations only flagged"),
    ("M198", "Froglet.Packages/FrogAiRules.cs", 'W(@"th[il]rdpartysk[il][il]")),', "null),", "the guard's marker spelled across words accepted"),
    ("M199", "Froglet.Packages/FrogAiSkills.cs", "if (ForbiddenReason(rune) is { } reason)", "if (ForbiddenReason(rune) is { } reason && false)", "invisible characters accepted"),
    ("M200", "Froglet.Packages/FrogAiSkills.cs", "if (expected is null || !expected.AsSpan().SequenceEqual(generated.Skill.Bytes))", "if (false)", "a generated skill edited by hand accepted"),
    ("M201", "Froglet.Packages/FrogAiSkills.cs", 'if (ContainerContentProblem(inner, "a quote") is { } problem)', 'if (ContainerContentProblem(inner, "a quote") is { } problem && false)', "hidden code inside a quote accepted"),
    ("M202", "Froglet.Packages/FrogAiSkills.cs", "if (SpacedListItem().IsMatch(line))", "if (false)", "a list item with hidden code accepted"),
    ("M203", "Froglet.Packages/FrogAiSkills.cs", "if (!IsSkillPath(path))", "if (false)", "other files in the AI section accepted"),
    ("M204", "Froglet.Packages/FrogAiSkills.cs", "if (ReferenceDefinition().IsMatch(line))", "if (false)", "link reference definitions (the [//]: # comment) accepted"),
    ("M205", "Froglet.Packages/FrogAiSkills.cs", "if (c == '<' && index + 1 < text.Length", "if (false && index + 1 < text.Length", "raw HTML and comments accepted"),
    ("M206", "Froglet.Packages/FrogAiSkills.cs", 'return !trimmed.Split(\' \').Any(word => word.StartsWith("--allow", StringComparison.Ordinal) ||', 'return !trimmed.Split(\' \').Any(word => false ||', "a frog block passing --allow-*"),
    ("M207", "Froglet.Packages/FrogAiSkillGuard.cs", 'if (body.Contains(nonce, StringComparison.Ordinal) || body.Contains("THIRD-PARTY SKILL", StringComparison.OrdinalIgnoreCase))', "if (false)", "a skill holding the guard's markers exported"),
    ("M208", "Froglet.Packages/FrogAiSkillGuard.cs", "public static string NewNonce() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(NonceBytes));", 'public static string NewNonce() => "5f0c2a9e41d7";', "a nonce a skill can know"),
    ("M209", "Froglet.Packages/FrogAiProject.cs", ": accepted == skill.Skill.Sha256 ? FrogAiSkillState.Enabled : FrogAiSkillState.Changed;", ": FrogAiSkillState.Enabled;", "a skill whose bytes changed counts as enabled"),
    # M210 (the AI carry ignoring --frozen) is equivalent and left out: FrogInstaller refuses any change of version under
    # --frozen before it carries the skills across ("--frozen forbids"), so a changed skill never reaches that check.
    ("M211", "Froglet.Packages/FrogAiProject.cs", "if (published.Any(entry => entry.Name == skill && entry.Quarantined))", "if (false)", "a held skill stays enabled on reinstall"),
    ("M212", "Froglet.Packages/FrogAiProject.cs", "if (published.Any(entry => entry.Name == name && entry.Quarantined))", "if (false)", "a held skill stays enabled on update"),
    ("M213", "Froglet.Packages/FrogAiProject.cs", "if (now.Skill.Sha256 == sha)", "if (true)", "a changed skill accepted on update without asking"),
    ("M214", "Froglet.Packages/FrogAiProject.cs", "else if (entry.State != FrogAiSkillState.Enabled)", "else if (false)", "a skill not enabled exported"),
    ("M215", "Froglet.Registry/RegistryService.AiSkills.cs", "if ((await OwnerAccountsAsync(name, cancellation).ConfigureAwait(false)).Contains(caller.User.Id))", "if (false)", "owners report their own skills"),
    ("M216", "Froglet.Registry/RegistryService.AiSkills.cs", ">= ReportsPerDay)", ">= ReportsPerDay && false)", "reports not limited per day"),
    ("M217", "Froglet.Registry/RegistryService.AiSkills.cs", " && report.CreatedAt - report.ReporterCreatedAt >= minimumAge", "", "young accounts' reports counted"),
    ("M218", "Froglet.Registry/RegistryService.AiSkills.cs", " && !owners.Contains(report.ReporterId)", "", "owners' reports counted"),
    ("M219", "Froglet.Registry/RegistryService.AiSkills.cs", "if (Math.Min(accounts, addresses) < AutoQuarantineReports)", "if (accounts < AutoQuarantineReports)", "reports from one address counted as many"),
    ("M220", "Froglet.Registry/RegistryService.AiSkills.cs", "report.CreatedAt > since && ", "", "reports from before a release counted again"),
    ("M221", "Froglet.Registry/RegistryService.AiSkills.cs", "Quarantined = held.Contains((version.Version, skill.Name))", "Quarantined = false", "the index does not say a skill is held"),
    ("M222", "Froglet.Registry/RegistryService.AiSkills.cs", "if (Math.Min(accounts, addresses) < AutoQuarantineReports)\n            return false;", "if (true)\n            return false;", "reports never hold a skill back"),
    ("M223", "Froglet.Registry/RegistryApp.AiSkills.cs", "SecurityHeaders.UseInertPolicy(context);", "", "a skill's text served without the sandbox"),
    ("M228", "Froglet.Registry/Web/WebAuth.cs", "context.Items.ContainsKey(InertKey) ? InertPolicy : ", "", "the sandbox asked for and not given"),
    ("M224", "Froglet.Registry/RegistryApp.AiSkills.cs", 'if (caller is null)\n            {\n                await ApiError(context, 401, "Missing or invalid token: a report', 'if (false)\n            {\n                await ApiError(context, 401, "Missing or invalid token: a report', "reports without an account"),
    ("M225", "Froglet.Registry/Store/Repository.AiSkills.cs", "if (state is not null && Convert.ToInt64(state, System.Globalization.CultureInfo.InvariantCulture) == 0)", "if (false)", "a held skill held again, its owners notified twice"),
    ("M226", "Froglet.Registry/Store/Repository.AiSkills.cs", "WHERE package = @p AND version = @v AND skill = @s AND released_at IS NULL", "WHERE package = @p AND version = @v AND skill = @s", "a released skill released again"),
    ("M227", "Froglet/ProjectSystem/FletDependencyLock.cs", 'Expect(formatVersion >= FormatVersionWithSources, $"aiSkills of \'{name}\' needs lock format {FormatVersionWithSources}");', "", "aiSkills read from a format 1 lock"),
    # Code colouring (feat/frogpkg-ui item 4; numbered M186 to M193 on its branch)
    ("M229", "Froglet.Registry/Web/Highlight/Tokenizer.cs", "            if (clock.Elapsed > budget)\n            {", "            if (false)\n            {", "a publisher's file coloured for as long as it takes"),
    ("M230", "Froglet.Registry/Web/Highlight/Tokenizer.cs", "if (length <= MaxLineLength)", "if (true)", "lines of any length matched against every pattern"),
    ("M231", "Froglet.Registry/Web/Highlight/Grammar.cs", "Regex = new Regex(translated, RegexOptions.CultureInvariant, MatchTimeout),", "Regex = new Regex(translated, RegexOptions.CultureInvariant),", "a grammar's pattern backtracks without a timeout"),
    ("M232", "Froglet.Registry/Web/Highlight/Tokenizer.cs", "if (stuck > 8 || next == position && !bestIsEnd && bestRule?.Begin is null)", "if (false)", "a rule matching nothing loops for ever"),
    ("M233", "Froglet.Registry/Web/Highlight/Tokenizer.cs", "if (rule.Patterns.Count == 0 || depth >= MaxCaptureDepth)", "if (rule.Patterns.Count == 0)", "a capture scanning itself recurses without bound"),
    ("M234", "Froglet.Registry/Web/Highlight/CodeHighlighter.cs", "language.Engine == CodeEngine.None || code.Length > MaxChars)", "language.Engine == CodeEngine.None)", "a text of any size coloured"),
    ("M235", "Froglet.Registry/Web/Ui.cs", "if (code.Length <= SmallCode)", "if (true)", "Froglet's lexer on a 1 MB stack: nested interpolations end the process"),
    ("M236", "Froglet.Registry/Web/Highlight/Tokenizer.cs", "!pattern.Anchored || position == anchor ? pattern.Regex : pattern.Unanchored", "pattern.Regex", "\\G matches wherever a search starts (rules never close)"),
    # The package page's side card (feat/frogpkg-ui item 5): the publisher's links, what an update's commands gain
    ("M237", "Froglet.Registry/Web/Pages.cs", "if (SafeUrl.External(url) is not { } href)", "if (url is not { } href)", "a repository or homepage of any scheme followed"),
    ("M238", "Froglet.Registry/Web/Pages.cs", "foreach (string grant in SandboxOf(previous?.Entry).Added(SandboxOf(record.Entry)))", "foreach (string grant in Array.Empty<string>())", "an update whose commands reach further says nothing"),
    ("M239", "Froglet.Registry/Web/Pages.cs", "foreach (FrogPublishedCommand command in commands.Where(command => oldCommands.All(old => old.Name != command.Name)))", "foreach (FrogPublishedCommand command in Array.Empty<FrogPublishedCommand>())", "an update's new commands not said"),
    ("M240", "Froglet.Registry/Web/Pages.cs", "        if (IsNative(record.Entry))\n", "        if (false)\n", "native code not said"),
    # Frogdoc Markdown (feat/frogpkg-ui item 5b): a README's own images, served inert; the bounds of the new kinds
    ("M241", "Froglet.Registry/Web/Pages.cs", 'path.Split(\'/\').Any(segment => segment is "" or "." or ".."))', 'path.Split(\'/\').Any(segment => segment is ""))', "an asset path climbing out with '..'"),
    ("M242", "Froglet.Registry/Web/Pages.cs", "path.IndexOfAny(['\\\\', ':', '?', '#', '%']) >= 0 ||", "", "an asset path with a scheme, a query or a backslash"),
    ("M243", "Froglet.Registry/Web/Pages.cs", "SniffImage(bytes) is not { } type || type != FrogDocPackage.ImageTypes[Path.GetExtension(asset)]", "FrogDocPackage.ImageTypes[Path.GetExtension(asset)] is not { } type", "an asset served by its name whatever its bytes"),
    ("M244", "Froglet.Registry/Web/Pages.cs", "entry => entry == asset, MaxReadmeImageBytes, MaxReadmeImageBytes)", "entry => entry == asset, long.MaxValue, long.MaxValue)", "an asset of any size read and served"),
    ("M245", "Froglet.Registry/Web/Pages.cs", " && file.Size <= MaxReadmeImageBytes", "", "a README shows an image of any size"),
    ("M246", "Froglet.Registry/Security/SafeMarkdown.cs", "if (images < MaxImages && links?.Image", "if (links?.Image", "a document shows any number of images"),
    ("M247", "Froglet.Registry/Web/WebAuth.cs", " &&\n            !context.Items.ContainsKey(InertKey))", ")", "a package's images never cached"),
    ("M248", "Froglet.Registry/Security/SafeMarkdownModel.cs", "if (tabs.Count is 0 or > MaxTabs ||", "if (tabs.Count is 0 ||", "a tab group of any size"),
    ("M249", "Froglet.Registry/Security/SafeMarkdownModel.cs", "string text = Label(PlainText(image), MaxBadgeText);", "string text = PlainText(image);", "a badge's text of any length"),
    # Each version's source (feat/frogpkg-ui item 6): the Frog-Source header checked before it is kept and shown
    ("M250", "Froglet.Packages/FrogSources.cs", "text is { Length: > 0 and <= MaxTag } && TagShape().IsMatch(text) &&", "text is { Length: > 0 and <= MaxTag } &&", "a tag of any characters kept and shown"),
    ("M251", "Froglet.Packages/FrogSources.cs", "text is { Length: 40 or 64 } && text.All(", "text is not null && text.All(", "a commit of any length kept"),
    ("M252", "Froglet.Registry/RegistryService.cs", "FrogSources.FromHeader(sourceHeader) ??\n            throw new RegistryException(400, $\"The {FrogSources.Header} header is malformed.\");", "FrogSources.FromHeader(sourceHeader);", "a malformed source published silently"),
]


def run(command):
    return subprocess.run(command, cwd=ROOT, capture_output=True, text=True)


def main():
    wanted = set(sys.argv[1:])
    report = []
    for name, path, old, new, what in MUTANTS:
        if wanted and name not in wanted:
            continue
        file = ROOT / path
        original = file.read_text(encoding="utf-8")
        # A mutant may make several replacements in its file (old and new as tuples): two layers of one guard.
        olds, news = (old, new) if isinstance(old, tuple) else ((old,), (new,))
        if any(original.count(part) != 1 for part in olds):
            report.append(f"{name} NOT APPLIED ({[original.count(part) for part in olds]} matches) {path}: {what}")
            print(report[-1], flush=True)
            continue
        mutated = original
        for part, replacement in zip(olds, news):
            mutated = mutated.replace(part, replacement)
        started = time.time()
        try:
            file.write_text(mutated, encoding="utf-8")
            node = [test for test in NODE_TESTS if path.endswith(".js") and run(["node", test]).returncode != 0]
            if path.startswith(PLAYGROUND_CS):
                out = ROOT / "Web/Froglet.Playground.Wasm/bin/mutant-publish"
                shutil.rmtree(out, ignore_errors=True)
                published = run(["dotnet", "publish", "Web/Froglet.Playground.Wasm", "-c", "Release", "-o", str(out), "-nologo", "-v", "q"])
                if published.returncode != 0:
                    node.append("publish (does not compile)")
                else:
                    judged = subprocess.run(["node", RUNNABLE_TEST, "Release"], cwd=ROOT, capture_output=True, text=True,
                                            env={**os.environ, "FROGLET_WWWROOT": str(out / "wwwroot")})
                    if judged.returncode != 0:
                        node.append(RUNNABLE_TEST)
                shutil.rmtree(out, ignore_errors=True)
            if not node and WWWROOT and path.startswith(SCRIPTS):
                shutil.copyfile(file, pathlib.Path(WWWROOT) / file.name)
                if run(["node", FRAME_TEST, "Debug"]).returncode != 0:
                    node.append(FRAME_TEST)
            route = next((r for r in (AI, NAMES, PRIVATE, CORE, RESOLVER) if path.startswith(r[0]) and not path.startswith(SERVER)), None)
            tests, test_filter = (route[1], ["--filter", route[2]]) if route else (TESTS, [])
            build = None if node else run(["dotnet", "build", tests, "-nologo", "-v", "q", "-m:2"])
            if node:
                verdict = "killed by " + ", ".join(pathlib.Path(test).name for test in node)
            elif build.returncode != 0:
                verdict = "killed (does not compile)"
            else:
                test = run(["dotnet", "test", tests, "--no-build", "-nologo", *test_filter])
                verdict = "killed" if test.returncode != 0 else "SURVIVED"
                if test.returncode != 0:
                    failed = [line.strip() for line in test.stdout.splitlines() if line.strip().startswith("Failed ")]
                    verdict += f" by {len(failed)} test(s): " + "; ".join(line.split(" [")[0].replace("Failed ", "").split(".")[-1] for line in failed[:3])
        finally:
            file.write_text(original, encoding="utf-8")
            if WWWROOT and path.startswith(SCRIPTS):
                shutil.copyfile(file, pathlib.Path(WWWROOT) / file.name)
        report.append(f"{name} {verdict} — {what} ({path}, {time.time() - started:.0f} s)")
        print(report[-1], flush=True)
    run(["dotnet", "build", TESTS, "-nologo", "-v", "q", "-m:2"])  # leave the tree built from the real sources
    if any(path.startswith((CORE[0], RESOLVER[0], *NAMES[0], *PRIVATE[0])) for name, path, *_ in MUTANTS if not wanted or name in wanted):
        run(["dotnet", "build", CORE[1], "-nologo", "-v", "q", "-m:2"])
    (ROOT / "Tests/Froglet.Registry.Tests/mutants-report.txt").write_text("\n".join(report) + "\n", encoding="utf-8")
    survivors = [line for line in report if "SURVIVED" in line or "NOT APPLIED" in line]
    print(f"\n{len(report) - len(survivors)}/{len(report)} killed")
    return 1 if survivors else 0


if __name__ == "__main__":
    sys.exit(main())
