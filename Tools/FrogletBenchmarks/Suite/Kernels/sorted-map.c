/* sorted-map, idiomatic: a treap of int64_t keys and values — a binary search tree kept balanced by random
   priorities — with insertion, lookup, floor and removal by rotation, and an in-order walk. */
#include "froglet-rt.h"

typedef struct Node {
    int64_t key;
    int64_t value;
    uint32_t priority;
    struct Node *left;
    struct Node *right;
} Node;

static uint32_t next_priority(uint32_t *state) {
    *state ^= *state << 13;
    *state ^= *state >> 17;
    *state ^= *state << 5;
    return *state;
}

static Node *rotate_right(Node *node) {
    Node *left = node->left;
    node->left = left->right;
    left->right = node;
    return left;
}

static Node *rotate_left(Node *node) {
    Node *right = node->right;
    node->right = right->left;
    right->left = node;
    return right;
}

static Node *put(Node *node, int64_t key, int64_t value, uint32_t *state) {
    if (node == NULL) {
        Node *created = (Node *)malloc(sizeof(Node));
        *created = (Node){ key, value, next_priority(state), NULL, NULL };
        return created;
    }
    if (key == node->key) {
        node->value = value;
    } else if (key < node->key) {
        node->left = put(node->left, key, value, state);
        if (node->left->priority > node->priority)
            node = rotate_right(node);
    } else {
        node->right = put(node->right, key, value, state);
        if (node->right->priority > node->priority)
            node = rotate_left(node);
    }
    return node;
}

static Node *erase(Node *node, int64_t key) {
    if (node == NULL)
        return NULL;
    if (key < node->key) {
        node->left = erase(node->left, key);
    } else if (key > node->key) {
        node->right = erase(node->right, key);
    } else if (node->left == NULL || node->right == NULL) {
        Node *child = node->left != NULL ? node->left : node->right;
        free(node);
        return child;
    } else if (node->left->priority > node->right->priority) {
        node = rotate_right(node);
        node->right = erase(node->right, key);
    } else {
        node = rotate_left(node);
        node->left = erase(node->left, key);
    }
    return node;
}

static const Node *find(const Node *node, int64_t key) {
    while (node != NULL && node->key != key)
        node = key < node->key ? node->left : node->right;
    return node;
}

static const Node *floor_of(const Node *node, int64_t key) {
    const Node *best = NULL;
    while (node != NULL) {
        if (node->key == key)
            return node;
        if (node->key < key) {
            best = node;
            node = node->right;
        } else {
            node = node->left;
        }
    }
    return best;
}

static int64_t walk(Node *node, int64_t checksum, FrogletStatus *status) {
    if (node == NULL)
        return checksum;
    checksum = walk(node->left, checksum, status);
    checksum = froglet_add_i64(checksum, froglet_mul_i64(node->key, node->value, status), status);
    checksum = walk(node->right, checksum, status);
    free(node);
    return checksum;
}

int64_t hand_written_kernel(int64_t iterations, FrogletStatus *status) {
    Node *scores = NULL;
    uint32_t state = 2463534242u;
    int64_t checksum = 0;
    for (int64_t index = 0; index < iterations; index++) {
        int64_t key = froglet_rem_i64(froglet_mul_i64(index, 7919, status), 4096, status);
        scores = put(scores, key, index, &state);
        const Node *read = find(scores, froglet_rem_i64(froglet_mul_i64(index, 31, status), 4096, status));
        checksum = froglet_add_i64(checksum, read != NULL ? read->value : 0, status);
        const Node *below = floor_of(scores, froglet_rem_i64(froglet_mul_i64(index, 13, status), 4096, status));
        checksum = froglet_add_i64(checksum, below != NULL ? below->key : -1, status);
        if (froglet_rem_i64(index, 3, status) == 0)
            scores = erase(scores, froglet_rem_i64(froglet_mul_i64(index, 17, status), 4096, status));
        if (froglet_failed(status))
            break;
    }
    checksum = walk(scores, checksum, status);
    return froglet_failed(status) ? 0 : checksum;
}
