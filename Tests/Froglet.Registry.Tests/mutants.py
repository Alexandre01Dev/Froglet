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
# A mutant of Froglet itself (the trace of values) is judged by Froglet's own tests of it.
CORE = ("Froglet/", "Tests/Froglet.Tests/Froglet.Tests.csproj", "FullyQualifiedName~ValueTraceTests|FullyQualifiedName~DebuggerTests")
# A mutant of the resolver is judged by Froglet's package tests (resolver, end to end).
RESOLVER = ("Froglet.Packages/FrogResolver.cs", "Tests/Froglet.Tests/Froglet.Tests.csproj",
            "FullyQualifiedName~FrogPackageResolverTests|FullyQualifiedName~FrogPackageEndToEndTests|FullyQualifiedName~FrogOwnerNameTests")
# A mutant of package names, of frog.lock's aliases or of the folder registry is judged by the same package tests.
NAMES = (("Froglet/ProjectSystem/FletPackageNaming.cs", "Froglet/ProjectSystem/FletDependencyLock.cs", "Froglet.Packages/FrogRegistry.cs"),
         RESOLVER[1], RESOLVER[2])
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
    ("M12", "Froglet.Registry/Security/SafeMarkdown.cs", "        .DisableHtml()\n", "", "raw HTML allowed in Markdown"),
    ("M13", "Froglet.Registry/Security/Html.cs", 'public void AppendFormatted(string? text) => _text.Append(Encoder.Encode(text ?? ""));', 'public void AppendFormatted(string? text) => _text.Append(text ?? "");', "page holes not encoded"),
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
    ("M27", "Froglet.Registry/Security/SafeMarkdown.cs", 'if (!attributes.StartsWith(" src=\\"" + imagePrefix, StringComparison.Ordinal) ||', "if (false ||", "images from anywhere in docs pages"),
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
    ("M46", "Froglet.Registry/Web/Layout.cs", '<meta name=\\"froglet-run\\" content=', '<script type=\\"module\\" src=\\"/run/froglet-runnable.js\\"></script><meta name=\\"froglet-run\\" content=', "a page view loads the component"),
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
    ("M72", "Froglet.Registry/Web/Pages.cs", "string? chosen = files.Any(file => file.Path == asked) ? asked", "string? chosen = asked.Length > 0 ? asked", "the Code tab shows any path asked for"),
    ("M73", "Froglet.Registry/Web/Pages.cs", ': Html.Of($"<code>{content}</code>");', ': Html.Raw($"<code>{content}</code>");', "the Code tab puts a file's text in the page as markup"),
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
    # AI skills in packages (feat/ai-skills): the checks, the guard, the project's acceptance, the registry's reports
    # and quarantine. Judged by the AI skill tests alone (AI below), as the rest of the suite does not exercise them.
    ("M140", "Froglet.Packages/FrogAiRules.cs", "if (despacedText.Length != wordText.Length)", "if (false)", "words spelled one letter at a time not checked"),
    ("M141", "Froglet.Packages/FrogAiRules.cs", "string collapsedText = collapsed.Text.ToString();", "string collapsedText = wordText;", "words split across spaces, punctuation or markup not checked"),
    ("M142", "Froglet.Packages/FrogAiRules.cs", "foreach (string variant in leet)", "foreach (string variant in Array.Empty<string>())", "digits for letters not read"),
    ("M143", "Froglet.Packages/FrogAiRules.cs", "if (StrongCodes.Contains(rule.Code))", "if (false)", "ROT13 not decoded"),
    ("M144", "Froglet.Packages/FrogAiRules.cs", "if (depth < MaxDecodeDepth)", "if (depth < 1)", "nested encodings decoded one level only"),
    ("M145", "Froglet.Packages/FrogAiRules.cs", "string inPlace = InlineEscape().Replace(text, group => DecodeInPlace(group.Value));", "string inPlace = text;", "escapes inside a line not decoded in place"),
    ("M146", "Froglet.Packages/FrogAiRules.cs", "if (IpLiteral().IsMatch(host))", "if (false)", "addresses to IP numbers accepted"),
    ("M147", "Froglet.Packages/FrogAiRules.cs", "if (template && !allowed)", "if (false)", "an address to another host with a part to fill in accepted"),
    ("M148", "Froglet.Packages/FrogAiRules.cs", "foreach (char c in Fold(rune))", "foreach (char c in rune.ToString())", "look-alike letters not folded"),
    ("M149", "Froglet.Packages/FrogAiRules.cs", '@"|--allow-[a-z]|--accept-findings"),', '@""),', "a skill passing frog's --allow-* or --accept-findings"),
    ("M150", "Froglet.Packages/FrogAiRules.cs", 'new("FAI012", FrogAiSeverity.Refused,', 'new("FAI012", FrogAiSeverity.Flagged,', "reading credential stores only flagged"),
    ("M151", "Froglet.Packages/FrogAiRules.cs", 'new("FAI011", FrogAiSeverity.Refused,', 'new("FAI011", FrogAiSeverity.Flagged,', "download-and-run and skipped confirmations only flagged"),
    ("M152", "Froglet.Packages/FrogAiRules.cs", 'W(@"th[il]rdpartysk[il][il]")),', "null),", "the guard's marker spelled across words accepted"),
    ("M153", "Froglet.Packages/FrogAiSkills.cs", "if (ForbiddenReason(rune) is { } reason)", "if (ForbiddenReason(rune) is { } reason && false)", "invisible characters accepted"),
    ("M154", "Froglet.Packages/FrogAiSkills.cs", "if (expected is null || !expected.AsSpan().SequenceEqual(generated.Skill.Bytes))", "if (false)", "a generated skill edited by hand accepted"),
    ("M155", "Froglet.Packages/FrogAiSkills.cs", 'if (ContainerContentProblem(inner, "a quote") is { } problem)', 'if (ContainerContentProblem(inner, "a quote") is { } problem && false)', "hidden code inside a quote accepted"),
    ("M156", "Froglet.Packages/FrogAiSkills.cs", "if (SpacedListItem().IsMatch(line))", "if (false)", "a list item with hidden code accepted"),
    ("M157", "Froglet.Packages/FrogAiSkills.cs", "if (!IsSkillPath(path))", "if (false)", "other files in the AI section accepted"),
    ("M158", "Froglet.Packages/FrogAiSkills.cs", "if (ReferenceDefinition().IsMatch(line))", "if (false)", "link reference definitions (the [//]: # comment) accepted"),
    ("M159", "Froglet.Packages/FrogAiSkills.cs", "if (c == '<' && index + 1 < text.Length", "if (false && index + 1 < text.Length", "raw HTML and comments accepted"),
    ("M160", "Froglet.Packages/FrogAiSkills.cs", 'return !trimmed.Split(\' \').Any(word => word.StartsWith("--allow", StringComparison.Ordinal) ||', 'return !trimmed.Split(\' \').Any(word => false ||', "a frog block passing --allow-*"),
    ("M161", "Froglet.Packages/FrogAiSkillGuard.cs", 'if (body.Contains(nonce, StringComparison.Ordinal) || body.Contains("THIRD-PARTY SKILL", StringComparison.OrdinalIgnoreCase))', "if (false)", "a skill holding the guard's markers exported"),
    ("M162", "Froglet.Packages/FrogAiSkillGuard.cs", "public static string NewNonce() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(NonceBytes));", 'public static string NewNonce() => "5f0c2a9e41d7";', "a nonce a skill can know"),
    ("M163", "Froglet.Packages/FrogAiProject.cs", ": accepted == skill.Skill.Sha256 ? FrogAiSkillState.Enabled : FrogAiSkillState.Changed;", ": FrogAiSkillState.Enabled;", "a skill whose bytes changed counts as enabled"),
    # M164 (the AI carry ignoring --frozen) is equivalent and left out: FrogInstaller refuses any change of version under
    # --frozen before it carries the skills across ("--frozen forbids"), so a changed skill never reaches that check.
    ("M165", "Froglet.Packages/FrogAiProject.cs", "if (published.Any(entry => entry.Name == skill && entry.Quarantined))", "if (false)", "a held skill stays enabled on reinstall"),
    ("M166", "Froglet.Packages/FrogAiProject.cs", "if (published.Any(entry => entry.Name == name && entry.Quarantined))", "if (false)", "a held skill stays enabled on update"),
    ("M167", "Froglet.Packages/FrogAiProject.cs", "if (now.Skill.Sha256 == sha)", "if (true)", "a changed skill accepted on update without asking"),
    ("M168", "Froglet.Packages/FrogAiProject.cs", "else if (entry.State != FrogAiSkillState.Enabled)", "else if (false)", "a skill not enabled exported"),
    ("M169", "Froglet.Registry/RegistryService.AiSkills.cs", "if ((await OwnerAccountsAsync(name, cancellation).ConfigureAwait(false)).Contains(caller.User.Id))", "if (false)", "owners report their own skills"),
    ("M170", "Froglet.Registry/RegistryService.AiSkills.cs", ">= ReportsPerDay)", ">= ReportsPerDay && false)", "reports not limited per day"),
    ("M171", "Froglet.Registry/RegistryService.AiSkills.cs", " && report.CreatedAt - report.ReporterCreatedAt >= minimumAge", "", "young accounts' reports counted"),
    ("M172", "Froglet.Registry/RegistryService.AiSkills.cs", " && !owners.Contains(report.ReporterId)", "", "owners' reports counted"),
    ("M173", "Froglet.Registry/RegistryService.AiSkills.cs", "if (Math.Min(accounts, addresses) < AutoQuarantineReports)", "if (accounts < AutoQuarantineReports)", "reports from one address counted as many"),
    ("M174", "Froglet.Registry/RegistryService.AiSkills.cs", "report.CreatedAt > since && ", "", "reports from before a release counted again"),
    ("M175", "Froglet.Registry/RegistryService.AiSkills.cs", "Quarantined = held.Contains((version.Version, skill.Name))", "Quarantined = false", "the index does not say a skill is held"),
    ("M176", "Froglet.Registry/RegistryService.AiSkills.cs", "if (Math.Min(accounts, addresses) < AutoQuarantineReports)\n            return false;", "if (true)\n            return false;", "reports never hold a skill back"),
    ("M177", "Froglet.Registry/RegistryApp.AiSkills.cs", "SecurityHeaders.UseInertPolicy(context);", "", "a skill's text served without the sandbox"),
    ("M182", "Froglet.Registry/Web/WebAuth.cs", "context.Items.ContainsKey(InertKey) ? InertPolicy : ", "", "the sandbox asked for and not given"),
    ("M178", "Froglet.Registry/RegistryApp.AiSkills.cs", 'if (caller is null)\n            {\n                await ApiError(context, 401, "Missing or invalid token: a report', 'if (false)\n            {\n                await ApiError(context, 401, "Missing or invalid token: a report', "reports without an account"),
    ("M179", "Froglet.Registry/Store/Repository.AiSkills.cs", "if (state is not null && Convert.ToInt64(state, System.Globalization.CultureInfo.InvariantCulture) == 0)", "if (false)", "a held skill held again, its owners notified twice"),
    ("M180", "Froglet.Registry/Store/Repository.AiSkills.cs", "WHERE package = @p AND version = @v AND skill = @s AND released_at IS NULL", "WHERE package = @p AND version = @v AND skill = @s", "a released skill released again"),
    ("M181", "Froglet/ProjectSystem/FletDependencyLock.cs", 'Expect(formatVersion >= FormatVersion2, $"aiSkills of \'{name}\' needs lock format {FormatVersion2}");', "", "aiSkills read from a format 1 lock"),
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
        if original.count(old) != 1:
            report.append(f"{name} NOT APPLIED ({original.count(old)} matches) {path}: {what}")
            print(report[-1], flush=True)
            continue
        started = time.time()
        try:
            file.write_text(original.replace(old, new), encoding="utf-8")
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
            route = next((r for r in (AI, NAMES, CORE, RESOLVER) if path.startswith(r[0])), None)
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
    if any(path.startswith((CORE[0], RESOLVER[0], *NAMES[0])) for name, path, *_ in MUTANTS if not wanted or name in wanted):
        run(["dotnet", "build", CORE[1], "-nologo", "-v", "q", "-m:2"])
    (ROOT / "Tests/Froglet.Registry.Tests/mutants-report.txt").write_text("\n".join(report) + "\n", encoding="utf-8")
    survivors = [line for line in report if "SURVIVED" in line or "NOT APPLIED" in line]
    print(f"\n{len(report) - len(survivors)}/{len(report)} killed")
    return 1 if survivors else 0


if __name__ == "__main__":
    sys.exit(main())
