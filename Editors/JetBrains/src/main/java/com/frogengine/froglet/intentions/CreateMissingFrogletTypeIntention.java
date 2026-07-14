package com.frogengine.froglet.intentions;

import com.frogengine.froglet.FrogletLanguage;
import com.intellij.codeInsight.intention.IntentionAction;
import com.intellij.openapi.command.WriteCommandAction;
import com.intellij.openapi.editor.Document;
import com.intellij.openapi.editor.Editor;
import com.intellij.openapi.project.Project;
import com.intellij.openapi.util.TextRange;
import com.intellij.psi.PsiFile;
import org.jetbrains.annotations.NotNull;

import java.util.regex.Matcher;
import java.util.regex.Pattern;

/** Offers a quick declaration when an extends/implements type is not present in the file. */
public final class CreateMissingFrogletTypeIntention implements IntentionAction {
    private static final Pattern EXTENDS = Pattern.compile(
        "\\bextends\\s+([\\p{L}_][\\p{L}\\p{Nd}_]*)"
    );
    private static final Pattern CLASS_INTERFACES = Pattern.compile(
        "\\bclass\\s+[\\p{L}_][\\p{L}\\p{Nd}_]*(?:\\s+extends\\s+[\\p{L}_][\\p{L}\\p{Nd}_]*)?\\s*:\\s*" +
            "([^\\{\\n]+)"
    );
    private static final Pattern INTERFACE_BASES = Pattern.compile(
        "\\binterface\\s+[\\p{L}_][\\p{L}\\p{Nd}_]*\\s*:\\s*([^\\{\\n]+)"
    );

    private TypeRequest request;

    @Override
    public @NotNull String getText() {
        return request == null
            ? "Create missing Froglet type"
            : "Create Froglet " + (request.interfaceType() ? "interface" : "class") +
                " '" + request.name() + "'";
    }

    @Override
    public @NotNull String getFamilyName() {
        return "Froglet declarations";
    }

    @Override
    public boolean isAvailable(@NotNull Project project, Editor editor, PsiFile file) {
        if (!file.getName().endsWith(".flet") || !file.getLanguage().isKindOf(FrogletLanguage.INSTANCE)) return false;
        request = findRequest(file.getText(), editor.getCaretModel().getOffset());
        return request != null && !declaredInFile(file.getText(), request.name());
    }

    @Override
    public void invoke(@NotNull Project project, Editor editor, PsiFile file) {
        TypeRequest current = findRequest(file.getText(), editor.getCaretModel().getOffset());
        if (current == null || declaredInFile(file.getText(), current.name())) return;
        String declaration = current.interfaceType()
            ? "interface " + current.name() + " {\n}"
            : "class " + current.name() + " {\n}";
        Document document = editor.getDocument();
        String source = document.getText();
        String separator = source.isBlank() ? "" : source.endsWith("\n") ? "\n" : "\n\n";
        int offset = document.getTextLength();
        WriteCommandAction.runWriteCommandAction(project, "Create Froglet type", null, () ->
            document.insertString(offset, separator + declaration + "\n")
        );
    }

    @Override
    public boolean startInWriteAction() {
        return false;
    }

    static TypeRequest findRequest(String source, int offset) {
        TypeRequest request = findSingleType(source, offset, EXTENDS, false);
        if (request != null) return request;
        request = findListType(source, offset, CLASS_INTERFACES);
        if (request != null) return request;
        return findListType(source, offset, INTERFACE_BASES);
    }

    private static TypeRequest findSingleType(String source, int offset, Pattern pattern, boolean interfaceType) {
        Matcher matcher = pattern.matcher(source);
        while (matcher.find()) {
            if (matcher.start(1) <= offset && offset <= matcher.end(1)) {
                return new TypeRequest(matcher.group(1), matcher.start(1), matcher.end(1), interfaceType);
            }
        }
        return null;
    }

    private static TypeRequest findListType(String source, int offset, Pattern pattern) {
        Matcher matcher = pattern.matcher(source);
        while (matcher.find()) {
            int listStart = matcher.start(1);
            int listEnd = matcher.end(1);
            if (offset < listStart || offset > listEnd) continue;
            Matcher name = Pattern.compile("[\\p{L}_][\\p{L}\\p{Nd}_]*").matcher(matcher.group(1));
            while (name.find()) {
                int start = listStart + name.start();
                int end = listStart + name.end();
                if (start <= offset && offset <= end) {
                    return new TypeRequest(name.group(), start, end, pattern == CLASS_INTERFACES || pattern == INTERFACE_BASES);
                }
            }
        }
        return null;
    }

    private static boolean declaredInFile(String source, String name) {
        return Pattern.compile("\\b(?:class|interface)\\s+" + Pattern.quote(name) + "\\b")
            .matcher(source).find();
    }

    record TypeRequest(String name, int start, int end, boolean interfaceType) {
    }
}
