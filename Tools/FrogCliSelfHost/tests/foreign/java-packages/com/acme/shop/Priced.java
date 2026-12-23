package com.acme.shop;

/** What has a price. */
public interface Priced {
    int cost();
    Priced reduced(int percent);
    boolean dearerThan(Priced other);
}
