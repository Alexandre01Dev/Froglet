package com.frogengine.froglet.psi;

import com.intellij.psi.tree.IElementType;

public final class FrogletElementTypes {
    public static final IElementType BLOCK = new FrogletElementType("BLOCK");
    public static final IElementType TYPE_REFERENCE = new FrogletElementType("TYPE_REFERENCE");
    public static final IElementType FUNCTION_DECLARATION = new FrogletElementType("FUNCTION_DECLARATION");
    public static final IElementType IMPORT_DECLARATION = new FrogletElementType("IMPORT_DECLARATION");
    public static final IElementType INCLUDE_DECLARATION = new FrogletElementType("INCLUDE_DECLARATION");
    public static final IElementType USE_DECLARATION = new FrogletElementType("USE_DECLARATION");
    public static final IElementType ANNOTATION = new FrogletElementType("ANNOTATION");
    public static final IElementType EXCLUDE_DECLARATION = new FrogletElementType("EXCLUDE_DECLARATION");
    public static final IElementType EXPORT_DECLARATION = new FrogletElementType("EXPORT_DECLARATION");
    public static final IElementType CLASS_DECLARATION = new FrogletElementType("CLASS_DECLARATION");
    public static final IElementType STRUCT_DECLARATION = new FrogletElementType("STRUCT_DECLARATION");
    public static final IElementType INTERFACE_DECLARATION = new FrogletElementType("INTERFACE_DECLARATION");
    public static final IElementType FIELD_DECLARATION = new FrogletElementType("FIELD_DECLARATION");
    public static final IElementType VARIABLE_DECLARATION = new FrogletElementType("VARIABLE_DECLARATION");
    public static final IElementType CONSTRUCTOR_DECLARATION = new FrogletElementType("CONSTRUCTOR_DECLARATION");
    public static final IElementType LIST_EXPRESSION = new FrogletElementType("LIST_EXPRESSION");
    public static final IElementType MAP_EXPRESSION = new FrogletElementType("MAP_EXPRESSION");
    public static final IElementType MAP_ENTRY = new FrogletElementType("MAP_ENTRY");
    public static final IElementType INDEX_EXPRESSION = new FrogletElementType("INDEX_EXPRESSION");
    public static final IElementType SLICE_EXPRESSION = new FrogletElementType("SLICE_EXPRESSION");
    public static final IElementType INDEX_ASSIGNMENT = new FrogletElementType("INDEX_ASSIGNMENT");
    public static final IElementType FOR_STATEMENT = new FrogletElementType("FOR_STATEMENT");
    public static final IElementType FOR_BINDING = new FrogletElementType("FOR_BINDING");
    public static final IElementType RANGE_EXPRESSION = new FrogletElementType("RANGE_EXPRESSION");
    public static final IElementType RANGE_STEP_KEYWORD = new FrogletElementType("RANGE_STEP_KEYWORD");
    public static final IElementType BREAK_STATEMENT = new FrogletElementType("BREAK_STATEMENT");
    public static final IElementType CONTINUE_STATEMENT = new FrogletElementType("CONTINUE_STATEMENT");
    public static final IElementType DEFER_STATEMENT = new FrogletElementType("DEFER_STATEMENT");
    public static final IElementType USING_STATEMENT = new FrogletElementType("USING_STATEMENT");
    public static final IElementType THROW_STATEMENT = new FrogletElementType("THROW_STATEMENT");
    public static final IElementType TRY_STATEMENT = new FrogletElementType("TRY_STATEMENT");
    public static final IElementType CATCH_CLAUSE = new FrogletElementType("CATCH_CLAUSE");
    public static final IElementType FINALLY_CLAUSE = new FrogletElementType("FINALLY_CLAUSE");
    public static final IElementType PARAMETER = new FrogletElementType("PARAMETER");
    public static final IElementType REFERENCE_EXPRESSION = new FrogletElementType("REFERENCE_EXPRESSION");
    public static final IElementType SUPER_EXPRESSION = new FrogletElementType("SUPER_EXPRESSION");
    public static final IElementType EVENT_DECLARATION = new FrogletElementType("EVENT_DECLARATION");
    public static final IElementType EMIT_STATEMENT = new FrogletElementType("EMIT_STATEMENT");
    public static final IElementType INTERFACE_MODULE = new FrogletElementType("INTERFACE_MODULE");
    public static final IElementType NATIVE_FUNCTION = new FrogletElementType("NATIVE_FUNCTION");
    public static final IElementType NATIVE_CONSTRUCTOR = new FrogletElementType("NATIVE_CONSTRUCTOR");
    public static final IElementType NATIVE_TYPE = new FrogletElementType("NATIVE_TYPE");
    public static final IElementType NATIVE_PROPERTY = new FrogletElementType("NATIVE_PROPERTY");
    public static final IElementType NATIVE_EVENT = new FrogletElementType("NATIVE_EVENT");

    private FrogletElementTypes() {
    }
}
