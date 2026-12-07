package com.frogengine.froglet.pond;

import com.google.gson.JsonObject;
import com.intellij.execution.ExecutionException;
import com.intellij.execution.RunContentExecutor;
import com.intellij.execution.configurations.GeneralCommandLine;
import com.intellij.execution.configurations.PtyCommandLine;
import com.intellij.execution.process.KillableColoredProcessHandler;
import com.intellij.ide.trustedProjects.TrustedProjects;
import com.intellij.ide.ui.LafManagerListener;
import com.intellij.ide.util.PropertiesComponent;
import com.intellij.openapi.application.ApplicationManager;
import com.intellij.openapi.application.ModalityState;
import com.intellij.openapi.diagnostic.Logger;
import com.intellij.openapi.editor.colors.EditorColorsManager;
import com.intellij.openapi.editor.event.CaretEvent;
import com.intellij.openapi.editor.event.CaretListener;
import com.intellij.openapi.editor.LogicalPosition;
import com.intellij.openapi.fileEditor.FileEditor;
import com.intellij.openapi.fileEditor.FileEditorState;
import com.intellij.openapi.fileEditor.OpenFileDescriptor;
import com.intellij.openapi.fileEditor.TextEditor;
import com.intellij.openapi.project.Project;
import com.intellij.openapi.roots.ProjectRootManager;
import com.intellij.openapi.util.Disposer;
import com.intellij.openapi.util.UserDataHolderBase;
import com.intellij.openapi.vfs.LocalFileSystem;
import com.intellij.openapi.vfs.VirtualFile;
import com.intellij.ui.components.JBLabel;
import com.intellij.ui.jcef.JBCefApp;
import com.intellij.ui.jcef.JBCefBrowser;
import com.intellij.ui.jcef.JBCefBrowserBase;
import com.intellij.ui.jcef.JBCefJSQuery;
import com.intellij.util.Alarm;
import com.intellij.util.concurrency.AppExecutorUtil;
import com.intellij.util.ui.JBUI;
import java.awt.BorderLayout;
import java.awt.FlowLayout;
import java.awt.event.HierarchyEvent;
import java.beans.PropertyChangeListener;
import java.nio.charset.StandardCharsets;
import java.nio.file.Path;
import java.security.SecureRandom;
import java.util.ArrayDeque;
import java.util.ArrayList;
import java.util.Base64;
import java.util.List;
import java.util.concurrent.CompletionException;
import javax.swing.BoxLayout;
import javax.swing.JButton;
import javax.swing.JComponent;
import javax.swing.JPanel;
import javax.swing.SwingConstants;
import org.cef.browser.CefBrowser;
import org.cef.browser.CefFrame;
import org.cef.callback.CefCallback;
import org.cef.handler.CefLifeSpanHandlerAdapter;
import org.cef.handler.CefRequestHandlerAdapter;
import org.cef.handler.CefResourceHandler;
import org.cef.handler.CefResourceHandlerAdapter;
import org.cef.handler.CefResourceRequestHandler;
import org.cef.handler.CefResourceRequestHandlerAdapter;
import org.cef.misc.BoolRef;
import org.cef.misc.IntRef;
import org.cef.misc.StringRef;
import org.cef.network.CefRequest;
import org.cef.network.CefResponse;
import org.jetbrains.annotations.NotNull;
import org.jetbrains.annotations.Nullable;

/**
 * The graph beside a Froglet file: Tadpole, pond's page, in JCEF, inside the IDE's own shell page
 * ({@link PondShell}). It starts pond (through {@link PondServerService}) and creates its browser only when it is first
 * shown, sends the page the IDE's theme and this file's cursor, and opens what the page asks to open once it has
 * checked that the file is in the project and in its content roots. Nothing from the page runs a command or opens a
 * URL; the browser loads only the shell and pond's own address.
 *
 * <p>The page starts on the function under the cursor ({@link PondProtocol#DEFAULT_VIEW}). A pond with no editor page,
 * or a page that says nothing in {@link PondPage#READY_TIMEOUT_MS}, is said in the panel with a Retry button, not left
 * blank.
 */
public final class PondGraphEditor extends UserDataHolderBase implements FileEditor {

