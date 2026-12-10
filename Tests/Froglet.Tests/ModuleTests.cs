using Froglet.Compilation;
using Froglet.Compilation.Il;
using Froglet.Diagnostics;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Froglet.Syntax;
using Xunit;

namespace Froglet.Tests;

public sealed class ModuleTests
{
    [Fact]
    public void Parse_ExposesImportPathsAndExportedDeclarations()
    {
        SyntaxTree tree = SyntaxTree.Parse("""
            import game.math.isOdd;
            export fun isOdd(value: Int): Bool { return true; }
            """);

        Assert.Empty(tree.Diagnostics);
        ImportDeclarationSyntax import = Assert.IsType<ImportDeclarationSyntax>(tree.Root.Statements[0]);
        ExportDeclarationSyntax export = Assert.IsType<ExportDeclarationSyntax>(tree.Root.Statements[1]);
        Assert.Equal("game.math.isOdd", import.QualifiedName);
        Assert.Equal(["game", "math", "isOdd"], import.PathSegments.Select(segment => segment.Text));
        Assert.Equal(2, import.DotTokens.Count);
        Assert.IsType<FunctionDeclarationSyntax>(export.Declaration);
    }

    [Fact]
    public void Parse_ExposesGroupedAndWildcardImportSelections()
    {
        SyntaxTree tree = SyntaxTree.Parse("""
            import game.math.{isOdd, isEven};
            import core.*;
            """);

        Assert.Empty(tree.Diagnostics);
        ImportDeclarationSyntax grouped = Assert.IsType<ImportDeclarationSyntax>(tree.Root.Statements[0]);
        ImportDeclarationSyntax wildcard = Assert.IsType<ImportDeclarationSyntax>(tree.Root.Statements[1]);
        Assert.True(grouped.IsGrouped);
        Assert.False(grouped.IsWildcard);
        Assert.Equal("game.math", grouped.ModuleQualifiedName);
        Assert.Equal(["isOdd", "isEven"], grouped.ImportedNames.Select(name => name.Text));
        Assert.Single(grouped.CommaTokens);
        Assert.True(wildcard.IsWildcard);
        Assert.Equal("core", wildcard.ModuleQualifiedName);
        Assert.NotNull(wildcard.StarToken);
    }

    [Theory]
    [InlineData("import game.math.{\n    isOdd,\n    isEven\n};", 1)]
    [InlineData("import game.math.{\n    isOdd,\n    isEven,\n};", 2)]
    [InlineData("import game.math.{isOdd\n    , isEven};", 1)]
    [InlineData("import game.math.{\r\n\r\n    isOdd,\r\n\r\n    isEven\r\n\r\n}", 1)]
    public void Parse_AGroupedImportListMaySpanLines(string source, int commas)
    {
        // As in a list literal, a line break may follow '{', each name and each ','; a trailing ',' is accepted.
        SyntaxTree tree = SyntaxTree.Parse(source + "\nvar after = 1;");

        Assert.Empty(tree.Diagnostics);
        ImportDeclarationSyntax grouped = Assert.IsType<ImportDeclarationSyntax>(tree.Root.Statements[0]);
        Assert.Equal(["isOdd", "isEven"], grouped.ImportedNames.Select(name => name.Text));
        Assert.Equal(commas, grouped.CommaTokens.Count);
        Assert.Equal(2, tree.Root.Statements.Count);
    }

    [Theory]
    [InlineData("import game.math.{\n\n};", "FLET1105")]
    [InlineData("import game.math.{\n    isOdd\n    isEven\n};", "FLET1103")]
    [InlineData("import game.math.{\n    isOdd,\n", "FLET1103")]
    public void Parse_AGroupedImportListOverLinesStillReportsItsErrors(string source, string code)
    {
        SyntaxTree tree = SyntaxTree.Parse(source);

        Assert.Contains(tree.Diagnostics, diagnostic => diagnostic.Code == code);
    }

