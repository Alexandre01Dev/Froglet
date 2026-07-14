package com.frogengine.froglet.navigation;

import com.frogengine.froglet.FrogletLanguage;
import com.frogengine.froglet.modules.FrogletModuleResolver;
import com.frogengine.froglet.classes.FrogletClassSupport;
import com.frogengine.froglet.psi.FrogletClassDeclaration;
import com.frogengine.froglet.psi.FrogletFieldDeclaration;
import com.frogengine.froglet.psi.FrogletFunctionDeclaration;
import com.frogengine.froglet.psi.FrogletInterfaceDeclaration;
import com.frogengine.froglet.psi.FrogletTokenTypes;
import com.frogengine.froglet.psi.FrogletVariableDeclaration;
import com.frogengine.froglet.psi.FrogletForBinding;
import com.frogengine.froglet.psi.FrogletForStatement;
import com.frogengine.froglet.interfaces.FrogletInterfaceSupport;
import com.frogengine.froglet.generated.FrogletGeneratedSyntax;
import com.frogengine.froglet.project.FrogletProjectManifestSupport;
import com.intellij.openapi.editor.Document;
import com.intellij.openapi.util.TextRange;
import com.intellij.patterns.PlatformPatterns;
import com.intellij.psi.PsiDocumentManager;
import com.intellij.psi.PsiElement;
import com.intellij.psi.PsiFile;
import com.intellij.psi.PsiReference;
import com.intellij.psi.PsiReferenceBase;
import com.intellij.psi.PsiReferenceContributor;
import com.intellij.psi.PsiReferenceProvider;
import com.intellij.util.IncorrectOperationException;
import com.intellij.util.ProcessingContext;
import org.jetbrains.annotations.NotNull;
import org.jetbrains.annotations.Nullable;

public final class FrogletReferenceContributor extends PsiReferenceContributor {
    @Override
    public void registerReferenceProviders(@NotNull com.intellij.psi.PsiReferenceRegistrar registrar) {
        registrar.registerReferenceProvider(
            PlatformPatterns.psiElement().withLanguage(FrogletLanguage.INSTANCE),
            new FrogletReferenceProvider()
        );
    }

    private static final class FrogletReferenceProvider extends PsiReferenceProvider {
        @Override
        public PsiReference @NotNull [] getReferencesByElement(
            @NotNull PsiElement element,
            @NotNull ProcessingContext context
        ) {
            if (element.getFirstChild() != null || element.getNode() == null ||
                (element.getNode().getElementType() != FrogletTokenTypes.IDENTIFIER &&
                    element.getNode().getElementType() != FrogletTokenTypes.TYPE_NAME)) {
                return PsiReference.EMPTY_ARRAY;
            }
            FrogletFunctionDeclaration declaration =
                com.intellij.psi.util.PsiTreeUtil.getParentOfType(element, FrogletFunctionDeclaration.class, false);
            if (declaration != null && declaration.getNameIdentifier() == element) {
                return PsiReference.EMPTY_ARRAY;
            }
            FrogletClassDeclaration classDeclaration =
                com.intellij.psi.util.PsiTreeUtil.getParentOfType(element, FrogletClassDeclaration.class, false);
            if (classDeclaration != null && classDeclaration.getNameIdentifier() == element) {
                return PsiReference.EMPTY_ARRAY;
            }
            FrogletInterfaceDeclaration interfaceDeclaration =
                com.intellij.psi.util.PsiTreeUtil.getParentOfType(element, FrogletInterfaceDeclaration.class, false);
            if (interfaceDeclaration != null && interfaceDeclaration.getNameIdentifier() == element) {
                return PsiReference.EMPTY_ARRAY;
            }
            FrogletFieldDeclaration fieldDeclaration =
                com.intellij.psi.util.PsiTreeUtil.getParentOfType(element, FrogletFieldDeclaration.class, false);
            if (fieldDeclaration != null && fieldDeclaration.getNameIdentifier() == element) {
                return PsiReference.EMPTY_ARRAY;
            }
            FrogletVariableDeclaration variableDeclaration =
                com.intellij.psi.util.PsiTreeUtil.getParentOfType(element, FrogletVariableDeclaration.class, false);
            if (variableDeclaration != null && variableDeclaration.getNameIdentifier() == element) {
                return PsiReference.EMPTY_ARRAY;
            }
            FrogletForBinding forBinding =
                com.intellij.psi.util.PsiTreeUtil.getParentOfType(element, FrogletForBinding.class, false);
            if (forBinding != null && forBinding.getNameIdentifier() == element) {
                return PsiReference.EMPTY_ARRAY;
            }
            PsiFile file = element.getContainingFile();
            int offset = element.getTextOffset();
            for (FrogletModuleResolver.ImportSpec spec : FrogletModuleResolver.imports(file)) {
                int segmentIndex = spec.segmentIndexAt(offset);
                if (segmentIndex >= 0) {
                    return new PsiReference[]{new FrogletSymbolReference(element, spec, segmentIndex)};
                }
            }
            return isCallTarget(element) || isMemberName(element) ||
                FrogletClassSupport.findType(file, element.getText()) != null ||
                findVariable(file, element.getText(), offset) != null ||
                findForBinding(element, element.getText()) != null
                ? new PsiReference[]{new FrogletSymbolReference(element, null, -1)}
                : PsiReference.EMPTY_ARRAY;
        }

