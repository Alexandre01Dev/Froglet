package com.frogengine.froglet.run;

import org.junit.Test;

import java.nio.charset.StandardCharsets;
import java.nio.file.Path;
import java.util.List;

import static org.junit.Assert.assertEquals;
import static org.junit.Assert.assertTrue;

public final class FrogletRunnerCommandTest {
    @Test
    public void pluginRegistersTheFrogletRunAction() throws Exception {
        try (var stream = getClass().getResourceAsStream("/META-INF/plugin.xml")) {
            assertTrue(stream != null);
            String pluginXml = new String(stream.readAllBytes(), StandardCharsets.UTF_8);
            assertTrue(pluginXml.contains("id=\"Froglet.RunFile\""));
            assertTrue(pluginXml.contains("com.frogengine.froglet.run.FrogletRunFileAction"));
        }
    }

    @Test
    public void buildsVmCommandWithStandaloneRunnerOptions() {
        Path root = Path.of("/repo");
        assertEquals(List.of(
            "dotnet", "run", "--project", root.resolve("Core/Core.csproj").toString(), "--",
            root.resolve("Examples/Froglet/main.flet").toString(), "--mode", "vm",
            "--max-instructions", "5000", "--width", "1280", "--height", "720", "--title", "Froglet Game"
        ), FrogletRunnerCommand.build(
            root.resolve("Core/Core.csproj"),
            root.resolve("Examples/Froglet/main.flet"),
            new FrogletRunnerCommand.Options(
                FrogletRunnerCommand.Mode.VM,
                "",
                List.of(),
                FrogletRunnerCommand.BudgetMode.OFF,
                "5000",
                "1280",
                "720",
                "Froglet Game"
            )
        ));
    }

    @Test
    public void buildsVmFunctionCommandWithScalarArgumentsAndIndependentBudget() {
        Path root = Path.of("/repo");
        FrogletRunnerCommand.Options options = new FrogletRunnerCommand.Options(
            FrogletRunnerCommand.Mode.VM,
            "kernel",
            List.of("250000", "true", "null", "hello"),
            FrogletRunnerCommand.BudgetMode.OFF,
            "8000",
            "",
            "",
            ""
        );

        assertEquals(List.of(
            "dotnet", "run", "--project", root.resolve("Core/Core.csproj").toString(), "--",
            root.resolve("script.flet").toString(), "--mode", "vm", "--function", "kernel",
            "--arg", "250000", "--arg", "true", "--arg", "null", "--arg", "hello",
            "--max-instructions", "8000"
        ), FrogletRunnerCommand.build(
            root.resolve("Core/Core.csproj"),
            root.resolve("script.flet"),
            options
        ));
        FrogletRunnerCommand.BackendStatus status = FrogletRunnerCommand.backendStatus(options);
        assertEquals("VM (function)", status.label());
        assertTrue(status.description().contains("preserves its globals"));
        assertTrue(status.description().contains("independent exact instruction budget"));
        assertTrue(status.description().contains("scalars only"));
        assertTrue(status.description().contains("Core window projects are unsupported"));
    }

    @Test
    public void buildsWholeFileIlPreferredCommandWithoutAFunction() {
        Path root = Path.of("/repo");
        assertEquals(List.of(
            "dotnet", "run", "--project", root.resolve("Core/Core.csproj").toString(), "--",
            root.resolve("hello.flet").toString(), "--mode", "il"
        ), FrogletRunnerCommand.build(
            root.resolve("Core/Core.csproj"),
            root.resolve("hello.flet"),
            new FrogletRunnerCommand.Options(
                FrogletRunnerCommand.Mode.IL,
                "",
                List.of(),
                FrogletRunnerCommand.BudgetMode.OFF,
                "",
                "",
                "",
                ""
            )
        ));
        FrogletRunnerCommand.BackendStatus status = FrogletRunnerCommand.backendStatus(
            new FrogletRunnerCommand.Options(
                FrogletRunnerCommand.Mode.IL,
                "",
                List.of(),
                FrogletRunnerCommand.BudgetMode.OFF,
                "",
                "",
                "",
                ""
            )
        );
        assertEquals("IL preferred · backend reported by runner", status.label());
        assertTrue(status.description().contains("one shared typed .NET IL module"));
        assertTrue(status.description().contains("initializer plus event handlers"));
        assertTrue(status.description().contains("preserving globals, collections, and objects"));
        assertTrue(status.description().contains("unsupported mixed VM/IL cases remain explicit"));
        assertTrue(status.description().contains("recommended performance default"));
    }

