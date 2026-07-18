package com.frogengine.froglet.completion;

import com.frogengine.froglet.FrogletLanguage;
import com.frogengine.froglet.generated.FrogletGeneratedSyntax;
import com.frogengine.froglet.generation.FrogletClassGenerationSupport;
import com.frogengine.froglet.interfaces.FrogletInterfaceSupport;
import com.frogengine.froglet.project.FrogletProjectManifestSupport;
import com.frogengine.froglet.classes.FrogletClassSupport;
import com.frogengine.froglet.psi.FrogletClassDeclaration;
import com.frogengine.froglet.psi.FrogletFieldDeclaration;
import com.frogengine.froglet.psi.FrogletFunctionDeclaration;
import com.frogengine.froglet.psi.FrogletInterfaceDeclaration;
import com.frogengine.froglet.psi.FrogletConstructorDeclaration;
import com.frogengine.froglet.modules.FrogletModuleResolver;
import com.frogengine.froglet.navigation.FrogletCSharpBindingSupport;
import com.frogengine.froglet.psi.FrogletTokenTypes;
import com.intellij.codeInsight.completion.CompletionContributor;
import com.intellij.codeInsight.completion.CompletionParameters;
import com.intellij.codeInsight.completion.CompletionProvider;
import com.intellij.codeInsight.completion.CompletionResultSet;
import com.intellij.codeInsight.completion.CompletionType;
import com.intellij.codeInsight.lookup.LookupElementBuilder;
import com.intellij.patterns.PlatformPatterns;
import com.intellij.psi.PsiElement;
import com.intellij.psi.PsiFile;
import com.intellij.psi.tree.IElementType;
import com.intellij.util.ProcessingContext;
import org.jetbrains.annotations.NotNull;

import java.util.ArrayList;
import java.util.Arrays;
import java.util.Comparator;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;
import java.util.regex.Matcher;
import java.util.regex.Pattern;

public final class FrogletCompletionContributor extends CompletionContributor {
    static boolean isDefiniteTypePosition(String prefix) {
        String qualified = "[\\p{L}_][\\p{L}\\p{Nd}_]*(?:\\.[\\p{L}_][\\p{L}\\p{Nd}_]*)*";
        return prefix.matches("(?s).*:\\s*" + qualified + "(?:\\.)?$") ||
            prefix.matches("(?s).*:\\s*$") || prefix.matches("(?s).*\\bis\\s*[\\p{L}_][\\p{L}\\p{Nd}_]*(?:\\.[\\p{L}_][\\p{L}\\p{Nd}_]*)*\\.?$") ||
            prefix.matches("(?s).*\\bis\\s*$") || inheritanceTypePosition(prefix) != null ||
            insideListTypeArgument(prefix);
    }

    static boolean isNullableSuffixPosition(String prefix) {
        return prefix.matches("(?s).*(?::|\\b(?:var|const)\\s+)[\\p{L}_][\\p{L}\\p{Nd}_]*(?:<[^>]*>)?$");
    }

    static boolean isSuperMemberPosition(String prefix) {
        return prefix.matches("(?s).*\\bsuper\\s*\\.\\s*[\\p{L}_][\\p{L}\\p{Nd}_]*$") ||
            prefix.matches("(?s).*\\bsuper\\s*\\.\\s*$");
    }

    static boolean isDeclarationSnippet(String label) {
        return List.of("class", "abstractclass", "interface", "fun", "abstractfun",
            "exportfun", "exportclass", "exportglobal", "init").contains(label);
    }

    static String inheritanceTypePosition(String prefix) {
        String qualified = "[\\p{L}_][\\p{L}\\p{Nd}_]*(?:\\.[\\p{L}_][\\p{L}\\p{Nd}_]*)*";
        if (prefix.matches("(?s).*\\b(?:abstract\\s+)?class\\s+" + qualified + "\\s+extends\\s+" + qualified + "$") ||
            prefix.matches("(?s).*\\b(?:abstract\\s+)?class\\s+" + qualified + "\\s+extends\\s*$")) return "base";
        if (prefix.matches("(?s).*\\b(?:(?:abstract\\s+)?class|interface)\\s+" + qualified +
            "(?:\\s+extends\\s+" + qualified + ")?\\s*:\\s*(?:" + qualified + "\\s*,\\s*)*" + qualified + "$") ||
            prefix.matches("(?s).*\\b(?:(?:abstract\\s+)?class|interface)\\s+" + qualified +
                "(?:\\s+extends\\s+" + qualified + ")?\\s*:\\s*(?:" + qualified + "\\s*,\\s*)*$")) return "interface";
        if (prefix.matches(
            "(?s).*\\b(?:abstract\\s+)?class\\s+[\\p{L}_][\\p{L}\\p{Nd}_]*\\s+extends\\s+" +
                "[\\p{L}_][\\p{L}\\p{Nd}_]*$"
        ) || prefix.matches(
            "(?s).*\\b(?:abstract\\s+)?class\\s+[\\p{L}_][\\p{L}\\p{Nd}_]*\\s+extends\\s*$"
        )) return "base";
        if (prefix.matches(
            "(?s).*\\b(?:(?:abstract\\s+)?class|interface)\\s+[\\p{L}_][\\p{L}\\p{Nd}_]*" +
                "(?:\\s+extends\\s+[\\p{L}_][\\p{L}\\p{Nd}_]*)?\\s*:\\s*" +
                "(?:[\\p{L}_][\\p{L}\\p{Nd}_]*\\s*,\\s*)*[\\p{L}_][\\p{L}\\p{Nd}_]*$"
        ) || prefix.matches(
            "(?s).*\\b(?:(?:abstract\\s+)?class|interface)\\s+[\\p{L}_][\\p{L}\\p{Nd}_]*" +
                "(?:\\s+extends\\s+[\\p{L}_][\\p{L}\\p{Nd}_]*)?\\s*:\\s*" +
                "(?:[\\p{L}_][\\p{L}\\p{Nd}_]*\\s*,\\s*)*$"
        )) return "interface";
        return null;
    }

    private static boolean insideListTypeArgument(String prefix) {
        Matcher matcher = Pattern.compile("[\\p{L}_][\\p{L}\\p{Nd}_]*|[<>]").matcher(prefix);
        List<String> tokens = new java.util.ArrayList<>();
        while (matcher.find()) tokens.add(matcher.group());
        List<String> stack = new java.util.ArrayList<>();
        for (int index = 0; index < tokens.size(); index++) {
            String token = tokens.get(index);
            if (token.equals("<")) stack.add(index == 0 ? "" : tokens.get(index - 1));
            else if (token.equals(">") && !stack.isEmpty()) stack.removeLast();
        }
        return stack.stream().anyMatch(type -> List.of("List", "Map", "Optional").contains(type));
    }

    static boolean isPossibleTypeFirstPosition(String prefix) {
        return FrogletCompletionProvider.TYPE_FIRST_TYPE_POSITION.matcher(prefix).matches();
    }

    public FrogletCompletionContributor() {
        extend(
            CompletionType.BASIC,
            PlatformPatterns.psiElement().withLanguage(FrogletLanguage.INSTANCE),
            new FrogletCompletionProvider()
        );
    }

    private static final class FrogletCompletionProvider extends CompletionProvider<CompletionParameters> {
        private static final Pattern IMPORT_POSITION = Pattern.compile(
            "(?s).*\\bimport\\s+([\\p{L}\\p{Nd}_.]*)$"
        );
        private static final Pattern GROUPED_IMPORT_POSITION = Pattern.compile(
            "(?s).*\\bimport\\s+([\\p{L}_][\\p{L}\\p{Nd}_.]*)\\.\\{[^}\\n;]*$"
        );
        private static final Pattern INCLUDE_POSITION = Pattern.compile(
            "(?s).*\\binclude\\s+([\\p{L}\\p{Nd}_.]*)$"
        );
        private static final Pattern INCLUDE_ALIAS_POSITION = Pattern.compile(
            "(?s).*\\binclude\\s+([\\p{L}_][\\p{L}\\p{Nd}_.]*)\\s+as\\s*([\\p{L}\\p{Nd}_]*)$"
        );
        private static final Pattern USE_POSITION = Pattern.compile(
            "(?s).*\\buse\\s+([\\p{L}\\p{Nd}_.]*)$"
        );
        private static final Pattern ANNOTATION_POSITION = Pattern.compile(
            "(?s).*@([\\p{L}\\p{Nd}_]*)$"
        );
        private static final Pattern TYPE_FIRST_TYPE_POSITION = Pattern.compile(
            "(?s).*(?:^|[\\n;{}])\\s*(?:(?:var|const)\\s+)?[\\p{L}_][\\p{L}\\p{Nd}_]*$"
        );

