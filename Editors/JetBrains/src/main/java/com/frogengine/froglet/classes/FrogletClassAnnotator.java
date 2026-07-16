package com.frogengine.froglet.classes;

import com.frogengine.froglet.psi.FrogletClassDeclaration;
import com.frogengine.froglet.psi.FrogletFieldDeclaration;
import com.frogengine.froglet.psi.FrogletFile;
import com.frogengine.froglet.psi.FrogletConstructorDeclaration;
import com.frogengine.froglet.psi.FrogletFunctionDeclaration;
import com.frogengine.froglet.psi.FrogletInterfaceDeclaration;
import com.frogengine.froglet.psi.FrogletSuperExpression;
import com.frogengine.froglet.psi.FrogletVariableDeclaration;
import com.frogengine.froglet.modules.FrogletModuleResolver;
import com.frogengine.froglet.completion.FrogletNumericTypes;
import com.frogengine.froglet.highlighting.FrogletSyntaxHighlighter;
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
        for (FrogletInterfaceDeclaration declaration : FrogletClassSupport.interfaces(file)) {
            String interfaceName = declaration.getName();
            if (interfaceName == null) continue;
            if (!classNames.add(interfaceName) && declaration.getNameIdentifier() != null) {
                error(holder, declaration.getNameIdentifier(),
                    "FLET1402 Type '" + interfaceName + "' is already declared.");
            }
            validateInterfaceMethods(holder, declaration);
            for (FrogletConstructorCallScanner.Call call :
                FrogletConstructorCallScanner.findCalls(file.getText(), interfaceName)) {
                holder.newAnnotation(
                        HighlightSeverity.ERROR,
                        "FLET1427 Interface '" + interfaceName + "' cannot be instantiated."
                    )
                    .range(call.range())
                    .create();
            }
        }
        for (FrogletClassDeclaration declaration : FrogletClassSupport.classes(file)) {
            String className = declaration.getName();
            if (className == null) continue;
            if (declaration.isStruct() && (declaration.isAbstract() || declaration.getBaseClassName() != null)) {
                error(holder, declaration.getNameIdentifier() == null ? declaration : declaration.getNameIdentifier(),
                    "FLET1436 A struct cannot be abstract or extend a base class.");
            }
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
                if (member instanceof FrogletFunctionDeclaration method && method.isStatic() &&
                    (method.isAbstract() || method.isOverride())) {
                    error(holder, method, "FLET1437 A static method cannot be abstract or override an instance method.");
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
            validateRequiredFieldInitialization(holder, declaration, constructors, file);
            validateValueMethods(holder, declaration, className);
            validateClassMethodBodies(holder, declaration);
            if (!declaration.isAbstract() && declaration.getInterfaceNames().contains("Disposable")) {
                boolean disposable = FrogletClassSupport.members(declaration).stream()
                    .filter(FrogletFunctionDeclaration.class::isInstance)
                    .map(FrogletFunctionDeclaration.class::cast)
                    .anyMatch(method -> "dispose".equals(method.getName()) && method.getParameters().isEmpty());
                if (!disposable) {
                    error(holder, declaration.getNameIdentifier() == null ? declaration : declaration.getNameIdentifier(),
                        "FLET1435 Disposable class must implement dispose() with no parameters.");
                }
            }
            validateMemberAccesses(holder, declaration, file);
            validateSuperCalls(holder, declaration, file);
            for (FrogletConstructorCallScanner.Call call :
                FrogletConstructorCallScanner.findCalls(file.getText(), className)) {
                if (declaration.isAbstract()) {
                    holder.newAnnotation(
                            HighlightSeverity.ERROR,
                            "FLET1428 Abstract class '" + className + "' cannot be instantiated."
                        )
                        .range(call.range())
                        .create();
                    continue;
                }
                validateConstructorCall(
                    holder,
                    className,
                    constructors.isEmpty() && "Error".equals(declaration.getBaseClassName())
                        ? implicitErrorConstructorParameters(declaration)
                        : constructors.isEmpty() ? java.util.List.of() : constructors.getFirst().getParameters(),
                    call
                );
            }
        }
        for (FrogletSuperExpression expression :
            com.intellij.psi.util.PsiTreeUtil.findChildrenOfType(file, FrogletSuperExpression.class)) {
            if (com.intellij.psi.util.PsiTreeUtil.getParentOfType(expression, FrogletClassDeclaration.class) == null) {
                error(holder, expression, "FLET1434 No inherited method is available through super.");
            }
        }
        validateTypeHierarchies(holder, file);
        validateStaticMemberAccesses(holder, file);
    }

    private static void validateStaticMemberAccesses(AnnotationHolder holder, FrogletFile file) {
        Pattern pattern = Pattern.compile("\\b([\\p{L}_][\\p{L}\\p{Nd}_]*)\\s*\\.\\s*([\\p{L}_][\\p{L}\\p{Nd}_]*)");
        Matcher matcher = pattern.matcher(file.getText());
        while (matcher.find()) {
            FrogletClassDeclaration declaration = FrogletClassSupport.findClass(file, matcher.group(1));
            if (declaration == null) continue;
            PsiElement member = FrogletClassSupport.findMemberIncludingInherited(file, declaration.getName(), matcher.group(2));
            if (!(member instanceof FrogletFieldDeclaration field && field.isStatic()) &&
                !(member instanceof FrogletFunctionDeclaration method && method.isStatic())) {
                holder.newAnnotation(HighlightSeverity.ERROR,
                        "FLET1438 Type '" + declaration.getName() + "' does not expose static member '" +
                            matcher.group(2) + "'.")
                    .range(new TextRange(matcher.start(2), matcher.end(2)))
                    .create();
            }
        }
    }

    private static java.util.List<FrogletConstructorDeclaration.Parameter> implicitErrorConstructorParameters(
        FrogletClassDeclaration declaration
    ) {
        return FrogletClassSupport.members(declaration).stream()
            .filter(FrogletFieldDeclaration.class::isInstance)
            .map(FrogletFieldDeclaration.class::cast)
            .filter(field -> field.getName() != null)
            .map(field -> new FrogletConstructorDeclaration.Parameter(field.getName(), field.getTypeName()))
            .toList();
    }

    private static void validateInterfaceMethods(
        AnnotationHolder holder,
        FrogletInterfaceDeclaration declaration
    ) {
        for (FrogletFunctionDeclaration method :
            com.intellij.psi.util.PsiTreeUtil.getChildrenOfTypeAsList(
                declaration,
                FrogletFunctionDeclaration.class
        )) {
            if (method.isOverride()) {
                error(holder, method, "FLET1431 An interface method cannot use the override modifier.");
            }
            if (method.hasBody()) {
                if (method.isAbstract()) {
                    error(holder, method, "FLET1415 An abstract method cannot declare a body.");
                }
                error(holder, method, "FLET1416 An interface method cannot declare a body.");
            }
        }
        for (FrogletConstructorDeclaration constructor :
            com.intellij.psi.util.PsiTreeUtil.getChildrenOfTypeAsList(
                declaration,
                FrogletConstructorDeclaration.class
            )) {
            error(holder, constructor, "FLET1419 An interface cannot declare a constructor.");
        }
    }

    private static void validateClassMethodBodies(
        AnnotationHolder holder,
        FrogletClassDeclaration declaration
    ) {
        for (PsiElement member : FrogletClassSupport.members(declaration)) {
            if (!(member instanceof FrogletFunctionDeclaration method)) continue;
            if (method.isAbstract() && method.hasBody()) {
                error(holder, method, "FLET1415 An abstract method cannot declare a body.");
            } else if (!method.isAbstract() && !method.hasBody()) {
                error(holder, method, "FLET1417 A non-abstract method requires a body.");
            }
            if (method.isAbstract() && !declaration.isAbstract()) {
                error(holder, method, "FLET1418 Abstract methods are allowed only in abstract classes.");
            }
        }
    }

    private static void validateTypeHierarchies(AnnotationHolder holder, FrogletFile file) {
        for (FrogletClassDeclaration declaration : FrogletClassSupport.classes(file)) {
            String name = declaration.getName();
            if (name == null) continue;
            String baseName = declaration.getBaseClassName();
            if (baseName != null) {
                typeHighlight(holder, headerTypeElement(declaration, baseName));
                PsiElement baseType = FrogletModuleResolver.resolveType(file, baseName);
                if (baseType instanceof FrogletInterfaceDeclaration) {
                    error(holder, headerTypeElement(declaration, baseName),
                        "FLET1422 Interface '" + baseName + "' cannot be extended as a class.");
                } else if (!baseName.equals("Error") && !(baseType instanceof FrogletClassDeclaration)) {
                    error(holder, headerTypeElement(declaration, baseName),
                        "FLET1421 Unknown base class '" + baseName + "'.");
                }
            }
            for (String interfaceName : declaration.getInterfaceNames()) {
                typeHighlight(holder, headerTypeElement(declaration, interfaceName));
                PsiElement interfaceType = FrogletModuleResolver.resolveType(file, interfaceName);
                if (interfaceType instanceof FrogletClassDeclaration) {
                    error(holder, headerTypeElement(declaration, interfaceName),
                        "FLET1424 Type '" + interfaceName + "' is not an interface.");
                } else if (!interfaceName.equals("Disposable") && !(interfaceType instanceof FrogletInterfaceDeclaration)) {
                    error(holder, headerTypeElement(declaration, interfaceName),
                        "FLET1423 Unknown interface '" + interfaceName + "'.");
                }
            }
            validateInheritedMethods(holder, file, declaration);
            if (hasHierarchyCycle(file, name, new HashSet<>(), new HashSet<>()) &&
                declaration.getNameIdentifier() != null) {
                error(holder, declaration.getNameIdentifier(),
                    "FLET1420 Type '" + name + "' participates in an inheritance cycle.");
            }
        }
        for (FrogletInterfaceDeclaration declaration : FrogletClassSupport.interfaces(file)) {
            String name = declaration.getName();
            if (name == null) continue;
            for (String baseName : declaration.getBaseInterfaceNames()) {
                typeHighlight(holder, headerTypeElement(declaration, baseName));
                PsiElement baseType = FrogletModuleResolver.resolveType(file, baseName);
                if (baseType instanceof FrogletClassDeclaration) {
                    error(holder, headerTypeElement(declaration, baseName),
                        "FLET1424 Type '" + baseName + "' is not an interface.");
                } else if (!(baseType instanceof FrogletInterfaceDeclaration)) {
                    error(holder, headerTypeElement(declaration, baseName),
                        "FLET1423 Unknown interface '" + baseName + "'.");
                }
            }
            validateInterfaceInheritanceMethods(holder, file, declaration);
            if (hasHierarchyCycle(file, name, new HashSet<>(), new HashSet<>()) &&
                declaration.getNameIdentifier() != null) {
                error(holder, declaration.getNameIdentifier(),
                    "FLET1420 Type '" + name + "' participates in an inheritance cycle.");
            }
        }
    }

    private static void validateInheritedMethods(
        AnnotationHolder holder,
        FrogletFile file,
        FrogletClassDeclaration declaration
    ) {
        Map<String, MethodContract> inherited = new LinkedHashMap<>();
        String baseName = declaration.getBaseClassName();
        if (baseName != null) {
            Map<String, MethodContract> baseContracts = new LinkedHashMap<>();
            collectMethodContracts(file, baseName, baseContracts, new HashSet<>());
            mergeInheritedContracts(holder, declaration, inherited, baseContracts);
        }
        for (String interfaceName : declaration.getInterfaceNames()) {
            Map<String, MethodContract> interfaceContracts = new LinkedHashMap<>();
            collectMethodContracts(file, interfaceName, interfaceContracts, new HashSet<>());
            mergeInheritedContracts(holder, declaration, inherited, interfaceContracts);
        }
        Map<String, MethodContract> effective = new LinkedHashMap<>(inherited);
        for (PsiElement member : FrogletClassSupport.members(declaration)) {
            if (!(member instanceof FrogletFunctionDeclaration method) || method.getName() == null) continue;
            MethodContract current = contract(method, method.isAbstract());
            MethodContract inheritedMethod = inherited.get(method.getName());
            if (method.isOverride()) {
                if (inheritedMethod == null) {
                    error(holder, method, "FLET1430 Override method '" + method.getName() +
                        "' does not match an inherited method.");
                } else if (isInterfaceOnlyInherited(file, declaration, method.getName())) {
                    error(holder, method, "FLET1431 Override cannot target an interface method directly.");
                }
            }
            if (inheritedMethod != null && !inheritedMethod.shape().equals(current.shape())) {
                error(holder, method, "FLET1425 Method '" + declaration.getName() + "." + method.getName() +
                    "' must match the inherited signature.");
            }
            effective.put(method.getName(), current);
        }
        if (!declaration.isAbstract()) {
            for (MethodContract contract : effective.values()) {
                if (contract.isAbstract()) {
                    error(holder, declaration.getNameIdentifier() == null ? declaration : declaration.getNameIdentifier(),
                        "FLET1426 Class '" + declaration.getName() + "' must implement abstract method '" +
                            contract.name() + "'.");
                }
            }
        }
    }

    private static void validateInterfaceInheritanceMethods(
        AnnotationHolder holder,
        FrogletFile file,
        FrogletInterfaceDeclaration declaration
    ) {
        Map<String, MethodContract> inherited = new LinkedHashMap<>();
        for (String baseName : declaration.getBaseInterfaceNames()) {
            Map<String, MethodContract> baseContracts = new LinkedHashMap<>();
            collectMethodContracts(file, baseName, baseContracts, new HashSet<>());
            mergeInheritedContracts(holder, declaration, inherited, baseContracts);
        }
        for (FrogletFunctionDeclaration method :
            com.intellij.psi.util.PsiTreeUtil.getChildrenOfTypeAsList(
                declaration,
                FrogletFunctionDeclaration.class
            )) {
            MethodContract inheritedMethod = inherited.get(method.getName());
            if (inheritedMethod != null && !inheritedMethod.shape().equals(contract(method, true).shape())) {
                error(holder, method, "FLET1425 Method '" + declaration.getName() + "." + method.getName() +
                    "' must match the inherited signature.");
            }
        }
    }

    private static void mergeInheritedContracts(
        AnnotationHolder holder,
        PsiElement declaration,
        Map<String, MethodContract> target,
        Map<String, MethodContract> incoming
    ) {
        for (Map.Entry<String, MethodContract> entry : incoming.entrySet()) {
            MethodContract existing = target.get(entry.getKey());
            if (existing != null && !existing.shape().equals(entry.getValue().shape())) {
                error(holder, declaration, "FLET1425 Inherited method '" + entry.getKey() +
                    "' has conflicting signatures.");
                continue;
            }
            target.putIfAbsent(entry.getKey(), entry.getValue());
        }
    }

    private static boolean isInterfaceOnlyInherited(
        FrogletFile file,
        FrogletClassDeclaration declaration,
        String methodName
    ) {
        String base = declaration.getBaseClassName();
        if (base != null && classHierarchyContainsMethod(file, base, methodName, new HashSet<>())) {
            return false;
        }
        for (String interfaceName : declaration.getInterfaceNames()) {
            if (interfaceHierarchyContainsMethod(file, interfaceName, methodName, new HashSet<>())) {
                return true;
            }
        }
        return false;
    }

    private static boolean classHierarchyContainsMethod(
        FrogletFile file,
        String typeName,
        String methodName,
        Set<String> visiting
    ) {
        if (!visiting.add(typeName)) return false;
        FrogletClassDeclaration type = FrogletClassSupport.findClass(file, typeName);
        if (type == null) return false;
        if (FrogletClassSupport.findDirectMember(type, methodName) instanceof FrogletFunctionDeclaration) return true;
        return type.getBaseClassName() != null &&
            classHierarchyContainsMethod(file, type.getBaseClassName(), methodName, visiting);
    }

    private static boolean interfaceHierarchyContainsMethod(
        FrogletFile file,
        String typeName,
        String methodName,
        Set<String> visiting
    ) {
        if (!visiting.add(typeName)) return false;
        FrogletInterfaceDeclaration type = FrogletClassSupport.findInterface(file, typeName);
        if (type == null) return false;
        if (FrogletClassSupport.findDirectMember(type, methodName) instanceof FrogletFunctionDeclaration) return true;
        return type.getBaseInterfaceNames().stream().anyMatch(base ->
            interfaceHierarchyContainsMethod(file, base, methodName, visiting));
    }

    private static void collectMethodContracts(
        FrogletFile file,
        String typeName,
        Map<String, MethodContract> result,
        Set<String> visiting
    ) {
        if (!visiting.add(typeName)) return;
        FrogletClassDeclaration classDeclaration = FrogletClassSupport.findClass(file, typeName);
        if (classDeclaration != null) {
            String base = classDeclaration.getBaseClassName();
            if (base != null) collectMethodContracts(file, base, result, visiting);
            for (String interfaceName : classDeclaration.getInterfaceNames()) {
                collectMethodContracts(file, interfaceName, result, visiting);
            }
            for (PsiElement member : FrogletClassSupport.members(classDeclaration)) {
                if (member instanceof FrogletFunctionDeclaration method && method.getName() != null) {
                    result.put(method.getName(), contract(method, method.isAbstract()));
                }
            }
            return;
        }
        FrogletInterfaceDeclaration interfaceDeclaration = FrogletClassSupport.findInterface(file, typeName);
        if (interfaceDeclaration == null) return;
        for (String base : interfaceDeclaration.getBaseInterfaceNames()) {
            collectMethodContracts(file, base, result, visiting);
        }
        for (FrogletFunctionDeclaration method :
            com.intellij.psi.util.PsiTreeUtil.getChildrenOfTypeAsList(
                interfaceDeclaration,
                FrogletFunctionDeclaration.class
            )) {
            if (method.getName() != null) result.put(method.getName(), contract(method, true));
        }
    }

    private static MethodContract contract(FrogletFunctionDeclaration method, boolean isAbstract) {
        List<String> parameters = method.getParameters().stream()
            .map(parameter -> (parameter.isReference() ? "ref " : "") + parameter.getTypeName())
            .toList();
        return new MethodContract(
            method.getName() == null ? "" : method.getName(),
            new MethodShape(parameters, method.getReturnTypeName()),
            isAbstract
        );
    }

    private static boolean hasHierarchyCycle(
        FrogletFile file,
        String name,
        Set<String> visiting,
        Set<String> complete
    ) {
        if (complete.contains(name)) return false;
        if (!visiting.add(name)) return true;
        FrogletClassDeclaration classDeclaration = FrogletClassSupport.findClass(file, name);
        if (classDeclaration != null) {
            String base = classDeclaration.getBaseClassName();
            if (base != null && hasHierarchyCycle(file, base, visiting, complete)) return true;
            for (String interfaceName : classDeclaration.getInterfaceNames()) {
                if (hasHierarchyCycle(file, interfaceName, visiting, complete)) return true;
            }
        } else {
            FrogletInterfaceDeclaration declaration = FrogletClassSupport.findInterface(file, name);
            if (declaration != null) {
                for (String base : declaration.getBaseInterfaceNames()) {
                    if (hasHierarchyCycle(file, base, visiting, complete)) return true;
                }
            }
        }
        visiting.remove(name);
        complete.add(name);
        return false;
    }

    private static PsiElement headerTypeElement(PsiElement declaration, String typeName) {
        for (PsiElement child = declaration.getFirstChild(); child != null; child = child.getNextSibling()) {
            if (child.getNode() != null && child.getNode().getElementType() ==
                com.frogengine.froglet.psi.FrogletElementTypes.TYPE_REFERENCE &&
                child.getText().trim().equals(typeName)) return child;
        }
        return declaration;
    }

    private static void typeHighlight(AnnotationHolder holder, PsiElement element) {
        holder.newSilentAnnotation(HighlightSeverity.INFORMATION)
            .range(element)
            .textAttributes(FrogletSyntaxHighlighter.TYPE)
            .create();
    }

    private record MethodShape(List<String> parameterTypes, String returnType) {
    }

    private record MethodContract(String name, MethodShape shape, boolean isAbstract) {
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
        if (field.isConstant() && field.isReadonly()) {
            error(holder, field, "FLET1413 A class field cannot be both const and readonly.");
        }
        String text = field.getText();
        int equals = text.indexOf('=');
        if (equals >= 0) {
            String value = text.substring(equals + 1).trim();
            if (!value.matches("null|true|false|[0-9]+(?:\\.[0-9]+)?|\"(?:\\\\.|[^\"])*\"")) {
                error(holder, field, "FLET1405 Field defaults must be literals.");
            }
        }
    }

    private static void validateRequiredFieldInitialization(
        AnnotationHolder holder,
        FrogletClassDeclaration declaration,
        java.util.List<FrogletConstructorDeclaration> constructors,
        FrogletFile file
    ) {
        if (constructors.isEmpty() && "Error".equals(declaration.getBaseClassName())) return;
        FrogletConstructorDeclaration constructor = constructors.isEmpty() ? null : constructors.getFirst();
        for (PsiElement member : FrogletClassSupport.members(declaration)) {
            if (!(member instanceof FrogletFieldDeclaration field) || field.getNameIdentifier() == null) continue;
            if (field.getText().contains("=") || isDefaultableFieldType(field.getTypeName(), file, new HashSet<>()) ||
                constructorAssignsField(constructor, field.getName())) {
                continue;
            }
            error(holder, field.getNameIdentifier(), "FLET1234 Field '" + declaration.getName() + "." +
                field.getName() + "' requires an initializer or assignment through this." + field.getName() +
                " in init().");
        }
    }

    private static boolean isDefaultableFieldType(String type, FrogletFile file, Set<String> visiting) {
        if (type.endsWith("?")) return true;
        String base = type.replaceFirst("<.*>$", "");
        if (base.equals("Bool") || base.equals("List") || base.equals("Map") ||
            FrogletNumericTypes.isNumeric(base)) return true;
        FrogletClassDeclaration declaration = FrogletClassSupport.findClass(file, base);
        if (declaration == null || declaration.isAbstract() || !visiting.add(base)) return false;
        FrogletConstructorDeclaration constructor = FrogletClassSupport.constructor(declaration);
        if (constructor != null && !constructor.getParameters().isEmpty()) return false;
        return FrogletClassSupport.members(declaration).stream()
            .filter(FrogletFieldDeclaration.class::isInstance)
            .map(FrogletFieldDeclaration.class::cast)
            .allMatch(field -> field.getText().contains("=") ||
                constructorAssignsField(constructor, field.getName()) ||
                isDefaultableFieldType(field.getTypeName(), file, new HashSet<>(visiting)));
    }

    private static boolean constructorAssignsField(FrogletConstructorDeclaration constructor, String fieldName) {
        if (constructor == null || fieldName == null) return false;
        Pattern assignment = Pattern.compile("\\bthis\\s*\\.\\s*" + Pattern.quote(fieldName) + "\\s*=");
        return assignment.matcher(constructor.getText()).find();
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
            file,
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
        Matcher typedParameter = Pattern.compile(
            "\\b([\\p{L}_][\\p{L}\\p{Nd}_]*)\\s*:\\s*" + Pattern.quote(className) + "\\b"
        ).matcher(file.getText());
        while (typedParameter.find()) {
            validateReceiverMembers(
                holder,
                file,
                declaration,
                file.getText(),
                0,
                typedParameter.group(1),
                reportedOffsets,
                reportedAssignments
            );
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
                        file,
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
                file,
                declaration,
                file.getText(),
                0,
                variableName,
                reportedOffsets,
                reportedAssignments
            );
        }
    }

    private static void validateSuperCalls(
        AnnotationHolder holder,
        FrogletClassDeclaration declaration,
        FrogletFile file
    ) {
        String baseName = declaration.getBaseClassName();
        Pattern calls = Pattern.compile("\\bsuper\\s*\\.\\s*([\\p{L}_][\\p{L}\\p{Nd}_]*)\\s*\\(");
        Matcher matcher = calls.matcher(declaration.getText());
        FrogletClassDeclaration base = baseName == null ? null : FrogletClassSupport.findClass(file, baseName);
        while (matcher.find()) {
            String methodName = matcher.group(1);
            PsiElement target = base == null ? null :
                FrogletClassSupport.findMemberIncludingInherited(file, base.getName(), methodName);
            String code;
            String message;
            if (target == null) {
                code = "FLET1434";
                message = "No inherited method '" + methodName + "' is available through super.";
            } else if (target instanceof FrogletFunctionDeclaration method && method.isAbstract()) {
                code = "FLET1433";
                message = "Abstract inherited method '" + methodName + "' cannot be called through super.";
            } else {
                continue;
            }
            int start = declaration.getTextOffset() + matcher.start(1);
            holder.newAnnotation(HighlightSeverity.ERROR, code + " " + message)
                .range(new TextRange(start, declaration.getTextOffset() + matcher.end(1)))
                .create();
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
        FrogletFile file,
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
            PsiElement member = FrogletClassSupport.findMemberIncludingInherited(
                file,
                declaration.getName(),
                name
            );
            int memberOffset = baseOffset + access.start(1);
            if (member == null && reportedOffsets.add(memberOffset)) {
                holder.newAnnotation(
                        HighlightSeverity.ERROR,
                        "FLET1403 Class '" + declaration.getName() + "' has no member '" + name + "'."
                    )
                    .range(new TextRange(memberOffset, baseOffset + access.end(1)))
                    .create();
            } else if (member instanceof FrogletFieldDeclaration field) {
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
                boolean reference = isReferenceAccess(source, access.start());
                FrogletClassDeclaration fieldOwner =
                    com.intellij.psi.util.PsiTreeUtil.getParentOfType(field, FrogletClassDeclaration.class);
                boolean insideDeclaringClass = fieldOwner != null && fieldOwner.getTextRange().contains(memberOffset);
                if (field.isPrivate() && !insideDeclaringClass && reportedOffsets.add(memberOffset)) {
                    holder.newAnnotation(
                            HighlightSeverity.ERROR,
                            "FLET1411 Private field '" + name + "' is inaccessible outside class '" +
                                (fieldOwner == null ? declaration.getName() : fieldOwner.getName()) + "'."
                        )
                        .range(new TextRange(memberOffset, baseOffset + access.end(1)))
                        .create();
                } else if (field.isConstant() && (assignment || reference) &&
                    reportedAssignments.add(memberOffset)) {
                    holder.newAnnotation(
                            HighlightSeverity.ERROR,
                            "FLET1404 Constant field '" + name + "' cannot be assigned or referenced."
                        )
                        .range(new TextRange(memberOffset, baseOffset + access.end(1)))
                        .create();
                } else if (field.isReadonly() && !insideDeclaringClass && (assignment || reference) &&
                    reportedAssignments.add(memberOffset)) {
                    holder.newAnnotation(
                            HighlightSeverity.ERROR,
                            "FLET1412 Readonly field '" + name +
                                "' can be written or referenced only inside its declaring class."
                        )
                        .range(new TextRange(memberOffset, baseOffset + access.end(1)))
                        .create();
                }
            }
        }
    }

    private static boolean isReferenceAccess(String source, int receiverStart) {
        int cursor = receiverStart - 1;
        while (cursor >= 0 && Character.isWhitespace(source.charAt(cursor))) cursor--;
        int end = cursor + 1;
        while (cursor >= 0 && Character.isJavaIdentifierPart(source.charAt(cursor))) cursor--;
        if (source.substring(cursor + 1, end).equals("ref")) return true;

        int statementStart = receiverStart;
        while (statementStart > 0 && ";{}\n\r".indexOf(source.charAt(statementStart - 1)) < 0) {
            statementStart--;
        }
        String prefix = source.substring(statementStart, receiverStart);
        return prefix.matches("(?s)\\s*ref\\s+[\\p{L}_][\\p{L}\\p{Nd}_]*\\s*=.*");
    }

    private static void error(AnnotationHolder holder, PsiElement element, String message) {
        holder.newAnnotation(HighlightSeverity.ERROR, message).range(element).create();
    }
}
