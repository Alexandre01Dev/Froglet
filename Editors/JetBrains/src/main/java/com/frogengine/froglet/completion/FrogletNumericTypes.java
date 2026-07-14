package com.frogengine.froglet.completion;

import org.jetbrains.annotations.Nullable;

import java.math.BigDecimal;
import java.math.BigInteger;
import java.util.Map;

/** Shared editor-side mirror of Froglet's concrete numeric type rules. */
public final class FrogletNumericTypes {
    private static final Map<String, NumericType> TYPES = Map.ofEntries(
        Map.entry("Int", new NumericType("Int64", 64, true, true)),
        Map.entry("Int8", new NumericType("Int8", 8, true, true)),
        Map.entry("Int16", new NumericType("Int16", 16, true, true)),
        Map.entry("Int32", new NumericType("Int32", 32, true, true)),
        Map.entry("Int64", new NumericType("Int64", 64, true, true)),
        Map.entry("Byte", new NumericType("UInt8", 8, true, false)),
        Map.entry("UInt8", new NumericType("UInt8", 8, true, false)),
        Map.entry("UInt16", new NumericType("UInt16", 16, true, false)),
        Map.entry("UInt32", new NumericType("UInt32", 32, true, false)),
        Map.entry("UInt64", new NumericType("UInt64", 64, true, false)),
        Map.entry("Float", new NumericType("Float64", 64, false, true)),
        Map.entry("Float32", new NumericType("Float32", 32, false, true)),
        Map.entry("Float64", new NumericType("Float64", 64, false, true))
    );

    private FrogletNumericTypes() {
    }

    public static boolean isNumeric(String typeName) {
        return typeName.equals("Number") || TYPES.containsKey(typeName);
    }

    public static boolean isInteger(String typeName) {
        NumericType type = TYPES.get(typeName);
        return type != null && type.integer();
    }

    public static boolean isUnsignedInteger(String typeName) {
        NumericType type = TYPES.get(typeName);
        return type != null && type.integer() && !type.signed();
    }

    public static boolean isAssignable(String source, String target) {
        if (source.equals("Any") || target.equals("Any") || source.equals(target)) return true;
        if (target.equals("Number")) return isNumeric(source);
        NumericType sourceType = TYPES.get(source);
        NumericType targetType = TYPES.get(target);
        if (sourceType != null && targetType != null) {
            return !targetType.integer() || sourceType.integer();
        }
        return target.equals("Void") && source.equals("Null");
    }

    /** Returns the source-facing arithmetic result type, or null for non-numeric operands. */
    public static @Nullable String promote(String leftName, String rightName) {
        if (!isNumeric(leftName) || !isNumeric(rightName)) return null;
        if (leftName.equals("Number") || rightName.equals("Number")) return "Number";
        NumericType left = TYPES.get(leftName);
        NumericType right = TYPES.get(rightName);
        String canonical;
        if (!left.integer() || !right.integer()) {
            int floatWidth = Math.max(left.integer() ? 0 : left.bits(), right.integer() ? 0 : right.bits());
            int integerWidth = Math.max(left.integer() ? left.bits() : 0, right.integer() ? right.bits() : 0);
            canonical = floatWidth == 64 || integerWidth > 32 ? "Float64" : "Float32";
        } else {
            int width = Math.max(32, Math.max(left.bits(), right.bits()));
            if (left.signed() == right.signed()) {
                canonical = integerName(width, left.signed());
            } else {
                NumericType signed = left.signed() ? left : right;
                NumericType unsigned = left.signed() ? right : left;
                int signedWidth = Math.max(32, signed.bits());
                if (signedWidth <= unsigned.bits()) signedWidth = unsigned.bits() < 64 ? 64 : 0;
                canonical = integerName(signedWidth, true);
            }
        }
        if (canonical == null) return "Number";
        if (canonical.equals("Int64") && (leftName.equals("Int") || rightName.equals("Int"))) return "Int";
        if (canonical.equals("Float64") && (leftName.equals("Float") || rightName.equals("Float"))) return "Float";
        return canonical;
    }

    public static boolean literalFits(String literalText, String targetType) {
        NumericType type = TYPES.get(targetType);
        if (type == null) return true;
        try {
            if (type.integer()) {
                BigInteger value = new BigInteger(literalText);
                BigInteger minimum = type.signed()
                    ? BigInteger.ONE.shiftLeft(type.bits() - 1).negate()
                    : BigInteger.ZERO;
                BigInteger maximum = type.signed()
                    ? BigInteger.ONE.shiftLeft(type.bits() - 1).subtract(BigInteger.ONE)
                    : BigInteger.ONE.shiftLeft(type.bits()).subtract(BigInteger.ONE);
                return value.compareTo(minimum) >= 0 && value.compareTo(maximum) <= 0;
            }
            BigDecimal value = new BigDecimal(literalText);
            if (type.bits() == 64) return true;
            return value.abs().compareTo(new BigDecimal(Float.toString(Float.MAX_VALUE))) <= 0;
        } catch (NumberFormatException ignored) {
            return true;
        }
    }

    public static String rangeDescription(String typeName) {
        NumericType type = TYPES.get(typeName);
        if (type == null) return "the supported numeric range";
        if (!type.integer()) return "the finite " + type.bits() + "-bit floating-point range";
        BigInteger minimum = type.signed()
            ? BigInteger.ONE.shiftLeft(type.bits() - 1).negate()
            : BigInteger.ZERO;
        BigInteger maximum = type.signed()
            ? BigInteger.ONE.shiftLeft(type.bits() - 1).subtract(BigInteger.ONE)
            : BigInteger.ONE.shiftLeft(type.bits()).subtract(BigInteger.ONE);
        return minimum + " to " + maximum;
    }

    private static @Nullable String integerName(int bits, boolean signed) {
        if (bits == 32) return signed ? "Int32" : "UInt32";
        if (bits == 64) return signed ? "Int64" : "UInt64";
        return null;
    }

    private record NumericType(String canonical, int bits, boolean integer, boolean signed) {
    }
}