        @Override
        protected void addCompletions(
            @NotNull CompletionParameters parameters,
            @NotNull ProcessingContext context,
            @NotNull CompletionResultSet result
        ) {
            if (isInsideCommentOrString(parameters)) {
                return;
            }

            CharSequence source = parameters.getEditor().getDocument().getImmutableCharSequence();
            int caretOffset = parameters.getOffset();
            String prefix = source.subSequence(0, Math.min(caretOffset, source.length())).toString();
            boolean forHeaderKeywordPosition = prefix.matches(
                "(?s).*\\bfor\\s*\\(\\s*[\\p{L}_][\\p{L}\\p{Nd}_]*\\s+[\\p{L}_]*$"
            );
            boolean rangeStepPosition = isRangeStepPosition(prefix);
            boolean declarationName = !forHeaderKeywordPosition && !rangeStepPosition && prefix.matches(
                "(?s).*\\b(?:fun\\s+[\\p{L}_][\\p{L}\\p{Nd}_]*|" +
                    "(?:(?:private|readonly)\\s+)*(?:(?:var|const)\\s+)?" +
                    "[\\p{L}_][\\p{L}\\p{Nd}_]*\\s+" +
                    "[\\p{L}_][\\p{L}\\p{Nd}_]*)$"
            );
            if (prefix.matches(
                "(?s).*\\b(?:(?:abstract\\s+)?class|interface)\\s+[\\p{L}_][\\p{L}\\p{Nd}_]*\\s*$"
            )) declarationName = false;
            Map<String, FrogletSymbolScanner.FunctionSymbol> importedFunctions =
                importedFunctions(parameters.getOriginalFile());
            addClassConstructors(importedFunctions, parameters.getOriginalFile());
            FrogletSymbolScanner.Symbols symbols = FrogletSymbolScanner.scan(
                source,
                caretOffset,
                importedFunctions
            );

            Matcher importMatcher = IMPORT_POSITION.matcher(prefix);
            Matcher groupedImportMatcher = GROUPED_IMPORT_POSITION.matcher(prefix);
            Matcher includeMatcher = INCLUDE_POSITION.matcher(prefix);
            Matcher includeAliasMatcher = INCLUDE_ALIAS_POSITION.matcher(prefix);
            Matcher useMatcher = USE_POSITION.matcher(prefix);
            Matcher annotationMatcher = ANNOTATION_POSITION.matcher(prefix);
            boolean eventPath = prefix.matches("(?s).*\\b(?:event|on|emit)\\s+[A-Za-z_.]*$");
            boolean exclusionPath = prefix.matches("(?s).*\\bexclude\\s+[A-Za-z_.]*$");
            boolean definiteTypePosition = isDefiniteTypePosition(prefix);
            boolean possibleTypeFirstPosition = isPossibleTypeFirstPosition(prefix);
            boolean memberPosition = prefix.matches("(?s).*\\.\\s*[\\p{L}_][\\p{L}\\p{Nd}_]*$") ||
                prefix.matches("(?s).*\\.\\s*$");
            if (groupedImportMatcher.matches()) {
                addImportSelections(result, parameters.getOriginalFile(), groupedImportMatcher.group(1));
            } else if (importMatcher.matches()) {
                addImportPaths(result, parameters.getOriginalFile(), importMatcher.group(1));
            } else if (includeMatcher.matches()) {
                addExtensionModules(result, includeMatcher.group(1), "declarative include");
            } else if (includeAliasMatcher.matches()) {
                addIncludeAlias(result, includeAliasMatcher.group(1), includeAliasMatcher.group(2));
            } else if (useMatcher.matches()) {
                addUseFeatures(parameters.getOriginalFile(), result, useMatcher.group(1));
            } else if (annotationMatcher.matches()) {
                addAnnotations(result, annotationMatcher.group(1));
            } else if (exclusionPath) {
                addNativeModules(result);
            } else if (definiteTypePosition) {
                String inheritancePosition = inheritanceTypePosition(prefix);
                if (inheritancePosition == null) {
                    Matcher qualifiedType = Pattern.compile("(?s).*:\\s*([\\p{L}_][\\p{L}\\p{Nd}_]*(?:\\.[\\p{L}_][\\p{L}\\p{Nd}_]*)*)\\.$")
                        .matcher(prefix);
                    if (qualifiedType.matches()) addQualifiedTypes(result, parameters.getOriginalFile(), qualifiedType.group(1));
                    else addTypes(result, parameters.getOriginalFile());
                }
                else addInheritanceTypes(result, parameters.getOriginalFile(), inheritancePosition.equals("base"));
                if (isNullableSuffixPosition(prefix)) {
                    result.addElement(LookupElementBuilder.create("?")
                        .withTypeText("nullable type suffix · defaults to null", true));
                }
            } else if (eventPath) {
                addEventSymbols(result, parameters.getOriginalFile());
            } else if (memberPosition) {
                Matcher includeAlias = Pattern.compile(
                    "(?s).*\\binclude\\s+[\\p{L}_][\\p{L}\\p{Nd}_.]*\\s+as\\s+([\\p{L}_][\\p{L}\\p{Nd}_]*)\\s*\\.\\s*[\\p{L}\\p{Nd}_]*$"
                ).matcher(prefix);
                if (includeAlias.matches()) {
                    addIncludeMembers(result, parameters.getOriginalFile(), includeAlias.group(1));
                }
                String receiverType = FrogletSymbolScanner.inferReceiverType(source, caretOffset, symbols);
                PsiElement atCaret = parameters.getOriginalFile().findElementAt(Math.max(0, caretOffset - 1));
                FrogletClassDeclaration enclosing = atCaret == null ? null :
                    com.intellij.psi.util.PsiTreeUtil.getParentOfType(atCaret, FrogletClassDeclaration.class);
                boolean insideMethod = atCaret != null &&
                    com.intellij.psi.util.PsiTreeUtil.getParentOfType(
                        atCaret,
                        FrogletFunctionDeclaration.class
                    ) != null;
                if (insideMethod && isSuperMemberPosition(prefix)) {
                    receiverType = enclosing == null || enclosing.getBaseClassName() == null
                        ? "Any" : enclosing.getBaseClassName();
                }
                if (receiverType.equals("Any") && prefix.matches("(?s).*\\bthis\\s*\\.[\\p{L}\\p{Nd}_]*$")) {
                    receiverType = enclosing == null || enclosing.getName() == null ? "Any" : enclosing.getName();
                }
                Matcher qualifiedReceiver = Pattern.compile("(?s).*\\b([\\p{L}_][\\p{L}\\p{Nd}_]*(?:\\.[\\p{L}_][\\p{L}\\p{Nd}_]*)*)\\s*\\.\\s*[\\p{L}\\p{Nd}_]*$")
                    .matcher(prefix);
                boolean typeQualifiedReceiver = qualifiedReceiver.matches() &&
                    FrogletModuleResolver.resolveType(parameters.getOriginalFile(), qualifiedReceiver.group(1)) != null;
                if (typeQualifiedReceiver) receiverType = qualifiedReceiver.group(1);
                addMembers(
                    result,
                    receiverType,
                    symbols.realTimeContext(),
                    parameters.getOriginalFile(),
                    enclosing,
                    typeQualifiedReceiver
                );
                Matcher usingResource = Pattern.compile("(?s).*\\b([\\p{L}_][\\p{L}\\p{Nd}_]*)\\s*\\.\\s*[\\p{L}\\p{Nd}_]*$")
                    .matcher(prefix);
                if (usingResource.matches() && symbols.visibleValues().containsKey(usingResource.group(1)) &&
                    symbols.visibleValues().get(usingResource.group(1)).usingResource()) {
                    result.addElement(LookupElementBuilder.create("dispose")
                        .withTailText("(): Void", true)
                        .withTypeText("using cleanup", true));
                }
            } else if (!declarationName) {
                // A bare identifier at statement start can become either a type-first declaration
                // (`Sprite player = ...`) or an executable call (`print(...)`). Keep both families visible.
                if (possibleTypeFirstPosition) {
                    addTypes(result, parameters.getOriginalFile());
                }
                addSnippets(result, parameters.getOriginalFile(), caretOffset, afterClosingBrace(prefix));
                addKeywords(result, prefix, parameters.getOriginalFile(), caretOffset);
                addAssignmentOperators(result, prefix);
                if (rangeStepPosition) {
                    result.addElement(LookupElementBuilder.create("step")
                        .bold()
                        .withTypeText("range modifier", true));
                }
                addNativeSymbols(result, symbols.realTimeContext(), parameters.getOriginalFile());
                addFunctions(result, symbols, parameters.getOriginalFile());
                addSourceAutoImports(result, parameters.getOriginalFile());
                addClasses(result, parameters.getOriginalFile(), symbols.realTimeContext());
                addValues(result, symbols.visibleValues());
            }
        }

