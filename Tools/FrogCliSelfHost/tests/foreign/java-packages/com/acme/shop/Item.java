package com.acme.shop;

/** Something to sell. */
public record Item(String name, int price) {
    public Item {
        if (price < 0) throw new IllegalArgumentException(name + " costs " + price);
    }
    public Item reduced(int percent) { return new Item(name, price - price * percent / 100); }
}
