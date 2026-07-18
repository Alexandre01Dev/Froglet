package com.frogengine.froglet.completion;

import org.junit.Test;

import static org.junit.Assert.assertEquals;

public final class FrogletParameterInfoHandlerTest {
    @Test
    public void ignoresNestedStringAndCommentPunctuationForActiveParameter() {
        String source = "Player(\"last, first\", createPoint(1, 2), /* ), ignored */ value";

        FrogletParameterInfoHandler.CallSite call =
            FrogletParameterInfoHandler.findCall(source, source.length());

        assertEquals("Player", call.name());
        assertEquals(2, call.parameterIndex());
    }

    @Test
    public void selectsTheInnermostOpenCall() {
        String source = "Player(name, createPoint(1, 2";

        FrogletParameterInfoHandler.CallSite call =
            FrogletParameterInfoHandler.findCall(source, source.length());

        assertEquals("createPoint", call.name());
        assertEquals(1, call.parameterIndex());
    }

    @Test
    public void countsMultipleRefArgumentsAsIndependentParameters() {
        String source = "accumulateRefs(ref first, ref second";

        FrogletParameterInfoHandler.CallSite call =
            FrogletParameterInfoHandler.findCall(source, source.length());

        assertEquals("accumulateRefs", call.name());
        assertEquals(1, call.parameterIndex());
    }
}