        private static void addAssignmentOperators(CompletionResultSet result, String prefix) {
            String line = prefix.substring(Math.max(prefix.lastIndexOf('\n'), prefix.lastIndexOf('\r')) + 1);
            if (!line.matches(
                ".*(?:[\\p{L}_][\\p{L}\\p{Nd}_]*(?:\\s*\\.\\s*[\\p{L}_][\\p{L}\\p{Nd}_]*)?" +
                    "|[\\p{L}_][\\p{L}\\p{Nd}_]*\\s*\\[[^\\r\\n]+\\])\\s*$"
            )) return;
            for (String operator : FrogletGeneratedSyntax.REFERENCES.compoundAssignmentOperators()) {
                result.addElement(LookupElementBuilder.create(operator)
                    .bold()
                    .withTypeText("compound assignment", true));
            }
        }

        private static void addNativeModules(CompletionResultSet result) {
            for (FrogletGeneratedSyntax.InterfaceModule module : FrogletGeneratedSyntax.INTERFACES.modules()) {
                result.addElement(LookupElementBuilder.create(module.name())
                    .withTypeText(module.fileName() + " · auto-include exclusion", true));
            }
        }

        private static void addExtensionModules(CompletionResultSet result, String partial, String detail) {
            for (FrogletGeneratedSyntax.InterfaceModule module : FrogletGeneratedSyntax.INTERFACES.modules()) {
                if (!module.name().startsWith(partial)) continue;
                result.addElement(LookupElementBuilder.create(module.name())
                    .withTypeText(module.fileName() + " · " + detail + " · " +
                        FrogletGeneratedSyntax.INCLUDE_ALIAS_SYNTAX, true));
            }
            for (String qualified : FrogletGeneratedSyntax.NATIVE_IMPORT_PATHS) {
                if (!qualified.startsWith(partial)) continue;
                result.addElement(LookupElementBuilder.create(qualified)
                    .withTypeText("native API · " + detail + " · " +
                        FrogletGeneratedSyntax.INCLUDE_ALIAS_SYNTAX, true));
            }
        }

        private static void addIncludeAlias(CompletionResultSet result, String module, String partial) {
            String[] segments = module.split("\\.");
            String defaultAlias = segments.length == 0 ? module : segments[segments.length - 1];
            if (defaultAlias.startsWith(partial)) {
                result.addElement(LookupElementBuilder.create(defaultAlias)
                    .withTypeText("include alias for " + module, true));
            }
        }

        private static void addUseFeatures(PsiFile file, CompletionResultSet result, String partial) {
            for (String feature : com.frogengine.froglet.project.FrogletFeatureManifestSupport.authorizedFeatures(file)) {
                if (!feature.startsWith(partial)) continue;
                result.addElement(LookupElementBuilder.create(feature)
                    .withTypeText("use activation · " + FrogletGeneratedSyntax.USE_KEYWORD, true));
            }
        }

        private static void addAnnotations(CompletionResultSet result, String partial) {
            for (String name : FrogletGeneratedSyntax.ANNOTATION_NAMES) {
                if (!name.startsWith(partial)) continue;
                result.addElement(LookupElementBuilder.create(name)
                    .withTypeText("annotation · add use core.ecs", true));
            }
        }

        private static boolean afterClosingBrace(String prefix) {
            return prefix.stripTrailing().endsWith("}");
        }

        private static void addSnippets(
            CompletionResultSet result,
            PsiFile file,
            int caretOffset,
            boolean afterClosingBrace
        ) {
            PsiElement element = file.findElementAt(Math.max(0, caretOffset - 1));
            FrogletClassDeclaration declaration = element == null ? null :
                com.intellij.psi.util.PsiTreeUtil.getParentOfType(element, FrogletClassDeclaration.class);
            boolean insideClass = declaration != null;
            boolean insideInterface = element != null &&
                com.intellij.psi.util.PsiTreeUtil.getParentOfType(element, FrogletInterfaceDeclaration.class) != null;
            boolean directTypeBody = element != null &&
                com.intellij.psi.util.PsiTreeUtil.getParentOfType(element, FrogletFunctionDeclaration.class) == null &&
                com.intellij.psi.util.PsiTreeUtil.getParentOfType(element, FrogletConstructorDeclaration.class) == null;
            for (FrogletGeneratedSyntax.Snippet snippet : FrogletGeneratedSyntax.SNIPPETS) {
                // Top-level declarations are deliberately generated through Alt+Insert. Keeping
                // them out of ordinary completion prevents accepting a class/interface template
                // when the user only intended to complete the keyword.
                if (isDeclarationSnippet(snippet.label())) {
                    continue;
                }
                if (snippet.label().equals("defer") && insideTryBlock(file, caretOffset)) continue;
                if (snippet.label().equals("rethrow") && !insideCatchBlock(file, caretOffset)) continue;
                boolean classOnly = List.of(
                    "init", "readonlyfield", "privatefield", "tostring", "equalshashcode",
                    "hashcodeequals", "valuehooks"
                ).contains(snippet.label());
                boolean typeMemberOnly = snippet.label().equals("abstractfun");
                boolean moduleOnly = List.of("class", "interface", "abstractclass").contains(snippet.label()) ||
                    snippet.label().startsWith("ongame");
                if (classOnly && !insideClass || typeMemberOnly && (!directTypeBody ||
                    !(insideInterface || declaration != null && declaration.isAbstract())) ||
                    moduleOnly && (insideClass || insideInterface) ||
                    snippet.label().equals("else") && !afterClosingBrace) continue;
                String insertText = declaration == null
                    ? snippet.insertText()
                    : classSnippetText(declaration, snippet);
                if (insertText == null) continue;
                result.addElement(LookupElementBuilder.create(snippet.label())
                    .bold()
                    .withTypeText(snippet.detail(), true)
                    .withInsertHandler((context, item) -> {
                        ExpandedSnippet expanded = expandSnippet(insertText);
                        context.getDocument().replaceString(
                            context.getStartOffset(), context.getTailOffset(), expanded.text());
                        context.getEditor().getCaretModel().moveToOffset(context.getStartOffset() + expanded.caret());
                    }));
            }
        }

        private static boolean insideTryBlock(PsiFile file, int caretOffset) {
            String source = file.getText();
            int safeOffset = Math.max(0, Math.min(caretOffset, source.length()));
            return java.util.regex.Pattern.compile("\\btry\\s*\\{[^}]*$", java.util.regex.Pattern.DOTALL)
                .matcher(source.substring(0, safeOffset)).find();
        }

        private static boolean insideCatchBlock(PsiFile file, int caretOffset) {
            String source = file.getText();
            int safeOffset = Math.max(0, Math.min(caretOffset, source.length()));
            return Pattern.compile("\\bcatch\\s*\\([^)]*\\)\\s*\\{[^}]*$", Pattern.DOTALL)
                .matcher(source.substring(0, safeOffset)).find();
        }

        private static String classSnippetText(
            FrogletClassDeclaration declaration,
            FrogletGeneratedSyntax.Snippet snippet
        ) {
            List<FrogletClassGenerationSupport.Candidate> candidates =
                FrogletClassGenerationSupport.candidates(declaration);
            return switch (snippet.label()) {
                case "init" -> candidates.stream()
                    .filter(candidate -> candidate.label().startsWith("Constructor"))
                    .map(FrogletClassGenerationSupport.Candidate::text).findFirst().orElse(null);
                case "tostring" -> candidates.stream()
                    .filter(candidate -> candidate.label().startsWith("toString"))
                    .map(FrogletClassGenerationSupport.Candidate::text).findFirst().orElse(null);
                case "equalshashcode", "hashcodeequals" -> candidates.stream()
                    .filter(candidate -> candidate.label().contains("equals") ||
                        candidate.label().contains("hashCode"))
                    .map(FrogletClassGenerationSupport.Candidate::text).findFirst().orElse(null);
                case "valuehooks" -> candidates.stream()
                    .filter(candidate -> candidate.label().startsWith("All missing"))
                    .map(FrogletClassGenerationSupport.Candidate::text)
                    .findFirst()
                    .orElseGet(() -> {
                        List<String> hooks = candidates.stream()
                            .filter(candidate -> !candidate.label().startsWith("Constructor"))
                            .map(FrogletClassGenerationSupport.Candidate::text).toList();
                        return hooks.isEmpty() ? null : String.join("\n\n", hooks);
                    });
                default -> snippet.insertText();
            };
        }

