package com.acme.shop;

/** Has an interface that another file declares, and answers with it. */
public class Book implements Priced {
    private final String title;
    private final int cost;
    public Book(String title, int cost) { this.title = title; this.cost = cost; }
    @Override public int cost() { return cost; }
    @Override public Priced reduced(int percent) { return new Book(title, cost - cost * percent / 100); }
    @Override public boolean dearerThan(Priced other) { return cost > other.cost(); }
    @Override public String toString() { return title + " at " + cost; }
}
