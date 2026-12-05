#!/usr/bin/env python3
"""Hand-made mutants of the platforms code (FROGLET_SPEC.md 15.4): each mutant changes one decision of the
implementation, the platform tests must fail on it ("killed"). A mutant the tests do not notice ("survived") is a
missing test. Rule 6b of LILYFRAME_STATUS.md asks for mutants on security-relevant code: the system files, the
fragment readers and the capability checks are among these.

The mutants run in a detached copy of the repository (under FROG_BUILD_ROOT, ~/build by default), so the working
tree is never touched. Usage, from the repository root:

    python3 -I scripts/platform-mutants.py [--only N[,N...]] [--keep]

Prints one line per mutant and a summary; exits 1 when a mutant survived or the copy does not build.
"""

import os
import shutil
import subprocess
import sys
import time

TESTS = "Tests/Froglet.Tests/Froglet.Tests.csproj"
FILTER = ("FullyQualifiedName~Froglet.Tests.Platform|FullyQualifiedName~Froglet.Tests.ForeignBindingsTests|FullyQualifiedName~Froglet.Tests.FrogSupplyChainTests.PackageCodeStartingPrograms|"
          "FullyQualifiedName~Froglet.Tests.FrogSupplyChainTests.APackageForPhonesOnly|"
          "FullyQualifiedName~Froglet.Tests.FrogSupplyChainTests.PackageCodeReachingTheCamera")

F = "Froglet/"
PLATFORMS = F + "Hosting/FletPlatforms.cs"
READER = F + "ProjectSystem/FletProjectPlatforms.cs"
FILE = F + "Compilation/Platforms/FletPlatformFile.cs"
SELECTION = F + "Compilation/Platforms/FletPlatformSelection.cs"
PASSES = F + "Compilation/Platforms/FletPlatformPassResults.cs"
COMPILATION = F + "Compilation/FletCompilation.cs"
GRAPH = F + "Compilation/SourceModuleGraph.cs"
SYSTEM = F + "ProjectSystem/SystemFiles/FletSystemFiles.cs"
FRAGMENTS = F + "ProjectSystem/SystemFiles/FletSystemFragments.cs"
SCHEMA = F + "ProjectSystem/FletAppSettingsSchema.cs"
DEVICE = F + "ProjectSystem/FletDeviceCapabilities.cs"