        private static ExpandedSnippet expandSnippet(String source) {
            Matcher matcher = Pattern.compile("\\$\\{(\\d+)(?::([^}]*))?}").matcher(source);
            StringBuilder result = new StringBuilder();
            int cursor = 0;
            int caret = -1;
            while (matcher.find()) {
                result.append(source, cursor, matcher.start());
                String replacement = matcher.group(2) == null ? "" : matcher.group(2);
                if (matcher.group(1).equals("0")) caret = result.length();
                result.append(replacement);
                if (caret < 0 && matcher.group(1).equals("1")) caret = result.length() - replacement.length();
                cursor = matcher.end();
            }
            result.append(source, cursor, source.length());
            return new ExpandedSnippet(result.toString(), caret < 0 ? result.length() : caret);
        }

        private record ExpandedSnippet(String text, int caret) {
        }

        private static boolean isInsideCommentOrString(CompletionParameters parameters) {
            int offset = Math.max(0, parameters.getOffset() - 1);
            PsiElement element = parameters.getOriginalFile().findElementAt(offset);
            if (element == null || element.getNode() == null) {
                return false;
            }
            IElementType type = element.getNode().getElementType();
            return type == FrogletTokenTypes.STRING || type == FrogletTokenTypes.LINE_COMMENT ||
                type == FrogletTokenTypes.BLOCK_COMMENT;
        }

        private static void addKeywords(CompletionResultSet result, String prefix, PsiFile file, int caretOffset) {
            List<String> keywords = new ArrayList<>(FrogletGeneratedSyntax.KEYWORDS);
            keywords.sort(Comparator.naturalOrder());
            boolean afterClosingBrace = prefix.stripTrailing().endsWith("}");
            boolean insideForHeader = prefix.matches(
                "(?s).*\\bfor\\s*\\(\\s*[\\p{L}_][\\p{L}\\p{Nd}_]*\\s+[\\p{L}_]*$"
            );
            PsiElement element = file.findElementAt(Math.max(0, caretOffset - 1));
            FrogletClassDeclaration enclosingClass = element == null ? null :
                com.intellij.psi.util.PsiTreeUtil.getParentOfType(element, FrogletClassDeclaration.class);
            FrogletInterfaceDeclaration enclosingInterface = element == null ? null :
                com.intellij.psi.util.PsiTreeUtil.getParentOfType(element, FrogletInterfaceDeclaration.class);
            boolean directClassBody = enclosingClass != null &&
                com.intellij.psi.util.PsiTreeUtil.getParentOfType(element, FrogletFunctionDeclaration.class) == null &&
                com.intellij.psi.util.PsiTreeUtil.getParentOfType(element, FrogletConstructorDeclaration.class) == null;
            for (String keyword : keywords) {
                if (keyword.equals("else") && !afterClosingBrace) {
                    continue;
                }
                if (keyword.equals("defer") && insideTryBlock(file, caretOffset)) {
                    continue;
                }
                if (keyword.equals("in") && !insideForHeader) {
                    continue;
                }
                if (List.of("private", "readonly").contains(keyword) && !directClassBody) {
                    continue;
                }
                if (keyword.equals("override") && !directClassBody) {
                    continue;
                }
                if (keyword.equals("super") &&
                    (enclosingClass == null ||
                        com.intellij.psi.util.PsiTreeUtil.getParentOfType(
                            element,
                            FrogletFunctionDeclaration.class
                        ) == null)) {
                    continue;
                }
                if (List.of("class", "interface").contains(keyword) &&
                    (enclosingClass != null || enclosingInterface != null)) {
                    continue;
                }
                if (keyword.equals("extends") && !prefix.matches(
                    "(?s).*\\b(?:abstract\\s+)?class\\s+[\\p{L}_][\\p{L}\\p{Nd}_]*\\s+[\\p{L}_]*$")) {
                    continue;
                }
                if (keyword.equals("abstract") && (
                    enclosingClass != null && (!enclosingClass.isAbstract() || !directClassBody) ||
                    enclosingInterface != null &&
                        com.intellij.psi.util.PsiTreeUtil.getParentOfType(
                            element,
                            FrogletFunctionDeclaration.class
                        ) != null
                )) {
                    continue;
                }
                result.addElement(LookupElementBuilder.create(keyword)
                    .bold()
                    .withTypeText("keyword", true));
            }
            for (String keyword : List.of("class", "this")) {
                if (!FrogletGeneratedSyntax.KEYWORDS.contains(keyword)) {
                    result.addElement(LookupElementBuilder.create(keyword).bold().withTypeText("keyword", true));
                }
            }
        }

        private static boolean isRangeStepPosition(String prefix) {
            int forStart = prefix.lastIndexOf("for");
            if (forStart < 0) return false;
            String header = prefix.substring(forStart);
            if (!header.matches("(?s)for\\s*\\([^)]*\\bin\\s+.+\\.\\..+\\s+[\\p{L}_]*$") ||
                header.matches("(?s).*\\bstep\\s+.+")) {
                return false;
            }
            return true;
        }

        private static void addTypes(CompletionResultSet result, PsiFile file) {
            for (FrogletGeneratedSyntax.TypeInfo type : FrogletGeneratedSyntax.TYPES) {
                String module = FrogletInterfaceSupport.moduleForType(type.name());
                String source = module == null
                    ? type.kind() + " type"
                    : type.kind() + " type · " +
                        FrogletInterfaceSupport.interfaceFileNameForModule(module) + " · globally available";
                result.addElement(LookupElementBuilder.create(type.name())
                    .withTypeText(source, true)
                    .withTailText(" — " + type.documentation(), true));
            }
            for (com.frogengine.froglet.psi.FrogletNativeDeclaration type :
                FrogletInterfaceSupport.nativeTypes(file.getProject())) {
                String name = type.getName();
                if (name == null) continue;
                com.frogengine.froglet.psi.FrogletNativeDeclaration constructor =
                    FrogletInterfaceSupport.findConstructor(file.getProject(), name);
                LookupElementBuilder element = LookupElementBuilder.create(name)
                    .withTypeText("native type · generated .fleti", true);
                if (constructor != null) {
                    String signature = nativeConstructorSignature(name, constructor);
                    element = element.withTailText(signature.substring(name.length()), true);
                }
                result.addElement(element);
            }
            for (FrogletClassDeclaration type : FrogletClassSupport.classes(file)) {
                if (type.getName() != null) {
                    String detail = type.isExported()
                        ? "exported class · C# " + FrogletCSharpBindingSupport.wrapperName(type.getName())
                        : type.isAbstract() ? "abstract class" : "class";
                    result.addElement(LookupElementBuilder.create(type.getName()).withTypeText(detail, true));
                }
            }
            for (FrogletInterfaceDeclaration type : FrogletClassSupport.interfaces(file)) {
                if (type.getName() != null) {
                    result.addElement(LookupElementBuilder.create(type.getName())
                        .withTypeText("interface", true));
                }
            }
            for (FrogletModuleResolver.SourceTypeCandidate candidate :
                FrogletModuleResolver.sourceTypeCandidates(file)) {
                if (FrogletClassSupport.findType(file, candidate.name()) != null) continue;
                LookupElementBuilder element = LookupElementBuilder.create(candidate.name())
                    .withTypeText(candidate.qualifiedName() + " · exported source type", true);
                result.addElement(withAutoImport(element, candidate.qualifiedName()));
            }
            for (String collectionType : List.of("List", "Map")) {
                if (!FrogletGeneratedSyntax.TYPE_NAMES.contains(collectionType)) {
                    result.addElement(LookupElementBuilder.create(collectionType)
                        .withTypeText("builtin collection type", true));
                }
            }
        }

        private static void addQualifiedTypes(CompletionResultSet result, PsiFile file, String modulePath) {
            List<String> segments = Arrays.asList(modulePath.split("\\."));
            for (FrogletModuleResolver.CompletionCandidate candidate :
                FrogletModuleResolver.completionCandidates(file, segments)) {
                result.addElement(LookupElementBuilder.create(candidate.lookup())
                    .withTypeText(candidate.detail(), true));
            }
            FrogletModuleResolver.IncludeSpec alias = FrogletModuleResolver.resolveIncludeAlias(file, modulePath);
            if (alias != null) {
                for (PsiElement type : FrogletModuleResolver.exportedTypesForInclude(file, alias)) {
                    if (type instanceof com.intellij.psi.PsiNamedElement named && named.getName() != null) {
                        result.addElement(LookupElementBuilder.create(named.getName())
                            .withTypeText(alias.moduleName() + " · exported source type", true));
                    }
                }
            }
        }

