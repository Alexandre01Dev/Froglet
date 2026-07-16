package com.frogengine.froglet.project;

import com.intellij.psi.tree.IElementType;

public final class FrogletProjectTokenTypes {
    public static final IElementType INCLUDE = new IElementType("INCLUDE", FrogletProjectLanguage.INSTANCE);
    public static final IElementType FEATURE = new IElementType("FEATURE", FrogletProjectLanguage.INSTANCE);
    public static final IElementType STARTUP = new IElementType("STARTUP", FrogletProjectLanguage.INSTANCE);
    public static final IElementType ROOT = new IElementType("ROOT", FrogletProjectLanguage.INSTANCE);
    public static final IElementType FUNCTION = new IElementType("FUNCTION", FrogletProjectLanguage.INSTANCE);
    public static final IElementType EVENT = new IElementType("EVENT", FrogletProjectLanguage.INSTANCE);
    public static final IElementType AS = new IElementType("AS", FrogletProjectLanguage.INSTANCE);
    public static final IElementType PERMISSION = new IElementType("PERMISSION", FrogletProjectLanguage.INSTANCE);
    public static final IElementType IDENTIFIER = new IElementType("IDENTIFIER", FrogletProjectLanguage.INSTANCE);
    public static final IElementType COMMENT = new IElementType("COMMENT", FrogletProjectLanguage.INSTANCE);
    public static final IElementType DOT = new IElementType("DOT", FrogletProjectLanguage.INSTANCE);
    public static final IElementType PATH_SEPARATOR = new IElementType("PATH_SEPARATOR", FrogletProjectLanguage.INSTANCE);
    public static final IElementType SEMICOLON = new IElementType("SEMICOLON", FrogletProjectLanguage.INSTANCE);

    private FrogletProjectTokenTypes() {
    }
}