    static final String VIEW_KEY = "froglet.pond.view";
    static final int FOLLOW_DELAY_MS = 150;
    private static final Logger LOG = Logger.getInstance(PondGraphEditor.class);
    private static final int MESSAGES_PER_SECOND = 30;
    private static final SecureRandom RANDOM = new SecureRandom();

    private final Project project;
    private final VirtualFile file;
    private final JPanel panel = new JPanel(new BorderLayout());
    private final Alarm followAlarm;
    private final Alarm readyAlarm;
    private final ArrayDeque<Long> recent = new ArrayDeque<>();
    private @Nullable TextEditor textEditor;
    private @Nullable Path projectRoot;
    private boolean acquired;
    private boolean started;
    private boolean ready;
    private boolean disposed;
    /** The server did not serve a page: Retry starts a new pond rather than asking the same one again. */
    private boolean stale;
    /** Counts browsers, so that an answer for a browser that was closed meanwhile is dropped. */
    private int generation;
    private @Nullable JBCefBrowser browser;
    private @Nullable JBCefJSQuery query;
    private volatile @Nullable String shellHtml;
    private volatile @Nullable String shellPolicy;
    private volatile @Nullable String pondOrigin;

    private record Button(String label, Runnable run) {}

    public PondGraphEditor(@NotNull Project project, @NotNull VirtualFile file) {
        this.project = project;
        this.file = file;
        this.followAlarm = new Alarm(Alarm.ThreadToUse.SWING_THREAD, this);
        this.readyAlarm = new Alarm(Alarm.ThreadToUse.SWING_THREAD, this);
        panel.addHierarchyListener(event -> {
            if ((event.getChangeFlags() & HierarchyEvent.SHOWING_CHANGED) != 0 && panel.isShowing() && !started) {
                start();
            }
        });
        var connection = ApplicationManager.getApplication().getMessageBus().connect(this);
        connection.subscribe(LafManagerListener.TOPIC, (LafManagerListener) manager -> laterOnEdt(this::sendTheme));
        connection.subscribe(EditorColorsManager.TOPIC, scheme -> laterOnEdt(this::sendTheme));
        status("The graph starts when this panel is shown.");
    }

    /** The text editor whose cursor the graph follows. */
    void attach(@NotNull TextEditor editor) {
        this.textEditor = editor;
        editor.getEditor().getCaretModel().addCaretListener(new CaretListener() {
            @Override
            public void caretPositionChanged(@NotNull CaretEvent event) {
                followAlarm.cancelAllRequests();
                followAlarm.addRequest(PondGraphEditor.this::sendFollow, FOLLOW_DELAY_MS);
            }
        }, this);
    }

    Project project() {
        return project;
    }

    private void laterOnEdt(Runnable action) {
        ApplicationManager.getApplication().invokeLater(() -> {
            if (!disposed) {
                action.run();
            }
        }, ModalityState.any());
    }

    // ------------------------------------------------------------------ starting

    private List<Path> contentRoots() {
        List<Path> roots = new ArrayList<>();
        for (VirtualFile root : ProjectRootManager.getInstance(project).getContentRoots()) {
            try {
                roots.add(root.toNioPath());
            } catch (UnsupportedOperationException error) {
                // Not on the local disk.
            }
        }
        if (roots.isEmpty() && project.getBasePath() != null) {
            roots.add(Path.of(project.getBasePath()));
        }
        return roots;
    }

    private void start() {
        if (disposed) {
            return;
        }
        started = true;
        if (!JBCefApp.isSupported()) {
            status("This IDE's runtime has no JCEF, so pond's graph cannot show here. "
                + "Run pond view in a terminal to open it in a browser.");
            return;
        }
        Path path;
        try {
            path = file.toNioPath();
        } catch (UnsupportedOperationException error) {
            status("This file is not on the local disk.");
            return;
        }
        projectRoot = PondProjects.findProjectRoot(path, contentRoots());
        if (projectRoot == null) {
            status("This file is outside the project's content roots.");
            return;
        }
        if (!TrustedProjects.isProjectTrusted(project)) {
            status("pond runs only in trusted projects: starting it builds the project. Trust the project to see "
                + "its graph.", new Button("Retry", this::retry));
            return;
        }
        status("Starting pond… The first start indexes the project.");
        Path root = projectRoot;
        acquired = true;
        PondServerService.getInstance(project).acquire(root).whenComplete((server, error) -> laterOnEdt(() -> {
            if (error != null) {
                failed(error instanceof CompletionException && error.getCause() != null ? error.getCause() : error);
            } else {
                checkPage(server);
            }
        }));
    }

