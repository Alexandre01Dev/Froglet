package com.frogengine.froglet.classes;

import com.frogengine.froglet.psi.FrogletClassDeclaration;
import com.frogengine.froglet.psi.FrogletFieldDeclaration;
import com.frogengine.froglet.psi.FrogletFunctionDeclaration;
import com.frogengine.froglet.psi.FrogletInterfaceDeclaration;
import com.frogengine.froglet.psi.FrogletConstructorDeclaration;
import com.frogengine.froglet.psi.FrogletVariableDeclaration;
import com.intellij.psi.PsiElement;
import com.intellij.psi.PsiFile;
import com.intellij.psi.util.PsiTreeUtil;
import org.jetbrains.annotations.NotNull;
import org.jetbrains.annotations.Nullable;

import java.util.ArrayList;
import java.util.List;
import java.util.HashSet;
import java.util.Set;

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

    public static @NotNull List<FrogletInterfaceDeclaration> interfaces(PsiFile file) {
        return PsiTreeUtil.findChildrenOfType(file, FrogletInterfaceDeclaration.class).stream()
            .filter(FrogletInterfaceDeclaration::isAtModuleScope)
            .toList();
    }

    public static @Nullable FrogletInterfaceDeclaration findInterface(PsiFile file, String name) {
        return interfaces(file).stream().filter(type -> name.equals(type.getName())).findFirst().orElse(null);
    }

    public static @Nullable PsiElement findType(PsiFile file, String name) {
        FrogletClassDeclaration classDeclaration = findClass(file, name);
        return classDeclaration == null ? findInterface(file, name) : classDeclaration;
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

    /** Finds a member declared directly on the type, without walking its base types. */
    public static @Nullable PsiElement findDirectMember(FrogletClassDeclaration declaration, String name) {
        return findMember(declaration, name);
    }

    public static @Nullable PsiElement findDirectMember(FrogletInterfaceDeclaration declaration, String name) {
        return findMember(declaration, name);
    }

    public static @Nullable PsiElement findMember(FrogletInterfaceDeclaration declaration, String name) {
        for (FrogletFunctionDeclaration member :
            PsiTreeUtil.getChildrenOfTypeAsList(declaration, FrogletFunctionDeclaration.class)) {
            if (name.equals(member.getName())) return member;
        }
        return null;
    }

    public static @NotNull List<PsiElement> membersIncludingInherited(PsiFile file, String typeName) {
        List<PsiElement> result = new ArrayList<>();
        collectMembers(file, typeName, result, new HashSet<>());
        return List.copyOf(result);
    }

    public static @Nullable PsiElement findMemberIncludingInherited(PsiFile file, String typeName, String name) {
        return membersIncludingInherited(file, typeName).stream()
            .filter(member -> member instanceof com.intellij.psi.PsiNamedElement named && name.equals(named.getName()))
            .findFirst().orElse(null);
    }

    private static void collectMembers(PsiFile file, String typeName, List<PsiElement> result, Set<String> visiting) {
        if (!visiting.add(typeName)) return;
        FrogletClassDeclaration classDeclaration = findClass(file, typeName);
        if (classDeclaration != null) {
            String base = classDeclaration.getBaseClassName();
            if (base != null) collectMembers(file, base, result, visiting);
            for (String interfaceName : classDeclaration.getInterfaceNames()) {
                collectMembers(file, interfaceName, result, visiting);
            }
            for (PsiElement member : members(classDeclaration)) addOrReplace(result, member);
            return;
        }
        FrogletInterfaceDeclaration interfaceDeclaration = findInterface(file, typeName);
        if (interfaceDeclaration == null) return;
        for (String base : interfaceDeclaration.getBaseInterfaceNames()) collectMembers(file, base, result, visiting);
        for (FrogletFunctionDeclaration member :
            PsiTreeUtil.getChildrenOfTypeAsList(interfaceDeclaration, FrogletFunctionDeclaration.class)) {
            addOrReplace(result, member);
        }
    }

    private static void addOrReplace(List<PsiElement> result, PsiElement member) {
        if (!(member instanceof com.intellij.psi.PsiNamedElement named) || named.getName() == null) return;
        result.removeIf(existing -> existing instanceof com.intellij.psi.PsiNamedElement existingName &&
            named.getName().equals(existingName.getName()));
        result.add(member);
    }

    public static @Nullable FrogletConstructorDeclaration constructor(FrogletClassDeclaration declaration) {
        return PsiTreeUtil.getChildOfType(declaration, FrogletConstructorDeclaration.class);
    }
}