        private static @Nullable FrogletForBinding findForBinding(PsiElement element, String name) {
            for (FrogletForStatement statement =
                com.intellij.psi.util.PsiTreeUtil.getParentOfType(element, FrogletForStatement.class, false);
                statement != null;
                statement = com.intellij.psi.util.PsiTreeUtil.getParentOfType(
                    statement, FrogletForStatement.class, true)) {
                FrogletForBinding binding = statement.getBinding();
                if (binding != null && name.equals(binding.getName()) && statement.isInsideBody(element)) {
                    return binding;
                }
            }
            return null;
        }

        private static @Nullable FrogletVariableDeclaration findVariable(
            PsiFile file,
            String name,
            int beforeOffset
        ) {
            FrogletVariableDeclaration result = null;
            for (FrogletVariableDeclaration declaration :
                com.intellij.psi.util.PsiTreeUtil.findChildrenOfType(file, FrogletVariableDeclaration.class)) {
                if (declaration.getTextOffset() < beforeOffset && name.equals(declaration.getName()) &&
                    (result == null || declaration.getTextOffset() > result.getTextOffset())) {
                    result = declaration;
                }
            }
            return result;
        }

        private static boolean isCallTarget(PsiElement element) {
            String source = element.getContainingFile().getText();
            int cursor = element.getTextRange().getEndOffset();
            while (cursor < source.length() && Character.isWhitespace(source.charAt(cursor))) {
                cursor++;
            }
            if (cursor >= source.length() || source.charAt(cursor) != '(') {
                return false;
            }
            cursor = element.getTextRange().getStartOffset() - 1;
            while (cursor >= 0 && Character.isWhitespace(source.charAt(cursor))) {
                cursor--;
            }
            return cursor < 0 || source.charAt(cursor) != '.';
        }

        private static boolean isMemberName(PsiElement element) {
            String source = element.getContainingFile().getText();
            int cursor = element.getTextOffset() - 1;
            while (cursor >= 0 && Character.isWhitespace(source.charAt(cursor))) cursor--;
            return cursor >= 0 && source.charAt(cursor) == '.';
        }
    }

    private static final class FrogletSymbolReference extends PsiReferenceBase<PsiElement> {
        private final @Nullable FrogletModuleResolver.ImportSpec importSpec;
        private final int segmentIndex;

        private FrogletSymbolReference(
            PsiElement element,
            @Nullable FrogletModuleResolver.ImportSpec importSpec,
            int segmentIndex
        ) {
            super(element, TextRange.from(0, element.getTextLength()), true);
            this.importSpec = importSpec;
            this.segmentIndex = segmentIndex;
        }

        @Override
        public @Nullable PsiElement resolve() {
            PsiFile file = getElement().getContainingFile();
            if (importSpec != null) {
                return FrogletModuleResolver.resolveImportSegment(file, importSpec, segmentIndex);
            }
            String name = getElement().getText();
            if (looksLikeCall(getElement())) {
                FrogletFunctionDeclaration local = FrogletModuleResolver.findLocalFunction(file, name);
                if (local != null) return local;
                PsiElement imported = FrogletModuleResolver.resolveImportedElement(file, name);
                if (imported != null) return imported;
                for (FrogletGeneratedSyntax.NativeSymbol symbol : FrogletGeneratedSyntax.NATIVE_SYMBOLS) {
                    if (symbol.name().equals(name) &&
                        FrogletProjectManifestSupport.isAutoIncluded(file, symbol.module())) {
                        return FrogletInterfaceSupport.findFunction(file.getProject(), symbol.module(), name);
                    }
                }
            }
            PsiElement member = resolveMember(file, getElement());
            if (member != null) return member;
            if (getElement().getParent() != null && getElement().getParent().getNode() != null &&
                getElement().getParent().getNode().getElementType() ==
                    com.frogengine.froglet.psi.FrogletElementTypes.TYPE_REFERENCE) {
                PsiElement localType = FrogletClassSupport.findType(file, name);
                return localType == null ? FrogletInterfaceSupport.findType(file.getProject(), name) : localType;
            }
            FrogletForBinding forBinding = FrogletReferenceProvider.findForBinding(getElement(), name);
            if (forBinding != null) return forBinding;
            FrogletVariableDeclaration variable = FrogletReferenceProvider.findVariable(
                file,
                name,
                getElement().getTextOffset()
            );
            if (variable != null) return variable;
            PsiElement localType = FrogletClassSupport.findType(file, name);
            return localType == null ? FrogletInterfaceSupport.findType(file.getProject(), name) : localType;
        }

