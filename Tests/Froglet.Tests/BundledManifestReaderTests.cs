using Froglet.ProjectSystem;
using Froglet.ProjectSystem.Bundled;
using Xunit;

namespace Froglet.Tests;

/// <summary>The manifest of a bundled package (Docs/DESIGN-BUNDLED-PACKAGES.md §3), rule by rule.</summary>
public sealed class BundledManifestReaderTests
{
    private static readonly string Valid = """
        // A comment before the block.
        project std.sample {
            bundled
            description = "A sample"
            license     = "Froglet"
            keywords      sample, two-words
            capabilities  process, net
            platforms     windows, linux
            modules       std.sample, std.sample.extra
            internal      nativesample
            implementation {
                module    = "Froglet.Sample.SampleModule"
                generated = ["Froglet.Sample.A", "Froglet.Sample.B"]
            }
        }
        """.ReplaceLineEndings("\n");

    // Aliases are older paths of a package's one module.
    private static readonly string Aliased = Valid.Replace(
        "modules       std.sample, std.sample.extra", "modules       std.sample\n    aliases       sample");

    private static FletBundledPackage? Read(string text, out List<string> errors, string folder = "std.sample",
        IReadOnlyList<string>? files = null)
    {
        errors = [];
        return FletBundledManifestReader.Read(folder, text, files ?? ["project.pad"], errors);
    }

    private static void AssertRefused(string text, string fragment, string folder = "std.sample")
    {
        FletBundledPackage? package = Read(text, out List<string> errors, folder);
        Assert.Null(package);
        Assert.Contains(errors, error => error.Contains(fragment, StringComparison.Ordinal));
        Assert.All(errors, error => Assert.StartsWith(folder + "/project.pad", error, StringComparison.Ordinal));
    }

    private static string WithLine(string line) => Valid.Replace("    bundled\n", "    bundled\n    " + line + "\n");

    [Fact]
    public void A_full_manifest_is_read_into_its_package()
    {
        FletBundledPackage? package = Read(Valid, out List<string> errors, files: ["z.md", "project.pad", "a/b.flet"]);

        Assert.Empty(errors);
        Assert.NotNull(package);
        Assert.Equal("std.sample", package.Name);
        Assert.Equal("std", package.Owner);
        Assert.Equal(FletBundledPackageKind.Library, package.Kind);
        Assert.Equal("A sample", package.Description);
        Assert.Equal("Froglet", package.License);
        Assert.Equal(["sample", "two-words"], package.Keywords);
        Assert.Equal(["net", "process"], package.Capabilities);
        Assert.Equal(["windows", "linux"], package.Platforms);
        Assert.Equal(["std.sample", "std.sample.extra"], package.Modules);
        Assert.Equal(["nativesample"], package.InternalModules);
        Assert.Empty(package.Aliases);
        Assert.Equal(["Froglet.Sample.SampleModule"], package.TypesFor(FletBundledRoles.Module));
        Assert.Equal(["Froglet.Sample.A", "Froglet.Sample.B"], package.TypesFor(FletBundledRoles.Generated));
        Assert.Empty(package.TypesFor(FletBundledRoles.Provider));
        Assert.Equal(["a/b.flet", "project.pad", "z.md"], package.Files);
        Assert.Equal("std.sample", package.ToString());
    }

    [Theory]
    [InlineData("std.sample", true)]
    [InlineData("std.sample.extra", true)]
    [InlineData("nativesample", true)]
    [InlineData("sample", false)]
    [InlineData("std", false)]
    [InlineData("std.other", false)]
    [InlineData("Sample", false)]
    public void A_package_claims_its_modules_internal_modules_and_aliases(string module, bool claimed)
    {
        FletBundledPackage package = Read(Valid, out _)!;
        Assert.Equal(claimed, package.Claims(module));
    }

