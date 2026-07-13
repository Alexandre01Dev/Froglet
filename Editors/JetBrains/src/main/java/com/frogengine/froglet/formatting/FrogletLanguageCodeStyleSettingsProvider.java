package com.frogengine.froglet.formatting;

import com.frogengine.froglet.FrogletLanguage;
import com.intellij.lang.Language;
import com.intellij.psi.codeStyle.CodeStyleSettingsCustomizable;
import com.intellij.psi.codeStyle.LanguageCodeStyleSettingsProvider;
import org.jetbrains.annotations.NotNull;
import org.jetbrains.annotations.Nullable;

public final class FrogletLanguageCodeStyleSettingsProvider extends LanguageCodeStyleSettingsProvider {
    @Override
    public @NotNull Language getLanguage() {
        return FrogletLanguage.INSTANCE;
    }

    @Override
    public void customizeSettings(
        @NotNull CodeStyleSettingsCustomizable consumer,
        @NotNull SettingsType settingsType
    ) {
        if (settingsType == SettingsType.SPACING_SETTINGS) {
            consumer.showStandardOptions("SPACE_AROUND_ASSIGNMENT_OPERATORS", "SPACE_AROUND_LOGICAL_OPERATORS");
        }
    }

    @Override
    public @Nullable String getCodeSample(@NotNull SettingsType settingsType) {
        return """
            fun update(score) {
                while (score < 5) {
                    score = score + 1;
                }
                return score;
            }
            """;
    }
}
