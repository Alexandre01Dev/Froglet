package com.frogengine.froglet.documentation;

import com.frogengine.froglet.generated.FrogletGeneratedSyntax;
import com.frogengine.froglet.psi.FrogletVariableDeclaration;
import com.frogengine.froglet.psi.FrogletClassDeclaration;
import com.frogengine.froglet.psi.FrogletFunctionDeclaration;
import com.frogengine.froglet.psi.FrogletInterfaceDeclaration;
import com.frogengine.froglet.psi.FrogletNativeDeclaration;
import com.frogengine.froglet.interfaces.FrogletInterfaceSupport;
import com.frogengine.froglet.navigation.FrogletCSharpBindingSupport;
import com.intellij.lang.documentation.DocumentationProvider;
import com.intellij.psi.PsiElement;
import com.intellij.psi.PsiReference;
import com.intellij.psi.util.PsiTreeUtil;
import org.jetbrains.annotations.Nullable;

public final class FrogletDocumentationProvider implements DocumentationProvider {
    @Override
    public @Nullable String getQuickNavigateInfo(PsiElement element, PsiElement originalElement) {
        FrogletClassDeclaration exportedClass = findExportedClass(element, originalElement);
        if (exportedClass != null) {
            return "export class " + exportedClass.getName() + " → C# " +
                FrogletCSharpBindingSupport.wrapperName(exportedClass.getName());
        }
        PsiElement nominalType = findNominalType(element, originalElement);
        if (nominalType instanceof FrogletClassDeclaration declaration) {
            return classHeader(declaration);
        }
        if (nominalType instanceof FrogletInterfaceDeclaration declaration) {
            return interfaceHeader(declaration);
        }
        FrogletNativeDeclaration declaration = findNativeDeclaration(element, originalElement);
        if (declaration != null) return declaration.getText().strip();
        FrogletGeneratedSyntax.NativeSymbol nativeSymbol = findNativeSymbol(element, originalElement);
        if (nativeSymbol != null) {
            return nativeSymbol.signature();
        }
        FrogletFunctionDeclaration valueMethod = findValueMethod(element, originalElement);
        if (valueMethod != null) return valueMethod.getSignature();
        FrogletVariableDeclaration variable = findVariable(element, originalElement);
        if (variable == null) return null;
        return variable.isExported()
            ? "export " + variable.getName() + ": " + variable.getTypeName() + " → C# " +
              FrogletCSharpBindingSupport.globalGetterName(variable.getName()) + "()"
            : variable.getName() + ": " + variable.getTypeName();
    }

    @Override
    public @Nullable String generateDoc(PsiElement element, PsiElement originalElement) {
        FrogletClassDeclaration exportedClass = findExportedClass(element, originalElement);
        if (exportedClass != null) {
            return "<pre>export class " + escape(exportedClass.getName()) + "</pre><p>Generated C# wrapper: <code>" +
                escape(FrogletCSharpBindingSupport.wrapperName(exportedClass.getName())) +
                "</code>.</p><p>Private fields are omitted. Const and readonly fields are exposed as getter-only " +
                "properties.</p><p>Host-invoked generated methods are not yet certified real-time.</p>";
        }
        PsiElement nominalType = findNominalType(element, originalElement);
        if (nominalType instanceof FrogletClassDeclaration declaration) {
            return "<pre>" + escape(classHeader(declaration)) + "</pre><p>" +
                "Abstract classes cannot be instantiated. Calls through base and interface types use dynamic " +
                "dispatch.</p>";
        }
        if (nominalType instanceof FrogletInterfaceDeclaration declaration) {
            return "<pre>" + escape(interfaceHeader(declaration)) + "</pre><p>" +
                "Interfaces declare bodyless method contracts and cannot be instantiated.</p>";
        }
        FrogletNativeDeclaration declaration = findNativeDeclaration(element, originalElement);
        if (declaration != null) {
            String documentation = FrogletInterfaceSupport.documentation(declaration);
            return "<pre>" + escape(declaration.getText().strip()) + "</pre><p>" +
                escape(documentation).replace("\n", "<br>") + "</p>";
        }
        FrogletGeneratedSyntax.NativeSymbol symbol = findNativeSymbol(element, originalElement);
        if (symbol == null) {
            FrogletFunctionDeclaration valueMethod = findValueMethod(element, originalElement);
            if (valueMethod != null) {
                return valueMethodDocumentation(valueMethod);
            }
            FrogletVariableDeclaration variable = findVariable(element, originalElement);
            if (variable == null) return null;
            String export = variable.isExported()
                ? "<p>Generated C# accessor: <code>" +
                  escape(FrogletCSharpBindingSupport.globalGetterName(variable.getName())) +
                  "(this IFletRuntimeExports runtime)</code>.</p>"
                : "";
            return "<pre>" + escape(variable.getName() + ": " + variable.getTypeName()) + "</pre>" + export;
        }
        StringBuilder documentation = new StringBuilder("<pre>")
            .append(escape(symbol.signature()))
            .append("</pre><p>")
            .append(escape(symbol.documentation()))
            .append("</p>");
        if (!symbol.parameters().isEmpty()) {
            documentation.append("<p><b>Parameters</b></p><ul>");
            for (FrogletGeneratedSyntax.NativeParameter parameter : symbol.parameters()) {
                documentation.append("<li><code>")
                    .append(escape(parameter.name()))
                    .append(parameter.optional() ? "?" : "")
                    .append(": ")
                    .append(escape(parameter.type()))
                    .append("</code> — ")
                    .append(escape(parameter.description()))
                    .append("</li>");
            }
            documentation.append("</ul>");
        }
        return documentation.toString();
    }