    [Fact]
    public void The_list_form_of_a_names_key_is_read_too()
    {
        FletBundledPackage? package = Read(Valid.Replace("modules       std.sample, std.sample.extra",
            "modules = [\"std.sample\", \"std.sample.extra\"]"), out List<string> errors);
        Assert.Empty(errors);
        Assert.Equal(["std.sample", "std.sample.extra"], package!.Modules);
    }

    [Theory]
    [InlineData("syntax", FletBundledPackageKind.Syntax)]
    [InlineData("feature", FletBundledPackageKind.Feature)]
    [InlineData("library", FletBundledPackageKind.Library)]
    public void The_kind_is_one_word(string word, FletBundledPackageKind kind)
    {
        FletBundledPackage? package = Read(WithLine("kind " + word), out List<string> errors);
        Assert.Empty(errors);
        Assert.Equal(kind, package!.Kind);
    }

    [Fact]
    public void A_syntax_or_a_feature_may_list_no_module()
    {
        string text = """
            project froglet.sample {
                bundled
                kind feature
                description = "Handlers"
                license = "Froglet"
                implementation { lowering = "Froglet.Sample.Handler" }
            }
            """;
        FletBundledPackage? package = Read(text, out List<string> errors, "froglet.sample");
        Assert.Empty(errors);
        Assert.Equal("froglet", package!.Owner);
        Assert.Empty(package.Modules);
        Assert.Equal(["Froglet.Sample.Handler"], package.TypesFor(FletBundledRoles.Lowering));
    }

    [Fact]
    public void A_line_manifest_is_refused() =>
        AssertRefused("name std.sample\nversion 1.0.0\n", "a bundled manifest is a project block");

    [Fact]
    public void A_syntax_error_of_the_block_is_reported_with_its_code() =>
        AssertRefused("project std.sample {\n    description = \n}\n", "FLET152");

    [Fact]
    public void A_project_without_a_name_is_refused() =>
        AssertRefused(Valid.Replace("project std.sample {", "project {"), "a bundled package has a name");

    [Theory]
    [InlineData("sample", "is not a package name")]
    [InlineData("std.sample.more", "is not a package name")]
    [InlineData("std.Sample", "is not a package name")]
    [InlineData("alice.sample", "only std and froglet own")]
    public void A_name_outside_std_and_froglet_or_not_owner_dot_name_is_refused(string name, string fragment) =>
        AssertRefused(Valid.Replace("project std.sample {", "project " + name + " {"), fragment, name);

    [Fact]
    public void The_name_must_be_the_folder() =>
        AssertRefused(Valid, "must live in the folder Bundled/std.sample, not Bundled/std.other", "std.other");

    [Theory]
    [InlineData("version = \"1.0.0\"", "'version' is refused here: a bundled package's version is the toolchain's")]
    [InlineData("froglet = \"0.1\"", "'froglet' is refused here")]
    [InlineData("dependencies { json = \"^1.0.0\" }", "'dependencies' is refused here")]
    [InlineData("native sqlite3", "'native' is refused here")]
    [InlineData("startup \"x.flet\"", "'startup' is refused here")]
    [InlineData("upstream { url = \"x\" }", "'upstream' is refused here")]
    [InlineData("registry = \"http://x\"", "'registry' is refused here")]
    [InlineData("include std", "'include' is refused here")]
    [InlineData("features { x = \"y\" }", "'features' is refused here")]
    [InlineData("forbid net", "'forbid' is refused here")]
    [InlineData("colour = \"green\"", "'colour' is not a key of a bundled manifest")]
    [InlineData("description = \"Twice\"", "'description' is written twice")]
    [InlineData("kind", "kind needs at least one word")]
    [InlineData("kind = \"syntax\"", "kind is written as a statement")]
    [InlineData("kind syntax, feature", "kind takes one word")]
    [InlineData("kind plugin", "'plugin' is not a kind")]
    [InlineData("keywords Upper", "'Upper': a keyword is")]
    [InlineData("keywords x_y", "'x_y': a keyword is")]
    [InlineData("platforms Windows", "'Windows': a platform is a lowercase word")]
    public void A_wrong_or_refused_key_is_reported(string line, string fragment) =>
        AssertRefused(WithLine(line), fragment);