    @Test
    public void acceptsProjectManifestAndStartupOverrides() {
        Path root = Path.of("/repo");
        Path manifest = root.resolve("froglet.fletproj");
        FrogletRunnerCommand.Options projectStartup = new FrogletRunnerCommand.Options(
            FrogletRunnerCommand.Mode.VM, "", "", false, List.of(),
            FrogletRunnerCommand.BudgetMode.OFF, "", "", "", "");
        assertEquals(List.of(
            "dotnet", "run", "--project", root.resolve("Core/Core.csproj").toString(), "--",
            manifest.toString(), "--mode", "vm"
        ), FrogletRunnerCommand.build(root.resolve("Core/Core.csproj"), manifest, projectStartup));

        FrogletRunnerCommand.Options event = new FrogletRunnerCommand.Options(
            FrogletRunnerCommand.Mode.VM, "", "game.start", false, List.of("42"),
            FrogletRunnerCommand.BudgetMode.OFF, "", "", "", "");
        assertTrue(FrogletRunnerCommand.build(root.resolve("Core/Core.csproj"), manifest, event)
            .containsAll(List.of("--event", "game.start", "--arg", "42")));

        FrogletRunnerCommand.Options rootOverride = new FrogletRunnerCommand.Options(
            FrogletRunnerCommand.Mode.VM, "", "", true, List.of(),
            FrogletRunnerCommand.BudgetMode.OFF, "", "", "", "");
        assertTrue(FrogletRunnerCommand.build(root.resolve("Core/Core.csproj"), manifest, rootOverride)
            .contains("--root"));
    }

    @Test(expected = IllegalArgumentException.class)
    public void rejectsConflictingStartupOverrides() {
        FrogletRunnerCommand.build(
            Path.of("/repo/Core/Core.csproj"),
            Path.of("/repo/froglet.fletproj"),
            new FrogletRunnerCommand.Options(
                FrogletRunnerCommand.Mode.VM, "main", "game.start", true, List.of(),
                FrogletRunnerCommand.BudgetMode.OFF, "", "", "", "")
        );
    }

    @Test
    public void buildsStrictIlCommandWithFunctionAndRepeatableArguments() {
        Path root = Path.of("/repo");
        assertEquals(List.of(
            "dotnet", "run", "--project", root.resolve("Core/Core.csproj").toString(), "--",
            root.resolve("script.flet").toString(), "--mode", "il", "--function", "kernel",
            "--arg", "42", "--arg", "true", "--arg", "hello world"
        ), FrogletRunnerCommand.build(
            root.resolve("Core/Core.csproj"),
            root.resolve("script.flet"),
            new FrogletRunnerCommand.Options(
                FrogletRunnerCommand.Mode.IL,
                "kernel",
                List.of("42", "true", "hello world"),
                FrogletRunnerCommand.BudgetMode.OFF,
                "",
                "",
                "",
                ""
            )
        ));
        FrogletRunnerCommand.BackendStatus status = FrogletRunnerCommand.backendStatus(
            new FrogletRunnerCommand.Options(
                FrogletRunnerCommand.Mode.IL,
                "kernel",
                List.of("42"),
                FrogletRunnerCommand.BudgetMode.OFF,
                "",
                "",
                "",
                ""
            )
        );
        assertTrue(status.description().contains("All Froglet bytecode opcodes are IL-capable"));
        assertTrue(status.description().contains("never falls back"));
    }

