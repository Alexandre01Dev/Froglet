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
                FrogletRunnerCommand.Mode.VM, "ignored", List.of("ignored"), "5000", "1280", "720", "Froglet Game"
            )
        ));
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
            new FrogletRunnerCommand.Options(FrogletRunnerCommand.Mode.IL, "", List.of(), "", "", "", "")
        ));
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
                FrogletRunnerCommand.Mode.IL, "kernel", List.of("42", "true", "hello world"), "", "", "", ""
            )
        ));
    }

    @Test(expected = IllegalArgumentException.class)
    public void rejectsIlArgumentsWithoutAStrictFunction() {
        FrogletRunnerCommand.build(
            Path.of("/repo/Core/Core.csproj"),
            Path.of("/repo/script.flet"),
            new FrogletRunnerCommand.Options(FrogletRunnerCommand.Mode.IL, "", List.of("42"), "", "", "", "")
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
}