    [Theory]
    [InlineData("version", "a bundled package's version is the toolchain's")]
    [InlineData("froglet", "a bundled package always matches the toolchain that ships it")]
    [InlineData("dependencies", "a bundled package depends on nothing it does not ship with")]
    [InlineData("native", "a bundled package's native code is the toolchain's (name it in implementation)")]
    [InlineData("startup", "a bundled package runs no startup code")]
    [InlineData("upstream", "a bundled package has no upstream")]
    [InlineData("registry", "a bundled package comes from no registry")]
    [InlineData("include", "a bundled package's modules are listed with modules")]
    [InlineData("features", "a bundled package declares no language feature")]
    [InlineData("forbid", "forbid belongs to the project that uses packages")]
    public void A_refused_key_says_why_and_nothing_else(string key, string reason)
    {
        // Written as a statement, which no refused key is read as: anything past the refusal would add an error.
        Assert.Null(Read(WithLine(key + " x"), out List<string> errors));
        Assert.Equal($"std.sample/project.pad:4: '{key}' is refused here: {reason}.", Assert.Single(errors));
    }

    [Fact]
    public void A_key_written_twice_is_read_once()
    {
        Assert.Null(Read(Valid.Replace("    implementation", "    kind nope\n    kind other\n    implementation"),
            out List<string> errors));
        Assert.Equal(2, errors.Count);
        Assert.Contains(errors, error => error.EndsWith("'nope' is not a kind: library, syntax or feature.", StringComparison.Ordinal));
        Assert.Contains(errors, error => error.EndsWith("'kind' is written twice.", StringComparison.Ordinal));
    }

    [Fact]
    public void An_unknown_capability_lists_the_known_ones() =>
        Assert.EndsWith(
            "'teleport': not a capability (" + string.Join(", ", FletCapabilities.All) + ").",
            Assert.Single(ReadErrors(Valid.Replace("capabilities  process, net", "capabilities  teleport"))));

    [Fact]
    public void An_unknown_role_lists_the_roles_and_is_not_read() =>
        Assert.EndsWith(
            "'plugin' is not a role: " + string.Join(", ", FletBundledRoles.All) + ".",
            Assert.Single(ReadErrors(WithImplementation("implementation { module = \"A.B\"\n plugin A.B }"))));

    [Fact]
    public void A_role_written_twice_is_read_once() =>
        Assert.EndsWith(
            "the role 'module' is written twice: give a list.",
            Assert.Single(ReadErrors(WithImplementation("implementation { module = \"A.B\"\n module = 5 }"))));

    [Fact]
    public void A_parse_error_is_the_only_error()
    {
        // No 'bundled' line and a broken block: the reader stops at what the parser reported.
        List<string> errors = ReadErrors("project std.sample {\n    description = \n}\n");
        Assert.NotEmpty(errors);
        Assert.All(errors, error => Assert.Contains(": FLET", error, StringComparison.Ordinal));
    }

    [Fact]
    public void Null_arguments_are_refused()
    {
        List<string> errors = [];
        Assert.Throws<ArgumentNullException>(() => FletBundledManifestReader.Read(null!, Valid, ["project.pad"], errors));
        Assert.Throws<ArgumentNullException>(() => FletBundledManifestReader.Read("std.sample", null!, ["project.pad"], errors));
        Assert.Throws<ArgumentNullException>(() => FletBundledManifestReader.Read("std.sample", "not a block", null!, errors));
        Assert.Throws<ArgumentNullException>(() => FletBundledManifestReader.Read("std.sample", Valid, ["project.pad"], null!));
        Assert.Empty(errors);
    }

