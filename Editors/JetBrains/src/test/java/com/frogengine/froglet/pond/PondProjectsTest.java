package com.frogengine.froglet.pond;

import static org.junit.Assert.assertEquals;
import static org.junit.Assert.assertFalse;
import static org.junit.Assert.assertNull;
import static org.junit.Assert.assertTrue;

import java.io.IOException;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.nio.file.Path;
import java.util.List;
import org.junit.Assume;
import org.junit.Rule;
import org.junit.Test;
import org.junit.rules.TemporaryFolder;

public final class PondProjectsTest {

    @Rule
    public final TemporaryFolder temporary = new TemporaryFolder();

    private static final boolean WINDOWS = System.getProperty("os.name").toLowerCase().startsWith("windows");

    private Path write(Path file, String text) throws IOException {
        Files.createDirectories(file.getParent());
        Files.writeString(file, text, StandardCharsets.UTF_8);
        return file;
    }

    @Test
    public void theProjectIsTheNearestFolderWithAProjectFileInsideTheContentRoot() throws IOException {
        Path workspace = temporary.getRoot().toPath();
        Path game = workspace.resolve("game");
        write(game.resolve("project.pad"), "project game\n");
        Path file = write(game.resolve("shop").resolve("price.flet"), "");
        assertEquals(game, PondProjects.findProjectRoot(file, List.of(workspace)));

        Path legacy = workspace.resolve("old");
        write(legacy.resolve("froglet.fletproj"), "");
        assertEquals(legacy, PondProjects.findProjectRoot(write(legacy.resolve("a.flet"), ""), List.of(workspace)));

        // Without a project file, the content root; outside every content root, none.
        Path loose = write(workspace.resolve("loose").resolve("b.flet"), "");
        assertEquals(workspace, PondProjects.findProjectRoot(loose, List.of(workspace)));
        assertNull(PondProjects.findProjectRoot(loose, List.of(game)));
    }

    @Test
    public void theSearchNeverLeavesTheContentRoot() throws IOException {
        Path outer = temporary.getRoot().toPath();
        write(outer.resolve("project.pad"), "");
        Path inner = outer.resolve("inner");
        Path file = write(inner.resolve("c.flet"), "");
        assertEquals(inner, PondProjects.findProjectRoot(file, List.of(inner)));
    }

    @Test
    public void aProjectDeclaresPondInItsPadOrItsLock() throws IOException {
        Path root = temporary.newFolder("declares").toPath();
        assertFalse(PondProjects.declaresPond(root));
        write(root.resolve("project.pad"), "project x\ntools {\n  frogengine.pond = \"^0.3\"\n}\n");
        assertTrue(PondProjects.declaresPond(root));
        write(root.resolve("project.pad"), "project x\ntool frogengine.pond 0.3\n");
        assertTrue(PondProjects.declaresPond(root));
        write(root.resolve("project.pad"), "project x\n// tool frogengine.pond 0.3\n");
        assertFalse(PondProjects.declaresPond(root));
        write(root.resolve("frog.lock"), "{\"tools\":{\"frogengine.pond\":{\"version\":\"0.3.1\"}}}");
        assertTrue(PondProjects.declaresPond(root));
        write(root.resolve("frog.lock"), "{\"tools\":[{\"name\":\"frogengine.pond\"}]}");
        assertTrue(PondProjects.declaresPond(root));
        write(root.resolve("frog.lock"), "{\"tools\":[{\"name\":\"other\"}]}");
        assertFalse(PondProjects.declaresPond(root));
        write(root.resolve("frog.lock"), "not json");
        assertFalse(PondProjects.declaresPond(root));
    }

    private String exe(String name) {
        return WINDOWS ? name + ".exe" : name;
    }

    private Path program(Path folder, String name) throws IOException {
        Path file = write(folder.resolve(exe(name)), "#!/bin/sh\n");
        file.toFile().setExecutable(true);
        return file;
    }

