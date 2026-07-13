package com.frogengine.froglet.classes;

import com.frogengine.froglet.psi.FrogletClassDeclaration;
import com.frogengine.froglet.psi.FrogletFieldDeclaration;
import com.frogengine.froglet.psi.FrogletFile;
import com.intellij.lang.annotation.AnnotationHolder;
import com.intellij.lang.annotation.Annotator;
import com.intellij.lang.annotation.HighlightSeverity;
import com.intellij.openapi.util.TextRange;
import com.intellij.psi.PsiElement;
import org.jetbrains.annotations.NotNull;

import java.util.HashSet;
import java.util.Set;
import java.util.regex.Matcher;
import java.util.regex.Pattern;

public final class FrogletClassAnnotator implements Annotator {
    @Override public void annotate(@NotNull PsiElement element, @NotNull AnnotationHolder holder) {
        if (!(element instanceof FrogletFile file)) return;
        Set<String> classNames = new HashSet<>();
        for (FrogletClassDeclaration declaration : FrogletClassSupport.classes(file)) {
            String className = declaration.getName();
            if (className == null) continue;
            if (!classNames.add(className) && declaration.getNameIdentifier() != null) {
                error(holder, declaration.getNameIdentifier(), "FLET1402 Class '" + className + "' is already declared.");
            }
            Set<String> members = new HashSet<>();
            for (PsiElement member : FrogletClassSupport.members(declaration)) {
                if (member instanceof com.intellij.psi.PsiNamedElement named && named.getName() != null &&
                    !members.add(named.getName())) {
                    error(holder, member, "FLET1402 Class member '" + named.getName() + "' is already declared.");
                }
                if (member instanceof FrogletFieldDeclaration field) {
                    validateField(holder, field);
                }
            }
            validateMemberAccesses(holder, declaration, file);
            Matcher constructor = Pattern.compile("\\b" + Pattern.quote(className) + "\\s*\\(([^)]*)\\)")
                .matcher(file.getText());
            while (constructor.find()) {
                String beforeCall = file.getText().substring(0, constructor.start());
                boolean methodDeclaration = Pattern.compile("\\bfun\\s*$").matcher(beforeCall).find();
                if (!methodDeclaration && !constructor.group(1).isBlank()) {
                    holder.newAnnotation(HighlightSeverity.ERROR, "FLET1406 Constructor arguments are not supported.")
                        .range(new TextRange(constructor.start(), constructor.end())).create();
                }
            }
        }
    }

    private static void validateField(AnnotationHolder holder, FrogletFieldDeclaration field) {
        String text = field.getText();
        int equals = text.indexOf('=');
        if (equals >= 0) {
            String value = text.substring(equals + 1).trim();
            if (!value.matches("null|true|false|[0-9]+(?:\\.[0-9]+)?|\"(?:\\\\.|[^\"])*\"")) {
                error(holder, field, "FLET1405 Field defaults must be literals.");
            }
        }
    }

    private static void validateMemberAccesses(
        AnnotationHolder holder,
        FrogletClassDeclaration declaration,
        FrogletFile file
    ) {
        Set<Integer> reportedOffsets = new HashSet<>();
        Set<Integer> reportedAssignments = new HashSet<>();
        validateReceiverMembers(
            holder,
            declaration,
            declaration.getText(),
            declaration.getTextOffset(),
            "this",
            reportedOffsets,
            reportedAssignments
        );

        String className = declaration.getName();
        if (className == null) {
            return;
        }
        Pattern bindings = Pattern.compile(
            "\\b(?:var|const)\\s+([\\p{L}_][\\p{L}\\p{Nd}_]*)\\s*(?:" +
                ":\\s*" + Pattern.quote(className) + "\\b|" +
                "=\\s*" + Pattern.quote(className) + "\\s*\\(\\s*\\))"
        );
        Matcher binding = bindings.matcher(file.getText());
        while (binding.find()) {
            validateReceiverMembers(
                holder,
                declaration,
                file.getText(),
                0,
                binding.group(1),
                reportedOffsets,
                reportedAssignments
            );
        }
    }

    private static void validateReceiverMembers(
        AnnotationHolder holder,
        FrogletClassDeclaration declaration,
        String source,
        int baseOffset,
        String receiver,
        Set<Integer> reportedOffsets,
        Set<Integer> reportedAssignments
    ) {
        Pattern accesses = Pattern.compile(
            "\\b" + Pattern.quote(receiver) + "\\s*\\.\\s*([\\p{L}_][\\p{L}\\p{Nd}_]*)"
        );
        Matcher access = accesses.matcher(source);
        while (access.find()) {
            String name = access.group(1);
            PsiElement member = FrogletClassSupport.findMember(declaration, name);
            int memberOffset = baseOffset + access.start(1);
            if (member == null && reportedOffsets.add(memberOffset)) {
                holder.newAnnotation(
                        HighlightSeverity.ERROR,
                        "FLET1403 Class '" + declaration.getName() + "' has no member '" + name + "'."
                    )
                    .range(new TextRange(memberOffset, baseOffset + access.end(1)))
                    .create();
            } else if (member instanceof FrogletFieldDeclaration field && field.isConstant()) {
                int cursor = access.end();
                while (cursor < source.length() && Character.isWhitespace(source.charAt(cursor))) {
                    cursor++;
                }
                boolean assignment = cursor < source.length() && source.charAt(cursor) == '=' &&
                    (cursor + 1 >= source.length() || source.charAt(cursor + 1) != '=');
                if (assignment && reportedAssignments.add(memberOffset)) {
                    holder.newAnnotation(
                            HighlightSeverity.ERROR,
                            "FLET1404 Constant field '" + name + "' cannot be assigned."
                        )
                        .range(new TextRange(memberOffset, baseOffset + access.end(1)))
                        .create();
                }
            }
        }
    }

    private static void error(AnnotationHolder holder, PsiElement element, String message) {
        holder.newAnnotation(HighlightSeverity.ERROR, message).range(element).create();
    }
}
