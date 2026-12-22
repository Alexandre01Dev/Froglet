package dev.froglet.rt;

/** A length with its unit, {@code 4px}. */
public final class Length implements Named, Same {
    public final double value;
    /** px, em, rem, vw, vh, %, fr. */
    public final int unit;

    public Length(double value, int unit) {
        this.value = value;
        this.unit = unit;
    }

    static String unitText(int unit) {
        return new String[] {"px", "em", "rem", "vw", "vh", "%", "fr"}[unit];
    }

    private static Length checked(double value, int unit) {
        if (value - value != 0) {
            throw Rt.fail("FLET2003", "Length arithmetic overflow.");
        }
        return new Length(value, unit);
    }

    static Object arithmetic(String operator, Object a, Object b) {
        boolean isSum = operator.equals("+") || operator.equals("-");
        if (a instanceof Length && b instanceof Length && isSum) {
            Length left = (Length) a;
            Length right = (Length) b;
            if (left.unit != right.unit) {
                throw Rt.fail("FLET2001", "Length arithmetic requires matching units, found '" + unitText(left.unit) + "' and '"
                    + unitText(right.unit) + "'.");
            }
            return checked(operator.equals("+") ? left.value + right.value : left.value - right.value, left.unit);
        }
        if (a instanceof Length && Rt.isNumber(b) && operator.equals("*")) {
            return checked(((Length) a).value * Rt.number(b), ((Length) a).unit);
        }
        if (a instanceof Length && Rt.isNumber(b) && operator.equals("/")) {
            return checked(Rt.div(((Length) a).value, Rt.number(b)), ((Length) a).unit);
        }
        if (b instanceof Length && Rt.isNumber(a) && operator.equals("*")) {
            return checked(Rt.number(a) * ((Length) b).value, ((Length) b).unit);
        }
        throw Rt.fail("FLET2001", "Operator '" + operator + "' is not defined for '" + Rt.typeName(a) + "' and '"
            + Rt.typeName(b) + "'.");
    }

    @Override
    public String typeName() {
        return "Length";
    }

    @Override
    public boolean same(Object other) {
        return other instanceof Length && ((Length) other).unit == unit && Rt.equal(((Length) other).value, value);
    }

    @Override
    public int sameHash() {
        return unit;
    }

    @Override
    public String toString() {
        return Text.str(value) + unitText(unit);
    }
}