        private static void addInheritanceTypes(CompletionResultSet result, PsiFile file, boolean baseClass) {
            if (baseClass) {
                for (FrogletClassDeclaration type : FrogletClassSupport.classes(file)) {
                    if (type.getName() != null) {
                        result.addElement(LookupElementBuilder.create(type.getName())
                            .withTypeText(type.isAbstract() ? "abstract base class" : "base class", true));
                    }
                }
                return;
            }
            for (FrogletInterfaceDeclaration type : FrogletClassSupport.interfaces(file)) {
                if (type.getName() != null) {
                    result.addElement(LookupElementBuilder.create(type.getName())
                        .withTypeText("interface", true));
                }
            }
        }

        private static void addNativeSymbols(
            CompletionResultSet result,
            boolean realTimeContext,
            PsiFile file
        ) {
            for (FrogletGeneratedSyntax.NativeSymbol symbol : FrogletGeneratedSyntax.NATIVE_SYMBOLS) {
                if (FrogletModuleResolver.findLocalFunction(file, symbol.name()) != null) {
                    continue;
                }
                String qualifiedName = symbol.module() + "." + symbol.name();
                boolean autoIncluded = FrogletProjectManifestSupport.isAutoIncluded(file, symbol.module());
                boolean autoImport = !autoIncluded && !FrogletModuleResolver.importsQualifiedSymbol(
                    file.getText(), qualifiedName);
                LookupElementBuilder element = LookupElementBuilder.create(symbol.name())
                    .withPresentableText(symbol.name())
                    .withTailText(symbol.signature().substring(symbol.name().length()), true)
                    .withTypeText(
                        callableStatus(
                            symbol.module() +
                                (autoIncluded ? " · project auto-include" : autoImport ? " · auto-import" : ""),
                            symbol.realTimeSafe(),
                            symbol.mayAllocate()
                        ) +
                            " · " + symbol.returnType(),
                        true
                    );
                if (autoImport) {
                    element = withAutoImport(element, qualifiedName);
                }
                if (realTimeContext && !symbol.realTimeSafe()) {
                    element = element.withStrikeoutness(true);
                }
                result.addElement(element);
            }
            for (com.frogengine.froglet.psi.FrogletNativeDeclaration type :
                FrogletInterfaceSupport.nativeTypes(file.getProject())) {
                String name = type.getName();
                if (name == null || FrogletClassSupport.findClass(file, name) != null) continue;
                com.frogengine.froglet.psi.FrogletNativeDeclaration constructor =
                    FrogletInterfaceSupport.findConstructor(file.getProject(), name);
                if (constructor == null) continue;
                String signature = nativeConstructorSignature(name, constructor);
                LookupElementBuilder element = LookupElementBuilder.create(name)
                    .withTailText(signature.substring(name.length()), true)
                    .withTypeText("native constructor · generated .fleti · allocates", true);
                if (realTimeContext) element = element.withStrikeoutness(true);
                result.addElement(element);
            }
            for (String module : FrogletInterfaceSupport.registeredModules(file.getProject()).keySet()) {
                for (com.frogengine.froglet.psi.FrogletNativeDeclaration declaration :
                    FrogletInterfaceSupport.nativeFunctions(file.getProject(), module)) {
                    String name = declaration.getName();
                    if (name == null) continue;
                    String signature = nativeFunctionSignature(declaration);
                    LookupElementBuilder element = LookupElementBuilder.create(name)
                        .withTailText(signature.substring(name.length()), true)
                        .withTypeText(module + " · generated .fleti native function", true)
                        .withPsiElement(declaration);
                    result.addElement(element);
                }
            }
        }

        private static String nativeFunctionSignature(
            com.frogengine.froglet.psi.FrogletNativeDeclaration declaration
        ) {
            return declaration.getText().replaceFirst("(?s).*?native\\s+fun\\s+", "")
                .replace(";", "").trim();
        }

        private static List<FrogletSymbolScanner.ValueSymbol> nativeFunctionParameters(String signature) {
            int open = signature.indexOf('(');
            int close = signature.indexOf(')', open);
            if (open < 0 || close <= open || signature.substring(open + 1, close).trim().isEmpty()) {
                return List.of();
            }
            List<FrogletSymbolScanner.ValueSymbol> result = new ArrayList<>();
            for (String raw : signature.substring(open + 1, close).split(",")) {
                Matcher matcher = Pattern.compile(
                    "(?s)(ref\\s+)?([\\p{L}_][\\p{L}\\p{Nd}_]*)(\\?)?\\s*:\\s*" +
                        "([\\p{L}_][\\p{L}\\p{Nd}_]*)(\\?)?\\.?"
                ).matcher(raw.trim());
                if (!matcher.matches()) continue;
                String type = matcher.group(4) + (matcher.group(5) == null ? "" : "?");
                result.add(new FrogletSymbolScanner.ValueSymbol(matcher.group(2), type, true, false,
                    matcher.group(1) != null));
            }
            return List.copyOf(result);
        }

        private static String nativeConstructorSignature(
            String typeName,
            com.frogengine.froglet.psi.FrogletNativeDeclaration constructor
        ) {
            String text = constructor.getText().replaceFirst("(?s).*?native\\s+init\\s*", "init")
                .replace(";", "").trim();
            int open = text.indexOf('(');
            int close = text.indexOf(')', open);
            String parameters = open >= 0 && close > open ? text.substring(open + 1, close).trim() : "";
            return typeName + "(" + parameters + "): " + typeName;
        }

        private static void addSourceAutoImports(CompletionResultSet result, PsiFile file) {
            for (FrogletModuleResolver.AutoImportCandidate candidate :
                FrogletModuleResolver.sourceAutoImportCandidates(file)) {
                String signature = candidate.signature().replaceFirst("^fun\\s+", "");
                LookupElementBuilder element = LookupElementBuilder.create(candidate.name())
                    .withTailText(signature.substring(candidate.name().length()), true)
                    .withTypeText(candidate.module() + " · auto-import", true);
                result.addElement(withAutoImport(element, candidate.qualifiedName()));
            }
        }

        private static LookupElementBuilder withAutoImport(
            LookupElementBuilder element,
            String qualifiedName
        ) {
            return element.withInsertHandler((context, item) -> {
                FrogletModuleResolver.AutoImportEdit edit = FrogletModuleResolver.autoImportEdit(
                    context.getFile(),
                    context.getDocument().getImmutableCharSequence(),
                    qualifiedName
                );
                if (edit != null) {
                    context.getDocument().insertString(edit.offset(), edit.text());
                }
            });
        }

        private static void addImportPaths(CompletionResultSet result, PsiFile file, String pathPrefix) {
            String[] parts = pathPrefix.split("\\.", -1);
            List<String> completed = parts.length <= 1
                ? List.of()
                : Arrays.asList(parts).subList(0, parts.length - 1);
            for (FrogletModuleResolver.CompletionCandidate candidate :
                FrogletModuleResolver.completionCandidates(file, completed)) {
                result.addElement(LookupElementBuilder.create(candidate.lookup())
                    .withTypeText(candidate.detail(), true));
            }
        }

        private static void addImportSelections(CompletionResultSet result, PsiFile file, String modulePath) {
            List<String> completed = Arrays.asList(modulePath.split("\\."));
            for (FrogletModuleResolver.CompletionCandidate candidate :
                FrogletModuleResolver.completionCandidates(file, completed)) {
                result.addElement(LookupElementBuilder.create(candidate.lookup())
                    .withTypeText(candidate.detail(), true));
            }
        }

