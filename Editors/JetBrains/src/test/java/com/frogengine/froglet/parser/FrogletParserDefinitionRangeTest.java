package com.frogengine.froglet.parser;

import com.frogengine.froglet.psi.FrogletElementTypes;
import com.frogengine.froglet.psi.FrogletForBinding;
import com.frogengine.froglet.psi.FrogletForStatement;
import com.frogengine.froglet.psi.FrogletRangeExpression;
import com.frogengine.froglet.psi.FrogletSliceExpression;
import com.frogengine.froglet.psi.FrogletBreakStatement;
import com.frogengine.froglet.psi.FrogletContinueStatement;
import com.frogengine.froglet.psi.FrogletSuperExpression;
import com.intellij.psi.impl.source.tree.CompositeElement;
import org.junit.Test;

import static org.junit.Assert.assertTrue;

public final class FrogletParserDefinitionRangeTest {
    @Test
    public void createsDedicatedForAndRangePsiElements() {
        FrogletParserDefinition definition = new FrogletParserDefinition();

        assertTrue(definition.createElement(new CompositeElement(FrogletElementTypes.FOR_STATEMENT))
            instanceof FrogletForStatement);
        assertTrue(definition.createElement(new CompositeElement(FrogletElementTypes.FOR_BINDING))
            instanceof FrogletForBinding);
        assertTrue(definition.createElement(new CompositeElement(FrogletElementTypes.RANGE_EXPRESSION))
            instanceof FrogletRangeExpression);
        assertTrue(definition.createElement(new CompositeElement(FrogletElementTypes.SLICE_EXPRESSION))
            instanceof FrogletSliceExpression);
        assertTrue(definition.createElement(new CompositeElement(FrogletElementTypes.BREAK_STATEMENT))
            instanceof FrogletBreakStatement);
        assertTrue(definition.createElement(new CompositeElement(FrogletElementTypes.CONTINUE_STATEMENT))
            instanceof FrogletContinueStatement);
        assertTrue(definition.createElement(new CompositeElement(FrogletElementTypes.SUPER_EXPRESSION))
            instanceof FrogletSuperExpression);
    }
}
