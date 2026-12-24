package com.acme.tax;

/** A tax. */
public enum Rate {
    /** None. */
    NONE(0),
    BOOKS(5),
    REST(20);

    private final int percent;
    Rate(int percent) { this.percent = percent; }
    public int added(int price) { return price + price * percent / 100; }
}
