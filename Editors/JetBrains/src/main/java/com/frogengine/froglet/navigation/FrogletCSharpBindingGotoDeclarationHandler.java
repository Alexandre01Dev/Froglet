package com.frogengine.froglet.navigation;

import com.frogengine.froglet.classes.FrogletClassSupport;
import com.frogengine.froglet.psi.FrogletClassDeclaration;
import com.frogengine.froglet.psi.FrogletVariableDeclaration;
import com.intellij.codeInsight.navigation.actions.GotoDeclarationHandler;
import com.intellij.openapi.editor.Editor;
import com.intellij.openapi.project.Project;
import com.intellij.openapi.vfs.VirtualFile;
import com.intellij.psi.PsiElement;
import com.intellij.psi.PsiFile;
import com.intellij.psi.PsiManager;
import com.intellij.psi.search.FilenameIndex;
import com.intellij.psi.search.GlobalSearchScope;
import com.intellij.psi.util.PsiTreeUtil;
import org.jetbrains.annotations.NotNull;
import org.jetbrains.annotations.Nullable;

import java.util.ArrayList;
import java.util.List;
import java.util.regex.Matcher;
import java.util.regex.Pattern;

public final class FrogletCSharpBindingGotoDeclarationHandler implements GotoDeclarationHandler {
    @Override
    public PsiElement @Nullable [] getGotoDeclarationTargets(
        @Nullable PsiElement sourceElement,
        int offset,
        @NotNull Editor editor
    ) {
        if (sourceElement == null) {
            return null;
        }
        String generatedName = generatedNameForFrogletDeclaration(sourceElement);
        if (generatedName != null) {
            List<PsiElement> targets = findGeneratedDeclarations(sourceElement.getProject(), generatedName);
            return targets.isEmpty() ? null : targets.toArray(PsiElement[]::new);
        }
        if (sourceElement.getContainingFile() == null ||
            !sourceElement.getContainingFile().getName().equals(FrogletCSharpBindingSupport.GENERATED_FILE_NAME)) {
            return null;
        }
        List<PsiElement> targets = findFrogletDeclarations(sourceElement.getProject(), sourceElement.getText());
        return targets.isEmpty() ? null : targets.toArray(PsiElement[]::new);
    }

    private static @Nullable String generatedNameForFrogletDeclaration(PsiElement element) {
        FrogletClassDeclaration classDeclaration = PsiTreeUtil.getParentOfType(
            element,
            FrogletClassDeclaration.class,
            false
        );
        if (classDeclaration != null && classDeclaration.isExported() &&
            classDeclaration.getNameIdentifier() != null &&
            PsiTreeUtil.isAncestor(classDeclaration.getNameIdentifier(), element, false)) {
            return FrogletCSharpBindingSupport.wrapperName(classDeclaration.getName());
        }
        FrogletVariableDeclaration variable = PsiTreeUtil.getParentOfType(
            element,
            FrogletVariableDeclaration.class,
            false
        );
        if (variable != null && variable.isExported() && variable.hasExplicitType() &&
            variable.getNameIdentifier() != null &&
            PsiTreeUtil.isAncestor(variable.getNameIdentifier(), element, false)) {
            return FrogletCSharpBindingSupport.globalGetterName(variable.getName());
        }
        return null;
    }

    private static @NotNull List<PsiElement> findGeneratedDeclarations(Project project, String generatedName) {
        List<PsiElement> targets = new ArrayList<>();
        for (VirtualFile file : FilenameIndex.getVirtualFilesByName(
            FrogletCSharpBindingSupport.GENERATED_FILE_NAME,
            GlobalSearchScope.allScope(project)
        )) {
            PsiFile psiFile = PsiManager.getInstance(project).findFile(file);
            PsiElement target = psiFile == null ? null : findWord(psiFile, generatedName);
            if (target != null) {
                targets.add(target);
            }
        }
        return targets;
    }

    private static @NotNull List<PsiElement> findFrogletDeclarations(Project project, String generatedName) {
        List<PsiElement> targets = new ArrayList<>();
        for (VirtualFile file : FilenameIndex.getAllFilesByExt(
            project,
            "flet",
            GlobalSearchScope.projectScope(project)
        )) {
            PsiFile psiFile = PsiManager.getInstance(project).findFile(file);
            if (psiFile == null) {
                continue;
            }
            for (FrogletClassDeclaration declaration : FrogletClassSupport.exportedClasses(psiFile)) {
                if (declaration.getName() != null &&
                    FrogletCSharpBindingSupport.wrapperName(declaration.getName()).equals(generatedName) &&
                    declaration.getNameIdentifier() != null) {
                    targets.add(declaration.getNameIdentifier());
                }
            }
            for (FrogletVariableDeclaration variable : FrogletClassSupport.exportedGlobals(psiFile)) {
                if (variable.getName() != null && variable.hasExplicitType() &&
                    FrogletCSharpBindingSupport.globalGetterName(variable.getName()).equals(generatedName) &&
                    variable.getNameIdentifier() != null) {
                    targets.add(variable.getNameIdentifier());
                }
            }
        }
        return targets;
    }

    private static @Nullable PsiElement findWord(PsiFile file, String word) {
        Matcher matcher = Pattern.compile("\\b" + Pattern.quote(word) + "\\b").matcher(file.getText());
        return matcher.find() ? file.findElementAt(matcher.start()) : null;
    }
}