    [Theory]
    [InlineData("a")]
    [InlineData("z")]
    [InlineData("a0")]
    [InlineData("a9")]
    [InlineData("az-09")]
    [InlineData("m-n")]
    public void Keywords_are_lowercase_letters_digits_and_dashes(string keyword) =>
        Assert.Equal([keyword], Read(Valid.Replace("keywords      sample, two-words", "keywords      " + keyword), out _)!.Keywords);

    [Theory]
    [InlineData("\"0a\"")]
    [InlineData("\"9\"")]
    [InlineData("\"-a\"")]
    [InlineData("\"`a\"")]
    [InlineData("\"{a\"")]
    [InlineData("\"a{\"")]
    [InlineData("\"a`\"")]
    [InlineData("\"a/\"")]
    [InlineData("\"a:\"")]
    [InlineData("\"\"")]
    public void Other_keywords_are_refused(string keyword) =>
        AssertRefused(Valid.Replace("keywords      sample, two-words", "keywords = [" + keyword + "]"), "a keyword is");

    [Fact]
    public void A_keyword_has_a_length_limit()
    {
        string longest = new('k', FletBundledManifestReader.MaxSegmentLength);
        Assert.NotNull(Read(Valid.Replace("keywords      sample, two-words", "keywords      " + longest), out _));
        AssertRefused(Valid.Replace("keywords      sample, two-words", "keywords      " + longest + "k"), "a keyword is");
    }

    [Theory]
    [InlineData("a0")]
    [InlineData("a9")]
    [InlineData("z_0")]
    public void Segments_take_every_digit(string text) =>
        Assert.True(FletBundledManifestReader.IsSegment(text));

    private static List<string> ReadErrors(string text)
    {
        Assert.Null(Read(text, out List<string> errors));
        return errors;
    }

    private static string WithImplementation(string block) =>
        Valid[..Valid.IndexOf("    implementation", StringComparison.Ordinal)] + "    " + block + "\n}\n";

    [Fact]
    public void Bundled_takes_nothing() =>
        AssertRefused(Valid.Replace("    bundled\n", "    bundled yes\n"), "bundled takes nothing after it");

    [Fact]
    public void Bundled_must_be_said() =>
        AssertRefused(Valid.Replace("    bundled\n", ""), "add the line 'bundled'");

    [Fact]
    public void A_description_is_required() =>
        AssertRefused(Valid.Replace("    description = \"A sample\"\n", ""), "a bundled package has a description");

    [Fact]
    public void A_description_is_not_empty() =>
        AssertRefused(Valid.Replace("\"A sample\"", "\"  \""), "description is not empty");

    [Fact]
    public void A_description_is_a_string() =>
        AssertRefused(Valid.Replace("\"A sample\"", "42"), "description = \"text\"");

    [Fact]
    public void A_license_is_required() =>
        AssertRefused(Valid.Replace("    license     = \"Froglet\"\n", ""), "a bundled package has a license");

    [Fact]
    public void A_license_is_a_property() =>
        AssertRefused(Valid.Replace("license     = \"Froglet\"", "license Froglet"), "license = \"text\"");

    [Fact]
    public void A_library_lists_its_modules() =>
        AssertRefused(Valid.Replace("    modules       std.sample, std.sample.extra\n", ""), "a library lists the modules");

    [Fact]
    public void Implementation_is_required()
    {
        string text = Valid[..Valid.IndexOf("    implementation", StringComparison.Ordinal)] + "}\n";
        AssertRefused(text, "names the C# types behind it");
    }

    [Theory]
    [InlineData("capabilities teleport", "'teleport': not a capability")]
    [InlineData("capabilities net, net", "'net' is listed twice")]
    [InlineData("capabilities", "capabilities needs at least one word")]
    [InlineData("capabilities = \"net\"", "capabilities a, b (or capabilities = [\"a\", \"b\"])")]
    [InlineData("capabilities { net = \"x\" }", "capabilities a, b")]
    [InlineData("capabilities = [42]", "'42': not a capability")]
    public void Capabilities_are_known_names_listed_once(string replacement, string fragment) =>
        AssertRefused(Valid.Replace("capabilities  process, net", replacement), fragment);

