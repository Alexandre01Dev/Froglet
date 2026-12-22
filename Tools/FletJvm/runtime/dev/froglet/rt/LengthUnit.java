package dev.froglet.rt;

/** The unit of a Length, as a value of its own. */
public final class LengthUnit implements Named, Same {
    final int unit;

    public LengthUnit(int unit) {
        this.unit = unit;
    }

    @Override
    public String typeName() {
        return "LengthUnit";
    }

    @Override
    public boolean same(Object other) {
        return other instanceof LengthUnit && ((LengthUnit) other).unit == unit;
    }

    @Override
    public int sameHash() {
        return unit;
    }

    @Override
    public String toString() {
        return Length.unitText(unit);
    }
}