        private static Map<String, FrogletSymbolScanner.FunctionSymbol> importedFunctions(PsiFile file) {
            Map<String, FrogletSymbolScanner.FunctionSymbol> functions = new LinkedHashMap<>();
            for (FrogletModuleResolver.ImportSpec spec : FrogletModuleResolver.imports(file)) {
                for (FrogletModuleResolver.ResolvedSymbol imported : FrogletModuleResolver.resolveSymbols(file, spec)) {
                FrogletModuleResolver.ImportResolution resolution = imported.resolution();
                if (resolution.kind() != FrogletModuleResolver.ResolutionKind.SOURCE_EXPORTED ||
                    resolution.function() == null) {
                    continue;
                }
                String name = resolution.function().getName();
                if (name != null) {
                    String signature = resolution.function().getSignature().replaceFirst("^fun\\s+", "");
                    Matcher returnType = Pattern.compile("\\)\\s*:\\s*([\\p{L}_][\\p{L}\\p{Nd}_]*)")
                        .matcher(signature);
                    functions.putIfAbsent(name, new FrogletSymbolScanner.FunctionSymbol(
                        name,
                        List.of(),
                        returnType.find() ? returnType.group(1) : "Any",
                        signature
                    ));
                }
                }
            }
            for (FrogletModuleResolver.IncludeSpec include : FrogletModuleResolver.includes(file)) {
                if (include.alias() != null) continue;
                for (FrogletModuleResolver.ResolvedSymbol imported :
                    FrogletModuleResolver.resolveIncludedSymbols(file, include)) {
                    FrogletModuleResolver.ImportResolution resolution = imported.resolution();
                    if (resolution.kind() == FrogletModuleResolver.ResolutionKind.SOURCE_EXPORTED &&
                        resolution.function() != null) {
                        String name = resolution.function().getName();
                        if (name != null) {
                            String signature = resolution.function().getSignature().replaceFirst("^fun\\s+", "");
                            Matcher returnType = Pattern.compile("\\)\\s*:\\s*([\\p{L}_][\\p{L}\\p{Nd}_]*)")
                                .matcher(signature);
                            functions.putIfAbsent(name, new FrogletSymbolScanner.FunctionSymbol(
                                name, List.of(), returnType.find() ? returnType.group(1) : "Any", signature));
                        }
                    } else if (resolution.kind() == FrogletModuleResolver.ResolutionKind.NATIVE) {
                        FrogletGeneratedSyntax.NativeSymbol nativeSymbol = FrogletGeneratedSyntax.NATIVE_SYMBOLS.stream()
                            .filter(symbol -> symbol.module().equals(include.moduleName()) &&
                                symbol.name().equals(imported.name())).findFirst().orElse(null);
                        if (nativeSymbol != null) {
                            functions.putIfAbsent(nativeSymbol.name(), new FrogletSymbolScanner.FunctionSymbol(
                                nativeSymbol.name(), nativeSymbol.parameters().stream().map(parameter ->
                                    new FrogletSymbolScanner.ValueSymbol(parameter.name(), parameter.type(), false, false)).toList(),
                                nativeSymbol.returnType(), nativeSymbol.signature()));
                        } else {
                            com.frogengine.froglet.psi.FrogletNativeDeclaration declaration =
                                FrogletInterfaceSupport
                                    .nativeFunctions(file.getProject(), include.moduleName()).stream()
                                    .filter(candidate -> imported.name().equals(candidate.getName()))
                                    .findFirst().orElse(null);
                            if (declaration != null) {
                                String signature = nativeFunctionSignature(declaration);
                                Matcher returnType = Pattern
                                    .compile("\\)\\s*:\\s*([\\p{L}_][\\p{L}\\p{Nd}_]*\\??)")
                                    .matcher(signature);
                                functions.putIfAbsent(imported.name(), new FrogletSymbolScanner.FunctionSymbol(
                                    imported.name(), nativeFunctionParameters(signature),
                                    returnType.find() ? returnType.group(1) : "Any", signature));
                            }
                        }
                    }
                }
            }
            return functions;
        }

        private static void addIncludeMembers(
            CompletionResultSet result,
            PsiFile file,
            String alias
        ) {
            FrogletModuleResolver.IncludeSpec include = FrogletModuleResolver.resolveIncludeAlias(file, alias);
            if (include == null) return;
            for (FrogletModuleResolver.ResolvedSymbol symbol :
                FrogletModuleResolver.resolveIncludedSymbols(file, include.withAlias(null))) {
                if (symbol.resolution().kind() == FrogletModuleResolver.ResolutionKind.SOURCE_EXPORTED &&
                    symbol.resolution().function() != null) {
                    FrogletFunctionDeclaration function = symbol.resolution().function();
                    result.addElement(LookupElementBuilder.create(function.getName())
                        .withTailText(function.getSignature().substring(function.getName().length()), true)
                        .withTypeText(include.moduleName() + " · source export", true));
                } else {
                    PsiElement sourceType = FrogletModuleResolver.resolveAliasType(file, alias, symbol.name());
                    if (sourceType instanceof com.intellij.psi.PsiNamedElement named && named.getName() != null) {
                        result.addElement(LookupElementBuilder.create(named.getName())
                            .withTypeText(include.moduleName() + " · exported source type", true));
                        continue;
                    }
                    PsiElement sourceEvent = FrogletModuleResolver.resolveAliasEvent(file, alias, symbol.name());
                    if (sourceEvent != null) {
                        String sourceText = sourceEvent.getContainingFile().getText();
                        int open = sourceText.indexOf('(', sourceEvent.getTextOffset());
                        int close = sourceText.indexOf(')', open);
                        result.addElement(LookupElementBuilder.create(symbol.name())
                            .withTailText(open >= 0 && close > open ? sourceText.substring(open, close + 1) : "()", true)
                            .withTypeText(include.moduleName() + " · source event", true));
                        continue;
                    }
                    FrogletGeneratedSyntax.NativeSymbol nativeSymbol = FrogletGeneratedSyntax.NATIVE_SYMBOLS.stream()
                        .filter(candidate -> candidate.module().equals(include.moduleName()) &&
                            candidate.name().equals(symbol.name())).findFirst().orElse(null);
                    if (nativeSymbol != null) {
                        result.addElement(LookupElementBuilder.create(nativeSymbol.name())
                            .withTailText(nativeSymbol.signature().substring(nativeSymbol.name().length()), true)
                            .withTypeText(include.moduleName() + " · native", true));
                    } else {
                        com.frogengine.froglet.psi.FrogletNativeDeclaration nativeFunction =
                            FrogletInterfaceSupport.findFunction(
                                file.getProject(),
                                include.moduleName(),
                                symbol.name()
                            );
                        if (nativeFunction != null) {
                            String signature = nativeFunctionSignature(nativeFunction);
                            result.addElement(LookupElementBuilder.create(symbol.name())
                                .withTailText(signature.substring(symbol.name().length()), true)
                                .withTypeText(include.moduleName() + " · generated .fleti native function", true));
                            continue;
                        }
                        com.frogengine.froglet.psi.FrogletNativeDeclaration nativeType =
                            FrogletInterfaceSupport.findType(file.getProject(), include.moduleName(), symbol.name());
                        if (nativeType != null) {
                            com.frogengine.froglet.psi.FrogletNativeDeclaration constructor =
                                FrogletInterfaceSupport.findConstructor(file.getProject(), symbol.name());
                            LookupElementBuilder element = LookupElementBuilder.create(symbol.name())
                                .withTypeText(include.moduleName() + " · native type · generated .fleti", true);
                            if (constructor != null) {
                                String signature = nativeConstructorSignature(symbol.name(), constructor);
                                element = element.withTailText(signature.substring(symbol.name().length()), true);
                            }
                            result.addElement(element);
                            continue;
                        }
                        FrogletGeneratedSyntax.EventSymbol eventSymbol = FrogletGeneratedSyntax.EVENT_SYMBOLS.stream()
                            .filter(candidate -> candidate.name().endsWith("." + symbol.name()) &&
                                ((include.moduleName().equals("core") && candidate.name().startsWith("game.")) ||
                                    (include.moduleName().equals("runtime") && candidate.name().startsWith("runtime."))))
                            .findFirst().orElse(null);
                        if (eventSymbol != null) {
                            result.addElement(LookupElementBuilder.create(eventSymbol.name().substring(
                                    eventSymbol.name().indexOf('.') + 1))
                                .withTailText(eventSymbol.signature().substring(eventSymbol.name().length()), true)
                                .withTypeText(include.moduleName() + " · native event", true));
                        }
                    }
                }
            }
        }

