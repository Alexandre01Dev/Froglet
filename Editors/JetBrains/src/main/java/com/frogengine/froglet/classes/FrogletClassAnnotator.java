package com.frogengine.froglet.classes;

import com.frogengine.froglet.psi.FrogletClassDeclaration;
import com.frogengine.froglet.psi.FrogletFieldDeclaration;
import com.frogengine.froglet.psi.FrogletFile;
import com.frogengine.froglet.psi.FrogletConstructorDeclaration;
import com.frogengine.froglet.psi.FrogletFunctionDeclaration;
import com.frogengine.froglet.psi.FrogletVariableDeclaration;
import com.intellij.lang.annotation.AnnotationHolder;
import com.intellij.lang.annotation.Annotator;
import com.intellij.lang.annotation.HighlightSeverity;
import com.intellij.openapi.util.TextRange;
import com.intellij.psi.PsiElement;
import org.jetbrains.annotations.NotNull;

import java.util.HashSet;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;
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
                error(
                    holder,
                    declaration.getNameIdentifier(),
                    "FLET1402 Class '" + className + "' is already declared."
                );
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
            java.util.List<FrogletConstructorDeclaration> constructors =
                com.intellij.psi.util.PsiTreeUtil.getChildrenOfTypeAsList(
                    declaration,
                    FrogletConstructorDeclaration.class
                );
            for (int index = 0; index < constructors.size(); index++) {
                FrogletConstructorDeclaration constructor = constructors.get(index);
                if (index > 0) {
                    error(holder, constructor, "FLET1402 A class may declare only one constructor.");
                }
                validateConstructorReturns(holder, constructor);
            }
            validateValueMethods(holder, declaration, className);
            validateMemberAccesses(holder, declaration, file);
            for (FrogletConstructorCallScanner.Call call :
                FrogletConstructorCallScanner.findCalls(file.getText(), className)) {
                validateConstructorCall(
                    holder,
                    className,
                    constructors.isEmpty() ? java.util.List.of() : constructors.getFirst().getParameters(),
                    call
                );
            }
        }
    }

    private static void validateValueMethods(
        AnnotationHolder holder,
        FrogletClassDeclaration declaration,
        String className
    ) {
        Map<String, FrogletFunctionDeclaration> methods = new LinkedHashMap<>();
        for (PsiElement member : FrogletClassSupport.members(declaration)) {
            if (member instanceof FrogletFunctionDeclaration method && method.getName() != null) {
                methods.putIfAbsent(method.getName(), method);
            }
        }
        Map<String, String> signatures = new LinkedHashMap<>();
        methods.forEach((name, method) -> signatures.put(name, method.getSignature()));
        for (ValueMethodIssue issue : valueMethodIssues(className, signatures)) {
            FrogletFunctionDeclaration method = methods.get(issue.methodName());
            if (method != null) error(holder, method, issue.code() + " " + issue.message());
        }
    }

    static List<ValueMethodIssue> valueMethodIssues(String className, Map<String, String> signatures) {
        java.util.ArrayList<ValueMethodIssue> issues = new java.util.ArrayList<>();
        String identifier = "[\\p{L}_][\\p{L}\\p{Nd}_]*";
        Map<String, String> expected = Map.of(
            "toString", "(?s)fun\\s+toString\\s*\\(\\s*\\)\\s*:\\s*String\\s*",
            "equals", "(?s)fun\\s+equals\\s*\\(\\s*" + identifier + "\\s*:\\s*" +
                Pattern.quote(className) + "\\s*\\)\\s*:\\s*Bool\\s*",
            "hashCode", "(?s)fun\\s+hashCode\\s*\\(\\s*\\)\\s*:\\s*Int\\s*"
        );
        for (Map.Entry<String, String> entry : expected.entrySet()) {
            String signature = signatures.get(entry.getKey());
            if (signature != null && !signature.matches(entry.getValue())) {
                issues.add(new ValueMethodIssue(
                    "FLET1409",
                    entry.getKey(),
                    "Value method '" + className + "." + entry.getKey() + "' has an invalid signature."
                ));
            }
        }
        boolean hasEquals = signatures.containsKey("equals");
        boolean hasHashCode = signatures.containsKey("hashCode");
        if (hasEquals != hasHashCode) {
            issues.add(new ValueMethodIssue(
                "FLET1410",
                hasEquals ? "equals" : "hashCode",
                "Class '" + className + "' must declare equals and hashCode together."
            ));
        }
        return List.copyOf(issues);
    }

    record ValueMethodIssue(String code, String methodName, String message) {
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

    private static void validateConstructorReturns(
        AnnotationHolder holder,
        FrogletConstructorDeclaration constructor
    ) {
        for (TextRange valueRange : constructor.getExplicitReturnValueRanges()) {
            int start = constructor.getTextOffset() + valueRange.getStartOffset();
            holder.newAnnotation(HighlightSeverity.ERROR, "FLET1408 A constructor cannot return an explicit value.")
                .range(new TextRange(start, constructor.getTextOffset() + valueRange.getEndOffset()))
                .create();
        }
    }

    private static void validateConstructorCall(
        AnnotationHolder holder,
        String className,
        java.util.List<FrogletConstructorDeclaration.Parameter> parameters,
        FrogletConstructorCallScanner.Call call
    ) {
        java.util.List<FrogletConstructorCallScanner.Argument> arguments = call.arguments();
        if (arguments.size() != parameters.size()) {
            holder.newAnnotation(
                    HighlightSeverity.ERROR,
                    "FLET1205 Constructor '" + className + "' expects " + parameters.size() + " argument(s)."
                )
                .range(call.range())
                .create();
            return;
        }
        for (int index = 0; index < arguments.size(); index++) {
            String actual = literalType(arguments.get(index).text().trim());
            String expected = parameters.get(index).typeName();
            if (actual != null && !compatible(expected, actual)) {
                holder.newAnnotation(
                        HighlightSeverity.ERROR,
                        "FLET1216 Constructor parameter '" + parameters.get(index).name() +
                            "' expects '" + expected + "', but received '" + actual + "'."
                    )
                    .range(arguments.get(index).range())
                    .create();
            }
        }
    }

    private static String literalType(String argument) {
        if (argument.matches("\"(?:\\\\.|[^\"])*\"")) return "String";
        if (argument.matches("[0-9]+")) return "Int";
        if (argument.matches("[0-9]+\\.[0-9]+")) return "Float";
        if (argument.equals("true") || argument.equals("false")) return "Bool";
        if (argument.equals("null")) return "Null";
        return null;
    }

    private static boolean compatible(String expected, String actual) {
        return expected.equals("Any") || expected.equals(actual) ||
            expected.equals("Number") && (actual.equals("Int") || actual.equals("Float")) ||
            expected.equals("Float") && actual.equals("Int");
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
        for (FrogletConstructorDeclaration constructor :
            com.intellij.psi.util.PsiTreeUtil.getChildrenOfTypeAsList(
                declaration,
                FrogletConstructorDeclaration.class
            )) {
            for (FrogletConstructorDeclaration.Parameter parameter : constructor.getParameters()) {
                if (parameter.typeName().equals(className)) {
                    validateReceiverMembers(
                        holder,
                        declaration,
                        constructor.getText(),
                        constructor.getTextOffset(),
                        parameter.name(),
                        reportedOffsets,
                        reportedAssignments
                    );
                }
            }
        }
        for (FrogletVariableDeclaration variable :
            com.intellij.psi.util.PsiTreeUtil.findChildrenOfType(file, FrogletVariableDeclaration.class)) {
            String variableName = variable.getName();
            if (variableName == null || !isClassReceiver(variable, className)) {
                continue;
            }
            validateReceiverMembers(
                holder,
                declaration,
                file.getText(),
                0,
                variableName,
                reportedOffsets,
                reportedAssignments
            );
        }
    }

    private static boolean isClassReceiver(FrogletVariableDeclaration variable, String className) {
        if (variable.getTypeName().equals(className)) {
            return true;
        }
        int equals = variable.getText().indexOf('=');
        if (equals < 0) {
            return false;
        }
        String initializer = variable.getText().substring(equals + 1).stripLeading();
        return initializer.startsWith(className) &&
            initializer.substring(className.length()).stripLeading().startsWith("(");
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
                boolean assignment = cursor < source.length() && (
                    source.charAt(cursor) == '=' &&
                        (cursor + 1 >= source.length() || source.charAt(cursor + 1) != '=') ||
                    cursor + 1 < source.length() && "+-*/%".indexOf(source.charAt(cursor)) >= 0 &&
                        source.charAt(cursor + 1) == '='
                );
                PsiElement assignmentElement = declaration.getContainingFile().findElementAt(memberOffset);
                boolean constructorInitialization = receiver.equals("this") && assignmentElement != null &&
                    com.intellij.psi.util.PsiTreeUtil.getParentOfType(
                        assignmentElement,
                        FrogletConstructorDeclaration.class
                    ) != null;
                if (assignment && !constructorInitialization && reportedAssignments.add(memberOffset)) {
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
