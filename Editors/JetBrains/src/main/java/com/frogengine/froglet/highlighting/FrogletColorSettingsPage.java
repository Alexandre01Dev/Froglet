package com.frogengine.froglet.highlighting;

import com.intellij.openapi.editor.colors.TextAttributesKey;
import com.intellij.openapi.fileTypes.SyntaxHighlighter;
import com.intellij.openapi.options.colors.AttributesDescriptor;
import com.intellij.openapi.options.colors.ColorDescriptor;
import com.intellij.openapi.options.colors.ColorSettingsPage;
import org.jetbrains.annotations.NotNull;
import org.jetbrains.annotations.Nullable;

import javax.swing.Icon;
import java.util.Map;

public final class FrogletColorSettingsPage implements ColorSettingsPage {
    private static final AttributesDescriptor[] DESCRIPTORS = {
        new AttributesDescriptor("Keyword", FrogletSyntaxHighlighter.KEYWORD),
        new AttributesDescriptor("Boolean", FrogletSyntaxHighlighter.BOOLEAN),
        new AttributesDescriptor("Null", FrogletSyntaxHighlighter.NULL),
        new AttributesDescriptor("Type", FrogletSyntaxHighlighter.TYPE),
        new AttributesDescriptor("Number", FrogletSyntaxHighlighter.NUMBER),
        new AttributesDescriptor("String", FrogletSyntaxHighlighter.STRING),
        new AttributesDescriptor("Line comment", FrogletSyntaxHighlighter.LINE_COMMENT),
        new AttributesDescriptor("Block comment", FrogletSyntaxHighlighter.BLOCK_COMMENT),
        new AttributesDescriptor("Operator", FrogletSyntaxHighlighter.OPERATOR),
        new AttributesDescriptor("Braces", FrogletSyntaxHighlighter.BRACES),
        new AttributesDescriptor("Parentheses", FrogletSyntaxHighlighter.PARENTHESES),
        new AttributesDescriptor("Punctuation", FrogletSyntaxHighlighter.PUNCTUATION),
        new AttributesDescriptor("Bad character", FrogletSyntaxHighlighter.BAD_CHARACTER)
    };

    @Override
    public @Nullable Icon getIcon() {
        return null;
    }

    @Override
    public @NotNull SyntaxHighlighter getHighlighter() {
        return new FrogletSyntaxHighlighter();
    }

    @Override
    public @NotNull String getDemoText() {
        return """
            // Froglet syntax supported by the current compiler
            fun factorial(value: Int): Int {
                if (value <= 1) {
                    return 1;
                }

                return value * factorial(value - 1);
            }

            var result: Int = factorial(6);
            var missing: Null = null;
            print("factorial", result);
            """;
    }

    @Override
    public @Nullable Map<String, TextAttributesKey> getAdditionalHighlightingTagToDescriptorMap() {
        return null;
    }

    @Override
    public AttributesDescriptor @NotNull [] getAttributeDescriptors() {
        return DESCRIPTORS;
    }

    @Override
    public ColorDescriptor @NotNull [] getColorDescriptors() {
        return ColorDescriptor.EMPTY_ARRAY;
    }

    @Override
    public @NotNull String getDisplayName() {
        return "Froglet";
    }
}