    private static @Nullable FrogletFunctionDeclaration findValueMethod(
        PsiElement element,
        PsiElement originalElement
    ) {
        PsiElement candidate = originalElement == null ? element : originalElement;
        FrogletFunctionDeclaration method = candidate == null ? null : PsiTreeUtil.getParentOfType(
            candidate, FrogletFunctionDeclaration.class, false
        );
        if (method == null && candidate != null && candidate.getReference() != null) {
            PsiElement resolved = candidate.getReference().resolve();
            if (resolved instanceof FrogletFunctionDeclaration declaration) method = declaration;
        }
        return method != null && PsiTreeUtil.getParentOfType(method, FrogletClassDeclaration.class) != null &&
            java.util.Set.of("toString", "equals", "hashCode").contains(method.getName()) ? method : null;
    }

    private static String valueMethodDocumentation(FrogletFunctionDeclaration method) {
        String description = switch (method.getName()) {
            case "toString" -> "Controls print and display, including objects nested in Lists and Maps.";
            case "equals" -> "Controls ==, !=, List searches, and Map key equality. It must be declared with hashCode.";
            case "hashCode" -> "Selects Map buckets. It must be declared with equals.";
            default -> "Froglet class value method.";
        };
        return "<pre>" + escape(method.getSignature()) + "</pre><p>" + escape(description) + "</p>";
    }

    private static @Nullable FrogletNativeDeclaration findNativeDeclaration(
        PsiElement element,
        PsiElement originalElement
    ) {
        PsiElement candidate = originalElement == null ? element : originalElement;
        if (candidate instanceof FrogletNativeDeclaration declaration) return declaration;
        PsiReference reference = candidate == null ? null : candidate.getReference();
        PsiElement resolved = reference == null ? null : reference.resolve();
        return resolved instanceof FrogletNativeDeclaration declaration ? declaration : null;
    }

    private static @Nullable FrogletClassDeclaration findExportedClass(
        PsiElement element,
        PsiElement originalElement
    ) {
        PsiElement candidate = originalElement == null ? element : originalElement;
        FrogletClassDeclaration declaration = candidate == null ? null : PsiTreeUtil.getParentOfType(
            candidate,
            FrogletClassDeclaration.class,
            false
        );
        return declaration != null && declaration.isExported() ? declaration : null;
    }

    private static @Nullable PsiElement findNominalType(PsiElement element, PsiElement originalElement) {
        PsiElement candidate = originalElement == null ? element : originalElement;
        if (candidate instanceof FrogletClassDeclaration || candidate instanceof FrogletInterfaceDeclaration) {
            return candidate;
        }
        FrogletClassDeclaration classDeclaration = candidate == null ? null : PsiTreeUtil.getParentOfType(
            candidate, FrogletClassDeclaration.class, false);
        if (classDeclaration != null && classDeclaration.getNameIdentifier() == candidate) return classDeclaration;
        FrogletInterfaceDeclaration interfaceDeclaration = candidate == null ? null : PsiTreeUtil.getParentOfType(
            candidate, FrogletInterfaceDeclaration.class, false);
        if (interfaceDeclaration != null && interfaceDeclaration.getNameIdentifier() == candidate) {
            return interfaceDeclaration;
        }
        PsiReference reference = candidate == null ? null : candidate.getReference();
        PsiElement resolved = reference == null ? null : reference.resolve();
        return resolved instanceof FrogletClassDeclaration || resolved instanceof FrogletInterfaceDeclaration
            ? resolved
            : null;
    }

    private static String classHeader(FrogletClassDeclaration declaration) {
        StringBuilder result = new StringBuilder(declaration.isAbstract() ? "abstract class " : "class ")
            .append(declaration.getName());
        if (declaration.getBaseClassName() != null) {
            result.append(" extends ").append(declaration.getBaseClassName());
        }
        if (!declaration.getInterfaceNames().isEmpty()) {
            result.append(" : ").append(String.join(", ", declaration.getInterfaceNames()));
        }
        return result.toString();
    }

    private static String interfaceHeader(FrogletInterfaceDeclaration declaration) {
        return "interface " + declaration.getName() + (declaration.getBaseInterfaceNames().isEmpty()
            ? ""
            : " : " + String.join(", ", declaration.getBaseInterfaceNames()));
    }

    private static @Nullable FrogletGeneratedSyntax.NativeSymbol findNativeSymbol(
        PsiElement element,
        PsiElement originalElement
    ) {
        PsiElement candidate = originalElement == null ? element : originalElement;
        if (candidate == null || isMember(candidate)) {
            return null;
        }
        String name = candidate.getText();
        return FrogletGeneratedSyntax.NATIVE_SYMBOLS.stream()
            .filter(symbol -> symbol.name().equals(name))
            .findFirst()
            .orElse(null);
    }

    private static @Nullable FrogletVariableDeclaration findVariable(PsiElement element, PsiElement originalElement) {
        PsiElement candidate = originalElement == null ? element : originalElement;
        if (candidate instanceof FrogletVariableDeclaration variable) {
            return variable;
        }
        PsiReference reference = candidate == null ? null : candidate.getReference();
        PsiElement resolved = reference == null ? null : reference.resolve();
        return resolved instanceof FrogletVariableDeclaration variable ? variable : null;
    }

    private static boolean isMember(PsiElement element) {
        String text = element.getContainingFile().getText();
        int cursor = element.getTextOffset() - 1;
        while (cursor >= 0 && Character.isWhitespace(text.charAt(cursor))) {
            cursor--;
        }
        return cursor >= 0 && text.charAt(cursor) == '.';
    }

    private static String escape(String text) {
        return text.replace("&", "&amp;").replace("<", "&lt;").replace(">", "&gt;");
    }
}
