package com.frogengine.froglet.classes;

import com.frogengine.froglet.psi.FrogletClassDeclaration;
import com.frogengine.froglet.psi.FrogletFieldDeclaration;
import com.frogengine.froglet.psi.FrogletFunctionDeclaration;
import com.frogengine.froglet.psi.FrogletConstructorDeclaration;
import com.frogengine.froglet.psi.FrogletVariableDeclaration;
import com.intellij.psi.PsiElement;
import com.intellij.psi.PsiFile;
import com.intellij.psi.util.PsiTreeUtil;
import org.jetbrains.annotations.NotNull;
import org.jetbrains.annotations.Nullable;

import java.util.ArrayList;
import java.util.List;

public final class FrogletClassSupport {
    private FrogletClassSupport() { }

    public static @NotNull List<FrogletClassDeclaration> classes(PsiFile file) {
        return PsiTreeUtil.findChildrenOfType(file, FrogletClassDeclaration.class).stream()
            .filter(FrogletClassDeclaration::isAtModuleScope)
            .toList();
    }

    public static @NotNull List<FrogletClassDeclaration> exportedClasses(PsiFile file) {
        return classes(file).stream().filter(FrogletClassDeclaration::isExported).toList();
    }

    public static @NotNull List<FrogletVariableDeclaration> exportedGlobals(PsiFile file) {
        return PsiTreeUtil.findChildrenOfType(file, FrogletVariableDeclaration.class).stream()
            .filter(variable -> variable.isAtModuleScope() && variable.isExported())
            .toList();
    }

    public static @Nullable FrogletClassDeclaration findClass(PsiFile file, String name) {
        return classes(file).stream().filter(type -> name.equals(type.getName())).findFirst().orElse(null);
    }

    public static @NotNull List<PsiElement> members(FrogletClassDeclaration declaration) {
        List<PsiElement> members = new ArrayList<>();
        for (PsiElement child = declaration.getFirstChild(); child != null; child = child.getNextSibling()) {
            if (child instanceof FrogletFieldDeclaration || child instanceof FrogletFunctionDeclaration) {
                members.add(child);
            }
        }
        return members;
    }

    public static @Nullable PsiElement findMember(FrogletClassDeclaration declaration, String name) {
        for (PsiElement member : members(declaration)) {
            if (member instanceof com.intellij.psi.PsiNamedElement named && name.equals(named.getName())) return member;
        }
        return null;
    }

    public static @Nullable FrogletConstructorDeclaration constructor(FrogletClassDeclaration declaration) {
        return PsiTreeUtil.getChildOfType(declaration, FrogletConstructorDeclaration.class);
    }
}
