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
            .filter(field -> !field.isStatic())
            .filter(field -> field.getName() != null)
            .map(field -> new Field(field.getName(), field.getTypeName()))
            .toList();
        List<String> methods = FrogletClassSupport.members(declaration).stream()
            .filter(FrogletFunctionDeclaration.class::isInstance)
            .map(FrogletFunctionDeclaration.class::cast)
            .filter(method -> !method.isStatic())
            .map(FrogletFunctionDeclaration::getName)
            .toList();
        List<Candidate> result = new ArrayList<>(candidates(
            declaration.getName() == null ? "ClassName" : declaration.getName(), fields,
            FrogletClassSupport.constructor(declaration) != null, methods));
        java.util.Set<String> inheritedNames = new java.util.HashSet<>();
        if (declaration.getContainingFile() != null && declaration.getName() != null) {
            for (PsiElement member : FrogletClassSupport.membersIncludingInherited(
                declaration.getContainingFile(), declaration.getName())) {
                FrogletClassDeclaration owner =
                    com.intellij.psi.util.PsiTreeUtil.getParentOfType(member, FrogletClassDeclaration.class);
                if (owner != null && owner != declaration && member instanceof FrogletFunctionDeclaration method &&
                    method.getName() != null) {
                    inheritedNames.add(method.getName());
                }
            }
        }
        if (!inheritedNames.isEmpty()) {
            for (int index = 0; index < result.size(); index++) {
                Candidate candidate = result.get(index);
                String text = candidate.text();
                for (String hook : List.of("toString", "equals", "hashCode")) {
                    if (inheritedNames.contains(hook)) {
                        text = text.replaceAll("(?m)^fun " + java.util.regex.Pattern.quote(hook) + "\\b",
                            "override fun " + hook);
                    }
                }
                result.set(index, new Candidate(candidate.label(), text));
            }
        }
        result.addAll(inheritedOverrideCandidates(declaration));
        return List.copyOf(result);
    }

    private static List<Candidate> inheritedOverrideCandidates(FrogletClassDeclaration declaration) {
        if (declaration.getName() == null || declaration.getContainingFile() == null) return List.of();
        List<Candidate> result = new ArrayList<>();
        java.util.Set<String> seen = new java.util.HashSet<>();
        for (PsiElement member : FrogletClassSupport.membersIncludingInherited(
            declaration.getContainingFile(), declaration.getName())) {
            if (!(member instanceof FrogletFunctionDeclaration method) || method.getName() == null) continue;
            FrogletClassDeclaration owner =
                com.intellij.psi.util.PsiTreeUtil.getParentOfType(member, FrogletClassDeclaration.class);
            if (owner == null || owner == declaration || !seen.add(method.getName())) continue;
            String signature = method.getContractSignature();
            if (!signature.startsWith("fun ")) continue;
            result.add(new Candidate(
                "override " + signature.substring("fun ".length()),
                overrideBody(signature, method.getReturnTypeName())
            ));
        }
        return List.copyOf(result);
    }

    private static String overrideBody(String signature, String returnType) {
        String header = "override " + signature;
        if ("Void".equals(returnType)) return header + " {\n}";
        String value = switch (returnType) {
            case "Bool" -> "false";
            case "String" -> "\"\"";
            case "Int", "Float", "Number", "Int8", "Int16", "Int32", "Int64",
                "UInt8", "UInt16", "UInt32", "UInt64", "Float32", "Float64" -> "0";
            default -> "null";
        };
        return header + " {\n    return " + value + ";\n}";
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
        // Keep generated value hooks conservative.  The compiler gives hooks
        // their exact semantics, but it cannot infer which fields define a
        // class's value identity.  Never silently turn every discoverable
        // field into an equality/hash contract.
        return "fun equals(other: " + className + "): Bool {\n    return true;\n}";
    }

    private static String hashCodeHook() {
        return "fun hashCode(): Int {\n    return 0;\n}";
    }

    public record Candidate(String label, String text) {
    }

    public record Field(String name, String typeName) {
    }
}
