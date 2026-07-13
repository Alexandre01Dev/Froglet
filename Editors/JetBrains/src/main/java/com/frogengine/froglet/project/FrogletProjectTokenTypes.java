package com.frogengine.froglet.project;

import com.intellij.psi.tree.IElementType;

public final class FrogletProjectTokenTypes {
    public static final IElementType INCLUDE = new IElementType("INCLUDE", FrogletProjectLanguage.INSTANCE);
    public static final IElementType IDENTIFIER = new IElementType("IDENTIFIER", FrogletProjectLanguage.INSTANCE);
    public static final IElementType COMMENT = new IElementType("COMMENT", FrogletProjectLanguage.INSTANCE);
    public static final IElementType DOT = new IElementType("DOT", FrogletProjectLanguage.INSTANCE);
    public static final IElementType SEMICOLON = new IElementType("SEMICOLON", FrogletProjectLanguage.INSTANCE);

    private FrogletProjectTokenTypes() {
    }
}