    /**
     * Asks the server (off the event thread) whether pond has the editor page before the browser is made: an old pond
     * or a page that is not installed is said in the panel, not shown as a blank one. A pond that does not answer the
     * question is still given the page, and waited for ({@link #armReady}).
     */
    private void checkPage(PondServer server) {
        int mine = generation;
        Path root = projectRoot;
        status("pond is running; asking it for its page…");
        AppExecutorUtil.getAppExecutorService().execute(() -> {
            String version = root != null ? PondServerService.getInstance(project).version(root) : null;
            String problem = null;
            try {
                JsonObject info = PondPage.info(server.origin(), server.token);
                LOG.info("pond " + (version != null ? version : "(version unknown)") + ": page "
                    + (info.has("page") ? info.get("page") : "?") + ", ops: "
                    + (info.has("ops") ? info.get("ops") : "?"));
                problem = PondPage.problemWith(version, info);
            } catch (PondPage.AskFailure error) {
                LOG.info("pond did not answer info (" + error.getMessage() + "); the page is shown, and waited for.");
            }
            String found = problem;
            laterOnEdt(() -> {
                if (mine != generation) {
                    return;
                }
                if (found != null) {
                    LOG.info("pond: " + found);
                    stale = true;
                    status(found, new Button("Retry", this::retry));
                } else {
                    load(server);
                }
            });
        });
    }

    /** The page has {@link PondPage#READY_TIMEOUT_MS} to say {@code ready}: else the panel says why, with Retry. */
    private void armReady(PondServer server) {
        int mine = generation;
        readyAlarm.cancelAllRequests();
        readyAlarm.addRequest(() -> readyTimedOut(server, mine), (int) PondPage.READY_TIMEOUT_MS);
    }

    private void readyTimedOut(PondServer server, int mine) {
        if (disposed || ready || mine != generation) {
            return;
        }
        Path root = projectRoot;
        AppExecutorUtil.getAppExecutorService().execute(() -> {
            String version = root != null ? PondServerService.getInstance(project).version(root) : null;
            JsonObject info = null;
            PondPage.AskFailure askError = null;
            try {
                info = PondPage.info(server.origin(), server.token);
            } catch (PondPage.AskFailure error) {
                askError = error;
            }
            String message = PondPage.silenceMessage(version, info, askError, PondPage.READY_TIMEOUT_MS);
            laterOnEdt(() -> {
                if (ready || mine != generation) {
                    return;
                }
                LOG.info("pond: the page did not say ready in " + PondPage.READY_TIMEOUT_MS + " ms: " + message);
                closeBrowser();
                stale = true;
                status(message, new Button("Retry", this::retry));
            });
        });
    }

    private void retry() {
        if (disposed) {
            return;
        }
        closeBrowser();
        if (acquired && projectRoot != null) {
            PondServerService service = PondServerService.getInstance(project);
            service.release(projectRoot);
            service.forget(projectRoot);
        }
        if (stale && projectRoot != null) {
            // The server that did not serve a page may be the old pond still running: the next one starts afresh.
            stale = false;
            PondServerService.getInstance(project).discard(projectRoot);
        }
        acquired = false;
        started = false;
        if (panel.isShowing()) {
            start();
        }
    }

    private void failed(Throwable error) {
        if (!(error instanceof PondServer.Failure failure)) {
            LOG.warn("pond: could not start", error);
            status("pond could not start: " + error.getMessage(), new Button("Retry", this::retry));
            return;
        }
        Path root = projectRoot;
        PondServerService service = PondServerService.getInstance(project);
        switch (failure.code) {
            case "not-found" -> {
                PondProjects.Resolved resolved = service.resolve(root);
                List<Button> buttons = new ArrayList<>();
                if (resolved.frog() != null) {
                    buttons.add(new Button("Install pond", () -> runInConsole("Install pond",
                        List.of(resolved.frog(), "tool", "install", PondProjects.POND_PACKAGE),
                        Path.of(System.getProperty("user.home")))));
                }
                buttons.add(new Button("Retry", this::retry));
                status(failure.getMessage(), buttons.toArray(Button[]::new));
            }
            case "native-consent" -> {
                PondProjects.Resolved resolved = service.resolve(root);
                if (resolved.launch() == null) {
                    status(failure.getMessage(), new Button("Retry", this::retry));
                    return;
                }
                List<String> command = new ArrayList<>();
                command.add(resolved.launch().command());
                command.addAll(resolved.launch().args());
                command.add("stats");
                status(failure.getMessage() + " The plugin never answers it for you.",
                    new Button("Answer in a Console", () -> runInConsole("pond: native code", command, root)),
                    new Button("Retry", this::retry));
            }
            default -> status(failure.getMessage() + (failure.command != null ? " (" + failure.command + ")" : "")
                + " Details are in the IDE log.", new Button("Retry", this::retry));
        }
    }

