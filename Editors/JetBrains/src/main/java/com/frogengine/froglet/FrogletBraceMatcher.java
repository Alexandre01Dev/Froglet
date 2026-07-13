package com.frogengine.froglet;

import com.frogengine.froglet.psi.FrogletTokenTypes;
import com.intellij.lang.BracePair;
import com.intellij.lang.PairedBraceMatcher;
import com.intellij.psi.PsiFile;
import com.intellij.psi.tree.IElementType;
import org.jetbrains.annotations.NotNull;
import org.jetbrains.annotations.Nullable;

public final class FrogletBraceMatcher implements PairedBraceMatcher {
    private static final BracePair[] PAIRS = {
        new BracePair(FrogletTokenTypes.LEFT_BRACE, FrogletTokenTypes.RIGHT_BRACE, true),
        new BracePair(FrogletTokenTypes.LEFT_PARENTHESIS, FrogletTokenTypes.RIGHT_PARENTHESIS, false),
        new BracePair(FrogletTokenTypes.LEFT_BRACKET, FrogletTokenTypes.RIGHT_BRACKET, false)
    };

    @Override
    public BracePair @NotNull [] getPairs() {
        return PAIRS;
    }

    @Override
    public boolean isPairedBracesAllowedBeforeType(
        @NotNull IElementType leftBraceType,
        @Nullable IElementType contextType
    ) {
        return true;
    }

    @Override
    public int getCodeConstructStart(PsiFile file, int openingBraceOffset) {
        return openingBraceOffset;
    }
}