        private static void addClassConstructors(
            Map<String, FrogletSymbolScanner.FunctionSymbol> functions,
            PsiFile file
        ) {
            for (FrogletClassDeclaration declaration : FrogletClassSupport.classes(file)) {
                String name = declaration.getName();
                if (name != null && !declaration.isAbstract()) {
                    FrogletConstructorDeclaration constructor = FrogletClassSupport.constructor(declaration);
                    List<FrogletConstructorDeclaration.Parameter> constructorParameters = constructor == null &&
                        "Error".equals(declaration.getBaseClassName())
                        ? FrogletClassSupport.members(declaration).stream()
                            .filter(FrogletFieldDeclaration.class::isInstance)
                            .map(FrogletFieldDeclaration.class::cast)
                            .filter(field -> field.getName() != null)
                            .map(field -> new FrogletConstructorDeclaration.Parameter(field.getName(), field.getTypeName()))
                            .toList()
                        : constructor == null ? List.of() : constructor.getParameters();
                    List<FrogletSymbolScanner.ValueSymbol> parameters = constructorParameters.stream()
                            .map(parameter -> new FrogletSymbolScanner.ValueSymbol(
                                parameter.name(),
                                parameter.typeName(),
                                !parameter.typeName().equals("Any"),
                                false
                            ))
                            .toList();
                    String signature = name + "(" + constructorParameters.stream()
                        .map(parameter -> parameter.name() + ": " + parameter.typeName())
                        .collect(java.util.stream.Collectors.joining(", ")) + "): " + name;
                    functions.putIfAbsent(name, new FrogletSymbolScanner.FunctionSymbol(
                        name,
                        parameters,
                        name,
                        signature
                    ));
                }
            }
        }

        private static void addMembers(
            CompletionResultSet result,
            String receiverType,
            boolean realTimeContext,
            PsiFile file,
            FrogletClassDeclaration enclosingClass,
            boolean typeQualifiedReceiver
        ) {
            if (receiverType.equals("Any")) {
                return;
            }
            String runtimeReceiverType = FrogletSymbolScanner.runtimeType(receiverType);
            addGenericMembers(result, receiverType, realTimeContext);
            java.util.Set<String> genericMemberNames = genericMemberNames(receiverType);
            for (FrogletGeneratedSyntax.TypeMember member : FrogletGeneratedSyntax.TYPE_MEMBERS) {
                if (!member.type().equals(runtimeReceiverType) &&
                    !(member.type().equals("Error") && isErrorSubclass(file, runtimeReceiverType))) {
                    continue;
                }
                if (genericMemberNames.contains(member.name())) continue;
                String signature = substituteListElement(member.signature(), receiverType);
                LookupElementBuilder element = LookupElementBuilder.create(member.name())
                    .withTailText(signature.substring(member.name().length()), true)
                    .withTypeText(
                        callableStatus(member.kind(), member.realTimeSafe(), member.mayAllocate()) +
                            (member.isWritable() ? " · writable" : ""),
                        true
                    );
                if (realTimeContext && !member.realTimeSafe()) {
                    element = element.withStrikeoutness(true);
                }
                result.addElement(element);
            }
            addCollectionMembers(result, runtimeReceiverType, realTimeContext);
            PsiElement typeDeclaration = FrogletModuleResolver.resolveType(file, receiverType);
            if (typeDeclaration != null) {
                FrogletClassDeclaration declaration = typeDeclaration instanceof FrogletClassDeclaration value
                    ? value : null;
                boolean insideDeclaringClass = declaration == enclosingClass;
                PsiFile declarationFile = typeDeclaration.getContainingFile();
                String declarationName = typeDeclaration instanceof com.intellij.psi.PsiNamedElement named &&
                    named.getName() != null ? named.getName() : receiverType;
                for (PsiElement member : FrogletClassSupport.membersIncludingInherited(
                    declarationFile == null ? file : declarationFile, declarationName)) {
                    if (member instanceof FrogletFieldDeclaration field && field.getName() != null) {
                        if (field.isStatic() != typeQualifiedReceiver) continue;
                        FrogletClassDeclaration fieldClass =
                            com.intellij.psi.util.PsiTreeUtil.getParentOfType(field, FrogletClassDeclaration.class);
                        boolean insideFieldClass = fieldClass == enclosingClass;
                        if (field.isPrivate() && !insideFieldClass) continue;
                        result.addElement(LookupElementBuilder.create(field.getName())
                            .withTypeText(fieldCompletionDetail(field, insideFieldClass), true));
                    } else if (member instanceof FrogletFunctionDeclaration method && method.getName() != null) {
                        if (method.isStatic() != typeQualifiedReceiver) continue;
                        FrogletClassDeclaration declaringClass =
                            com.intellij.psi.util.PsiTreeUtil.getParentOfType(method, FrogletClassDeclaration.class);
                        boolean inherited = declaringClass != null && declaringClass != enclosingClass;
                        result.addElement(LookupElementBuilder.create(method.getName())
                            .withTailText(method.getContractSignature()
                                .substring(("fun " + method.getName()).length()), true)
                            .withTypeText((inherited ? "inherited " : "") +
                                (method.isAbstract() || !method.hasBody() ? "abstract method" : "method") +
                                (inherited ? " · use override when replacing" : ""), true));
                    }
                }
            }
        }

        private static java.util.Set<String> genericMemberNames(String receiverType) {
            if (FrogletSymbolScanner.isOptionalType(receiverType) ||
                (FrogletSymbolScanner.isListType(receiverType) && !receiverType.equals("List")) ||
                (FrogletSymbolScanner.isMapType(receiverType) && !receiverType.equals("Map"))) {
                return java.util.Set.of("length", "add", "removeAt", "contains", "indexOf", "clear",
                    "containsKey", "get", "set", "remove", "hasValue", "value", "orElse");
            }
            return java.util.Set.of();
        }

        private static void addGenericMembers(
            CompletionResultSet result,
            String receiverType,
            boolean realTimeContext
        ) {
            if (FrogletSymbolScanner.isOptionalType(receiverType)) {
                String value = FrogletSymbolScanner.optionalValueType(receiverType);
                addGenericMember(result, "hasValue", "hasValue: Bool", true, realTimeContext);
                addGenericMember(result, "value", "value: " + value, true, realTimeContext);
                addGenericMember(result, "orElse", "orElse(fallback: " + value + "): " + value, true, realTimeContext);
            } else if (FrogletSymbolScanner.isMapType(receiverType) && !receiverType.equals("Map")) {
                String key = FrogletSymbolScanner.mapKeyType(receiverType);
                String value = FrogletSymbolScanner.mapValueType(receiverType);
                addGenericMember(result, "length", "length: Int", true, realTimeContext);
                addGenericMember(result, "containsKey", "containsKey(key: " + key + "): Bool", true, realTimeContext);
                addGenericMember(result, "get", "get(key: " + key + ", fallback?: " + value + "): " + value + "?", true, realTimeContext);
                addGenericMember(result, "set", "set(key: " + key + ", value: " + value + "): " + value, false, realTimeContext);
                addGenericMember(result, "remove", "remove(key: " + key + "): Bool", false, realTimeContext);
                addGenericMember(result, "clear", "clear(): Void", false, realTimeContext);
            } else if (FrogletSymbolScanner.isListType(receiverType) && !receiverType.equals("List")) {
                String value = FrogletSymbolScanner.listElementType(receiverType);
                addGenericMember(result, "length", "length: Int", true, realTimeContext);
                addGenericMember(result, "add", "add(value: " + value + "): Void", false, realTimeContext);
                addGenericMember(result, "removeAt", "removeAt(index: Int): " + value, false, realTimeContext);
                addGenericMember(result, "contains", "contains(value: " + value + "): Bool", false, realTimeContext);
                addGenericMember(result, "indexOf", "indexOf(value: " + value + "): Int", false, realTimeContext);
                addGenericMember(result, "clear", "clear(): Void", false, realTimeContext);
            }
        }

        private static void addGenericMember(
            CompletionResultSet result,
            String name,
            String signature,
            boolean realTimeSafe,
            boolean realTimeContext
        ) {
            LookupElementBuilder element = LookupElementBuilder.create(name)
                .withTailText(signature.substring(name.length()), true)
                .withTypeText(realTimeSafe ? "generic member · real-time safe" :
                    "generic member · not real-time safe (FLET5004)", true);
            result.addElement(realTimeContext && !realTimeSafe ? element.withStrikeoutness(true) : element);
        }


        private static boolean isErrorSubclass(PsiFile file, String typeName) {
            java.util.Set<String> visited = new java.util.HashSet<>();
            String current = typeName;
            while (current != null && visited.add(current)) {
                FrogletClassDeclaration declaration = FrogletClassSupport.findClass(file, current);
                if (declaration == null) return false;
                if ("Error".equals(declaration.getBaseClassName())) return true;
                current = declaration.getBaseClassName();
            }
            return false;
        }

        private static String fieldCompletionDetail(
            FrogletFieldDeclaration field,
            boolean insideDeclaringClass
        ) {
            String access = field.isPrivate() ? "private field" : field.isReadonly() ? "readonly field" :
                field.isConstant() ? "const field" : "field";
            String writable = field.isConstant() ? " · immutable" : field.isReadonly() && !insideDeclaringClass
                ? " · getter-only"
                : " · writable";
            String wrapper = field.isPrivate() ? " · omitted from C# wrapper" :
                field.isConstant() || field.isReadonly() ? " · getter-only C#" : "";
            return access + writable + wrapper + " · " + field.getTypeName();
        }

