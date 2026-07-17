package com.frogengine.froglet.project;

import com.intellij.openapi.project.Project;
import com.intellij.psi.PsiFile;
import org.jetbrains.annotations.NotNull;

import java.util.List;

/**
 * Boundary for installed host/package feature manifests. The compiler owns
 * installation and authorization; the IDE deliberately does not discover
 * JSON manifests automatically. Integrations can populate this service in a
 * future package-aware milestone without changing completion consumers.
 */
public final class FrogletFeatureManifestSupport {
    private FrogletFeatureManifestSupport() {
    }

    public static @NotNull List<String> installedFeatures(@NotNull Project project) {
        return List.of();
    }

    public static @NotNull List<String> authorizedFeatures(@NotNull PsiFile sourceFile) {
        return FrogletProjectManifestSupport.effectiveManifest(sourceFile).featureAuthorizations().stream()
            .map(FrogletProjectManifestSupport.FeatureAuthorization::feature)
            .toList();
    }
}
