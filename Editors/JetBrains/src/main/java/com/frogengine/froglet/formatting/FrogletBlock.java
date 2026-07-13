package com.frogengine.froglet.formatting;

import com.frogengine.froglet.psi.FrogletElementTypes;
import com.frogengine.froglet.psi.FrogletTokenTypes;
import com.intellij.formatting.Alignment;
import com.intellij.formatting.Block;
import com.intellij.formatting.ChildAttributes;
import com.intellij.formatting.Indent;
import com.intellij.formatting.Spacing;
import com.intellij.formatting.SpacingBuilder;
import com.intellij.formatting.Wrap;
import com.intellij.lang.ASTNode;
import com.intellij.psi.TokenType;
import com.intellij.psi.formatter.common.AbstractBlock;
import com.intellij.psi.tree.IElementType;
import org.jetbrains.annotations.NotNull;
import org.jetbrains.annotations.Nullable;

import java.util.ArrayList;
import java.util.List;

final class FrogletBlock extends AbstractBlock {
    private final SpacingBuilder spacingBuilder;
    private final Indent indent;

    FrogletBlock(
        @NotNull ASTNode node,
        @Nullable Wrap wrap,
        @Nullable Alignment alignment,
        @NotNull SpacingBuilder spacingBuilder,
        @Nullable Indent indent
    ) {
        super(node, wrap, alignment);
        this.spacingBuilder = spacingBuilder;
        this.indent = indent;
    }

    @Override
    protected List<Block> buildChildren() {
        List<Block> blocks = new ArrayList<>();
        ASTNode child = myNode.getFirstChildNode();
        IElementType openingType = child == null ? null : child.getElementType();
        boolean braces = openingType == FrogletTokenTypes.LEFT_BRACE;
        boolean parentheses = openingType == FrogletTokenTypes.LEFT_PARENTHESIS ||
            openingType == FrogletTokenTypes.LEFT_BRACKET;

        while (child != null) {
            IElementType childType = child.getElementType();
            if (child.getTextLength() > 0 && childType != TokenType.WHITE_SPACE &&
                childType != FrogletTokenTypes.NEW_LINE) {
                Indent childIndent = Indent.getNoneIndent();
                if (isContainer(myNode.getElementType()) && !isBoundary(childType)) {
                    childIndent = parentheses ? Indent.getContinuationIndent() : Indent.getNormalIndent();
                }
                blocks.add(new FrogletBlock(child, null, null, spacingBuilder, childIndent));
            }
            child = child.getTreeNext();
        }
        return blocks;
    }

    @Override
    public @Nullable Indent getIndent() {
        return indent;
    }

    @Override
    public @Nullable Spacing getSpacing(@Nullable Block child1, @NotNull Block child2) {
        return spacingBuilder.getSpacing(this, child1, child2);
    }

    @Override
    public @NotNull ChildAttributes getChildAttributes(int newChildIndex) {
        ASTNode first = myNode.getFirstChildNode();
        if (isContainer(myNode.getElementType()) && first != null) {
            if (first.getElementType() == FrogletTokenTypes.LEFT_PARENTHESIS ||
                first.getElementType() == FrogletTokenTypes.LEFT_BRACKET) {
                return new ChildAttributes(Indent.getContinuationIndent(), null);
            }
            return new ChildAttributes(Indent.getNormalIndent(), null);
        }
        return new ChildAttributes(Indent.getNoneIndent(), null);
    }

    @Override
    public boolean isLeaf() {
        return myNode.getFirstChildNode() == null;
    }

    private static boolean isBoundary(IElementType type) {
        return type == FrogletTokenTypes.LEFT_BRACE || type == FrogletTokenTypes.RIGHT_BRACE ||
            type == FrogletTokenTypes.LEFT_PARENTHESIS || type == FrogletTokenTypes.RIGHT_PARENTHESIS ||
            type == FrogletTokenTypes.LEFT_BRACKET || type == FrogletTokenTypes.RIGHT_BRACKET;
    }

    private static boolean isContainer(IElementType type) {
        return type == FrogletElementTypes.BLOCK || type == FrogletElementTypes.LIST_EXPRESSION ||
            type == FrogletElementTypes.MAP_EXPRESSION || type == FrogletElementTypes.SLICE_EXPRESSION;
    }
}