        private static String substituteListElement(String signature, String receiverType) {
            if (!FrogletSymbolScanner.isListType(receiverType)) return signature;
            return signature.replaceAll(
                "\\bT\\b",
                java.util.regex.Matcher.quoteReplacement(FrogletSymbolScanner.listElementType(receiverType))
            );
        }

        private static void addCollectionMembers(
            CompletionResultSet result,
            String receiverType,
            boolean realTimeContext
        ) {
            List<CollectionMember> members = receiverType.equals("List") ? List.of(
                new CollectionMember("length", "length: Int", true),
                new CollectionMember("add", "add(value: Any): Void", false),
                new CollectionMember("removeAt", "removeAt(index: Int): Any", false),
                new CollectionMember("contains", "contains(value: Any): Bool", false),
                new CollectionMember("indexOf", "indexOf(value: Any): Int", false),
                new CollectionMember("clear", "clear(): Void", false)
            ) : receiverType.equals("Map") ? List.of(
                new CollectionMember("length", "length: Int", true),
                new CollectionMember("containsKey", "containsKey(key: Any): Bool", true),
                new CollectionMember("get", "get(key: Any, fallback?: Any): Any", true),
                new CollectionMember("set", "set(key: Any, value: Any): Any", false),
                new CollectionMember("remove", "remove(key: Any): Bool", false),
                new CollectionMember("clear", "clear(): Void", false)
            ) : List.of();
            for (CollectionMember member : members) {
                if (FrogletGeneratedSyntax.TYPE_MEMBERS.stream().anyMatch(generated ->
                    generated.type().equals(receiverType) && generated.name().equals(member.name()))) continue;
                LookupElementBuilder element = LookupElementBuilder.create(member.name())
                    .withTailText(member.signature().substring(member.name().length()), true)
                    .withTypeText(member.realTimeSafe() ? "real-time safe" : "not real-time safe (FLET5004)", true);
                result.addElement(
                    realTimeContext && !member.realTimeSafe() ? element.withStrikeoutness(true) : element
                );
            }
        }

        private static void addClasses(CompletionResultSet result, PsiFile file, boolean realTimeContext) {
            for (FrogletClassDeclaration type : FrogletClassSupport.classes(file)) {
                if (type.getName() == null || type.isAbstract()) continue;
                FrogletConstructorDeclaration constructor = FrogletClassSupport.constructor(type);
                String signature = constructor == null
                    ? type.getName() + "(): " + type.getName()
                    : constructor.getSignature(type.getName());
                LookupElementBuilder element = LookupElementBuilder.create(type.getName())
                    .withTailText(signature.substring(type.getName().length()), true)
                    .withTypeText("class constructor · allocates" +
                        (type.isExported()
                            ? " · C# " + FrogletCSharpBindingSupport.wrapperName(type.getName())
                            : "") +
                        (realTimeContext ? " · not real-time safe (FLET5004)" : ""), true);
                result.addElement(realTimeContext ? element.withStrikeoutness(true) : element);
            }
        }

        private static void addEventSymbols(CompletionResultSet result, PsiFile file) {
            Map<String, String> events = new LinkedHashMap<>();
            for (FrogletGeneratedSyntax.EventSymbol symbol : FrogletGeneratedSyntax.EVENT_SYMBOLS) {
                String module = symbol.name().startsWith("runtime.") ? "runtime" : "core";
                if (module.equals("runtime") || FrogletProjectManifestSupport.isAutoIncluded(file, module) ||
                    FrogletModuleResolver.includesUnaliasedModule(file, module) ||
                    file.getText().contains("import " + module + ".")) {
                    events.put(symbol.name(), symbol.signature());
                }
            }
            for (String module : FrogletInterfaceSupport.registeredModules(file.getProject()).keySet()) {
                if (!FrogletProjectManifestSupport.isAutoIncluded(file, module) &&
                    !FrogletModuleResolver.includesUnaliasedModule(file, module) &&
                    !file.getText().contains("import " + module + ".")) continue;
                for (com.frogengine.froglet.psi.FrogletNativeDeclaration declaration :
                    FrogletInterfaceSupport.events(file.getProject(), module)) {
                    if (declaration.getName() != null) {
                        String name = declaration.getName();
                        String signature = declaration.getText().replaceFirst("(?s).*?native\\s+event\\s+", "")
                            .replace(";", "").trim();
                        events.put(name, signature);
                    }
                }
            }
            java.util.regex.Matcher sourceEvents = java.util.regex.Pattern
                .compile("(?m)\\b(?:export\\s+)?event\\s+([\\p{L}_][\\p{L}\\p{Nd}_]*)\\s*\\(([^)]*)\\)")
                .matcher(file.getText());
            while (sourceEvents.find()) {
                String name = sourceEvents.group(1);
                events.put(name, name + "(" + sourceEvents.group(2).trim() + ")");
            }
            for (FrogletModuleResolver.ImportSpec spec : FrogletModuleResolver.imports(file)) {
                for (String importedName : spec.importedNames()) {
                    PsiElement importedEvent = FrogletModuleResolver.resolveImportedEvent(file, importedName);
                    if (importedEvent != null) {
                        String text = importedEvent.getContainingFile().getText();
                        int open = text.indexOf('(', importedEvent.getTextOffset());
                        int close = text.indexOf(')', open);
                        if (open >= 0 && close > open) events.put(importedName,
                            importedName + text.substring(open, close + 1));
                    }
                }
            }
            for (FrogletModuleResolver.IncludeSpec include : FrogletModuleResolver.includes(file)) {
                if (include.alias() == null) continue;
                for (FrogletGeneratedSyntax.EventSymbol symbol : FrogletGeneratedSyntax.EVENT_SYMBOLS) {
                    String module = symbol.name().startsWith("runtime.") ? "runtime" : "core";
                    if (!module.equals(include.moduleName())) continue;
                    String member = symbol.name().substring(symbol.name().indexOf('.') + 1);
                    events.put(include.alias() + "." + member,
                        include.alias() + "." + member + symbol.signature().substring(symbol.name().length()));
                }
                for (FrogletModuleResolver.ResolvedSymbol symbol :
                    FrogletModuleResolver.resolveIncludedSymbols(file, include.withAlias(null))) {
                    PsiElement declaration = FrogletModuleResolver.resolveAliasEvent(file, include.alias(), symbol.name());
                    if (declaration == null) continue;
                    String text = declaration.getContainingFile().getText();
                    int open = text.indexOf('(', declaration.getTextOffset());
                    int close = text.indexOf(')', open);
                    if (open >= 0 && close > open) {
                        String key = include.alias() + "." + symbol.name();
                        events.put(key, key + text.substring(open, close + 1));
                    }
                }
            }
            for (Map.Entry<String, String> event : events.entrySet()) {
                result.addElement(LookupElementBuilder.create(event.getKey())
                    .withPresentableText(event.getKey())
                    .withTailText(event.getValue().substring(event.getKey().length()), true)
                    .withTypeText("Froglet event", true));
            }
        }

        private static void addFunctions(
            CompletionResultSet result,
            FrogletSymbolScanner.Symbols symbols,
            PsiFile file
        ) {
            symbols.functions().forEach((name, function) -> {
                if (FrogletClassSupport.findClass(file, name) == null) {
                    result.addElement(LookupElementBuilder.create(name)
                        .withTailText(function.signature().substring(name.length()), true)
                        .withTypeText("function", true));
                }
            });
        }

        private static void addValues(
            CompletionResultSet result,
            Map<String, FrogletSymbolScanner.ValueSymbol> values
        ) {
            for (FrogletSymbolScanner.ValueSymbol value : values.values()) {
                String typeText = value.declaredType() ? value.typeName() : value.typeName() + " (inferred)";
                result.addElement(LookupElementBuilder.create(value.name()).withTypeText(typeText, true));
            }
        }

        private static String callableStatus(String source, boolean realTimeSafe, boolean mayAllocate) {
            List<String> notes = new ArrayList<>();
            notes.add(source);
            notes.add(realTimeSafe ? "real-time safe" : "not real-time safe (FLET5004)");
            notes.add(mayAllocate ? "allocates" : "no allocation");
            return String.join(" · ", notes);
        }

        private record CollectionMember(String name, String signature, boolean realTimeSafe) {
        }
    }
}