    [Theory]
    [InlineData("modules \"std..sample\"", "a module path is lowercase words")]
    [InlineData("modules Std.sample", "'Std.sample': a module path")]
    [InlineData("modules std.sample, std.sample", "'std.sample' is listed twice")]
    public void Modules_are_module_paths(string replacement, string fragment) =>
        AssertRefused(Valid.Replace("modules       std.sample, std.sample.extra", replacement), fragment);

    [Fact]
    public void Internal_modules_are_module_paths() =>
        AssertRefused(Valid.Replace("internal      nativesample", "internal      Native"), "'Native': a module path");

    [Fact]
    public void Aliases_are_module_paths() =>
        AssertRefused(Aliased.Replace("aliases       sample", "aliases       \"sample.\""), "a module path is lowercase");

    [Fact]
    public void An_alias_stands_for_the_one_module_of_its_package()
    {
        FletBundledPackage? package = Read(Aliased, out List<string> errors);
        Assert.Empty(errors);
        Assert.Equal(["std.sample"], package!.Modules);
        Assert.Equal(["sample"], package.Aliases);
        Assert.True(package.Claims("sample"));
    }

    [Fact]
    public void Aliases_of_a_package_with_two_modules_are_refused() =>
        AssertRefused(
            Aliased.Replace("modules       std.sample\n", "modules       std.sample, std.sample.extra\n"),
            "list exactly one module");

    [Fact]
    public void Aliases_of_a_package_without_modules_are_refused() =>
        AssertRefused(Aliased.Replace("    modules       std.sample\n", "    kind          feature\n"), "list exactly one module");

    [Fact]
    public void A_module_listed_as_internal_too_is_refused() =>
        AssertRefused(Valid.Replace("internal      nativesample", "internal      std.sample.extra"),
            "the module 'std.sample.extra' is listed twice");

    [Fact]
    public void A_module_listed_in_two_fields_is_refused() =>
        AssertRefused(Aliased.Replace("aliases       sample", "aliases       std.sample"), "the module 'std.sample' is listed twice");

    [Theory]
    [InlineData("implementation = \"x\"", "implementation is a block")]
    [InlineData("implementation extra { module = \"A.B\" }", "implementation is a block")]
    [InlineData("implementation { plugin = \"A.B\" }", "'plugin' is not a role")]
    [InlineData("implementation { module = \"A.B\"\n module = \"A.C\" }", "the role 'module' is written twice")]
    [InlineData("implementation { module A.B }", "module = \"Namespace.Type\", or a list of them")]
    [InlineData("implementation { module = A.B }", "module names a C# type in quotes")]
    [InlineData("implementation { module = \"A..B\" }", "module names a C# type in quotes")]
    [InlineData("implementation { module = \"A.9B\" }", "module names a C# type in quotes")]
    [InlineData("implementation { module = \"A.B-C\" }", "module names a C# type in quotes")]
    [InlineData("implementation { module = \"\" }", "module names a C# type in quotes")]
    [InlineData("implementation { module = [\"A.B\", \"A.B\"] }", "'A.B' is listed twice")]
    [InlineData("implementation { module = [] }", "module names at least one type")]
    public void Implementation_names_types_by_role(string block, string fragment)
    {
        int start = Valid.IndexOf("    implementation", StringComparison.Ordinal);
        AssertRefused(Valid[..start] + "    " + block + "\n}\n", fragment);
    }

    [Theory]
    [InlineData("Froglet.Sample.Type", true)]
    [InlineData("_Private.Type2", true)]
    [InlineData("Type", true)]
    [InlineData("", false)]
    [InlineData(".Type", false)]
    [InlineData("Type.", false)]
    [InlineData("1Type", false)]
    [InlineData("Ty pe", false)]
    [InlineData("Ty-pe", false)]
    [InlineData("Generic`1", false)]
    public void Type_names_are_identifiers_joined_by_dots(string text, bool valid) =>
        Assert.Equal(valid, FletBundledManifestReader.IsTypeName(text));