# (file, text, replacement, what it breaks). Each text occurs exactly once in its file.
MUTANTS = [
    (PLATFORMS, '[Desktop] = (FamilyLevel, new FletPlatformSet(0b000111))',
     '[Desktop] = (FamilyLevel, new FletPlatformSet(0b000011))', "desktop forgets linux"),
    (PLATFORMS, '[Unix] = (FamilyLevel, new FletPlatformSet(0b011110))',
     '[Unix] = (FamilyLevel, new FletPlatformSet(0b001110))', "unix forgets ios"),
    (PLATFORMS, '[Apple] = (FamilyLevel, new FletPlatformSet(0b010010))',
     '[Apple] = (FamilyLevel, new FletPlatformSet(0b010110))', "apple takes linux"),
    (PLATFORMS, "public static bool IsMorePrecise(FletPlatformSet a, FletPlatformSet b) => b.ContainsAll(a) && a != b;",
     "public static bool IsMorePrecise(FletPlatformSet a, FletPlatformSet b) => b.ContainsAll(a);",
     "a set is more precise than itself"),
    (PLATFORMS, "return all.Where(candidate => !all.Any(other => IsMorePrecise(coverSet(other), coverSet(candidate)))).ToList();",
     "return all;", "every candidate is the most precise"),
    (PLATFORMS, "if (best.IsEmpty || set.Count < best.Count || (set.Count == best.Count && set.Mask < best.Mask))",
     "if (best.IsEmpty || set.Count > best.Count)", "an annotation covers through its least precise name"),
    (PLATFORMS, "best = Math.Max(best, Level(name));", "best = Math.Min(best, Level(name));",
     "the cover level is the lowest"),
    (PLATFORMS, 'string.Equals(platform, "web", StringComparison.Ordinal) ? FletBuildTarget.Web',
     'string.Equals(platform, "ios", StringComparison.Ordinal) ? FletBuildTarget.Web', "web is native"),
    (READER, "(otherSet == set && other > index)", "(otherSet == set)", "a repeated name is not redundant"),
    (READER, "if (reason is null && targeted is { } set && set.Overlaps(device.ReasonShownOn))",
     "if (reason is null && targeted is { } set && !set.Overlaps(device.ReasonShownOn))", "FLET4204 inverted"),
    (READER, "line[index + 1] is '\"' or '\\\\'", "line[index + 1] is '\\\\'", "an escaped quote ends the word"),
    (READER, "if (!schema.Repeatable && !seen.Add((owner.Text, key.Text)))", "if (false)", "no FLET4212"),
    (READER, 'if (rest.Count == 1 && rest[0] is { Text: "off", Quoted: false })', "if (false)",
     "capability off withdraws nothing"),
    (READER, "if (index != 0 || word.Text.Trim().Length == 0)", "if (word.Text.Trim().Length == 0)",
     "a late reason is accepted"),
    (SCHEMA, 'new("android", "min-os", null, ApiLevel, 1, 1, false, "30"),',
     'new("android", "min-os", null, AnyText, 1, 1, false, "30"),', "any Android API level"),
    (DEVICE, 'new("photos-add", "the photo library, to add pictures only", [], null, IosOnly, true, false),',
     'new("photos-add", "the photo library, to add pictures only", [], null, Apple, true, false),',
     "photos-add needs a reason on macOS"),
    (FILE, "if (SetOf(other, platform) == chosenSet)\n                    rival ??= other;\n                else\n                    ambiguous ??= other;",
     "if (SetOf(other, platform) != chosenSet)\n                    rival ??= other;\n                else\n                    ambiguous ??= other;",
     "FLET4124 and FLET4128 swapped"),
    (FILE, "return group.Base is { } baseMember && (!baseMember.IsAbstract || baseMember.HasBody) ? baseMember : null;",
     "return group.Base;", "an abstract base is chosen"),
    (FILE, "if (opener + 1 < firstBreak && closer > lastBreak)", "if (opener < firstBreak && closer >= lastBreak)",
     "the comment swallows a line break it cannot hold"),
    (FILE, "FletPlatformSet uncovered = reached.Except(named);", "FletPlatformSet uncovered = reached.Except(reached);",
     "no FLET4140"),
    (FILE, "FletPlatformSet twice = set.Intersect(named).Intersect(reached);",
     "FletPlatformSet twice = set.Intersect(FletPlatformSet.Empty);", "no FLET4141"),
    (FILE, "if (ReferenceEquals(reference, variant) || reference.Signature == variant.Signature)",
     "if (true)", "no FLET4125"),
    (FILE, "childContext.Intersect(armSet)", "childContext", "a nested when is checked where no program reaches it"),
    # Equivalent mutants left out: skipping a when inside a removed region (its blanks merge into the region's), and
    # keeping the chosen variant's @platform (lowering drops a built-in annotation).
    (FILE, "return when.Arms.FirstOrDefault(arm => arm.Wildcard is not null);", "return null;",
     "'_' covers nothing"),
    (SELECTION, "diagnostic.Position.Column < firstColumn[(diagnostic.FilePath, diagnostic.Position.Line)]);", "true);",
     "the consequences of an absent declaration stay"),
    (SELECTION, "return _brokenContracts.TryGetValue(candidate, out string? contract) ? contract : candidate;",
     "return candidate;", "a broken file cascades"),
    (SELECTION, "if (_missing.Contains(name))\n                continue;", "", "uses of a missing implementation stay"),
    (SELECTION, "if (platforms.IsEmpty || platforms.ContainsAll(targeted))", "if (platforms.IsEmpty)",
     "every diagnostic names its platforms"),
    (SELECTION, "if (wanted.Signature != signature)", "if (false)", "no FLET4120 for a signature"),
    (SELECTION, "if (available.Contains(Platform))\n            return true;", "return true;",
     "native modules exist everywhere"),
    (SELECTION, "CoveringNames(Platform).Where(name => File.Exists(stem + \".\" + name + \".flet\")),\n            name => FletPlatforms.Expand(name));",
     "CoveringNames(Platform).Reverse().Where(name => File.Exists(stem + \".\" + name + \".flet\")),\n            name => FletPlatformSet.All);",
     "the most general file wins"),
    (COMPILATION, "if (platforms.Targeted is { } listed && !listed.Contains(compilationPlatform))",
     "if (platforms.Targeted is { } listed && listed.IsEmpty && !listed.Contains(compilationPlatform))", "no FLET4103"),
    (COMPILATION, "string[] order = [compilationPlatform, .. targeted.Names.Where(name => name != compilationPlatform)];",
     "string[] order = [compilationPlatform];", "only the compilation platform is checked"),
    (PASSES, "if (type == first)\n                        continue;", "continue;", "no FLET1299 across arms"),
    (PASSES, ".Where(use => !requested.Contains(use.Capability))", ".Where(use => false)", "no FLET4202"),
    (PASSES, "if (literal is not null && requested.Contains(literal))", "if (true)", "no FLET4205"),
    (GRAPH, "if (_platforms is not null && !_platforms.IsAvailable(nativeInfo!, alias))", "if (false)",
     "an absent native module is included"),
    (GRAPH, "if (_platforms is not null && target.Manifest.Platforms.Targeted is { } works && !works.Contains(_platforms.Platform))",
     "if (false && target.Manifest.Platforms.Targeted is { } works)", "a package's platforms line is ignored"),
    (SYSTEM, "if (!request.Options.Contains(\"approximate\"))\n                        Permission(\"ACCESS_FINE_LOCATION\");",
     "Permission(\"ACCESS_FINE_LOCATION\");", "approximate location asks for the fine one"),
    (SYSTEM, 'new XAttribute("version", "6.0.0.0"),', 'new XAttribute("version", "5.0.0.0"),', "no Common Controls 6"),
    (SYSTEM, 'if (platform != "web" && identity.Id is null)', "if (false)", "no FLET4214"),
    (SYSTEM, 'plist.Set("NSCameraUsageDescription", reason);', "", "no camera usage description"),
    (FRAGMENTS, "if (permission is not null && needed.Contains(permission))", "if (false)", "no FLET4223"),
    (FRAGMENTS, "DtdProcessing = DtdProcessing.Ignore,", "DtdProcessing = DtdProcessing.Parse,", "DTDs are expanded"),
    (FRAGMENTS, "if (depth > MaxPlistDepth)\n            throw", "if (depth > MaxPlistDepth * 100)\n            throw",
     "plist depth unbounded"),
    (FRAGMENTS, "if (content.Length > MaxFragmentCharacters)", "if (false)", "fragment size unbounded"),
    (SELECTION, "if (best.Count > 1)\n                ambiguous =", "if (false)\n                ambiguous =",
     "two files equally covering a platform are not ambiguous"),
    (SELECTION, "alias ?? info.Name", "info.Name", "an absent module's alias is unknown"),
    (F + "Hosting/FletHostBuilder.cs", "(names.Length == 0 || names.Any(name => !FletPlatforms.IsName(name)))", "false",
     "a module's platforms are not checked"),
    (DEVICE, 'new("process", "the system\'s programs, started by std.process", [], null, FletPlatformSet.Empty, true, false)',
     'new("processes", "the system\'s programs, started by std.process", [], null, FletPlatformSet.Empty, true, false)',
     "process is no capability"),
    (F + "StandardLibrary/Process/StandardProcessModule.cs", "bool exited = process.WaitForExit(_options.Timeout);",
     "bool exited = process.WaitForExit(TimeSpan.FromSeconds(30));", "a program's time is unbounded"),
    (F + "StandardLibrary/Process/StandardProcessModule.cs", "if (_text.Length + read > _limit)", "if (false)",
     "a program's output is unbounded"),
    (F + "StandardLibrary/Process/StandardProcessModule.cs", "if (outcome.ExitCode != 0)\n        {", "if (false)\n        {",
     "output() hides a failure"),
    (F + "StandardLibrary/Process/StandardProcessModule.cs", 'Platforms: "windows, macos, linux, android");',
     'Platforms: "native");', "std.process exists on iOS"),
    # The generated glue (FROGLET_SPEC.md 15.4.15): a trust boundary, run on a real JVM by ForeignBindingsTests.
    (F + "Compilation/Foreign/FletForeignBindings.cs", "if (!(*env)->ExceptionCheck(env))\n                    return 0;",
     "return 0;", "a Java exception is never seen"),
    (F + "Compilation/Foreign/FletForeignBindings.cs", "if ((*env)->PushLocalFrame(env, 16) != 0) {",
     "if (0) {", "no local frame per call (PushLocalFrame removed, PopLocalFrame left unbalanced)"),
    (F + "Compilation/Foreign/FletForeignBindings.cs", "                if (attached)\n                    (*fletkt_vm)->DetachCurrentThread(fletkt_vm);\n            }",
     "            }", "an attached thread is never detached"),
    (F + "Compilation/Foreign/FletForeignBindings.cs", "if ((next & 0xC0u) != 0x80u) { free(units); return NULL; }",
     "", "a broken UTF-8 sequence crosses"),
    (F + "Compilation/Foreign/FletForeignBindings.cs", "if (j_result == NULL)\\n            fletforeign_set_error",
     "if (0)\\n            fletforeign_set_error", "a null String result is not reported"),
    (F + "Compilation/Foreign/FletForeignBindings.cs", "if (!fletkt_ready) {", "if (0) {", "a call before init reaches the JVM"),
    (F + "Compilation/Foreign/FletForeignBindings.cs", '            text.Append("    static final Signature")',
     '            if (index < 0) text.Append("    static final Signature")',
     "the static check names no function (an instance method passes)"),
    (F + "Compilation/C/CFunctionEmitter.cs", 'afterCall.Insert(0, "fletforeign_raise(status);");', "",
     "a foreign error never reaches the Froglet program"),
    (F + "Compilation/C/FletCCompiler.cs", "Externs.Where(declaration => declaration.ForeignLanguage is null)",
     "Externs.Where(declaration => true)", "a foreign class is linked as a library"),
    (F + "Compilation/BytecodeCompiler.Externs.cs", "!Foreign.FletForeignLanguages.PlatformsOf(foreignLanguage).Contains(selected))",
     "false)", "a Kotlin function in another program than android's"),
    (F + "Compilation/Foreign/FletForeignLanguages.cs", "FletExternScalar.Void => asResult,\n            _ => false",
     "FletExternScalar.Void => asResult,\n            _ => true", "any type crosses to Kotlin or Swift"),
    # Found by building the glue with the real toolchains (Swift 6.4 on Linux, NDK r30): ForeignBindingsTests.Toolchains.
    (F + "Compilation/Foreign/FletForeignBindings.cs",
     "if (functions.Any(function => function.Parameters.Any(type => type.Scalar == FletExternScalar.String)))",
     "if (true)", "the JNI string helpers are emitted where nothing uses them (-Werror)"),
    (F + "Compilation/Foreign/FletForeignBindings.cs", "        text.Append(binding);\n", "",
     "the Swift shim calls a function it never bound"),
    (F + "Compilation/Foreign/FletForeignBindings.cs", '$"    let function: ({string.Join(", ", types)}) throws -> "',
     '$"    let function: ({string.Join(", ", types)}) -> "', "the Swift binding cannot take a throwing function"),
    (FRAGMENTS, "if (isFolder ? !folders.Contains(name, StringComparer.Ordinal) : !files.Contains(name, StringComparer.Ordinal))",
     "if (false)", "no FLET4220"),
]


