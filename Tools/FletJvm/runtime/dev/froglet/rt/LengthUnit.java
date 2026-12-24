package dev.froglet.rt;

/** The unit of a Length, as a value of its own. */
public final class LengthUnit extends Value {
    final int unit;

    public LengthUnit(int unit) {
        this.unit = unit;
    }

    @Override
    protected String $typeName() {
        return "LengthUnit";
    }

    @Override
    protected boolean $same(Object other) {
        return other instanceof LengthUnit && ((LengthUnit) other).unit == unit;
    }

    @Override
    protected int $hash() {
        return unit;
    }

    @Override
    public String toString() {
        return Length.unitText(unit);
    }
}
