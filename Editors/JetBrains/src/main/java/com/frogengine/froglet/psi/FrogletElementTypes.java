package com.frogengine.froglet.psi;

import com.intellij.psi.tree.IElementType;

public final class FrogletElementTypes {
    public static final IElementType BLOCK = new FrogletElementType("BLOCK");
    public static final IElementType TYPE_REFERENCE = new FrogletElementType("TYPE_REFERENCE");
    public static final IElementType FUNCTION_DECLARATION = new FrogletElementType("FUNCTION_DECLARATION");
    public static final IElementType IMPORT_DECLARATION = new FrogletElementType("IMPORT_DECLARATION");
    public static final IElementType EXPORT_DECLARATION = new FrogletElementType("EXPORT_DECLARATION");
    public static final IElementType CLASS_DECLARATION = new FrogletElementType("CLASS_DECLARATION");
    public static final IElementType FIELD_DECLARATION = new FrogletElementType("FIELD_DECLARATION");

    private FrogletElementTypes() {
    }
}
