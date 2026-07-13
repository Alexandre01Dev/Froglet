package com.frogengine.froglet.navigation;

import com.frogengine.froglet.FrogletLanguage;
import com.frogengine.froglet.modules.FrogletModuleResolver;
import com.frogengine.froglet.classes.FrogletClassSupport;
import com.frogengine.froglet.psi.FrogletClassDeclaration;
import com.frogengine.froglet.psi.FrogletFieldDeclaration;
import com.frogengine.froglet.psi.FrogletFunctionDeclaration;
import com.frogengine.froglet.psi.FrogletTokenTypes;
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
            if (classDeclaration != null && classDeclaration.getNameIdentifier() == element) return PsiReference.EMPTY_ARRAY;
            FrogletFieldDeclaration fieldDeclaration =
                com.intellij.psi.util.PsiTreeUtil.getParentOfType(element, FrogletFieldDeclaration.class, false);
            if (fieldDeclaration != null && fieldDeclaration.getNameIdentifier() == element) return PsiReference.EMPTY_ARRAY;
            PsiFile file = element.getContainingFile();
            int offset = element.getTextOffset();
            for (FrogletModuleResolver.ImportSpec spec : FrogletModuleResolver.imports(file)) {
                int segmentIndex = spec.segmentIndexAt(offset);
                if (segmentIndex >= 0) {
                    return new PsiReference[]{new FrogletSymbolReference(element, spec, segmentIndex)};
                }
            }
            return isCallTarget(element) || isMemberName(element) ||
                FrogletClassSupport.findClass(file, element.getText()) != null
                ? new PsiReference[]{new FrogletSymbolReference(element, null, -1)}
                : PsiReference.EMPTY_ARRAY;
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
            FrogletFunctionDeclaration local = FrogletModuleResolver.findLocalFunction(file, name);
            if (local != null) return local;
            FrogletFunctionDeclaration imported = FrogletModuleResolver.resolveImportedCall(file, name);
            if (imported != null) return imported;
            PsiElement member = resolveMember(file, getElement());
            if (member != null) return member;
            return FrogletClassSupport.findClass(file, name);
        }

        private static @Nullable PsiElement resolveMember(PsiFile file, PsiElement element) {
            String source = file.getText();
            int dot = element.getTextOffset() - 1;
            while (dot >= 0 && Character.isWhitespace(source.charAt(dot))) dot--;
            if (dot < 0 || source.charAt(dot) != '.') return null;
            int end = dot;
            int start = end - 1;
            while (start >= 0 && (Character.isLetterOrDigit(source.charAt(start)) || source.charAt(start) == '_')) start--;
            String receiver = source.substring(start + 1, end);
            FrogletClassDeclaration type = null;
            if (receiver.equals("this")) {
                type = com.intellij.psi.util.PsiTreeUtil.getParentOfType(element, FrogletClassDeclaration.class);
            } else {
                java.util.regex.Matcher matcher = java.util.regex.Pattern.compile(
                    "\\b(?:var|const)\\s+" + java.util.regex.Pattern.quote(receiver) +
                        "\\s*:\\s*([\\p{L}_][\\p{L}\\p{Nd}_]*)"
                ).matcher(source.substring(0, element.getTextOffset()));
                String typeName = null;
                while (matcher.find()) {
                    typeName = matcher.group(1);
                }
                if (typeName == null) {
                    matcher = java.util.regex.Pattern.compile(
                        "\\b(?:var|const)\\s+" + java.util.regex.Pattern.quote(receiver) +
                            "\\s*=\\s*([\\p{L}_][\\p{L}\\p{Nd}_]*)\\s*\\(\\s*\\)"
                    ).matcher(source.substring(0, element.getTextOffset()));
                    while (matcher.find()) {
                        typeName = matcher.group(1);
                    }
                }
                if (typeName != null) {
                    type = FrogletClassSupport.findClass(file, typeName);
                }
            }
            return type == null ? null : FrogletClassSupport.findMember(type, element.getText());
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
