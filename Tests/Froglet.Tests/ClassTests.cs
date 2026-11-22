using Froglet.Bytecode;
using Froglet.Compilation;
using Froglet.Diagnostics;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Froglet.Syntax;
using Xunit;

namespace Froglet.Tests;

public sealed class ClassTests
{
    [Fact]
    public void Parse_PreservesClassesFieldsMethodsAndMemberAssignments()
    {
        SyntaxTree tree = SyntaxTree.Parse("""
            class Counter {
                var value: Int = 0;
                fun add(amount: Int): Int {
                    this.value = this.value + amount;
                    return this.value;
                }
            }
            """);

        Assert.Empty(tree.Diagnostics);
        ClassDeclarationSyntax declaration = Assert.IsType<ClassDeclarationSyntax>(tree.Root.Statements[0]);
        Assert.Equal("Counter", declaration.Identifier.Text);
        Assert.IsType<VariableDeclarationSyntax>(declaration.Members[0]);
        FunctionDeclarationSyntax method = Assert.IsType<FunctionDeclarationSyntax>(declaration.Members[1]);
        ExpressionStatementSyntax statement = Assert.IsType<ExpressionStatementSyntax>(method.Body.Statements[0]);
        Assert.IsType<MemberAssignmentExpressionSyntax>(statement.Expression);
    }

    [Fact]
    public void Parse_PreservesTypedConstructorDeclarations()
    {
        SyntaxTree tree = SyntaxTree.Parse("""
            class Player {
                init(name: String, x: Float) {
                    this.name = name;
                }
                readonly name: String = "";
                var x: Float = 0.0;
            }
            """);

        Assert.Empty(tree.Diagnostics);
        ClassDeclarationSyntax declaration = Assert.IsType<ClassDeclarationSyntax>(tree.Root.Statements[0]);
        ConstructorDeclarationSyntax constructor = Assert.IsType<ConstructorDeclarationSyntax>(
            declaration.Members[0]);
        Assert.Equal(SyntaxKind.InitKeyword, constructor.InitKeyword.Kind);
        Assert.Collection(
            constructor.Parameters,
            parameter => Assert.Equal("String", parameter.Type?.Name),
            parameter => Assert.Equal("Float", parameter.Type?.Name));
        VariableDeclarationSyntax nameField = Assert.IsType<VariableDeclarationSyntax>(declaration.Members[1]);
        Assert.True(nameField.IsReadonly);
    }

    [Fact]
    public void Parse_PreservesPrivateAndReadonlyFieldModifiers()
    {
        SyntaxTree tree = SyntaxTree.Parse("""
            class Player {
                readonly name: String = "frog";
                private var health: Int = 100;
            }
            """);

        Assert.Empty(tree.Diagnostics);
        ClassDeclarationSyntax declaration = Assert.IsType<ClassDeclarationSyntax>(tree.Root.Statements[0]);
        VariableDeclarationSyntax nameField = Assert.IsType<VariableDeclarationSyntax>(declaration.Members[0]);
        VariableDeclarationSyntax healthField = Assert.IsType<VariableDeclarationSyntax>(declaration.Members[1]);
        Assert.True(nameField.IsReadonly);
        Assert.False(nameField.IsPrivate);
        Assert.True(healthField.IsPrivate);
        Assert.False(healthField.IsReadonly);
    }

    [Fact]
    public void Parse_PreservesAbstractClassesInterfacesAndInheritanceClauses()
    {
        SyntaxTree tree = SyntaxTree.Parse("""
            interface Named : Tagged {
                fun name(): String
            }

            abstract class Entity extends BaseEntity : Named, Updatable {
                abstract fun tick(dt: Float): Void
            }
            """);

        Assert.Empty(tree.Diagnostics);

        InterfaceDeclarationSyntax interfaceDeclaration =
            Assert.IsType<InterfaceDeclarationSyntax>(tree.Root.Statements[0]);
        Assert.Equal("Named", interfaceDeclaration.Identifier.Text);
        Assert.Collection(
            interfaceDeclaration.BaseInterfaces,
            type => Assert.Equal("Tagged", type.Name));

        ClassDeclarationSyntax classDeclaration = Assert.IsType<ClassDeclarationSyntax>(tree.Root.Statements[1]);
        Assert.True(classDeclaration.IsAbstract);
        Assert.Equal("Entity", classDeclaration.Identifier.Text);
        Assert.Equal("BaseEntity", classDeclaration.BaseType?.Name);
        Assert.Collection(
            classDeclaration.InterfaceTypes,
            type => Assert.Equal("Named", type.Name),
            type => Assert.Equal("Updatable", type.Name));

        FunctionDeclarationSyntax method = Assert.IsType<FunctionDeclarationSyntax>(classDeclaration.Members[0]);
        Assert.True(method.IsAbstract);
        Assert.False(method.HasBody);
    }

