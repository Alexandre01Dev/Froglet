using System.Reflection;
using Froglet.Extensions;
using Froglet.Hosting;
using Froglet.ProjectSystem;
using Froglet.ProjectSystem.Bundled;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// The packages that ship with Froglet (Docs/DESIGN-BUNDLED-PACKAGES.md): the catalog embedded in Froglet.dll says the
/// truth about the C# that ships. A new host module, provider or handler fails here until a bundled package claims it.
/// </summary>
public sealed class BundledCatalogTests
{
    /// <summary>Every assembly frog ships a bundled package from.</summary>
    private static readonly Assembly[] ShippedAssemblies =
    [
        typeof(FletHost).Assembly,                                   // Froglet
        typeof(Froglet.Fory.ForyFletModule).Assembly,                // Froglet.Fory
        typeof(Froglet.Js.Web.WebPlatformModule).Assembly,           // Froglet.Js
        typeof(Froglet.Workbench.WorkbenchSourceModuleProvider).Assembly, // Froglet.Workbench
    ];

    /// <summary>Types of the shipped assemblies that implement a role but are not a bundled piece, with why.</summary>
    private static readonly IReadOnlyDictionary<string, string> NotBundled = new Dictionary<string, string>
    {
        ["Froglet.Hosting.FletConstantModule"] = "a host's helper: the module a source-module provider's result becomes",
        ["Froglet.Interop.Python.FletPythonLanguage+BridgeProvider"] =
            "froglet.python, served by the module graph to a file headed `interop python`, not by a host",
        ["Froglet.Interop.Python.FletPythonLanguage+ModuleProvider"] =
            "the module of one `import python`, made by the module graph for that import, not by a host",
        ["Froglet.StandardLibrary.Jvm.InteropJvmModule"] = "frog's host module for jvm programs (interop.jvm), not a std package",
    };

    private static readonly IReadOnlyDictionary<string, Type> RoleInterfaces = new Dictionary<string, Type>
    {
        [FletBundledRoles.Module] = typeof(IFletModule),
        [FletBundledRoles.Generated] = typeof(IFletGeneratedModuleProvider),
        [FletBundledRoles.Provider] = typeof(IFletSourceModuleProvider),
        [FletBundledRoles.Lowering] = typeof(IFletLoweringHandler),
    };

    private static FletBundledCatalog Catalog => FletBundledCatalog.Shipped;

    [Fact]
    public void The_toolchain_ships_these_packages()
    {
        Assert.Equal(
            [
                "froglet.lowering", "froglet.workbench",
                "std.actors", "std.cli", "std.codec", "std.core", "std.csv", "std.dataset", "std.dom", "std.dotenv", "std.env", "std.fory", "std.fs", "std.http", "std.ini", "std.json", "std.kdl",
                "std.math", "std.memory", "std.parallel", "std.permissions", "std.platform", "std.plugins", "std.process", "std.project", "std.store", "std.streams", "std.sync", "std.system", "std.toml", "std.trace", "std.unbound", "std.workers", "std.xml", "std.yaml",
            ],
            Catalog.Packages.Select(package => package.Name));
    }

    [Fact]
    public void Every_type_that_implements_a_role_is_claimed_by_exactly_one_package_under_that_role()
    {
        List<string> problems = [];
        foreach ((string role, Type contract) in RoleInterfaces)
        {
            foreach (Type type in ShippedAssemblies.SelectMany(LoadableTypes)
                         .Where(type => type is { IsClass: true, IsAbstract: false } && contract.IsAssignableFrom(type)))
            {
                if (NotBundled.ContainsKey(type.FullName!))
                    continue;
                string[] owners = Catalog.Packages
                    .Where(package => package.TypesFor(role).Contains(type.FullName!, StringComparer.Ordinal))
                    .Select(package => package.Name)
                    .ToArray();
                if (owners.Length != 1)
                    problems.Add($"{type.FullName} ({role}) is claimed by [{string.Join(", ", owners)}]");
            }
        }

        Assert.Empty(problems);
    }