    @Test
    public void pondIsFoundInTheOrderAgreed() throws IOException {
        Path project = temporary.newFolder("p").toPath();
        Path bin = temporary.newFolder("bin").toPath();
        String separator = WINDOWS ? ";" : ":";
        // The system property first.
        PondProjects.Resolved byProperty = PondProjects.resolvePond(project, "/opt/pond/pond", "", WINDOWS);
        assertEquals("/opt/pond/pond", byProperty.launch().command());
        // Nothing: not found, not declared, no frog.
        PondProjects.Resolved nothing = PondProjects.resolvePond(project, null, bin.toString(), WINDOWS);
        assertFalse(nothing.found());
        assertFalse(nothing.declared());
        assertNull(nothing.frog());
        // frog alone, project not declaring pond: still not found, but frog is there to install it.
        Path frog = program(bin, "frog");
        PondProjects.Resolved frogOnly = PondProjects.resolvePond(project, null, bin.toString(), WINDOWS);
        assertFalse(frogOnly.found());
        assertEquals(frog.toString(), frogOnly.frog());
        // The project declares it: frog x pond.
        write(project.resolve("project.pad"), "tool frogengine.pond 0.3\n");
        PondProjects.Resolved byFrog = PondProjects.resolvePond(project, null, bin.toString(), WINDOWS);
        assertEquals(frog.toString(), byFrog.launch().command());
        assertEquals(List.of("x", "pond"), byFrog.launch().args());
        // pond on the PATH wins over frog x pond; relative and empty PATH entries are never searched.
        Path pond = program(bin, "pond");
        PondProjects.Resolved byPath = PondProjects.resolvePond(project, "",
            "relative" + separator + separator + "." + separator + bin, WINDOWS);
        assertEquals(pond.toString(), byPath.launch().command());
        assertEquals(List.of("view", "--serve", "--json", "--project", project.toString()),
            PondProjects.serveCommand(byPath.launch(), project).subList(1, 6));
    }

    @Test
    public void batchFilesAreNeverCandidates() throws IOException {
        Assume.assumeTrue(WINDOWS);
        Path bin = temporary.newFolder("batch").toPath();
        write(bin.resolve("pond.cmd"), "@echo off\n");
        write(bin.resolve("pond.bat"), "@echo off\n");
        assertNull(PondProjects.findOnPath("pond", bin.toString(), true));
        assertTrue(PondProjects.isBatchFile("C:\\tools\\pond.CMD"));
        assertTrue(PondProjects.isBatchFile("pond.bat"));
        assertFalse(PondProjects.isBatchFile("pond.exe"));
    }

    @Test
    public void projectPathsUseSlashesAndStayInside() throws IOException {
        Path root = temporary.newFolder("root").toPath();
        assertEquals("shop/price.flet", PondProjects.projectPath(root, root.resolve("shop").resolve("price.flet")));
        assertNull(PondProjects.projectPath(root, root.getParent().resolve("other.flet")));
        assertNull(PondProjects.projectPath(root, root));
        assertNull(PondProjects.projectPath(root, root.resolve("..").resolve("root2").resolve("x.flet")));
    }

    @Test
    public void openGoesOnlyToFilesOfTheProjectInTheContentRoots() throws IOException {
        Path workspace = temporary.newFolder("ws").toPath();
        Path root = workspace.resolve("game");
        Path price = write(root.resolve("shop").resolve("price.flet"), "");
        write(workspace.resolve("secret.flet"), "");
        assertEquals(price.toRealPath(), PondProjects.openTarget(root, "shop/price.flet", List.of(workspace)));
        assertNull(PondProjects.openTarget(root, "../secret.flet", List.of(workspace)));
        assertNull(PondProjects.openTarget(root, "shop", List.of(workspace)));
        assertNull(PondProjects.openTarget(root, "missing.flet", List.of(workspace)));
        assertNull(PondProjects.openTarget(root, "shop/price.flet", List.of(temporary.newFolder("elsewhere").toPath())));
        assertNull(PondProjects.openTarget(root, "a|b.flet", List.of(workspace)));
    }

    @Test
    public void openRefusesALinkOutOfTheProject() throws IOException {
        Path workspace = temporary.newFolder("links").toPath();
        Path root = workspace.resolve("game");
        Files.createDirectories(root);
        Path outside = write(temporary.newFolder("outside").toPath().resolve("x.flet"), "");
        Path link = root.resolve("x.flet");
        try {
            Files.createSymbolicLink(link, outside);
        } catch (IOException | UnsupportedOperationException error) {
            Assume.assumeNoException("this account cannot make symbolic links", error);
        }
        assertNull(PondProjects.openTarget(root, "x.flet", List.of(workspace)));
    }
}