    [Fact]
    public void Parse_PreservesOverrideMethodsAndSuperReceivers()
    {
        SyntaxTree tree = SyntaxTree.Parse("""
            class Entity {
                fun describe(): String { return "entity"; }
            }

            class Player extends Entity {
                override fun describe(): String {
                    return super.describe() + ":player";
                }
            }
            """);

        Assert.Empty(tree.Diagnostics);
        ClassDeclarationSyntax declaration = Assert.IsType<ClassDeclarationSyntax>(tree.Root.Statements[1]);
        FunctionDeclarationSyntax method = Assert.IsType<FunctionDeclarationSyntax>(declaration.Members[0]);
        Assert.True(method.IsOverride);
        Assert.Equal(SyntaxKind.OverrideKeyword, method.OverrideKeyword?.Kind);
        ReturnStatementSyntax returnStatement = Assert.IsType<ReturnStatementSyntax>(method.Body!.Statements[0]);
        BinaryExpressionSyntax binary = Assert.IsType<BinaryExpressionSyntax>(returnStatement.Expression);
        CallExpressionSyntax call = Assert.IsType<CallExpressionSyntax>(binary.Left);
        MemberAccessExpressionSyntax member = Assert.IsType<MemberAccessExpressionSyntax>(call.Target);
        Assert.Equal(SyntaxKind.SuperKeyword, Assert.IsType<NameExpressionSyntax>(member.Receiver).IdentifierToken.Kind);
    }