    /**
     * Runs a fixed command (frog's install, or pond's stats for frog's question about native code) in the Run tool
     * window, with a terminal, so that the user reads and answers frog; tries again when it ends.
     */
    private void runInConsole(String title, List<String> command, Path directory) {
        if (PondProjects.isBatchFile(command.get(0))) {
            status(command.get(0) + " is a batch file; name pond's executable with -D" + PondProjects.PATH_PROPERTY
                + ".", new Button("Retry", this::retry));
            return;
        }
        try {
            PtyCommandLine commandLine = new PtyCommandLine(command);
            commandLine.withWorkDirectory(directory.toFile());
            commandLine.withParentEnvironmentType(GeneralCommandLine.ParentEnvironmentType.CONSOLE);
            KillableColoredProcessHandler handler = new KillableColoredProcessHandler(commandLine);
            new RunContentExecutor(project, handler)
                .withTitle(title)
                .withActivateToolWindow(true)
                .withFocusToolWindow(true)
                .withAfterCompletion(() -> laterOnEdt(this::retry))
                .run();
        } catch (ExecutionException error) {
            status("Could not run " + command.get(0) + ": " + error.getMessage(), new Button("Retry", this::retry));
        }
    }

    // ------------------------------------------------------------------ the browser

    private void load(PondServer server) {
        closeBrowser();
        ready = false;
        JBCefBrowser created = JBCefBrowser.createBuilder().setEnableOpenDevToolsMenuItem(false).build();
        JBCefJSQuery relay = JBCefJSQuery.create((JBCefBrowserBase) created);
        relay.addHandler(payload -> {
            laterOnEdt(() -> fromPage(payload));
            return null;
        });
        byte[] nonce = new byte[18];
        RANDOM.nextBytes(nonce);
        String nonceText = Base64.getEncoder().encodeToString(nonce);
        pondOrigin = server.origin();
        shellPolicy = PondShell.contentSecurityPolicy(nonceText, server.origin());
        shellHtml = PondShell.html(nonceText, server.origin(), server.pageUrl(), server.token, relay.inject("payload"),
            PondTheme.background());
        created.getJBCefClient().addRequestHandler(new Requests(), created.getCefBrowser());
        created.getJBCefClient().addLifeSpanHandler(new CefLifeSpanHandlerAdapter() {
            @Override
            public boolean onBeforePopup(CefBrowser cefBrowser, CefFrame frame, String targetUrl, String targetName) {
                return true;
            }
        }, created.getCefBrowser());
        Disposer.register(this, created);
        Disposer.register(this, relay);
        browser = created;
        query = relay;
        panel.removeAll();
        panel.add(created.getComponent(), BorderLayout.CENTER);
        panel.revalidate();
        panel.repaint();
        created.loadURL(PondShell.URL);
        armReady(server);
    }

    private void closeBrowser() {
        ready = false;
        generation++;
        readyAlarm.cancelAllRequests();
        if (query != null) {
            Disposer.dispose(query);
            query = null;
        }
        if (browser != null) {
            Disposer.dispose(browser);
            browser = null;
        }
        shellHtml = null;
        pondOrigin = null;
    }

    private static boolean isShell(String url) {
        return url.equals(PondShell.URL) || url.startsWith(PondShell.URL + "?") || url.startsWith(PondShell.URL + "#");
    }

    private static boolean isShellHost(String url) {
        return url.equals(PondShell.ORIGIN) || url.startsWith(PondShell.ORIGIN + "/");
    }

    private boolean isPond(String url) {
        String origin = pondOrigin;
        return origin != null && (url.startsWith(origin + "/") || url.startsWith("ws" + origin.substring(4) + "/"));
    }

