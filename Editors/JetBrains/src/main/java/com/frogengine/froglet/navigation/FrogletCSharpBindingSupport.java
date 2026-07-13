package com.frogengine.froglet.navigation;

import com.frogengine.froglet.generated.FrogletGeneratedSyntax;
import org.jetbrains.annotations.NotNull;

public final class FrogletCSharpBindingSupport {
    public static final String GENERATED_FILE_NAME = "FrogletBindings.g.cs";

    private FrogletCSharpBindingSupport() {
    }

    public static @NotNull String wrapperName(@NotNull String frogletClassName) {
        return pascalIdentifier(frogletClassName) + FrogletGeneratedSyntax.CLASSES.generatedClassSuffix();
    }

    public static @NotNull String globalGetterName(@NotNull String frogletGlobalName) {
        return FrogletGeneratedSyntax.CLASSES.generatedGlobalGetterPrefix() + pascalIdentifier(frogletGlobalName);
    }

    private static @NotNull String pascalIdentifier(@NotNull String name) {
        if (name.isEmpty()) {
            return "Value";
        }
        return Character.toUpperCase(name.charAt(0)) + name.substring(1);
    }
}