    [Fact]
    public void CompileAndExecute_SupportsFieldsMethodsAndThis()
    {
        const string source = """
            class Counter {
                var value: Int = 0;

                fun add(amount: Int): Int {
                    this.value = this.value + amount;
                    return this.value;
                }
            }

            var counter: Counter = Counter();
            var first = counter.add(2);
            var second = counter.add(3);
            var result = counter.value;
            """;
        FletHost host = CreateHost();
        FletCompilationResult compilation = FletCompilation.Create(source, "classes.flet").Compile(host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletClass classDefinition = Assert.Single(compilation.Module!.Classes);
        Assert.Equal("Counter", classDefinition.Name);
        Assert.Equal("value", Assert.Single(classDefinition.Fields).Name);
        Assert.Equal("add", Assert.Single(classDefinition.Methods).Name);

        FletVirtualMachine vm = new(compilation.Module, host);
        FletExecutionResult execution = vm.Execute();

        Assert.True(execution.IsSuccess, execution.Error?.ToString());
        Assert.True(vm.TryGetGlobal("first", out FletValue first));
        Assert.True(vm.TryGetGlobal("second", out FletValue second));
        Assert.True(vm.TryGetGlobal("result", out FletValue result));
        Assert.Equal(FletValue.FromInteger(2), first);
        Assert.Equal(FletValue.FromInteger(5), second);
        Assert.Equal(FletValue.FromInteger(5), result);
    }

    [Fact]
    public void CompileAndExecute_SupportsTypedConstructorsAndReadonlyInitialization()
    {
        const string source = """
            class Player {
                readonly name: String = "unknown";
                var x: Float = 0.0;

                init(name: String, x: Float) {
                    if (name == "") {
                        return;
                    }
                    this.name = name;
                    this.x = x;
                }

                fun describe(): String {
                    return this.name;
                }
            }

            Player player = Player("Froggy", 24);
            Player early = Player("", 99);
            var name = player.describe();
            var x = player.x;
            var earlyName = early.name;
            var earlyX = early.x;
            """;
        FletHost host = CreateHost();
        FletCompilationResult compilation = FletCompilation.Create(source, "constructor.flet").Compile(host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletClass classDefinition = Assert.Single(compilation.Module!.Classes);
        FletConstructor constructor = Assert.IsType<FletConstructor>(classDefinition.Constructor);
        Assert.True(classDefinition.Fields[0].IsReadOnly);
        Assert.False(classDefinition.Fields[0].IsConst);
        Assert.Collection(
            constructor.Parameters,
            parameter => Assert.Equal(new FletParameterInfo("name", "String"), parameter),
            parameter => Assert.Equal(new FletParameterInfo("x", "Float"), parameter));

        FletVirtualMachine vm = new(compilation.Module, host);
        FletExecutionResult execution = vm.Execute();

        Assert.True(execution.IsSuccess, execution.Error?.ToString());
        Assert.True(vm.TryGetGlobal("name", out FletValue name));
        Assert.True(vm.TryGetGlobal("x", out FletValue x));
        Assert.True(vm.TryGetGlobal("earlyName", out FletValue earlyName));
        Assert.True(vm.TryGetGlobal("earlyX", out FletValue earlyX));
        Assert.Equal(FletValue.FromString("Froggy"), name);
        Assert.Equal(FletValue.FromFloat(24), x);
        Assert.Equal(FletValue.FromString("unknown"), earlyName);
        Assert.Equal(FletValue.FromFloat(0), earlyX);
    }

    [Fact]
    public void Compile_RequiresEveryNonDefaultFieldToBeInitializedByConstructors()
    {
        FletCompilationResult missingConstructor = FletCompilation.Create("""
            class Missing {
                var name: String;
            }
            """).Compile(CreateHost());
        FletCompilationResult missingBranch = FletCompilation.Create("""
            class Conditional {
                var name: String;

                init(name: String) {
                    if (name == "") {
                        this.name = name;
                    }
                }
            }
            """).Compile(CreateHost());

        Assert.Contains(missingConstructor.Diagnostics, diagnostic => diagnostic.Code == "FLET1433");
        Assert.Contains(missingBranch.Diagnostics, diagnostic => diagnostic.Code == "FLET1433");
    }

    [Fact]
    public void CompileAndExecute_AcceptsRequiredFieldsInitializedOnEveryConstructorPath()
    {
        const string source = """
            class Inventory {
                List<String> items;

                init(firstItem: String) {
                    this.items = List<String>();
                    this.items.add(firstItem);
                }
            }

            class Profile {
                var name: String;

                init(name: String) {
                    if (name == "") {
                        this.name = "anonymous";
                        return;
                    }
                    this.name = name;
                }
            }

            Inventory inventory = Inventory("potion");
            Profile profile = Profile("");
            var item = inventory.items[0];
            var name = profile.name;
            """;
        FletHost host = CreateHost();
        FletCompilationResult compilation = FletCompilation.Create(source, "constructor-fields.flet").Compile(host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletVirtualMachine vm = new(compilation.Module!, host);
        Assert.True(vm.Execute().IsSuccess);
        Assert.True(vm.TryGetGlobal("item", out FletValue item));
        Assert.True(vm.TryGetGlobal("name", out FletValue name));
        Assert.Equal(FletValue.FromString("potion"), item);
        Assert.Equal(FletValue.FromString("anonymous"), name);
    }

    [Fact]
    public void Compile_TracksRequiredFieldsAcrossTryCatchAndFinally()
    {
        FletCompilationResult validCatch = FletCompilation.Create("""
            class Profile {
                String name;
                init(useFallback: Bool) {
                    try {
                        if (useFallback) { throw Error("fallback"); }
                        this.name = "frog";
                    }
                    catch (error: Error) {
                        this.name = "anonymous";
                    }
                }
            }
            """).Compile(CreateHost());
        FletCompilationResult validFinally = FletCompilation.Create("""
            class Profile {
                String name;
                init() {
                    try { Int value = 1; }
                    finally { this.name = "frog"; }
                }
            }
            """).Compile(CreateHost());
        FletCompilationResult invalidCatch = FletCompilation.Create("""
            class Profile {
                String name;
                init() {
                    try { this.name = "frog"; }
                    catch (error: Error) { print(error.message); }
                }
            }
            """).Compile(CreateHost());

        Assert.True(validCatch.IsSuccess, FormatDiagnostics(validCatch));
        Assert.True(validFinally.IsSuccess, FormatDiagnostics(validFinally));
        Assert.Contains(invalidCatch.Diagnostics, diagnostic => diagnostic.Code == "FLET1433");
    }

    [Fact]
    public void Compile_PromotesTryVariablesOnlyWhenEveryCatchTerminates()
    {
        FletCompilationResult promoted = FletCompilation.Create("""
            fun read(): Int {
                try { Int value = 7; }
                catch (error: Error) { return 0; }
                return value;
            }
            Int result = read();
            """).Compile(CreateHost());
        FletCompilationResult scoped = FletCompilation.Create("""
            fun read(): Int {
                try { Int value = 7; }
                catch (error: Error) { print(error.message); }
                return value;
            }
            """).Compile(CreateHost());

        Assert.True(promoted.IsSuccess, FormatDiagnostics(promoted));
        Assert.Contains(scoped.Diagnostics, diagnostic => diagnostic.Code == "FLET1202");
    }

    [Fact]
    public void Compile_RequiresArgumentsWhenAClassDeclaresOnlyParameterizedInit()
    {
        const string classSource = """
            class Inventory {
                List<String> items;

                init(firstItem: String) {
                    this.items = List<String>();
                    this.items.add(firstItem);
                }
            }
            """;
        FletCompilationResult missingArgument = FletCompilation.Create(classSource + "\nInventory inventory;")
            .Compile(CreateHost());
        FletCompilationResult nullableInventory = FletCompilation.Create(classSource + "\nInventory? inventory;")
            .Compile(CreateHost());

        Assert.Contains(missingArgument.Diagnostics, diagnostic => diagnostic.Code == "FLET1234");
        Assert.True(nullableInventory.IsSuccess, FormatDiagnostics(nullableInventory));
    }

    [Fact]
    public void CompileAndExecute_DispatchesMethodsAcrossAbstractClassesAndInterfaces()
    {
        const string source = """
            interface Named {
                fun name(): String
            }

            abstract class Entity : Named {
                readonly id: Int = 7;
                abstract fun speed(): Int

                fun describe(): String {
                    return this.name() + ":fast";
                }
            }

            class Frog extends Entity {
                fun name(): String {
                    return "frog";
                }

                fun speed(): Int {
                    return 12;
                }
            }

            Named named = Frog();
            Entity entity = Frog();
            var nameValue = named.name();
            var speedValue = entity.speed();
            var summary = entity.describe();
            var identifier = entity.id;
            """;
        FletHost host = CreateHost();
        FletCompilationResult compilation = FletCompilation.Create(source, "inheritance.flet").Compile(host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletVirtualMachine vm = new(compilation.Module!, host);
        FletExecutionResult execution = vm.Execute();

        Assert.True(execution.IsSuccess, execution.Error?.ToString());
        Assert.True(vm.TryGetGlobal("nameValue", out FletValue nameValue));
        Assert.True(vm.TryGetGlobal("speedValue", out FletValue speedValue));
        Assert.True(vm.TryGetGlobal("summary", out FletValue summary));
        Assert.True(vm.TryGetGlobal("identifier", out FletValue identifier));
        Assert.Equal(FletValue.FromString("frog"), nameValue);
        Assert.Equal(FletValue.FromInteger(12), speedValue);
        Assert.Equal(FletValue.FromString("frog:fast"), summary);
        Assert.Equal(FletValue.FromInteger(7), identifier);
    }

    [Fact]
    public void CompileAndExecute_SupportsExplicitOverridesAndSuperCalls()
    {
        const string source = """
            class Entity {
                fun describe(): String {
                    return "entity";
                }
            }

            class Player extends Entity {
                override fun describe(): String {
                    return super.describe() + ":player";
                }
            }

            var result = Player().describe();
            """;
        FletHost host = CreateHost();
        FletCompilationResult compilation = FletCompilation.Create(source, "override.flet").Compile(host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletVirtualMachine vm = new(compilation.Module!, host);
        FletExecutionResult execution = vm.Execute();

        Assert.True(execution.IsSuccess, execution.Error?.ToString());
        Assert.True(vm.TryGetGlobal("result", out FletValue result));
        Assert.Equal(FletValue.FromString("entity:player"), result);
    }

    [Fact]
    public void Compile_ValidatesConstructorArityTypesAndDeclarations()
    {
        FletCompilationResult wrongCall = FletCompilation.Create("""
            class Player {
                var name: String = "";
                init(name: String) { this.name = name; }
            }
            var missing = Player();
            var wrong = Player(42);
            """).Compile(CreateHost());
        // Two constructors with the same parameter types; init() and init(name: String) are an overload set.
        FletCompilationResult duplicate = FletCompilation.Create("""
            class Player {
                init(name: String) {}
                init(label: String) {}
            }
            """).Compile(CreateHost());
        FletCompilationResult explicitReturn = FletCompilation.Create("""
            class Player {
                init() { return 42; }
            }
            """).Compile(CreateHost());
        FletCompilationResult foreignConstantMutation = FletCompilation.Create("""
            class Player {
                const name: String = "unknown";
                init(other: Player) { other.name = "changed"; }
            }
            """).Compile(CreateHost());
        FletCompilationResult constantInitialization = FletCompilation.Create("""
            class Player {
                const name: String = "unknown";
                init(name: String) { this.name = name; }
            }
            """).Compile(CreateHost());
        FletCompilationResult privateFieldRead = FletCompilation.Create("""
            class Vault {
                private var code: Int = 7;
            }

            var vault = Vault();
            var leaked = vault.code;
            """).Compile(CreateHost());
        FletCompilationResult readonlyExternalWrite = FletCompilation.Create("""
            class Player {
                readonly name: String = "unknown";
            }

            var player = Player();
            player.name = "changed";
            """).Compile(CreateHost());

        Assert.Contains(wrongCall.Diagnostics, diagnostic => diagnostic.Code == "FLET1205");
        Assert.Contains(wrongCall.Diagnostics, diagnostic => diagnostic.Code == "FLET1216");
        Assert.Contains(duplicate.Diagnostics, diagnostic => diagnostic.Code == "FLET1402");
        Assert.Contains(explicitReturn.Diagnostics, diagnostic => diagnostic.Code == "FLET1408");
        Assert.Contains(foreignConstantMutation.Diagnostics, diagnostic => diagnostic.Code == "FLET1404");
        Assert.Contains(constantInitialization.Diagnostics, diagnostic => diagnostic.Code == "FLET1404");
        Assert.Contains(privateFieldRead.Diagnostics, diagnostic => diagnostic.Code == "FLET1411");
        Assert.Contains(readonlyExternalWrite.Diagnostics, diagnostic => diagnostic.Code == "FLET1412");
    }

    [Fact]
    public void Compile_ValidatesAbstractAndInterfaceContracts()
    {
        FletCompilationResult invalidInterfaceBody = FletCompilation.Create("""
            interface Named {
                fun name(): String { return "frog"; }
            }
            """).Compile(CreateHost());
        FletCompilationResult missingImplementation = FletCompilation.Create("""
            interface Named {
                fun name(): String
            }

            class Frog : Named {
            }
            """).Compile(CreateHost());
        FletCompilationResult signatureMismatch = FletCompilation.Create("""
            abstract class Entity {
                abstract fun speed(): Int
            }

            class Frog extends Entity {
                fun speed(value: Int): Int { return value; }
            }
            """).Compile(CreateHost());
        FletCompilationResult abstractInstantiation = FletCompilation.Create("""
            abstract class Entity {
                abstract fun speed(): Int
            }

            var entity = Entity();
            """).Compile(CreateHost());
        FletCompilationResult interfaceInstantiation = FletCompilation.Create("""
            interface Named {
                fun name(): String
            }

            var named = Named();
            """).Compile(CreateHost());

        Assert.Contains(invalidInterfaceBody.Diagnostics, diagnostic => diagnostic.Code == "FLET1416");
        Assert.Contains(missingImplementation.Diagnostics, diagnostic => diagnostic.Code == "FLET1426");
        // speed(value: Int) is a new overload, disjoint from speed(), so speed() stays unimplemented.
        Diagnostic unimplemented = Assert.Single(signatureMismatch.Diagnostics);
        Assert.Equal("FLET1426", unimplemented.Code);
        Assert.Contains("speed(value: Int)", unimplemented.Message, StringComparison.Ordinal);
        Assert.Contains(abstractInstantiation.Diagnostics, diagnostic => diagnostic.Code == "FLET1428");
        Assert.Contains(interfaceInstantiation.Diagnostics, diagnostic => diagnostic.Code == "FLET1427");
    }

    [Fact]
    public void Compile_RejectsAnOverrideWithoutAnInheritedMethod()
    {
        FletCompilationResult compilation = FletCompilation.Create("""
            class Entity {
                fun update(): Void { }
            }

            class Player extends Entity {
                override fun missing(): Void { }
            }
            """).Compile(CreateHost());

        Assert.Contains(compilation.Diagnostics, diagnostic => diagnostic.Code == "FLET1430");
    }

    [Fact]
    public void Execute_EnforcesTypedFieldsAcrossDynamicConstructorArguments()
    {
        const string source = """
            fun dynamic(value) { return value; }

            class Player {
                readonly name: String = "unknown";
                init(name) { this.name = dynamic(name); }
            }

            var player = Player(42);
            """;
        FletHost host = CreateHost();
        FletCompilationResult compilation = FletCompilation.Create(source, "dynamic-constructor.flet").Compile(host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletExecutionResult execution = new FletVirtualMachine(compilation.Module!, host).Execute();

        Assert.False(execution.IsSuccess);
        Assert.Equal("FLET2403", execution.Error?.Code);
        Assert.Contains("expects 'String'", execution.Error?.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void CompileAndExecute_AllowsReadonlyWritesInsideTheDeclaringClass()
    {
        const string source = """
            class Player {
                readonly name: String = "unknown";

                fun rename(next: String): Void {
                    this.name = next;
                }
            }

            var player = Player();
            player.rename("Froggy");
            var result = player.name;
            """;
        FletHost host = CreateHost();
        FletCompilationResult compilation = FletCompilation.Create(source).Compile(host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        using FletVirtualMachine vm = new(compilation.Module!, host);
        Assert.True(vm.Execute().IsSuccess);
        Assert.True(vm.TryGetGlobal("result", out FletValue result));
        Assert.Equal(FletValue.FromString("Froggy"), result);
    }

    [Fact]
    public void Execute_UsesStableIdentityForObjectEqualityAndHashing()
    {
        const string source = """
            class Enemy {
                var health: Int = 100;
            }

            var first = Enemy();
            var alias = first;
            var second = Enemy();
            var same = first == alias;
            var different = first != second;
            """;
        FletHost host = CreateHost();
        FletCompilationResult compilation = FletCompilation.Create(source).Compile(host);
        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletVirtualMachine vm = new(compilation.Module!, host);

        Assert.True(vm.Execute().IsSuccess);
        Assert.True(vm.TryGetGlobal("first", out FletValue first));
        Assert.True(vm.TryGetGlobal("alias", out FletValue alias));
        Assert.True(vm.TryGetGlobal("second", out FletValue second));
        Assert.True(vm.TryGetGlobal("same", out FletValue same));
        Assert.True(vm.TryGetGlobal("different", out FletValue different));
        Assert.Equal(first, alias);
        Assert.Equal(first.GetHashCode(), alias.GetHashCode());
        Assert.NotEqual(first, second);
        Assert.Equal(FletValue.True, same);
        Assert.Equal(FletValue.True, different);
        Assert.StartsWith("<Enemy #", first.ToDisplayString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Compile_RejectsConstantFieldMutationAndNonLiteralDefaults()
    {
        FletCompilationResult constantMutation = FletCompilation.Create("""
            class Config {
                const version: Int = 1;
                fun change(): Void { this.version = 2; }
            }
            """).Compile(CreateHost());
        FletCompilationResult nonLiteralDefault = FletCompilation.Create("""
            class Invalid {
                var value: Int = 1 + 2;
            }
            """).Compile(CreateHost());

        Assert.Contains(constantMutation.Diagnostics, diagnostic => diagnostic.Code == "FLET1404");
        Assert.Contains(nonLiteralDefault.Diagnostics, diagnostic => diagnostic.Code == "FLET1405");
    }

    [Fact]
    public void Compile_RejectsInvalidStructInheritanceAndStaticMemberUsage()
    {
        FletCompilationResult invalidStruct = FletCompilation.Create("""
            class Entity {}
            abstract struct Invalid extends Entity {}
            """).Compile(CreateHost());
        FletCompilationResult invalidStaticMethod = FletCompilation.Create("""
            class Base { fun run(): Void {} }
            class Invalid extends Base {
                static override fun run(): Void {}
            }
            """).Compile(CreateHost());
        FletCompilationResult missingStaticMember = FletCompilation.Create("""
            class Counter { Int value = 0; }
            Int value = Counter.value;
            """).Compile(CreateHost());

        Assert.Contains(invalidStruct.Diagnostics, diagnostic => diagnostic.Code == "FLET1436");
        Assert.Contains(invalidStaticMethod.Diagnostics, diagnostic => diagnostic.Code == "FLET1437");
        Assert.Contains(missingStaticMember.Diagnostics, diagnostic => diagnostic.Code == "FLET1438");
    }

    [Fact]
    public void Compile_RejectsObjectCreationInsideRealTimeCallbacks()
    {
        FletCompilationResult compilation = FletCompilation.Create("""
            class Particle {
                var life: Float = 1.0;
            }

            on game.update(dt: Float) {
                var particle = Particle();
            }
            """).Compile(CreateHost());

        var diagnostic = Assert.Single(compilation.Diagnostics);
        Assert.Equal("FLET5004", diagnostic.Code);
        Assert.Contains("allocates", diagnostic.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Compile_ValidatesRealTimeSafetyTransitivelyAcrossMethods()
    {
        FletCompilationResult compilation = FletCompilation.Create("""
            class Worker {
                fun outer(): Void { this.inner(); }
                fun inner(): Void { "unsafe".substring(0); }
            }

            var worker: Worker = Worker();
            on game.update(dt: Float) {
                worker.outer();
            }
            """).Compile(CreateHost());

        var diagnostic = Assert.Single(compilation.Diagnostics);
        Assert.Equal("FLET5004", diagnostic.Code);
        Assert.Contains("String.substring", diagnostic.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Execute_EnforcesTypedFieldsAtDynamicBoundaries()
    {
        const string source = """
            fun dynamic(value) { return value; }

            class Score {
                var value: Int = 0;
                fun set(next): Void { this.value = dynamic(next); }
            }

            var score = Score();
            score.set("wrong");
            """;
        FletHost host = CreateHost();
        FletCompilationResult compilation = FletCompilation.Create(source, "field-type.flet").Compile(host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletExecutionResult execution = new FletVirtualMachine(compilation.Module!, host).Execute();

        Assert.False(execution.IsSuccess);
        Assert.Equal("FLET2403", execution.Error?.Code);
        Assert.Contains("expects 'Int'", execution.Error?.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Execute_RejectsAClassChangedBehindAnInferredType()
    {
        const string source = """
            class First {
                var value: Int = 1;
            }
            class Second {
                var other: Int = 2;
            }

            var item = First();
            item = Second();
            var result = item.value;
            """;
        FletHost host = CreateHost();
        FletCompilationResult compilation = FletCompilation.Create(source, "dynamic-class.flet").Compile(host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletExecutionResult execution = new FletVirtualMachine(compilation.Module!, host).Execute();

        Assert.False(execution.IsSuccess);
        Assert.Equal("FLET2401", execution.Error?.Code);
        Assert.Equal("dynamic-class.flet", execution.Error?.FilePath);
    }

    private static FletHost CreateHost() => new FletHostBuilder()
        .AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true)
        .AddModule(new TestGameFletModule())
        .Build();

    private static string FormatDiagnostics(FletCompilationResult result) =>
        string.Join(Environment.NewLine, result.Diagnostics.Select(diagnostic => diagnostic.ToString()));
}