    @Test(expected = IllegalArgumentException.class)
    public void rejectsArgumentsWithoutAFunction() {
        FrogletRunnerCommand.build(
            Path.of("/repo/Core/Core.csproj"),
            Path.of("/repo/script.flet"),
            new FrogletRunnerCommand.Options(
                FrogletRunnerCommand.Mode.VM,
                "",
                List.of("42"),
                FrogletRunnerCommand.BudgetMode.OFF,
                "",
                "",
                "",
                ""
            )
        );
    }

    @Test
    public void buildsSafeAndExactIlBudgets() {
        Path core = Path.of("/repo/Core/Core.csproj");
        Path script = Path.of("/repo/script.flet");
        FrogletRunnerCommand.Options safe = new FrogletRunnerCommand.Options(
            FrogletRunnerCommand.Mode.IL,
            "kernel",
            List.of("42"),
            FrogletRunnerCommand.BudgetMode.SAFE,
            "10000000",
            "",
            "",
            ""
        );
        FrogletRunnerCommand.Options exact = new FrogletRunnerCommand.Options(
            FrogletRunnerCommand.Mode.IL,
            "kernel",
            List.of("42"),
            FrogletRunnerCommand.BudgetMode.EXACT,
            "10000000",
            "",
            "",
            ""
        );
        FrogletRunnerCommand.Options defaultSafe = new FrogletRunnerCommand.Options(
            FrogletRunnerCommand.Mode.IL,
            "kernel",
            List.of("42"),
            FrogletRunnerCommand.BudgetMode.OFF,
            "10000000",
            "",
            "",
            ""
        );

        assertTrue(FrogletRunnerCommand.build(core, script, safe).containsAll(
            List.of("--max-instructions", "10000000", "--budget-mode", "safe")
        ));
        assertTrue(FrogletRunnerCommand.build(core, script, exact).containsAll(
            List.of("--max-instructions", "10000000", "--budget-mode", "exact")
        ));
        assertTrue(FrogletRunnerCommand.build(core, script, defaultSafe).contains("--max-instructions"));
        assertTrue(!FrogletRunnerCommand.build(core, script, defaultSafe).contains("--budget-mode"));
        assertTrue(FrogletRunnerCommand.backendStatus(safe).description().contains("count is approximate"));
        assertTrue(FrogletRunnerCommand.backendStatus(exact).description().contains("deterministically counts"));
        assertTrue(FrogletRunnerCommand.backendStatus(defaultSafe).description().contains("safe budgeting by default"));
    }

    @Test(expected = IllegalArgumentException.class)
    public void rejectsIlBudgetModeWithoutALimit() {
        FrogletRunnerCommand.build(
            Path.of("/repo/Core/Core.csproj"),
            Path.of("/repo/script.flet"),
            new FrogletRunnerCommand.Options(
                FrogletRunnerCommand.Mode.IL,
                "",
                List.of(),
                FrogletRunnerCommand.BudgetMode.SAFE,
                "",
                "",
                "",
                ""
            )
        );
    }

    @Test(expected = IllegalArgumentException.class)
    public void rejectsIlBudgetModeInVm() {
        FrogletRunnerCommand.build(
            Path.of("/repo/Core/Core.csproj"),
            Path.of("/repo/script.flet"),
            new FrogletRunnerCommand.Options(
                FrogletRunnerCommand.Mode.VM,
                "",
                List.of(),
                FrogletRunnerCommand.BudgetMode.EXACT,
                "5000",
                "",
                "",
                ""
            )
        );
    }

    @Test
    public void discoversCoreFromAnEntryParent() {
        Path root = Path.of("/repo");
        Path core = root.resolve("Core/Core.csproj");
        assertEquals(core, FrogletRunnerCommand.findCoreProject(
            root.resolve("Examples/Froglet/main.flet"),
            root,
            core::equals
        ));
    }

