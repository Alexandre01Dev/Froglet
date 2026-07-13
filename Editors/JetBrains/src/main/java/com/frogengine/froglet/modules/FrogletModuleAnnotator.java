package com.frogengine.froglet.modules;

import com.frogengine.froglet.psi.FrogletFile;
import com.frogengine.froglet.psi.FrogletFunctionDeclaration;
import com.intellij.lang.annotation.AnnotationHolder;
import com.intellij.lang.annotation.Annotator;
import com.intellij.lang.annotation.HighlightSeverity;
import com.intellij.psi.PsiElement;
import com.intellij.psi.util.PsiTreeUtil;
import org.jetbrains.annotations.NotNull;

import java.util.HashSet;
import java.util.Set;

public final class FrogletModuleAnnotator implements Annotator {
    @Override
    public void annotate(@NotNull PsiElement element, @NotNull AnnotationHolder holder) {
        if (!(element instanceof FrogletFile file) || file.getVirtualFile() == null) {
            return;
        }

        Set<String> localNames = new HashSet<>();
        Set<String> exportedNames = new HashSet<>();
        for (FrogletFunctionDeclaration function :
            PsiTreeUtil.findChildrenOfType(file, FrogletFunctionDeclaration.class)) {
            if (function.isAtModuleScope() && function.getName() != null) {
                localNames.add(function.getName());
                if (function.isExported() && !exportedNames.add(function.getName()) &&
                    function.getNameIdentifier() != null) {
                    holder.newAnnotation(
                            HighlightSeverity.ERROR,
                            "FLET1304 Export '" + function.getName() + "' is already declared."
                        )
                        .range(function.getNameIdentifier())
                        .create();
                }
            }
        }

        FrogletModuleResolver.ImportSpec firstSourceImport = null;
        for (FrogletModuleResolver.ImportSpec spec : FrogletModuleResolver.imports(file)) {
            if (spec.braceDepth() > 0) {
                error(holder, spec, "FLET1309 Import declarations are only allowed at module scope.");
                continue;
            }
            if (spec.grouped() && spec.importedNames().isEmpty()) {
                error(holder, spec, "FLET1105 A grouped import must contain at least one symbol.");
                continue;
            }
            if (spec.moduleSegments().isEmpty() || (!spec.wildcard() && spec.importedNames().isEmpty())) {
                error(holder, spec, "FLET1301 Import paths must contain a module and a symbol.");
                continue;
            }
            for (FrogletModuleResolver.ResolvedSymbol symbol : FrogletModuleResolver.resolveSymbols(file, spec)) {
                if (!localNames.add(symbol.name())) {
                    error(holder, spec, "FLET1308 Imported name conflicts with another module-scope name.");
                    continue;
                }
                FrogletModuleResolver.ImportResolution resolution = symbol.resolution();
                switch (resolution.kind()) {
                case NATIVE -> {
                    // Exact native paths take precedence over source-module lookup.
                }
                case SOURCE_EXPORTED -> {
                    if (firstSourceImport == null) {
                        firstSourceImport = spec;
                    }
                    if (resolution.moduleFile() != null &&
                        FrogletModuleResolver.hasInvalidImportedTopLevel(resolution.moduleFile())) {
                        error(holder, spec, "FLET1307 Imported modules may contain only imports and functions.");
                    }
                }
                case SOURCE_PRIVATE -> error(
                    holder,
                    spec,
                    "FLET1306 Source function '" + symbol.name() + "' is private."
                );
                case MISSING_SYMBOL -> error(
                    holder,
                    spec,
                    "FLET1306 Source module does not export '" + symbol.name() + "'."
                );
                case MISSING_MODULE -> error(holder, spec, "FLET1302 Imported source module cannot be read.");
                case INVALID -> error(holder, spec, "FLET1301 Invalid import path.");
                }
            }
        }

        if (firstSourceImport != null && FrogletModuleResolver.hasImportCycle(file)) {
            error(holder, firstSourceImport, "FLET1303 Source import cycle detected.");
        }
    }

    private static void error(
        AnnotationHolder holder,
        FrogletModuleResolver.ImportSpec spec,
        String message
    ) {
        holder.newAnnotation(HighlightSeverity.ERROR, message)
            .range(spec.range())
            .create();
    }
}
