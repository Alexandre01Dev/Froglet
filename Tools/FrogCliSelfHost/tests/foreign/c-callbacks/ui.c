#include "ui.h"
#include <stddef.h>

struct Node {
    int value;
};

static void (*keys[100])(int);
static int key_count;

void on_key(void (*pressed)(int key)) {
    if (key_count < 100) keys[key_count++] = pressed;
}

void press(int key) {
    for (int k = 0; k < key_count; k++) keys[k](key);
}

void each(int count, void (*visit)(int k)) {
    for (int k = 0; k < count; k++) visit(k);
}

void sort_numbers(int *values, int count, int (*compare)(int left, int right)) {
    for (int k = 1; k < count; k++)
        for (int j = k; j > 0 && compare(values[j - 1], values[j]) > 0; j--) {
            int other = values[j];
            values[j] = values[j - 1];
            values[j - 1] = other;
        }
}

void each_event(int count, void (*event)(const Event *event, void *user), void *user) {
    for (int k = 0; k < count; k++) {
        Event now = { k, k * 0.5 };
        event(&now, user);
    }
    event(NULL, user);
}

void each_node(int count, void (*visit)(Node *node, void *user), void *user) {
    for (int k = 0; k < count; k++) {
        Node now = { k * 10 };
        visit(&now, user);
    }
    visit(NULL, user);
}

void each_sure(int count, void (*event)(const Event *_Nonnull event, void *user), void *user) {
    for (int k = 0; k < count; k++) {
        Event now = { k, k * 0.5 };
        event(&now, user);
    }
}

int node_value(const Node *node) {
    return node->value;
}

int work_until(int (*stop)(int turn, void *user), void *user) {
    int turn = 0;
    while (!stop(turn, user)) turn++;
    return turn;
}
