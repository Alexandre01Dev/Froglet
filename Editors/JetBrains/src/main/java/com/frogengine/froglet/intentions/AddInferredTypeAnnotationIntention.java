package com.frogengine.froglet.intentions;

import com.frogengine.froglet.FrogletLanguage;
import com.intellij.codeInsight.intention.IntentionAction;
import com.intellij.openapi.command.WriteCommandAction;
import com.intellij.openapi.editor.Document;
import com.intellij.openapi.editor.Editor;
import com.intellij.openapi.project.Project;
import com.intellij.psi.PsiFile;
import org.jetbrains.annotations.NotNull;

import java.util.regex.Matcher;
import java.util.regex.Pattern;

public final class AddInferredTypeAnnotationIntention implements IntentionAction {
    private static final Pattern DECLARATION = Pattern.compile(
        "\\b(?:var|const)\\s+([\\p{L}_][\\p{L}\\p{Nd}_]*)\\s*=\\s*(.*)$"
    );

    @Override
    public @NotNull String getText() {
        return "Add unambiguous Froglet type annotation";
    }

    @Override
    public @NotNull String getFamilyName() {
        return "Froglet type annotations";
    }

    @Override
    public boolean isAvailable(@NotNull Project project, Editor editor, PsiFile file) {
        return file.getLanguage().isKindOf(FrogletLanguage.INSTANCE) && findEdit(editor) != null;
    }

    @Override
    public void invoke(@NotNull Project project, Editor editor, PsiFile file) {
        InferenceEdit edit = findEdit(editor);
        if (edit == null) {
            return;
        }
        WriteCommandAction.runWriteCommandAction(
            project,
            () -> editor.getDocument().insertString(edit.offset(), ": " + edit.typeName())
        );
    }

    @Override
    public boolean startInWriteAction() {
        return false;
    }

    private static InferenceEdit findEdit(Editor editor) {
        Document document = editor.getDocument();
        int offset = editor.getCaretModel().getOffset();
        int line = document.getLineNumber(offset);
        int lineStart = document.getLineStartOffset(line);
        int lineEnd = document.getLineEndOffset(line);
        String lineText = document.getText(new com.intellij.openapi.util.TextRange(lineStart, lineEnd));
        Matcher matcher = DECLARATION.matcher(lineText);
        if (!matcher.find()) {
            return null;
        }
        String typeName = inferType(matcher.group(2).stripLeading());
        if (typeName == null) {
            return null;
        }
        return new InferenceEdit(lineStart + matcher.end(1), typeName);
    }

    private static String inferType(String initializer) {
        if (initializer.matches("\"(?:\\\\.|[^\"\\\\])*\"\\s*[;}]?")) {
            return "String";
        }
        if (initializer.matches("(?:true|false)\\b.*")) {
            return "Bool";
        }
        if (initializer.matches("null\\b.*")) {
            return "Null";
        }
        if (initializer.matches("[0-9]+\\.[0-9]+(?:\\s*[;}]?)?")) {
            return "Float";
        }
        if (initializer.matches("[0-9]+(?:\\s*[;}]?)?")) {
            return "Int";
        }
        if (initializer.matches("createSprite\\s*\\(.*\\)\\s*[;}]?")) {
            return "Sprite";
        }
        return null;
    }

    private record InferenceEdit(int offset, String typeName) {
    }
}