    private static FrogletRunnerCommand.Options plain(FrogletRunnerCommand.Mode mode) {
        return new FrogletRunnerCommand.Options(mode, "", "", false, List.of(),
            FrogletRunnerCommand.BudgetMode.OFF, "", "", "", "");
    }

    @Test
    public void frogRunsTheNativeBackendWithDevForTheDevBuild() {
        Path file = Path.of("/work/hello.flet").toAbsolutePath().normalize();
        List<String> frog = List.of("dotnet", "/f/frog.dll");
        assertEquals(List.of("dotnet", "/f/frog.dll", "run", file.toString(), "--native"),
            FrogletRunnerCommand.buildFrog(frog, file, plain(FrogletRunnerCommand.Mode.NATIVE)));
        assertEquals(List.of("frog", "run", file.toString(), "--native", "--dev"),
            FrogletRunnerCommand.buildFrog(List.of("frog"), file, plain(FrogletRunnerCommand.Mode.NATIVE_DEV)));
        assertEquals(List.of("frog", "run", file.toString(), "--il"),
            FrogletRunnerCommand.buildFrog(List.of("frog"), file, plain(FrogletRunnerCommand.Mode.IL)));
        assertEquals(List.of("frog", "build", "--target", "web", file.toString()),
            FrogletRunnerCommand.buildFrog(List.of("frog"), file, plain(FrogletRunnerCommand.Mode.WEB)));
        // A project runs from its folder, so frog runs its startup entry.
        Path manifest = Path.of("/work/game/project.pad").toAbsolutePath().normalize();
        assertEquals(List.of("frog", "run", "--native"),
            FrogletRunnerCommand.buildFrog(List.of("frog"), manifest, plain(FrogletRunnerCommand.Mode.NATIVE)));
    }

    @Test(expected = IllegalArgumentException.class)
    public void theCoreRunnerRefusesTheNativeBackend() {
        FrogletRunnerCommand.build(Path.of("/repo/Core/Core.csproj"), Path.of("/repo/a.flet"),
            plain(FrogletRunnerCommand.Mode.NATIVE));
    }

    @Test(expected = IllegalArgumentException.class)
    public void theNativeBackendHasNoEvents() {
        FrogletRunnerCommand.buildFrog(List.of("frog"), Path.of("/w/a.flet"), new FrogletRunnerCommand.Options(
            FrogletRunnerCommand.Mode.NATIVE, "", "game.start", false, List.of(),
            FrogletRunnerCommand.BudgetMode.OFF, "", "", "", ""));
    }

    @Test
    public void findsTheCheckoutsCliBeforeThePath() {
        Path repo = Path.of("/repo").toAbsolutePath().normalize();
        Path dll = repo.resolve(Path.of("Tools", "FrogCli", "bin", "Release", "net10.0", "frog.dll"));
        Path onPath = Path.of("/usr/bin").toAbsolutePath().resolve("frog");
        java.util.Set<Path> files = java.util.Set.of(repo.resolve("Froglet.sln"), dll, onPath);
        assertEquals(List.of("dotnet", dll.toString()), FrogletRunnerCommand.findFrog(
            repo.resolve("Examples/a.flet"), null, onPath.getParent().toString(), Path.of("/home/me"), false, files::contains));
        assertEquals(List.of(onPath.toString()), FrogletRunnerCommand.findFrog(
            Path.of("/elsewhere/a.flet"), null, onPath.getParent().toString(), Path.of("/home/me"), false, files::contains));
        assertEquals(null, FrogletRunnerCommand.findFrog(
            Path.of("/elsewhere/a.flet"), null, "", Path.of("/home/me"), false, files::contains));
    }

    @Test
    public void readsFrogsNativeBuildLines() {
        assertTrue(FrogletRunnerCommand.startsNativeBuild("· Compiling natively…\n"));
        assertTrue(FrogletRunnerCommand.endsNativeBuild("  compiled natively with clang.exe in 41 s (release), cached\n"));
    }
}