    [Fact]
    public void A_type_name_has_a_length_limit()
    {
        Assert.True(FletBundledManifestReader.IsTypeName(new string('a', FletBundledManifestReader.MaxTypeNameLength)));
        Assert.False(FletBundledManifestReader.IsTypeName(new string('a', FletBundledManifestReader.MaxTypeNameLength + 1)));
    }

    [Theory]
    [InlineData("std", true)]
    [InlineData("a", true)]
    [InlineData("a_b9", true)]
    [InlineData("z", true)]
    [InlineData("", false)]
    [InlineData("9a", false)]
    [InlineData("_a", false)]
    [InlineData("aB", false)]
    [InlineData("a-b", false)]
    [InlineData("{", false)]
    [InlineData("`", false)]
    [InlineData("a/", false)]
    [InlineData("a:", false)]
    [InlineData("a`", false)]
    [InlineData("a{", false)]
    public void Segments_are_lowercase_words(string text, bool valid) =>
        Assert.Equal(valid, FletBundledManifestReader.IsSegment(text));

    [Fact]
    public void A_segment_has_a_length_limit()
    {
        Assert.True(FletBundledManifestReader.IsSegment(new string('a', FletBundledManifestReader.MaxSegmentLength)));
        Assert.False(FletBundledManifestReader.IsSegment(new string('a', FletBundledManifestReader.MaxSegmentLength + 1)));
    }

    [Theory]
    [InlineData("std", true)]
    [InlineData("std.dom.events", true)]
    [InlineData("", false)]
    [InlineData("std.", false)]
    [InlineData(".std", false)]
    public void Module_names_are_segments_joined_by_dots(string text, bool valid) =>
        Assert.Equal(valid, FletBundledManifestReader.IsModuleName(text));

    [Fact]
    public void Every_error_is_reported_with_its_line()
    {
        string text = "project std.sample {\n    bundled\n    version = \"1\"\n    colour = \"x\"\n}\n";
        Assert.Null(Read(text, out List<string> errors));
        Assert.Contains("std.sample/project.pad:3: 'version' is refused here: a bundled package's version is the toolchain's.", errors);
        Assert.Contains("std.sample/project.pad:4: 'colour' is not a key of a bundled manifest.", errors);
        Assert.Contains(errors, error => error.StartsWith("std.sample/project.pad:1: a bundled package has a description", StringComparison.Ordinal));
        Assert.Contains(errors, error => error.StartsWith("std.sample/project.pad:1: a bundled package has a license", StringComparison.Ordinal));
    }

    [Fact]
    public void Errors_already_in_the_list_are_kept_and_do_not_fail_a_valid_manifest()
    {
        List<string> errors = ["an earlier error"];
        FletBundledPackage? package = FletBundledManifestReader.Read("std.sample", Valid, ["project.pad"], errors);
        Assert.NotNull(package);
        Assert.Equal(["an earlier error"], errors);
    }

    [Fact]
    public void Owners_are_std_and_froglet() =>
        Assert.Equal(["std", "froglet"], FletBundledManifestReader.Owners);

    [Fact]
    public void Refusals_of_names()
    {
        Assert.Null(FletBundledManifestReader.NameRefusal("std.dom"));
        Assert.Null(FletBundledManifestReader.NameRefusal("froglet.fletx"));
        Assert.NotNull(FletBundledManifestReader.NameRefusal("std"));
        Assert.NotNull(FletBundledManifestReader.NameRefusal(".dom"));
        Assert.NotNull(FletBundledManifestReader.NameRefusal("std."));
        Assert.NotNull(FletBundledManifestReader.NameRefusal("frogengine.gpu"));
    }

    [Fact]
    public void Capabilities_are_kept_in_documented_order() =>
        Assert.Equal(FletCapabilities.Normalize(["process", "net"]), Read(Valid, out _)!.Capabilities);
}