        private static boolean looksLikeCall(PsiElement element) {
            String source = element.getContainingFile().getText();
            int cursor = element.getTextRange().getEndOffset();
            while (cursor < source.length() && Character.isWhitespace(source.charAt(cursor))) {
                cursor++;
            }
            return cursor < source.length() && source.charAt(cursor) == '(';
        }

        private static @Nullable PsiElement resolveMember(PsiFile file, PsiElement element) {
            String source = file.getText();
            int dot = element.getTextOffset() - 1;
            while (dot >= 0 && Character.isWhitespace(source.charAt(dot))) dot--;
            if (dot < 0 || source.charAt(dot) != '.') return null;
            int end = dot;
            int start = end - 1;
            while (start >= 0 &&
                (Character.isLetterOrDigit(source.charAt(start)) || source.charAt(start) == '_')) {
                start--;
            }
            String receiver = source.substring(start + 1, end);
            PsiElement type = null;
            String typeName = null;
            if (receiver.equals("this")) {
                type = com.intellij.psi.util.PsiTreeUtil.getParentOfType(element, FrogletClassDeclaration.class);
            } else if (receiver.equals("super")) {
                FrogletClassDeclaration enclosing =
                    com.intellij.psi.util.PsiTreeUtil.getParentOfType(element, FrogletClassDeclaration.class);
                if (enclosing != null && enclosing.getBaseClassName() != null) {
                    FrogletClassDeclaration base = FrogletClassSupport.findClass(file, enclosing.getBaseClassName());
                    if (base != null) {
                        // super is a direct, non-virtual call: deliberately do not
                        // resolve against the direct base's effective member set.
                        return FrogletClassSupport.findMemberIncludingInherited(file, base.getName(), element.getText());
                    }
                }
                return null;
            } else {
                java.util.regex.Matcher matcher = java.util.regex.Pattern.compile(
                    "\\b" + java.util.regex.Pattern.quote(receiver) +
                        "\\s*:\\s*([\\p{L}_][\\p{L}\\p{Nd}_]*)"
                ).matcher(source.substring(0, element.getTextOffset()));
                while (matcher.find()) {
                    typeName = matcher.group(1);
                }
                if (typeName == null) {
                    matcher = java.util.regex.Pattern.compile(
                        "\\b(?:(?:var|const)\\s+)?([\\p{L}_][\\p{L}\\p{Nd}_]*)\\s+" +
                            java.util.regex.Pattern.quote(receiver) + "\\s*="
                    ).matcher(source.substring(0, element.getTextOffset()));
                    while (matcher.find()) {
                        typeName = matcher.group(1);
                    }
                }
                if (typeName == null) {
                    matcher = java.util.regex.Pattern.compile(
                        "\\b(?:var|const)\\s+" + java.util.regex.Pattern.quote(receiver) +
                            "\\s*=\\s*([\\p{L}_][\\p{L}\\p{Nd}_]*)\\s*\\([^)]*\\)"
                    ).matcher(source.substring(0, element.getTextOffset()));
                    while (matcher.find()) {
                        typeName = matcher.group(1);
                    }
                }
                if (typeName != null) {
                    type = FrogletClassSupport.findType(file, typeName);
                }
            }
            if (type instanceof FrogletClassDeclaration declaration) {
                return FrogletClassSupport.findMemberIncludingInherited(file, declaration.getName(), element.getText());
            }
            if (type instanceof FrogletInterfaceDeclaration declaration) {
                return FrogletClassSupport.findMemberIncludingInherited(file, declaration.getName(), element.getText());
            }
            return typeName == null ? null : FrogletInterfaceSupport.findMember(
                file.getProject(), typeName, element.getText());
        }

        @Override
        public PsiElement handleElementRename(@NotNull String newElementName) throws IncorrectOperationException {
            Document document = PsiDocumentManager.getInstance(getElement().getProject())
                .getDocument(getElement().getContainingFile());
            if (document == null) {
                throw new IncorrectOperationException("Froglet document is unavailable.");
            }
            int start = getElement().getTextRange().getStartOffset();
            document.replaceString(start, getElement().getTextRange().getEndOffset(), newElementName);
            PsiDocumentManager.getInstance(getElement().getProject()).commitDocument(document);
            PsiElement renamed = getElement().getContainingFile().findElementAt(start);
            return renamed == null ? getElement() : renamed;
        }
    }
}
