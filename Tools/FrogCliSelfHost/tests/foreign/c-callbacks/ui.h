// What calls the program back: some have no `void *` to give back to it, some say NULL when they are done.
#ifndef UI_H
#define UI_H
typedef struct Event {
    int kind;
    double x;
} Event;
typedef struct Node Node;

/// `pressed` is called for each key from now on. Up to 100 functions.
void on_key(void (*pressed)(int key));
void press(int key);

void each(int count, void (*visit)(int k));
void sort_numbers(int *values, int count, int (*compare)(int left, int right));

/// Calls `event` for each event, then with NULL.
void each_event(int count, void (*event)(const Event *event, void *user), void *user);
/// Calls `visit` for each node, then with NULL.
void each_node(int count, void (*visit)(Node *node, void *user), void *user);
/// Never gives NULL.
void each_sure(int count, void (*event)(const Event *_Nonnull event, void *user), void *user);
int node_value(const Node *node);

/// Asks `stop` until it answers something else than 0: how many times it did.
int work_until(int (*stop)(int turn, void *user), void *user);
#endif