    [Fact]
    public void Every_type_a_package_names_ships_and_implements_its_role()
    {
        Dictionary<string, Type> shipped = ShippedAssemblies.SelectMany(LoadableTypes)
            .Where(type => type.FullName is not null)
            .GroupBy(type => type.FullName!)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);
        List<string> problems = [];
        foreach (FletBundledPackage package in Catalog.Packages)
        {
            foreach ((string role, IReadOnlyList<string> types) in package.Implementation)
            {
                foreach (string name in types)
                {
                    if (!shipped.TryGetValue(name, out Type? type))
                        problems.Add($"{package.Name}: {name} does not ship");
                    else if (!RoleInterfaces[role].IsAssignableFrom(type))
                        problems.Add($"{package.Name}: {name} is not a {RoleInterfaces[role].Name}");
                    else if (NotBundled.ContainsKey(name))
                        problems.Add($"{package.Name}: {name} is listed as not bundled");
                }
            }
        }

        Assert.Empty(problems);
    }

    [Fact]
    public void Each_module_is_claimed_by_the_package_that_names_its_type_and_says_its_capability_and_platforms()
    {
        List<string> problems = [];
        HashSet<string> provided = new(StringComparer.Ordinal);
        foreach (FletBundledPackage package in Catalog.Packages)
        {
            foreach (string typeName in package.TypesFor(FletBundledRoles.Module))
            {
                IFletModule module = (IFletModule)Instantiate(Find(typeName));
                try
                {
                    FletModuleInfo info = module.Info;
                    provided.Add(info.Name);
                    if (!package.Claims(info.Name))
                        problems.Add($"{package.Name} does not list the module '{info.Name}' of {typeName}");
                    string[] capability = info.Capability is null ? [] : [info.Capability];
                    bool isInternal = package.InternalModules.Contains(info.Name, StringComparer.Ordinal);
                    if (!isInternal && !capability.SequenceEqual(package.Capabilities))
                        problems.Add($"{package.Name}: capabilities [{string.Join(", ", package.Capabilities)}], " +
                                     $"but {info.Name} declares [{string.Join(", ", capability)}]");
                    if (!isInternal && !SplitPlatforms(info.Platforms).SequenceEqual(package.Platforms))
                        problems.Add($"{package.Name}: platforms [{string.Join(", ", package.Platforms)}], " +
                                     $"but {info.Name} declares '{info.Platforms}'");
                }
                finally
                {
                    (module as IDisposable)?.Dispose();
                }
            }

            foreach (string typeName in package.TypesFor(FletBundledRoles.Generated))
            {
                var generated = (IFletGeneratedModuleProvider)Instantiate(Find(typeName));
                provided.Add(generated.ModuleName);
                if (!package.Modules.Contains(generated.ModuleName, StringComparer.Ordinal))
                    problems.Add($"{package.Name} does not list the module '{generated.ModuleName}' of {typeName}");
                if (package.Capabilities.Count > 0 && package.TypesFor(FletBundledRoles.Module).Count == 0)
                    problems.Add($"{package.Name}: Froglet source reaches nothing by itself, yet it declares capabilities");
            }
        }

        // And nothing is listed that no type provides (aliases are other names of provided modules).
        foreach (FletBundledPackage package in Catalog.Packages)
        {
            foreach (string module in package.Modules.Concat(package.InternalModules))
            {
                if (!provided.Contains(module))
                    problems.Add($"{package.Name} lists '{module}', which no shipped type provides");
            }
        }

        Assert.Empty(problems);
    }

    [Fact]
    public void Every_module_a_shipped_host_registers_belongs_to_a_package()
    {
        FletHost host = new FletHostBuilder()
            .AddModule(new Froglet.StandardLibrary.StandardFletModule(), exposeGlobally: true)
            .Build();
        foreach (string generated in host.GeneratedModuleProviders.Keys)
            Assert.NotNull(Catalog.PackageOfModule(generated));
        Assert.Equal("std.core", Catalog.PackageOfModule("std")?.Name);
    }

    [Fact]
    public void The_embedded_files_are_exactly_the_repository_s_Bundled_folder()
    {
        string root = Path.Combine(FindRepositoryRoot(), "Bundled");
        string[] onDisk = Directory.GetFiles(root, "*", SearchOption.AllDirectories)
            .Select(path => Path.GetRelativePath(root, path).Replace('\\', '/'))
            .Where(path => path.Contains('/')) // Bundled/README.md is for contributors, not a package file
            .Order(StringComparer.Ordinal)
            .ToArray();
        string[] embedded = Catalog.Packages
            .SelectMany(package => package.Files.Select(file => package.Name + "/" + file))
            .Order(StringComparer.Ordinal)
            .ToArray();
        Assert.Equal(onDisk, embedded);

        foreach (string relative in onDisk)
        {
            int slash = relative.IndexOf('/');
            string expected = File.ReadAllText(Path.Combine(root, relative)).ReplaceLineEndings("\n");
            string? actual = Catalog.ReadFile(relative[..slash], relative[(slash + 1)..]);
            Assert.NotNull(actual);
            Assert.Equal(expected, actual.ReplaceLineEndings("\n"));
        }
    }

    [Theory]
    [InlineData("std.core", "interfaces/std.fleti")]
    [InlineData("std.http", "interfaces/http.fleti")]
    public void The_editors_ship_the_bundled_contracts_unchanged(string package, string contract)
    {
        string root = FindRepositoryRoot();
        string expected = Catalog.ReadFile(package, contract)!.ReplaceLineEndings("\n");
        string fileName = Path.GetFileName(contract);
        foreach (string copy in new[]
                 {
                     Path.Combine(root, "Editors", "VSCode", "interfaces", fileName),
                     Path.Combine(root, "Editors", "JetBrains", "src", "main", "resources", "froglet-interfaces", fileName),
                 })
        {
            Assert.Equal(expected, File.ReadAllText(copy).ReplaceLineEndings("\n"));
        }
    }

    [Theory]
    [InlineData("std.sync/sync.flet")]
    [InlineData("std.actors/actors.flet")]
    [InlineData("std.streams/streams.flet")]
    [InlineData("std.workers/workers.flet")]
    [InlineData("std.parallel/parallel.flet")]
    public void The_std_sources_are_read_from_their_package(string path)
    {
        string? text = FletBundledCatalog.ReadShippedFile(path);
        Assert.NotNull(text);
        Assert.Equal(text, FletBundledCatalog.ReadShippedFile(path.Replace('/', '\\')));
        int slash = path.IndexOf('/');
        Assert.Equal(Catalog.ReadFile(path[..slash], path[(slash + 1)..]), text);
    }

    [Fact]
    public void A_file_that_does_not_ship_reads_as_null()
    {
        Assert.Null(FletBundledCatalog.ReadShippedFile("std.sync/nothing.flet"));
        Assert.Null(Catalog.ReadFile("std.sync", "nothing.flet"));
        Assert.Null(Catalog.ReadFile("std.nothing", "project.pad"));
    }

    [Theory]
    [InlineData("std", "std.core")]
    [InlineData("std.dom", "std.dom")]
    [InlineData("std.dom.events", "std.dom")]
    [InlineData("http", "std.http")]
    [InlineData("nativeplatform", "std.platform")]
    [InlineData("webplatform", "std.platform")]
    [InlineData("nativememory", "std.memory")]
    [InlineData("std.nothing", null)]
    [InlineData("std.dom.events.click", "std.dom")]
    [InlineData("http.client", null)]
    [InlineData("core", null)]
    [InlineData("stdx", null)]
    [InlineData("", null)]
    public void A_module_path_leads_to_its_package(string module, string? package) =>
        Assert.Equal(package, Catalog.PackageOfModule(module)?.Name);

    [Fact]
    public void Packages_are_found_by_name()
    {
        Assert.Equal("std.dom", Catalog.Find("std.dom")?.Name);
        Assert.Null(Catalog.Find("std"));
        Assert.Null(Catalog.Find("frogengine.gpu"));
    }

    [Fact]
    public void Renamed_modules_keep_their_old_paths_as_aliases() =>
        Assert.Equal(
            [new("codec", "std.codec"), new("fory", "std.fory"), new KeyValuePair<string, string>("http", "std.http")],
            Catalog.ModuleAliases);

    [Theory]
    [InlineData("http", "std.http")]
    [InlineData("fory", "std.fory")]
    [InlineData("codec", "std.codec")]
    [InlineData("std.http", null)]
    [InlineData("nativeplatform", null)]
    [InlineData("std", null)]
    [InlineData("http.client", null)]
    [InlineData("nope", null)]
    public void An_alias_leads_to_its_module(string path, string? module) =>
        Assert.Equal(module, Catalog.ModuleOfAlias(path));

    [Theory]
    [InlineData("http", new[] { "std.http" })]
    [InlineData("HTTP", new[] { "std.http" })]
    [InlineData("  http   server ", new[] { "std.http" })]
    [InlineData("http fory", new string[0])]
    [InlineData("codec", new[] { "std.codec" })]
    [InlineData("encoding", new[] { "std.fory" })]
    [InlineData("froglet.", new[] { "froglet.lowering", "froglet.workbench" })]
    [InlineData("nothing-matches-this", new string[0])]
    public void Search_finds_every_word_in_a_name_module_alias_keyword_or_description(string query, string[] expected) =>
        Assert.Equal(expected, Catalog.Search(query).Select(package => package.Name));

    [Fact]
    public void Search_reads_modules_aliases_and_keywords_too()
    {
        FletBundledCatalog catalog = FletBundledCatalog.Load(
        [
            KeyValuePair.Create("std.dom/project.pad", Package("std.dom", " aliases webdom\n keywords markup\n")),
            KeyValuePair.Create("std.json/project.pad", Package("std.json")),
        ]);

        Assert.Equal(["std.dom"], catalog.Search("webdom").Select(package => package.Name));
        Assert.Equal(["std.dom"], catalog.Search("markup").Select(package => package.Name));
        Assert.Equal(["std.json"], catalog.Search("json").Select(package => package.Name));
        Assert.Equal(["std.dom", "std.json"], catalog.Search("").Select(package => package.Name));
        Assert.Equal(["std.dom", "std.json"], catalog.Search("D").Select(package => package.Name));
    }

    [Theory]
    [InlineData("std.domm", new[] { "std.dom", "std.toml" })]
    [InlineData("std.jsn", new[] { "std.json", "std.csv", "std.fs" })]
    [InlineData("std.dom", new[] { "std.toml" })]
    [InlineData("std.sync2", new[] { "std.sync" })]
    [InlineData("std.trac", new[] { "std.trace" })]
    [InlineData("std.dooom", new[] { "std.dom" })]
    [InlineData("std.doooom", new string[0])]
    [InlineData("std.fory0", new[] { "std.fory" })]
    public void Near_finds_the_packages_two_edits_away(string name, string[] expected) =>
        Assert.Equal(expected, Catalog.Near(name).Select(package => package.Name));

    [Fact]
    public void Near_lists_the_nearest_first_then_by_name()
    {
        FletBundledCatalog catalog = FletBundledCatalog.Load(
        [
            KeyValuePair.Create("std.aaa/project.pad", Package("std.aaa")),
            KeyValuePair.Create("std.abe/project.pad", Package("std.abe")),
            KeyValuePair.Create("std.abd/project.pad", Package("std.abd")),
        ]);

        Assert.Equal(["std.abd", "std.abe", "std.aaa"], catalog.Near("std.abc").Select(package => package.Name));
    }

    [Fact]
    public void Capabilities_follow_the_modules()
    {
        Assert.Equal([FletCapabilities.Net], Catalog.Find("std.http")!.Capabilities);
        Assert.Equal([FletCapabilities.Process], Catalog.Find("std.process")!.Capabilities);
        Assert.Empty(Catalog.Find("std.core")!.Capabilities);
    }

    // The catalog's own checks, on files given to Load.

    private const string Dom = "project std.dom {\n bundled\n description = \"d\"\n license = \"Froglet\"\n" +
                               " modules std.dom\n implementation { module = \"A.Dom\" }\n}\n";

    private static FletBundledCatalogException LoadFails(params (string Path, string Text)[] files) =>
        Assert.Throws<FletBundledCatalogException>(() =>
            FletBundledCatalog.Load(files.Select(file => KeyValuePair.Create(file.Path, file.Text))));

    [Fact]
    public void Load_reads_folders_with_either_separator()
    {
        FletBundledCatalog catalog = FletBundledCatalog.Load(
        [
            KeyValuePair.Create("std.dom/project.pad", Dom),
            KeyValuePair.Create("std.dom\\docs\\index.md", "# Dom"),
        ]);
        Assert.Equal(["docs/index.md", "project.pad"], catalog.Find("std.dom")!.Files);
        Assert.Equal("# Dom", catalog.ReadFile("std.dom", "docs/index.md"));
    }

    [Fact]
    public void Load_of_nothing_is_an_empty_catalog() =>
        Assert.Empty(FletBundledCatalog.Load([]).Packages);

    [Theory]
    [InlineData("project.pad")]
    [InlineData("/project.pad")]
    [InlineData("std.dom/")]
    [InlineData("std.dom//project.pad")]
    [InlineData("std.dom/../project.pad")]
    [InlineData("std.dom/./project.pad")]
    public void A_file_outside_a_package_folder_is_refused(string path)
    {
        FletBundledCatalogException error = LoadFails(("std.dom/project.pad", Dom), (path, "x"));
        Assert.Contains(error.Errors, message => message.StartsWith(path + ": a bundled file sits in a package folder",
            StringComparison.Ordinal));
    }

    [Fact]
    public void A_file_given_twice_is_refused()
    {
        FletBundledCatalogException error = LoadFails(("std.dom/project.pad", Dom), ("std.dom\\project.pad", Dom));
        Assert.Contains("std.dom/project.pad: the file is given twice.", error.Errors);
    }

    [Fact]
    public void A_folder_without_a_manifest_is_refused()
    {
        FletBundledCatalogException error = LoadFails(("std.dom/README.md", "# Dom"));
        Assert.Equal(["std.dom: a bundled package folder holds a project.pad."], error.Errors);
        Assert.Equal(
            "The bundled packages are invalid:" + Environment.NewLine + "std.dom: a bundled package folder holds a project.pad.",
            error.Message);
    }

    // The catalog built by Load, not the shipped one: the shipped catalog is loaded once per process.

    private static string Package(string name, string extra = "") =>
        Dom.Replace("std.dom {", name + " {").Replace(" modules std.dom\n", " modules " + name + "\n" + extra)
            .Replace("A.Dom", "A." + name.Replace(".", "", StringComparison.Ordinal));

    [Fact]
    public void Load_claims_modules_internal_modules_and_aliases()
    {
        FletBundledCatalog catalog = FletBundledCatalog.Load(
        [
            KeyValuePair.Create("std.dom/project.pad", Package("std.dom", " internal nativedom\n aliases dom\n")),
            KeyValuePair.Create("std.json/project.pad", Package("std.json")),
        ]);

        Assert.Equal("std.dom", catalog.PackageOfModule("std.dom")?.Name);
        Assert.Equal("std.dom", catalog.PackageOfModule("nativedom")?.Name);
        Assert.Equal("std.dom", catalog.PackageOfModule("dom")?.Name);
        Assert.Equal("std.json", catalog.PackageOfModule("std.json.parse")?.Name);
        Assert.Equal("std.dom", catalog.ModuleOfAlias("dom"));
        Assert.Null(catalog.ModuleOfAlias("nativedom"));
        Assert.Equal([KeyValuePair.Create("dom", "std.dom")], catalog.ModuleAliases);
    }

    [Theory]
    [InlineData(" internal std.json\n")]
    [InlineData(" aliases std.json\n")]
    public void An_internal_module_or_alias_claimed_by_another_package_is_refused(string extra)
    {
        FletBundledCatalogException error = LoadFails(
            ("std.dom/project.pad", Package("std.dom", extra)), ("std.json/project.pad", Package("std.json")));
        Assert.Equal(["the module 'std.json' is claimed by both std.dom and std.json."], error.Errors);
    }

    [Fact]
    public void Aliases_are_listed_in_order() =>
        Assert.Equal(
            ["a", "b"],
            FletBundledCatalog.Load(
            [
                KeyValuePair.Create("std.dom/project.pad", Package("std.dom", " aliases b\n")),
                KeyValuePair.Create("std.json/project.pad", Package("std.json", " aliases a\n")),
            ]).ModuleAliases.Select(pair => pair.Key));

    [Fact]
    public void Embedded_files_are_read_in_ordinal_order()
    {
        string[] paths = FletBundledCatalog.EmbeddedFiles(typeof(FletBundledCatalog).Assembly)
            .Select(file => file.Key).ToArray();
        Assert.Equal(paths.Order(StringComparer.Ordinal), paths);
        Assert.True(paths.Length > 1);
    }

    [Fact]
    public void A_module_claimed_by_two_packages_is_refused()
    {
        string json = Dom.Replace("std.dom {", "std.json {").Replace("A.Dom", "A.Json");
        FletBundledCatalogException error = LoadFails(("std.dom/project.pad", Dom), ("std.json/project.pad", json));
        Assert.Equal(["the module 'std.dom' is claimed by both std.dom and std.json."], error.Errors);
    }

    [Fact]
    public void Every_manifest_error_is_collected()
    {
        FletBundledCatalogException error = LoadFails(
            ("std.dom/project.pad", Dom.Replace(" bundled\n", "")),
            ("std.json/project.pad", Dom.Replace("std.dom {", "std.json {").Replace(" license = \"Froglet\"\n", "")));
        Assert.Equal(2, error.Errors.Count);
    }

    [Fact]
    public void Null_arguments_are_refused()
    {
        Assert.Throws<ArgumentNullException>(() => FletBundledCatalog.Load(null!));
        Assert.Throws<ArgumentNullException>(() => FletBundledCatalog.EmbeddedFiles(null!));
        Assert.Throws<ArgumentNullException>(() => FletBundledCatalog.ReadShippedFile(null!));
        Assert.Throws<ArgumentNullException>(() => Catalog.PackageOfModule(null!));
        Assert.Throws<ArgumentNullException>(() => Catalog.ModuleOfAlias(null!));
        Assert.Throws<ArgumentNullException>(() => Catalog.Search(null!));
        Assert.Throws<ArgumentNullException>(() => Catalog.Near(null!));
    }

    [Fact]
    public void An_assembly_without_bundled_files_embeds_none() =>
        Assert.Empty(FletBundledCatalog.EmbeddedFiles(typeof(BundledCatalogTests).Assembly));

    private static IEnumerable<Type> LoadableTypes(Assembly assembly)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException exception)
        {
            return exception.Types.OfType<Type>();
        }
    }

    private static Type Find(string fullName) =>
        ShippedAssemblies.Select(assembly => assembly.GetType(fullName)).OfType<Type>().FirstOrDefault()
        ?? throw new InvalidOperationException(fullName + " does not ship");

    /// <summary>Builds a type with its simplest constructor: optional arguments left out, a scheduler, defaults.</summary>
    private static object Instantiate(Type type)
    {
        ConstructorInfo constructor = type.GetConstructors()
            .OrderBy(candidate => candidate.GetParameters().Length)
            .First();
        object?[] arguments = constructor.GetParameters().Select(parameter =>
            parameter.IsOptional ? parameter.DefaultValue
            : parameter.ParameterType == typeof(IFletScheduler) ? new FletEventLoop()
            : parameter.ParameterType.IsValueType ? Activator.CreateInstance(parameter.ParameterType)
            : null).ToArray();
        return constructor.Invoke(arguments);
    }

    private static string[] SplitPlatforms(string? platforms) =>
        platforms is null
            ? []
            : platforms.Split([',', ' ', '\t'], StringSplitOptions.RemoveEmptyEntries);

    private static string FindRepositoryRoot()
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Froglet.sln")))
                return directory.FullName;
        }

        throw new InvalidOperationException("The repository root was not found above the test assembly.");
    }
}
