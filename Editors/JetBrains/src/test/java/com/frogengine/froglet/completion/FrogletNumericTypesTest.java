package com.frogengine.froglet.completion;

import org.junit.Test;

import static org.junit.Assert.assertEquals;
import static org.junit.Assert.assertFalse;
import static org.junit.Assert.assertTrue;

public final class FrogletNumericTypesTest {
    @Test
    public void mirrorsAliasesAndNumericAssignmentCompatibility() {
        assertTrue(FrogletNumericTypes.isInteger("Int"));
        assertTrue(FrogletNumericTypes.isUnsignedInteger("Byte"));
        assertTrue(FrogletNumericTypes.isAssignable("Int8", "UInt64"));
        assertTrue(FrogletNumericTypes.isAssignable("UInt32", "Float32"));
        assertFalse(FrogletNumericTypes.isAssignable("Float32", "Int64"));
        assertFalse(FrogletNumericTypes.isAssignable("Float64", "UInt8"));
    }

    @Test
    public void promotesWithMinimumThirtyTwoBitAndSafeMixedSignedRules() {
        assertEquals("Int32", FrogletNumericTypes.promote("Int8", "Int16"));
        assertEquals("UInt32", FrogletNumericTypes.promote("UInt8", "UInt16"));
        assertEquals("Int64", FrogletNumericTypes.promote("Int32", "UInt32"));
        assertEquals("Float32", FrogletNumericTypes.promote("Float32", "Int32"));
        assertEquals("Float64", FrogletNumericTypes.promote("Float32", "Int64"));
        assertEquals("Number", FrogletNumericTypes.promote("Int64", "UInt64"));
    }

    @Test
    public void checksLiteralRangesWithoutLosingUInt64Precision() {
        assertTrue(FrogletNumericTypes.literalFits("255", "UInt8"));
        assertFalse(FrogletNumericTypes.literalFits("256", "UInt8"));
        assertFalse(FrogletNumericTypes.literalFits("-129", "Int8"));
        assertTrue(FrogletNumericTypes.literalFits("18446744073709551615", "UInt64"));
        assertFalse(FrogletNumericTypes.literalFits("18446744073709551616", "UInt64"));
    }
}