    [Fact]
    public void CompileAndExecute_SupportsAGroupedImportOverSeveralLines()
    {
        using TemporaryModuleProject project = new();
        string entryPath = project.Write("main.flet", """
            import game.math.{
                add,
                subtract,
            };

            var result = add(20, 5) + subtract(20, 5);
            """);
        project.Write("game/math.flet", """
            export fun add(left: Int, right: Int): Int { return left + right; }
            export fun subtract(left: Int, right: Int): Int { return left - right; }
            """);
        FletHost host = CreateStandardHost();

        FletCompilationResult compilation = CompileFile(entryPath, host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletVirtualMachine vm = new(compilation.Module!, host);
        Assert.True(vm.Execute().IsSuccess);
        Assert.True(vm.TryGetGlobal("result", out FletValue result));
        Assert.Equal(FletValue.FromInteger(40), result);
    }

    [Fact]
    public void Compile_ImportsAndUsesExportedImmutableRecords()
    {
        using TemporaryModuleProject project = new();
        string entryPath = project.Write("main.flet", """
            include models.people as models;

            var ada = models.Person(name: "Ada", age: 37);
            models.Person annotated = models.Person(name: "Grace", age: 41);
            var older = models.rename(ada) with { age: 38 };
            Result<models.Person, String> wrapped = Ok(older);
            var resultName = match (wrapped) {
                Ok(person) => person.name,
                Err(_) => "error"
            };
            fun echo(person: models.Person): models.Person { return person; }
            var roundTrip = echo(ada);
            export String name = resultName + roundTrip.name + annotated.name;
            """);
        project.Write("models/people.flet", """
            export record Person { name: String, age: Int }
            export fun rename(person: Person): Person {
                return person with { age: person.age + 1 };
            }
            """);

        FletHost host = CreateStandardHost();
        FletCompilationResult compilation = CompileFile(entryPath, host);
        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        // A record type in a signature used to force the function onto the virtual machine (FLETIL1406).
        // Typed IL lowers it now, including across an include: the record of the included module is the
        // same definition object in the one compiled module both backends share.
        FletIlCompilationResult il = new FletIlCompiler(compilation.Module!, host).CompileFunction("echo");
        Assert.True(il.IsSuccess, il.Reason?.ToString());

        using FletVirtualMachine vm = new(compilation.Module!, host);
        FletExecutionResult execution = vm.Execute();
        Assert.True(execution.IsSuccess, execution.Error?.ToString());
        Assert.True(vm.TryGetGlobal("name", out FletValue name));
        Assert.Equal(FletValue.FromString("AdaAdaGrace"), name);
        Assert.True(vm.TryGetGlobal("ada", out FletValue ada));
        Assert.Equal(ada, Assert.IsType<FletValue>(il.Function!.InvokeFletValues(ada)));
    }

    [Theory]
    [InlineData("enum Person { North, South }")]
    [InlineData("class Person { }")]
    [InlineData("record Person { label: String }")]
    public void RuntimeRecordTypeIdentity_DoesNotAliasLocalSameNamedTypes(string localTypeDeclaration)
    {
        using TemporaryModuleProject project = new();
        string entryPath = project.Write("main.flet", $"""
            include models.people as models;

            {localTypeDeclaration}
            Any erased = models.Person(name: "Ada", age: 37);
            Person incorrectlyAccepted = erased;
            """);
        project.Write("models/people.flet", """
            export record Person { name: String, age: Int }
            """);

        FletHost host = CreateStandardHost();
        FletCompilationResult compilation = CompileFile(entryPath, host);
        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletExecutionResult execution = new FletVirtualMachine(compilation.Module!, host).Execute();
        Assert.False(execution.IsSuccess);
        Assert.Equal("FLET2005", execution.Error?.Code);
        Assert.Contains("Expected a value of type 'Person'", execution.Error!.Message, StringComparison.Ordinal);
        Assert.DoesNotContain('\u001F', execution.Error.Message);
    }

    [Fact]
    public void RuntimeRecordTypeIdentity_DistinguishesSameNamedRecordsAcrossAliases()
    {
        using TemporaryModuleProject project = new();
        string entryPath = project.Write("main.flet", """
            include models.people as models;
            include other.people as other;

            Any erased = models.Person(name: "Ada", age: 37);
            other.Person incorrectlyAccepted = erased;
            """);
        project.Write("models/people.flet", "export record Person { name: String, age: Int }\n");
        project.Write("other/people.flet", "export record Person { name: String, age: Int }\n");

        FletHost host = CreateStandardHost();
        FletCompilationResult compilation = CompileFile(entryPath, host);
        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletExecutionResult execution = new FletVirtualMachine(compilation.Module!, host).Execute();
        Assert.False(execution.IsSuccess);
        Assert.Equal("FLET2005", execution.Error?.Code);
        Assert.Contains("Expected a value of type 'other.Person'", execution.Error!.Message,
            StringComparison.Ordinal);
        Assert.DoesNotContain('\u001F', execution.Error.Message);
        Assert.DoesNotContain('\u001E', execution.Error.Message);
        Assert.DoesNotContain('\u001F', execution.Error.Message);
    }

    [Fact]
    public void Compile_InterfaceAndOverrideSignaturesMatchAcrossRecordAliases()
    {
        using TemporaryModuleProject project = new();
        string entryPath = project.Write("main.flet", """
            include models.people as models;
            import contracts.repo.IRepo;

            class Repository : IRepo {
                override fun echo(person: models.Person): models.Person { return person; }
            }
            var person = models.Person(name: "Ada");
            var echoed = Repository().echo(person);
            export String name = echoed.name;
            """);
        project.Write("models/people.flet", "export record Person { name: String }\n");
        project.Write("contracts/repo.flet", """
            import models.people.Person;
            export interface IRepo {
                fun echo(person: Person): Person;
            }
            """);

        FletHost host = CreateStandardHost();
        FletCompilationResult compilation = CompileFile(entryPath, host);
        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        using FletVirtualMachine vm = new(compilation.Module!, host);
        Assert.True(vm.Execute().IsSuccess);
        Assert.True(vm.TryGetGlobal("name", out FletValue name));
        Assert.Equal(FletValue.FromString("Ada"), name);
    }

    [Fact]
    public void Compile_InterfaceOverrideRejectsDifferentNominalRecordDefinitions()
    {
        using TemporaryModuleProject project = new();
        string entryPath = project.Write("main.flet", """
            include models.people as models;
            include other.people as other;
            import contracts.repo.IRepo;

            class Repository : IRepo {
                override fun echo(person: other.Person): other.Person { return person; }
            }
            """);
        project.Write("models/people.flet", "export record Person { name: String }\n");
        project.Write("other/people.flet", "export record Person { name: String }\n");
        project.Write("contracts/repo.flet", """
            import models.people.Person;
            export interface IRepo {
                fun echo(person: Person): Person;
            }
            """);

        FletCompilationResult compilation = CompileFile(entryPath, CreateStandardHost());
        Assert.Contains(compilation.Diagnostics, diagnostic => diagnostic.Code == "FLET1425");
        Assert.Null(compilation.Module);
    }

    [Fact]
    public void Compile_ClassOverrideSignaturesMatchAcrossRecordAliases()
    {
        using TemporaryModuleProject project = new();
        string entryPath = project.Write("main.flet", """
            include models.people as models;
            import contracts.repo.Base;

            class Derived extends Base {
                override fun echo(person: models.Person): models.Person { return person; }
            }
            var person = models.Person(name: "Ada");
            var echoed = Derived().echo(person);
            export String name = echoed.name;
            """);
        project.Write("models/people.flet", "export record Person { name: String }\n");
        project.Write("contracts/repo.flet", """
            import models.people.Person;
            export class Base {
                fun echo(person: Person): Person { return person; }
            }
            """);

        FletHost host = CreateStandardHost();
        FletCompilationResult compilation = CompileFile(entryPath, host);
        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        using FletVirtualMachine vm = new(compilation.Module!, host);
        FletExecutionResult execution = vm.Execute();
        Assert.True(execution.IsSuccess, execution.Error?.ToString());
        Assert.True(vm.TryGetGlobal("name", out FletValue name));
        Assert.Equal(FletValue.FromString("Ada"), name);
    }

    [Fact]
    public void Compile_ClassOverrideRejectsDistinctRecordAliases()
    {
        using TemporaryModuleProject project = new();
        string entryPath = project.Write("main.flet", """
            include other.people as other;
            import contracts.repo.Base;

            class Derived extends Base {
                override fun echo(person: other.Person): other.Person { return person; }
            }
            """);
        project.Write("models/people.flet", "export record Person { name: String }\n");
        project.Write("other/people.flet", "export record Person { name: String }\n");
        project.Write("contracts/repo.flet", """
            import models.people.Person;
            export class Base {
                fun echo(person: Person): Person { return person; }
            }
            """);

        FletCompilationResult compilation = CompileFile(entryPath, CreateStandardHost());
        Assert.Contains(compilation.Diagnostics, diagnostic => diagnostic.Code == "FLET1425");
        Assert.Null(compilation.Module);
    }

    [Fact]
    public void Parse_ExposesModuleIncludesAndAliases()
    {
        SyntaxTree tree = SyntaxTree.Parse("include game.math as math;");

        Assert.Empty(tree.Diagnostics);
        IncludeDeclarationSyntax include = Assert.IsType<IncludeDeclarationSyntax>(tree.Root.Statements[0]);
        Assert.Equal("game.math", include.ModuleQualifiedName);
        Assert.True(include.IsAliased);
        Assert.Equal("math", include.Alias?.Text);
    }

    [Fact]
    public void Parse_ExposesQualifiedTypeReferences()
    {
        SyntaxTree tree = SyntaxTree.Parse("models.Player player = models.Player();");

        Assert.Empty(tree.Diagnostics);
        VariableDeclarationSyntax variable = Assert.IsType<VariableDeclarationSyntax>(tree.Root.Statements[0]);
        Assert.Equal("models.Player", variable.Type?.Name);
        Assert.Equal(["models", "Player"], variable.Type?.PathSegments.Select(token => token.Text));
    }

    [Fact]
    public void CompileModuleIl_MatchesVmForQualifiedSourceTypes()
    {
        using TemporaryModuleProject project = new();
        string entryPath = project.Write("main.flet", """
            include models.player as models;

            models.Player player = models.Player("frog");
            models.Point first = models.Point();
            first.x = 4;
            models.Point second = first;
            second.x = 9;
            export String label = player.label();
            export Int created = models.Player.totalCreated();
            export Int originalPoint = first.x;
            """);
        project.Write("models/player.flet", """
            export interface Named {
                fun label(): String;
            }

            export class Player : Named {
                String name;
                private static Int created = 0;

                init(name: String) {
                    this.name = name;
                    Player.created += 1;
                }

                fun label(): String {
                    return this.name + " player";
                }

                static fun totalCreated(): Int {
                    return Player.created;
                }
            }

            export struct Point {
                Int x = 0;
            }
            """);

        FletHost vmHost = CreateStandardHost();
        FletCompilationResult vmCompilation = CompileFile(entryPath, vmHost);
        Assert.True(vmCompilation.IsSuccess, FormatDiagnostics(vmCompilation));
        using FletVirtualMachine vm = new(vmCompilation.Module!, vmHost);
        Assert.True(vm.Execute().IsSuccess);
        Assert.True(vm.TryGetGlobal("label", out FletValue label));
        Assert.True(vm.TryGetGlobal("created", out FletValue created));
        Assert.True(vm.TryGetGlobal("originalPoint", out FletValue originalPoint));
        Assert.Equal(FletValue.FromString("frog player"), label);
        Assert.Equal(FletValue.FromInteger(1), created);
        Assert.Equal(FletValue.FromInteger(4), originalPoint);

        FletHost ilHost = CreateStandardHost();
        FletCompilationResult ilSource = CompileFile(entryPath, ilHost);
        Assert.True(ilSource.IsSuccess, FormatDiagnostics(ilSource));
        FletIlModuleCompilationResult ilCompilation = new FletIlCompiler(ilSource.Module!, ilHost).CompileModule();
        Assert.True(ilCompilation.IsSuccess, ilCompilation.FailureReason);
        using FletIlCompiledModule ilModule = ilCompilation.Module!;
        ilModule.Initialize();
        Assert.True(ilModule.TryGetExportedValue("label", out FletValue ilLabel));
        Assert.True(ilModule.TryGetExportedValue("created", out FletValue ilCreated));
        Assert.True(ilModule.TryGetExportedValue("originalPoint", out FletValue ilOriginalPoint));
        Assert.Equal(label, ilLabel);
        Assert.Equal(created, ilCreated);
        Assert.Equal(originalPoint, ilOriginalPoint);
    }

    [Fact]
    public void CompileAndExecute_ResolvesTransitiveImportedBaseTypes()
    {
        using TemporaryModuleProject project = new();
        string entryPath = project.Write("main.flet", """
            include game.player as game;
            game.Player player = game.Player();
            Int result = player.value();
            """);
        project.Write("game/entity.flet", """
            export class Entity {
                fun value(): Int { return 42; }
            }
            """);
        project.Write("game/player.flet", """
            import game.entity.Entity;
            export class Player extends Entity {
            }
            """);

        FletCompilationResult compilation = CompileFile(entryPath, CreateStandardHost());

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        using FletVirtualMachine vm = new(compilation.Module!, CreateStandardHost());
        Assert.True(vm.Execute().IsSuccess);
        Assert.True(vm.TryGetGlobal("result", out FletValue result));
        Assert.Equal(FletValue.FromInteger(42), result);
    }

    [Fact]
    public void Compile_RejectsDistinctImportedTypesWithTheSameDeclaredName()
    {
        using TemporaryModuleProject project = new();
        string entryPath = project.Write("main.flet", """
            include game.first as first;
            include game.second as second;
            """);
        project.Write("game/first.flet", "export class Player { }");
        project.Write("game/second.flet", "export class Player { }");

        FletCompilationResult compilation = CompileFile(entryPath, CreateStandardHost());

        Diagnostic diagnostic = Assert.Single(compilation.Diagnostics, candidate => candidate.Code == "FLET1310");
        Assert.Contains("same name", diagnostic.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("import models.player.Player;")]
    [InlineData("import models.player.{Player};")]
    [InlineData("import models.player.*;")]
    [InlineData("include models.player;")]
    public void CompileAndExecute_ImportsExportedSourceTypes(string declaration)
    {
        using TemporaryModuleProject project = new();
        string entryPath = project.Write("main.flet", $"""
            {declaration}
            Player player = Player(42);
            Int result = player.value;
            """);
        project.Write("models/player.flet", """
            export class Player {
                Int value;
                init(value: Int) {
                    this.value = value;
                }
            }
            """);

        FletCompilationResult compilation = CompileFile(entryPath, CreateStandardHost());

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        using FletVirtualMachine vm = new(compilation.Module!, CreateStandardHost());
        Assert.True(vm.Execute().IsSuccess);
        Assert.True(vm.TryGetGlobal("result", out FletValue result));
        Assert.Equal(FletValue.FromInteger(42), result);
    }

    [Fact]
    public void CompileAndExecute_UsesQualifiedSourceModuleFunctions()
    {
        using TemporaryModuleProject project = new();
        string entryPath = project.Write("main.flet", """
            include game.math as math;

            Int result = math.add(20, 22);
            """);
        project.Write("game/math.flet", """
            export fun add(left: Int, right: Int): Int {
                return left + right;
            }
            """);
        FletHost host = CreateStandardHost();

        FletCompilationResult compilation = CompileFile(entryPath, host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        using FletVirtualMachine vm = new(compilation.Module!, host);
        Assert.True(vm.Execute().IsSuccess);
        Assert.True(vm.TryGetGlobal("result", out FletValue result));
        Assert.Equal(FletValue.FromInteger(42), result);
    }

    [Fact]
    public void CompileAndExecute_SourceModuleInterfacesPreserveResultTypeArguments()
    {
        using TemporaryModuleProject project = new();
        string entryPath = project.Write("main.flet", """
            include game.api as api;
            var result = api.load();
            var value = match (result) { Ok(number) => number, Err(message) => -1 };
            """);
        project.Write("game/api.flet", """
            export fun load(): Result<Int, String> { return Ok(42); }
            """);
        FletHost host = CreateStandardHost();

        FletCompilationResult compilation = CompileFile(entryPath, host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        using FletVirtualMachine vm = new(compilation.Module!, host);
        FletExecutionResult execution = vm.Execute();
        Assert.True(execution.IsSuccess, execution.Error?.ToString());
        Assert.True(vm.TryGetGlobal("value", out FletValue value));
        Assert.Equal(FletValue.FromInteger(42), value);
    }

    [Fact]
    public void CompileAndExecute_QualifiedSourceFunctionsAreValues()
    {
        using TemporaryModuleProject project = new();
        string entryPath = project.Write("main.flet", """
            include game.math as math;
            var f: fun(Int, Int): Int = math.add;
            Int result = f(20, 22);
            """);
        project.Write("game/math.flet", "export fun add(a: Int, b: Int): Int { return a + b; }");
        FletHost host = CreateStandardHost();
        FletCompilationResult compilation = CompileFile(entryPath, host);
        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        using FletVirtualMachine vm = new(compilation.Module!, host);
        FletExecutionResult execution = vm.Execute();
        Assert.True(execution.IsSuccess, execution.Error?.ToString());
        Assert.True(vm.TryGetGlobal("result", out FletValue result));
        Assert.Equal(FletValue.FromInteger(42), result);
    }

    [Fact]
    public void CompileAndExecute_UnaliasedIncludeExposesSourceExportsGlobally()
    {
        using TemporaryModuleProject project = new();
        string entryPath = project.Write("main.flet", """
            include game.math;
            Int result = add(20, 22);
            """);
        project.Write("game/math.flet", "export fun add(left: Int, right: Int): Int { return left + right; }");
        FletHost host = CreateStandardHost();

        FletCompilationResult compilation = CompileFile(entryPath, host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        using FletVirtualMachine vm = new(compilation.Module!, host);
        Assert.True(vm.Execute().IsSuccess);
        Assert.True(vm.TryGetGlobal("result", out FletValue result));
        Assert.Equal(FletValue.FromInteger(42), result);
    }

    [Fact]
    public void Compile_RejectsModuleAliasCollisionsWithLocalSymbols()
    {
        using TemporaryModuleProject project = new();
        string entryPath = project.Write("main.flet", """
            include game.math as math;
            Int math = 1;
            """);
        project.Write("game/math.flet", "export fun add(): Int { return 1; }");

        FletCompilationResult compilation = CompileFile(entryPath, CreateStandardHost());

        Assert.Contains(compilation.Diagnostics, diagnostic => diagnostic.Code == "FLET1308");
    }

    [Fact]
    public void CompileAndExecute_ImportsAnExportedSourceFunction()
    {
        using TemporaryModuleProject project = new();
        string entryPath = project.Write("main.flet", """
            import game.math.isOdd;

            var result: Bool = isOdd(9);
            """);
        project.Write("game/math.flet", """
            export fun isOdd(value: Int): Bool {
                if (value == 0) {
                    return false;
                }
                return isEven(value - 1);
            }

            fun isEven(value: Int): Bool {
                if (value == 0) {
                    return true;
                }
                return isOdd(value - 1);
            }
            """);
        FletHost host = CreateStandardHost();

        FletCompilationResult compilation = CompileFile(entryPath, host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        Assert.Equal(2, compilation.Module!.Sources.Count);
        FletVirtualMachine vm = new(compilation.Module, host);
        FletExecutionResult execution = vm.Execute();
        Assert.True(execution.IsSuccess, execution.Error?.ToString());
        Assert.True(vm.TryGetGlobal("result", out FletValue result));
        Assert.Equal(FletValue.True, result);
    }

    [Fact]
    public void CompileAndExecute_ImportsAnExportedEventContract()
    {
        using TemporaryModuleProject project = new();
        string entryPath = project.Write("main.flet", """
            import combat.events.damaged;

            Int total = 0;
            on damaged(amount) {
                total += amount;
            }
            """);
        project.Write("combat/events.flet", "export event damaged(amount: Int);");
        FletHost host = CreateStandardHost();

        FletCompilationResult compilation = CompileFile(entryPath, host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletVirtualMachine vm = new(compilation.Module!, host);
        Assert.True(vm.Execute().IsSuccess);
        Assert.True(vm.InvokeEvent("damaged", [FletValue.FromInteger(12)]).IsSuccess);
        Assert.True(vm.TryGetGlobal("total", out FletValue total));
        Assert.Equal(FletValue.FromInteger(12), total);
    }

    [Fact]
    public void Compile_RejectsEmittingAnImportedEventFromTheConsumer()
    {
        using TemporaryModuleProject project = new();
        string entryPath = project.Write("main.flet", """
            import combat.events.damaged;
            emit damaged(12);
            """);
        project.Write("combat/events.flet", "export event damaged(amount: Int);");

        FletCompilationResult compilation = CompileFile(entryPath, CreateStandardHost());

        Assert.Contains(compilation.Diagnostics, diagnostic => diagnostic.Code == "FLET1267");
    }

    [Fact]
    public void CompileAndExecute_DeclaringModuleEmitsAnExportedEvent()
    {
        using TemporaryModuleProject project = new();
        string entryPath = project.Write("main.flet", """
            import combat.events.{damaged, applyDamage};

            Int total = 0;
            on damaged(amount) {
                total += amount;
            }
            applyDamage(9);
            """);
        project.Write("combat/events.flet", """
            export event damaged(amount: Int);

            export fun applyDamage(amount: Int): Void {
                emit damaged(amount);
            }
            """);
        FletHost host = CreateStandardHost();

        FletCompilationResult compilation = CompileFile(entryPath, host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletVirtualMachine vm = new(compilation.Module!, host);
        Assert.True(vm.Execute().IsSuccess);
        Assert.True(vm.TryGetGlobal("total", out FletValue total));
        Assert.Equal(FletValue.FromInteger(9), total);
    }

    [Fact]
    public void CompileAndExecute_UsesQualifiedSourceEventContractsByIdentity()
    {
        using TemporaryModuleProject project = new();
        string entryPath = project.Write("main.flet", """
            include combat.events as combat;

            Int total = 0;
            on combat.damaged(amount) {
                total += amount;
            }
            combat.applyDamage(9);
            """);
        project.Write("combat/events.flet", """
            export event damaged(amount: Int);

            export fun applyDamage(amount: Int): Void {
                emit damaged(amount);
            }
            """);
        FletHost host = CreateStandardHost();

        FletCompilationResult compilation = CompileFile(entryPath, host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        using FletVirtualMachine vm = new(compilation.Module!, host);
        Assert.True(vm.Execute().IsSuccess);
        Assert.True(vm.TryGetGlobal("total", out FletValue total));
        Assert.Equal(FletValue.FromInteger(9), total);
    }

    [Fact]
    public void CompileAndExecute_DistinguishesSameNamedEventsFromDifferentAliases()
    {
        using TemporaryModuleProject project = new();
        string entryPath = project.Write("main.flet", """
            include combat.first as first;
            include combat.second as second;

            Int sequence = 0;
            on first.changed(value) {
                sequence = sequence * 10 + value;
            }
            on second.changed(value) {
                sequence = sequence * 10 + value;
            }
            first.trigger(1);
            second.trigger(2);
            """);
        project.Write("combat/first.flet", """
            export event changed(value: Int);
            export fun trigger(value: Int): Void { emit changed(value); }
            """);
        project.Write("combat/second.flet", """
            export event changed(value: Int);
            export fun trigger(value: Int): Void { emit changed(value); }
            """);
        FletHost host = CreateStandardHost();

        FletCompilationResult compilation = CompileFile(entryPath, host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        using FletVirtualMachine vm = new(compilation.Module!, host);
        Assert.True(vm.Execute().IsSuccess);
        Assert.True(vm.TryGetGlobal("sequence", out FletValue sequence));
        Assert.Equal(FletValue.FromInteger(12), sequence);
    }

    [Fact]
    public void CompileAndExecute_UsesQualifiedNativeModuleFunctions()
    {
        const string source = """
            include std as standard;
            standard.print("qualified native call");
            """;
        StringWriter output = new();
        FletHost host = new FletHostBuilder()
            .AddModule(new StandardFletModule(output), exposeGlobally: true)
            .Build();

        FletCompilationResult compilation = FletCompilation.Create(source).Compile(host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        using FletVirtualMachine vm = new(compilation.Module!, host);
        Assert.True(vm.Execute().IsSuccess);
        Assert.Equal($"qualified native call{Environment.NewLine}", output.ToString());
    }

    [Fact]
    public void CompileModuleIl_MatchesVmForQualifiedFunctionsAndEvents()
    {
        using TemporaryModuleProject project = new();
        string entryPath = project.Write("main.flet", """
            include std as standard;
            include combat.events as combat;

            on combat.damaged(amount) {
                standard.print("damage", amount);
            }
            combat.applyDamage(9);
            """);
        project.Write("combat/events.flet", """
            export event damaged(amount: Int);
            export fun applyDamage(amount: Int): Void { emit damaged(amount); }
            """);

        StringWriter vmOutput = new();
        FletHost vmHost = new FletHostBuilder()
            .AddModule(new StandardFletModule(vmOutput), exposeGlobally: true)
            .Build();
        FletCompilationResult vmCompilation = CompileFile(entryPath, vmHost);
        Assert.True(vmCompilation.IsSuccess, FormatDiagnostics(vmCompilation));
        using FletVirtualMachine vm = new(vmCompilation.Module!, vmHost);
        Assert.True(vm.Execute().IsSuccess);

        StringWriter ilOutput = new();
        FletHost ilHost = new FletHostBuilder()
            .AddModule(new StandardFletModule(ilOutput), exposeGlobally: true)
            .Build();
        FletCompilationResult ilSource = CompileFile(entryPath, ilHost);
        Assert.True(ilSource.IsSuccess, FormatDiagnostics(ilSource));
        FletIlModuleCompilationResult ilCompilation = new FletIlCompiler(ilSource.Module!, ilHost).CompileModule();
        Assert.True(ilCompilation.IsSuccess, ilCompilation.FailureReason);
        using FletIlCompiledModule ilModule = ilCompilation.Module!;
        ilModule.Initialize();

        Assert.Equal($"damage 9{Environment.NewLine}", vmOutput.ToString());
        Assert.Equal(vmOutput.ToString(), ilOutput.ToString());
    }

    [Fact]
    public void CompileAndExecute_SupportsGroupedSourceImports()
    {
        using TemporaryModuleProject project = new();
        string entryPath = project.Write("main.flet", """
            import game.math.{add, subtract};

            var result = add(20, 5) + subtract(20, 5);
            """);
        project.Write("game/math.flet", """
            export fun add(left: Int, right: Int): Int { return left + right; }
            export fun subtract(left: Int, right: Int): Int { return left - right; }
            """);
        FletHost host = CreateStandardHost();

        FletCompilationResult compilation = CompileFile(entryPath, host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletVirtualMachine vm = new(compilation.Module!, host);
        Assert.True(vm.Execute().IsSuccess);
        Assert.True(vm.TryGetGlobal("result", out FletValue result));
        Assert.Equal(FletValue.FromInteger(40), result);
    }

    [Fact]
    public void CompileAndExecute_SupportsWildcardSourceImports()
    {
        using TemporaryModuleProject project = new();
        string entryPath = project.Write("main.flet", """
            import game.math.*;

            var result = multiply(6, 7);
            """);
        project.Write("game/math.flet", """
            export fun multiply(left: Int, right: Int): Int { return left * right; }
            fun privateHelper(): Int { return 0; }
            """);
        FletHost host = CreateStandardHost();

        FletCompilationResult compilation = CompileFile(entryPath, host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletVirtualMachine vm = new(compilation.Module!, host);
        Assert.True(vm.Execute().IsSuccess);
        Assert.True(vm.TryGetGlobal("result", out FletValue result));
        Assert.Equal(FletValue.FromInteger(42), result);
    }

    [Fact]
    public void Execute_MapsImportedFunctionErrorsToTheirSourceFile()
    {
        using TemporaryModuleProject project = new();
        string entryPath = project.Write("main.flet", """
            import game.failure.fail;

            var result = fail();
            """);
        string importedPath = project.Write("game/failure.flet", """
            export fun fail(): Int {
                return 10 / 0;
            }
            """);
        FletHost host = CreateStandardHost();
        FletCompilationResult compilation = CompileFile(entryPath, host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletExecutionResult execution = new FletVirtualMachine(compilation.Module!, host).Execute();

        Assert.False(execution.IsSuccess);
        Assert.Equal("FLET2002", execution.Error?.Code);
        Assert.Equal(importedPath, execution.Error?.FilePath);
        Assert.Equal(2, execution.Error?.Position.Line);
    }

    [Fact]
    public void CompileAndExecute_ImportsANonGlobalNativeFunction()
    {
        using TemporaryModuleProject project = new();
        string entryPath = project.Write("main.flet", """
            import tools.doubleValue;

            var result = doubleValue(21);
            """);
        FletHost host = new FletHostBuilder()
            .AddModule(new StandardFletModule(TextWriter.Null))
            .AddModule(new ToolsModule())
            .Build();

        FletCompilationResult compilation = CompileFile(entryPath, host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletVirtualMachine vm = new(compilation.Module!, host);
        FletExecutionResult execution = vm.Execute();
        Assert.True(execution.IsSuccess, execution.Error?.ToString());
        Assert.True(vm.TryGetGlobal("result", out FletValue result));
        Assert.Equal(FletValue.FromInteger(42), result);
    }

    [Fact]
    public void CompileAndExecute_SupportsGroupedAndWildcardNativeImports()
    {
        using TemporaryModuleProject groupedProject = new();
        string groupedEntry = groupedProject.Write("main.flet", """
            import tools.{doubleValue, tripleValue};

            var result = doubleValue(10) + tripleValue(10);
            """);
        FletHost host = new FletHostBuilder()
            .AddModule(new StandardFletModule(TextWriter.Null))
            .AddModule(new ToolsModule())
            .Build();
        FletCompilationResult groupedCompilation = CompileFile(groupedEntry, host);

        Assert.True(groupedCompilation.IsSuccess, FormatDiagnostics(groupedCompilation));
        FletVirtualMachine groupedVm = new(groupedCompilation.Module!, host);
        Assert.True(groupedVm.Execute().IsSuccess);
        Assert.True(groupedVm.TryGetGlobal("result", out FletValue groupedResult));
        Assert.Equal(FletValue.FromInteger(50), groupedResult);

        using TemporaryModuleProject wildcardProject = new();
        string wildcardEntry = wildcardProject.Write("main.flet", """
            import tools.*;

            var result = tripleValue(14);
            """);
        FletCompilationResult wildcardCompilation = CompileFile(wildcardEntry, host);

        Assert.True(wildcardCompilation.IsSuccess, FormatDiagnostics(wildcardCompilation));
        FletVirtualMachine wildcardVm = new(wildcardCompilation.Module!, host);
        Assert.True(wildcardVm.Execute().IsSuccess);
        Assert.True(wildcardVm.TryGetGlobal("result", out FletValue wildcardResult));
        Assert.Equal(FletValue.FromInteger(42), wildcardResult);
    }

    [Fact]
    public void Compile_ReportsConflictsIntroducedByWildcardImports()
    {
        using TemporaryModuleProject project = new();
        string entryPath = project.Write("main.flet", """
            import game.first.*;
            import game.second.*;
            """);
        project.Write("game/first.flet", "export fun run(): Int { return 1; }");
        project.Write("game/second.flet", "export fun run(): Int { return 2; }");

        FletCompilationResult compilation = CompileFile(entryPath, CreateStandardHost());

        Assert.Contains(compilation.Diagnostics, diagnostic => diagnostic.Code == "FLET1308");
    }

    [Fact]
    public void Compile_ValidatesRealTimeSafetyAcrossImportedFunctions()
    {
        using TemporaryModuleProject project = new();
        string entryPath = project.Write("main.flet", """
            import game.actions.runUnsafe;

            on game.update(dt: Float) {
                runUnsafe();
            }
            """);
        project.Write("game/actions.flet", """
            import tools.slowOperation;

            export fun runUnsafe(): Void {
                slowOperation();
            }
            """);
        FletHost host = new FletHostBuilder()
            .AddModule(new StandardFletModule(TextWriter.Null))
            .AddModule(new ToolsModule())
            .AddModule(new TestGameFletModule())
            .Build();

        FletCompilationResult compilation = CompileFile(entryPath, host);

        Diagnostic diagnostic = Assert.Single(compilation.Diagnostics);
        Assert.Equal("FLET5004", diagnostic.Code);
        Assert.Contains("slowOperation", diagnostic.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Compile_MapsImportedDiagnosticsToTheirSourceFile()
    {
        using TemporaryModuleProject project = new();
        string entryPath = project.Write("main.flet", "import game.failure.fail;");
        string importedPath = project.Write("game/failure.flet", """
            export fun fail(): Int {
                return missing;
            }
            """);

        FletCompilationResult compilation = CompileFile(entryPath, CreateStandardHost());

        Diagnostic diagnostic = Assert.Single(compilation.Diagnostics);
        Assert.Equal("FLET1202", diagnostic.Code);
        Assert.Equal(importedPath, diagnostic.FilePath);
        Assert.Equal(2, diagnostic.Position.Line);
    }

    [Fact]
    public void Compile_RejectsImportingAPrivateFunction()
    {
        using TemporaryModuleProject project = new();
        string entryPath = project.Write("main.flet", "import game.math.hidden;");
        project.Write("game/math.flet", "fun hidden(): Int { return 42; }");

        FletCompilationResult compilation = CompileFile(entryPath, CreateStandardHost());

        Diagnostic diagnostic = Assert.Single(compilation.Diagnostics);
        Assert.Equal("FLET1306", diagnostic.Code);
        Assert.Contains("does not export 'hidden'", diagnostic.Message, StringComparison.Ordinal);
        Assert.Equal(entryPath, diagnostic.FilePath);
    }

    [Fact]
    public void Compile_ReportsMissingModulesAndImportCycles()
    {
        using TemporaryModuleProject missingProject = new();
        string missingEntry = missingProject.Write("main.flet", "import game.missing.run;");
        FletCompilationResult missing = CompileFile(missingEntry, CreateStandardHost());

        using TemporaryModuleProject cycleProject = new();
        string cycleEntry = cycleProject.Write("main.flet", "import game.a.callA;");
        cycleProject.Write("game/a.flet", """
            import game.b.callB;
            export fun callA(): Int { return callB(); }
            """);
        cycleProject.Write("game/b.flet", """
            import game.a.callA;
            export fun callB(): Int { return callA(); }
            """);
        FletCompilationResult cycle = CompileFile(cycleEntry, CreateStandardHost());

        Assert.Contains(missing.Diagnostics, diagnostic => diagnostic.Code == "FLET1302");
        Assert.Contains(cycle.Diagnostics, diagnostic => diagnostic.Code == "FLET1303");
    }

    [Fact]
    public void Compile_RejectsExecutableTopLevelCodeInImportedModules()
    {
        using TemporaryModuleProject project = new();
        string entryPath = project.Write("main.flet", "import game.state.read;");
        project.Write("game/state.flet", """
            print("loading");
            export fun read(): Int { return 1; }
            """);

        FletCompilationResult compilation = CompileFile(entryPath, CreateStandardHost());

        Diagnostic diagnostic = Assert.Single(compilation.Diagnostics);
        Assert.Equal("FLET1307", diagnostic.Code);
        Assert.Contains("top-level statements", diagnostic.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ImportedModules_KeepTheirOwnVariables()
    {
        // A module's variables are its own state: set before the entry runs, each module after those it imports,
        // shared by every function of the module, and never visible under their names from another module.
        using TemporaryModuleProject project = new();
        string entryPath = project.Write("main.flet", """
            import game.state.{bump, read, label};
            import game.other.{peek};
            var score = 100;
            bump();
            bump();
            print(read());
            print(score);
            print(label());
            print(peek());
            """);
        project.Write("game/state.flet", """
            import game.other.{base};
            var score = base() + 10;
            const names: List<String> = ["a", "b"];
            export fun bump() { score += 1; }
            export fun read(): Int { return score; }
            export fun label(): String { return names[1] + str(score); }
            """);
        project.Write("game/other.flet", """
            var score = 5;
            export fun base(): Int { return score; }
            export fun peek(): Int { return score; }
            """);
        StringWriter output = new();
        FletHost host = new FletHostBuilder()
            .AddModule(new StandardFletModule(output), exposeGlobally: true)
            .Build();

        FletCompilationResult compilation = CompileFile(entryPath, host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletExecutionResult execution = new FletVirtualMachine(compilation.Module!, host).Execute();
        Assert.True(execution.IsSuccess, execution.Error?.Message);
        Assert.Equal(["17", "100", "b17", "5"], output.ToString().ReplaceLineEndings("\n").TrimEnd().Split('\n'));
    }

    [Fact]
    public void TheModuleVariablesExample_PrintsWhatItsExpectedFileSays()
    {
        // Examples/Froglet/module_variables: main.flet and scores/board.flet, its output in expected.txt.
        string folder = AppContext.BaseDirectory;
        while (!Directory.Exists(Path.Combine(folder, "Examples", "Froglet", "module_variables")))
            folder = Path.GetDirectoryName(folder) ?? throw new DirectoryNotFoundException("Examples/Froglet/module_variables");
        string example = Path.Combine(folder, "Examples", "Froglet", "module_variables");
        StringWriter output = new();
        FletHost host = new FletHostBuilder()
            .AddModule(new StandardFletModule(output), exposeGlobally: true)
            .Build();

        FletCompilationResult compilation = CompileFile(Path.Combine(example, "main.flet"), host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletExecutionResult execution = new FletVirtualMachine(compilation.Module!, host).Execute();
        Assert.True(execution.IsSuccess, execution.Error?.Message);
        Assert.Equal(File.ReadAllText(Path.Combine(example, "expected.txt")).ReplaceLineEndings("\n"),
            output.ToString().ReplaceLineEndings("\n"));
    }

    [Fact]
    public void ImportedModules_StillRunNoStatementOfTheirOwn()
    {
        using TemporaryModuleProject project = new();
        string entryPath = project.Write("main.flet", "import game.state.read;");
        project.Write("game/state.flet", """
            var score = 10;
            score = 3;
            export fun read(): Int { return score; }
            """);

        FletCompilationResult compilation = CompileFile(entryPath, CreateStandardHost());

        Assert.Contains(compilation.Diagnostics, diagnostic => diagnostic.Code == "FLET1307");
    }

    [Theory]
    [InlineData("export var answer: Int = 42;")]
    [InlineData("export Int answer = 42;")]
    // A constant is a literal of its type: not an expression, not a Float written into an Int, no other type.
    [InlineData("export const answer: Int = 40 + 2;")]
    [InlineData("export const answer: Int = 4.5;")]
    [InlineData("export const answer: String = 42;")]
    [InlineData("export const answer: Int? = 42;")]
    [InlineData("export const answer: List<Int> = [42];")]
    public void Compile_RejectsVariableExportsFromImportedModules(string declaration)
    {
        using TemporaryModuleProject project = new();
        string entryPath = project.Write("main.flet", "import game.state.answer;");
        project.Write("game/state.flet", declaration);

        FletCompilationResult compilation = CompileFile(entryPath, CreateStandardHost());

        Assert.Contains(compilation.Diagnostics, diagnostic => diagnostic.Code == "FLET1305");
    }

    [Fact]
    public void Compile_ExportedConstantsAreReadThroughAnAliasAnImportAndTheirOwnModule()
    {
        using TemporaryModuleProject project = new();
        string entryPath = project.Write("main.flet", """
            include game.tuning as tuning;
            import game.tuning.LIMIT;

            print(tuning.SPEED * 2.0, tuning.NAME, tuning.ENABLED, LIMIT, tuning.NEGATIVE, tuning.boosted(), tuning.WIDENED);
            Float typed = tuning.SPEED;
            Int count = LIMIT + 1;
            print(typed + 0.5, count, typeOf(tuning.WIDENED), tuning.NEGATIVE_ZERO);
            """);
        project.Write("game/tuning.flet", TuningModule);

        Assert.Equal("2.5 frog true 7 -3 8.75 2\n1.75 8 Float -0\n", RunPrints(entryPath));
    }

    [Fact]
    public void Compile_ExportedConstantsComeWithAnIncludeWithoutAlias()
    {
        using TemporaryModuleProject project = new();
        string entryPath = project.Write("main.flet", """
            include game.tuning;
            import game.other.*;

            print(SPEED, LIMIT, boosted(), OTHER);
            fun shadow(SPEED: Int): Int { return SPEED + LIMIT; }
            print(shadow(1));
            """);
        project.Write("game/tuning.flet", TuningModule);
        project.Write("game/other.flet", "export const OTHER: String = \"other\";");

        Assert.Equal("1.25 7 8.75 other\n8\n", RunPrints(entryPath));
    }

    [Theory]
    [InlineData("tuning.SPEED = 2.0;", "FLET1285")]
    [InlineData("print(tuning.SPEED());", "FLET1285")]
    [InlineData("Int wrong = tuning.NAME;", "FLET1215")]
    public void Compile_AnExportedConstantIsAConstant(string statement, string code)
    {
        using TemporaryModuleProject project = new();
        string entryPath = project.Write("main.flet", "include game.tuning as tuning;\n" + statement);
        project.Write("game/tuning.flet", TuningModule);

        FletCompilationResult compilation = CompileFile(entryPath, CreateStandardHost());

        Assert.Contains(compilation.Diagnostics, diagnostic => diagnostic.Code == code);
    }

    [Theory]
    [InlineData("export const SPEED: Float = 1.0;\nexport const SPEED: Float = 2.0;")]
    [InlineData("export const SPEED: Float = 1.0;\nexport fun SPEED(): Float { return 2.0; }")]
    [InlineData("export fun SPEED(): Float { return 2.0; }\nexport const SPEED: Float = 1.0;")]
    public void Compile_AnExportedConstantsNameIsItsOwn(string module)
    {
        using TemporaryModuleProject project = new();
        string entryPath = project.Write("main.flet", "include game.tuning as tuning;");
        project.Write("game/tuning.flet", module);

        FletCompilationResult compilation = CompileFile(entryPath, CreateStandardHost());

        Assert.Contains(compilation.Diagnostics, diagnostic => diagnostic.Code == "FLET1304");
    }

    private const string TuningModule = """
        export const SPEED: Float = 1.25;
        export const NAME = "frog";
        export const ENABLED: Bool = true;
        export const LIMIT: Int = 7;
        export const NEGATIVE: Int = -3;
        export const NEGATIVE_ZERO: Float = -0.0;
        export const WIDENED: Float = 2;
        export fun boosted(): Float { return SPEED * LIMIT; }
        """;

    private static string RunPrints(string entryPath)
    {
        using StringWriter output = new() { NewLine = "\n" };
        FletHost host = new FletHostBuilder().AddModule(new StandardFletModule(output), exposeGlobally: true).Build();
        FletCompilationResult compilation = CompileFile(entryPath, host);
        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        using FletVirtualMachine vm = new(compilation.Module!, host);
        FletExecutionResult execution = vm.Execute();
        Assert.True(execution.IsSuccess, execution.Error?.ToString());
        return output.ToString();
    }

    private static FletCompilationResult CompileFile(string filePath, FletHost host) =>
        FletCompilation.Create(File.ReadAllText(filePath), filePath).Compile(host);

    private static FletHost CreateStandardHost() => new FletHostBuilder()
        .AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true)
        .Build();

    private static string FormatDiagnostics(FletCompilationResult result) =>
        string.Join(Environment.NewLine, result.Diagnostics.Select(diagnostic => diagnostic.ToString()));

    private sealed class ToolsModule : IFletModule
    {
        public FletModuleInfo Info { get; } = new("tools", new Version(1, 0, 0), FletApiVersion.V1);

        public void Register(FletModuleBuilder module)
        {
            module.NativeFunction("doubleValue", 1, 1, DoubleValue, true, false);
            module.NativeFunction("tripleValue", 1, 1, TripleValue, true, false);
            module.NativeFunction("slowOperation", 0, 0, SlowOperation, false, false);
        }

        private static FletCallResult DoubleValue(
            ref FletCallContext context,
            ReadOnlySpan<FletValue> arguments) =>
            FletCallResult.Success(FletValue.FromInteger(arguments[0].AsInteger() * 2));

        private static FletCallResult TripleValue(
            ref FletCallContext context,
            ReadOnlySpan<FletValue> arguments) =>
            FletCallResult.Success(FletValue.FromInteger(arguments[0].AsInteger() * 3));

        private static FletCallResult SlowOperation(
            ref FletCallContext context,
            ReadOnlySpan<FletValue> arguments) =>
            FletCallResult.Success(FletValue.Null);
    }

    private sealed class TemporaryModuleProject : IDisposable
    {
        public TemporaryModuleProject()
        {
            RootPath = Path.Combine(Path.GetTempPath(), $"froglet-modules-{Guid.NewGuid():N}");
            Directory.CreateDirectory(RootPath);
        }

        public string RootPath { get; }

        /// <summary>
        /// Writes <paramref name="relativePath"/> (with <c>/</c> separators) and returns its full path with the
        /// platform's separators, as the compiler reports it (<c>game\failure.flet</c> on Windows).
        /// </summary>
        public string Write(string relativePath, string source)
        {
            string filePath = Path.GetFullPath(Path.Combine(RootPath, relativePath));
            Directory.CreateDirectory(Path.GetDirectoryName(filePath)!);
            File.WriteAllText(filePath, source);
            return filePath;
        }

        public void Dispose()
        {
            Directory.Delete(RootPath, recursive: true);
        }
    }
}
