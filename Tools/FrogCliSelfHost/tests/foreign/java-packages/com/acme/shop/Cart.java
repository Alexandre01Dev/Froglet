package com.acme.shop;

import com.acme.tax.Rate;
import java.util.ArrayList;
import java.util.List;
import java.util.function.Consumer;

/** What someone buys. */
public class Cart {
    private final List<Item> items = new ArrayList<>();
    private Consumer<Item> watcher = item -> { };

    /** Adds one, and gives the cart back. */
    public Cart add(Item item) { items.add(item); watcher.accept(item); return this; }
    public void watch(Consumer<Item> watcher) { this.watcher = watcher; }
    public int total(Rate rate) { return rate.added(items.stream().mapToInt(Item::price).sum()); }
    public List<Item> items() { return items; }
    public static Cart of(Item... items) { Cart cart = new Cart(); for (Item item : items) cart.add(item); return cart; }
}