    /** What the browser may load: the shell, served here, and pond's own address. Nothing else reaches the network. */
    private final class Requests extends CefRequestHandlerAdapter {
        @Override
        public boolean onBeforeBrowse(CefBrowser cefBrowser, CefFrame frame, CefRequest request, boolean userGesture,
                                      boolean isRedirect) {
            String url = request.getURL();
            boolean allowed = frame.isMain() ? isShell(url) : isPond(url) || url.equals("about:blank");
            if (!allowed) {
                LOG.info("pond: refused a navigation to " + url);
            }
            return !allowed;
        }

        @Override
        public CefResourceRequestHandler getResourceRequestHandler(CefBrowser cefBrowser, CefFrame frame,
                                                                   CefRequest request, boolean isNavigation,
                                                                   boolean isDownload, String requestInitiator,
                                                                   BoolRef disableDefaultHandling) {
            String url = request.getURL();
            if (isPond(url) || !(url.startsWith("http:") || url.startsWith("https:") || url.startsWith("ws:")
                || url.startsWith("wss:") || url.startsWith("ftp:") || url.startsWith("file:"))) {
                return null;
            }
            String html = shellHtml;
            boolean shell = isShellHost(url) && isShell(url) && html != null;
            return new CefResourceRequestHandlerAdapter() {
                @Override
                public CefResourceHandler getResourceHandler(CefBrowser b, CefFrame f, CefRequest r) {
                    return shell ? new Served(200, html, shellPolicy) : new Served(isShellHost(url) ? 404 : 403,
                        "", null);
                }
            };
        }
    }

    /** A response made here: the shell, or a refusal for any other address. */
    private static final class Served extends CefResourceHandlerAdapter {
        private final int status;
        private final byte[] body;
        private final @Nullable String policy;
        private int offset;

        Served(int status, String body, @Nullable String policy) {
            this.status = status;
            this.body = body.getBytes(StandardCharsets.UTF_8);
            this.policy = policy;
        }

        @Override
        public boolean processRequest(CefRequest request, CefCallback callback) {
            callback.Continue();
            return true;
        }

        @Override
        public void getResponseHeaders(CefResponse response, IntRef length, StringRef redirect) {
            response.setStatus(status);
            response.setStatusText(status == 200 ? "OK" : status == 404 ? "Not Found" : "Forbidden");
            response.setMimeType("text/html");
            response.setHeaderByName("Cache-Control", "no-store", true);
            response.setHeaderByName("X-Content-Type-Options", "nosniff", true);
            response.setHeaderByName("Referrer-Policy", "no-referrer", true);
            if (policy != null) {
                response.setHeaderByName("Content-Security-Policy", policy, true);
            }
            length.set(body.length);
        }

        @Override
        public boolean readResponse(byte[] out, int bytesToRead, IntRef bytesRead, CefCallback callback) {
            if (offset >= body.length) {
                bytesRead.set(0);
                return false;
            }
            int count = Math.min(bytesToRead, body.length - offset);
            System.arraycopy(body, offset, out, 0, count);
            offset += count;
            bytesRead.set(count);
            return true;
        }
    }

    // ------------------------------------------------------------------ messages

    private boolean withinRate() {
        long now = System.nanoTime();
        while (!recent.isEmpty() && now - recent.peekFirst() > 1_000_000_000L) {
            recent.pollFirst();
        }
        if (recent.size() >= MESSAGES_PER_SECOND) {
            return false;
        }
        recent.addLast(now);
        return true;
    }

    private void fromPage(String payload) {
        if (browser == null || !withinRate()) {
            return;
        }
        PondProtocol.Checked checked = PondProtocol.check(PondProtocol.Direction.PAGE_TO_HOST, payload);
        if (!checked.ok()) {
            if ("unsupported-protocol".equals(checked.reason())) {
                closeBrowser();
                status("pond's page and this plugin speak different versions of their protocol: update pond or the "
                    + "Froglet plugin.", new Button("Retry", this::retry));
            } else {
                LOG.info("pond: refused a message from the page (" + checked.reason() + ")");
            }
            return;
        }
        JsonObject message = checked.message();
        switch (message.get("type").getAsString()) {
            case "ready" -> {
                ready = true;
                readyAlarm.cancelAllRequests();
                send(PondProtocol.hello());
                send(PondProtocol.view(PropertiesComponent.getInstance(project).getValue(VIEW_KEY,
                    PondProtocol.DEFAULT_VIEW)));
                sendTheme();
                sendFollow();
            }
            case "open" -> open(message);
            case "viewChanged" -> PropertiesComponent.getInstance(project).setValue(VIEW_KEY,
                message.get("view").getAsString(), PondProtocol.DEFAULT_VIEW);
            default -> {
                // The protocol has no other message from the page.
            }
        }
    }