def run(arguments, cwd, timeout):
    started = time.time()
    try:
        result = subprocess.run(arguments, cwd=cwd, capture_output=True, text=True, timeout=timeout)
        return result.returncode, result.stdout + result.stderr, time.time() - started
    except subprocess.TimeoutExpired:
        return -1, "timeout", time.time() - started


def main():
    keep = "--keep" in sys.argv
    only = None
    if "--only" in sys.argv:
        only = {int(value) for value in sys.argv[sys.argv.index("--only") + 1].split(",")}
    source = os.getcwd()
    if not os.path.exists(os.path.join(source, "Froglet.sln")):
        print("run from the repository root (Froglet.sln)")
        return 2
    root = os.environ.get("FROG_BUILD_ROOT", os.path.expanduser("~/build"))
    copy = os.path.join(root, "platform-mutants")
    if os.path.exists(copy):
        shutil.rmtree(copy)
    shutil.copytree(source, copy, ignore=shutil.ignore_patterns("bin", "obj", ".git", "node_modules", "TestResults"))

    build = ["nice", "-n", "10", "dotnet", "build", TESTS, "-c", "Debug", "-m:2", "-nologo", "-v", "q"]
    test = ["nice", "-n", "10", "dotnet", "test", TESTS, "--no-build", "--filter", FILTER]
    code, output, _ = run(build, copy, 1800)
    if code != 0:
        print("the copy does not build:\n" + output[-3000:])
        return 1
    code, output, _ = run(test, copy, 900)
    if code != 0:
        print("the platform tests fail before any mutant:\n" + output[-3000:])
        return 1

    survived = 0
    for number, (path, text, replacement, what) in enumerate(MUTANTS, start=1):
        if only is not None and number not in only:
            continue
        file = os.path.join(copy, path)
        with open(file, encoding="utf-8") as handle:
            original = handle.read()
        if original.count(text) != 1:
            print(f"{number:2} MISSING  {path}: {what} (the text occurs {original.count(text)} times)")
            survived += 1
            continue
        with open(file, "w", encoding="utf-8") as handle:
            handle.write(original.replace(text, replacement, 1))
        try:
            code, output, seconds = run(build, copy, 1800)
            if code != 0:
                verdict = "unviable"
            else:
                code, output, more = run(test, copy, 900)
                seconds += more
                verdict = "killed" if code != 0 else "SURVIVED"
                if code == 0:
                    survived += 1
            print(f"{number:2} {verdict:8} {seconds:5.0f} s  {path.split('/')[-1]}: {what}", flush=True)
        finally:
            with open(file, "w", encoding="utf-8") as handle:
                handle.write(original)
    if not keep:
        shutil.rmtree(copy, ignore_errors=True)
    print(f"{len(MUTANTS) if only is None else len(only)} mutants, {survived} survived")
    return 1 if survived else 0


if __name__ == "__main__":
    sys.exit(main())
