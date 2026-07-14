package com.frogengine.froglet.generation;

import com.frogengine.froglet.classes.FrogletClassSupport;
import com.frogengine.froglet.psi.FrogletClassDeclaration;
import com.frogengine.froglet.psi.FrogletFieldDeclaration;
import com.frogengine.froglet.psi.FrogletFunctionDeclaration;
import com.intellij.psi.PsiElement;
import org.jetbrains.annotations.NotNull;

import java.util.ArrayList;
import java.util.List;

public final class FrogletClassGenerationSupport {
    private FrogletClassGenerationSupport() {
    }

    public static @NotNull List<Candidate> candidates(@NotNull FrogletClassDeclaration declaration) {
        List<Field> fields = FrogletClassSupport.members(declaration).stream()
            .filter(FrogletFieldDeclaration.class::isInstance)
            .map(FrogletFieldDeclaration.class::cast)
            .filter(field -> !field.isConstant())
            .filter(field -> field.getName() != null)
            .map(field -> new Field(field.getName(), field.getTypeName()))
            .toList();
        List<String> methods = FrogletClassSupport.members(declaration).stream()
            .filter(FrogletFunctionDeclaration.class::isInstance)
            .map(FrogletFunctionDeclaration.class::cast)
            .map(FrogletFunctionDeclaration::getName)
            .toList();
        return candidates(declaration.getName() == null ? "ClassName" : declaration.getName(), fields,
            FrogletClassSupport.constructor(declaration) != null, methods);
    }

    static @NotNull List<Candidate> candidates(
        @NotNull String className,
        @NotNull List<Field> fields,
        boolean hasConstructor,
        @NotNull List<String> methods
    ) {
        List<Candidate> result = new ArrayList<>();
        if (!hasConstructor) result.add(new Candidate("Constructor init(...)", constructor(fields)));
        List<Candidate> hooks = new ArrayList<>();
        if (!methods.contains("toString")) hooks.add(new Candidate("toString(): String", toStringHook(className)));
        boolean hasEquals = methods.contains("equals");
        boolean hasHashCode = methods.contains("hashCode");
        if (!hasEquals && !hasHashCode) {
            hooks.add(new Candidate(
                "equals(other: " + className + "): Bool + hashCode(): Int",
                equalsHook(className, fields) + "\n\n" + hashCodeHook()
            ));
        } else if (!hasEquals) {
            hooks.add(new Candidate("Missing equals companion", equalsHook(className, fields)));
        } else if (!hasHashCode) {
            hooks.add(new Candidate("Missing hashCode companion", hashCodeHook()));
        }
        result.addAll(hooks);
        if (hooks.size() > 1) {
            result.add(new Candidate("All missing value-method hooks",
                String.join("\n\n", hooks.stream().map(Candidate::text).toList())));
        }
        return List.copyOf(result);
    }

    private static String constructor(List<Field> fields) {
        String parameters = String.join(", ", fields.stream()
            .map(field -> field.name() + ": " + field.typeName()).toList());
        String assignments = fields.isEmpty()
            ? ""
            : "\n" + String.join("\n", fields.stream()
                .map(field -> "    this." + field.name() + " = " + field.name() + ";").toList()) + "\n";
        return "init(" + parameters + ") {" + assignments + "}";
    }

    private static String toStringHook(String className) {
        return "fun toString(): String {\n    return \"" + className + "\";\n}";
    }

    private static String equalsHook(String className, List<Field> fields) {
        String comparison = fields.isEmpty()
            ? "true"
            : String.join(" && ", fields.stream()
                .map(field -> "this." + field.name() + " == other." + field.name()).toList());
        return "fun equals(other: " + className + "): Bool {\n    return " + comparison + ";\n}";
    }

    private static String hashCodeHook() {
        return "fun hashCode(): Int {\n    return 0;\n}";
    }

    public record Candidate(String label, String text) {
    }

    public record Field(String name, String typeName) {
    }
}