    private void open(JsonObject message) {
        Path root = projectRoot;
        if (root == null) {
            return;
        }
        String relative = message.get("file").getAsString();
        Path target = PondProjects.openTarget(root, relative, contentRoots());
        if (target == null) {
            LOG.info("pond: refused to open " + relative + ": not a file of the project");
            return;
        }
        VirtualFile found = LocalFileSystem.getInstance().refreshAndFindFileByNioFile(target);
        if (found == null) {
            return;
        }
        int line = message.get("line").getAsBigDecimal().intValue() - 1;
        int column = message.has("column") ? message.get("column").getAsBigDecimal().intValue() - 1 : 0;
        new OpenFileDescriptor(project, found, line, column).navigate(true);
    }

    private void send(String message) {
        JBCefBrowser current = browser;
        if (current != null && ready) {
            current.getCefBrowser().executeJavaScript(PondShell.toPageScript(message), PondShell.URL, 0);
        }
    }

    private void sendTheme() {
        if (ready) {
            send(PondTheme.message());
        }
    }

    private void sendFollow() {
        if (!ready || projectRoot == null) {
            return;
        }
        int line = 1;
        int column = 1;
        if (textEditor != null) {
            LogicalPosition position = textEditor.getEditor().getCaretModel().getLogicalPosition();
            line = position.line + 1;
            column = position.column + 1;
        }
        String path;
        try {
            path = PondProjects.projectPath(projectRoot, file.toNioPath());
        } catch (UnsupportedOperationException error) {
            path = null;
        }
        send(PondProtocol.follow(path, line, column));
    }

    // ------------------------------------------------------------------ status

    private void status(String text, Button... buttons) {
        JPanel box = new JPanel();
        box.setLayout(new BoxLayout(box, BoxLayout.Y_AXIS));
        box.setBorder(JBUI.Borders.empty(16));
        JBLabel label = new JBLabel("<html>" + escape(text) + "</html>", SwingConstants.LEFT);
        label.setAllowAutoWrapping(true);
        label.setAlignmentX(0f);
        box.add(label);
        if (buttons.length > 0) {
            JPanel row = new JPanel(new FlowLayout(FlowLayout.LEFT, 0, 8));
            row.setAlignmentX(0f);
            for (Button button : buttons) {
                JButton component = new JButton(button.label());
                component.addActionListener(event -> button.run().run());
                row.add(component);
            }
            box.add(row);
        }
        panel.removeAll();
        panel.add(box, BorderLayout.NORTH);
        panel.revalidate();
        panel.repaint();
    }

    private static String escape(String text) {
        return text.replace("&", "&amp;").replace("<", "&lt;").replace(">", "&gt;");
    }

    // ------------------------------------------------------------------ FileEditor

    @Override
    public @NotNull JComponent getComponent() {
        return panel;
    }

    @Override
    public @Nullable JComponent getPreferredFocusedComponent() {
        return browser != null ? browser.getComponent() : panel;
    }

    @Override
    public @NotNull String getName() {
        return "Graph";
    }

    @Override
    public void setState(@NotNull FileEditorState state) {}

    @Override
    public boolean isModified() {
        return false;
    }

    @Override
    public boolean isValid() {
        return file.isValid();
    }

    @Override
    public void addPropertyChangeListener(@NotNull PropertyChangeListener listener) {}

    @Override
    public void removePropertyChangeListener(@NotNull PropertyChangeListener listener) {}

    @Override
    public @NotNull VirtualFile getFile() {
        return file;
    }

    @Override
    public void dispose() {
        disposed = true;
        ready = false;
        browser = null;
        query = null;
        if (acquired && projectRoot != null) {
            PondServerService.getInstance(project).release(projectRoot);
            acquired = false;
        }
    }
}
