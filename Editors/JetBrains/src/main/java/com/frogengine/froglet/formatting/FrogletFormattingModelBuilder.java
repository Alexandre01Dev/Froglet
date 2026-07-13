package com.frogengine.froglet.formatting;

import com.frogengine.froglet.FrogletLanguage;
import com.frogengine.froglet.psi.FrogletTokenTypes;
import com.frogengine.froglet.psi.FrogletElementTypes;
import com.intellij.formatting.Alignment;
import com.intellij.formatting.FormattingContext;
import com.intellij.formatting.FormattingModel;
import com.intellij.formatting.FormattingModelBuilder;
import com.intellij.formatting.FormattingModelProvider;
import com.intellij.formatting.Indent;
import com.intellij.formatting.SpacingBuilder;
import com.intellij.formatting.Wrap;
import com.intellij.psi.codeStyle.CodeStyleSettings;
import org.jetbrains.annotations.NotNull;

public final class FrogletFormattingModelBuilder implements FormattingModelBuilder {
    @Override
    public @NotNull FormattingModel createModel(@NotNull FormattingContext formattingContext) {
        CodeStyleSettings settings = formattingContext.getCodeStyleSettings();
        SpacingBuilder spacingBuilder = new SpacingBuilder(settings, FrogletLanguage.INSTANCE)
            .around(FrogletTokenTypes.OPERATOR).spaces(1)
            .after(FrogletTokenTypes.FOR_KEYWORD).spaces(1)
            .around(FrogletTokenTypes.IN_KEYWORD).spaces(1)
            .around(FrogletTokenTypes.DOT_DOT).spaces(0)
            .around(FrogletElementTypes.RANGE_STEP_KEYWORD).spaces(1)
            .after(FrogletTokenTypes.COMMA).spaces(1)
            .before(FrogletTokenTypes.COMMA).spaces(0)
            .before(FrogletTokenTypes.COLON).spaces(0)
            .after(FrogletTokenTypes.COLON).spaces(1)
            .aroundInside(FrogletTokenTypes.COLON, FrogletElementTypes.SLICE_EXPRESSION).spaces(0)
            .aroundInside(FrogletTokenTypes.OPERATOR, FrogletElementTypes.TYPE_REFERENCE).spaces(0)
            .before(FrogletTokenTypes.LEFT_BRACE).spaces(1)
            .withinPair(
                FrogletTokenTypes.LEFT_PARENTHESIS,
                FrogletTokenTypes.RIGHT_PARENTHESIS
            ).spaces(0)
            .withinPair(FrogletTokenTypes.LEFT_BRACKET, FrogletTokenTypes.RIGHT_BRACKET).spaces(0)
            .before(FrogletTokenTypes.SEMICOLON).spaces(0);

        FrogletBlock rootBlock = new FrogletBlock(
            formattingContext.getNode(),
            Wrap.createWrap(com.intellij.formatting.WrapType.NONE, false),
            Alignment.createAlignment(),
            spacingBuilder,
            Indent.getNoneIndent()
        );
        return FormattingModelProvider.createFormattingModelForPsiFile(
            formattingContext.getContainingFile(),
            rootBlock,
            settings
        );
    }
}
