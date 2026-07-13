package com.frogengine.froglet.psi;

import com.intellij.openapi.util.TextRange;
import org.junit.Test;

import static org.junit.Assert.assertFalse;
import static org.junit.Assert.assertTrue;

public final class FrogletForStatementTest {
    @Test
    public void excludesHeaderOffsetsAndIncludesOnlyBodyOffsets() {
        String source = "var end = 3; for (end in 0..end) { print(end); }";
        TextRange body = new TextRange(source.indexOf('{'), source.lastIndexOf('}') + 1);

        assertFalse(FrogletForStatement.isBodyOffset(body, source.indexOf("0..end") + 3));
        assertTrue(FrogletForStatement.isBodyOffset(body, source.indexOf("print")));
        assertFalse(FrogletForStatement.isBodyOffset(body, body.getEndOffset()));
    }
}
