package com.frogengine.froglet.moss;

import com.intellij.psi.tree.IElementType;

public final class MossTokens {
    public static final IElementType KEYWORD = token("KEYWORD");
    public static final IElementType IDENTIFIER = token("IDENTIFIER");
    public static final IElementType AT_RULE = token("AT_RULE");
    public static final IElementType SELECTOR = token("SELECTOR");
    public static final IElementType NUMBER = token("NUMBER");
    public static final IElementType STRING = token("STRING");
    public static final IElementType COMMENT = token("COMMENT");
    public static final IElementType PUNCTUATION = token("PUNCTUATION");

    private static IElementType token(String name) { return new IElementType(name, MossLanguage.INSTANCE); }
    private MossTokens() { }
}
