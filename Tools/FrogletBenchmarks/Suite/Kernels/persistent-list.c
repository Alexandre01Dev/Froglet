/* persistent-list, idiomatic: a persistent 32-way trie of int64_t written for this size — three levels for 4 096
   elements — with reference-counted nodes, `set` copying the path to its element and sharing the rest, `add`
   copying the path to the new last element. */
#include "froglet-rt.h"

typedef struct Node {
    int32_t references;
    int32_t leaf;
    union {
        int64_t values[32];
        struct Node *children[32];
    } as;
} Node;

typedef struct Vector {
    Node *root;
    int64_t count;
} Vector;

static Node *node_new(int leaf) {
    Node *node = (Node *)calloc(1, sizeof(Node));
    node->references = 1;
    node->leaf = leaf;
    return node;
}

static void node_release(Node *node) {
    if (node == NULL || --node->references > 0)
        return;
    if (!node->leaf)
        for (int index = 0; index < 32; index++)
            node_release(node->as.children[index]);
    free(node);
}

static Node *node_copy(const Node *node) {
    Node *copy = (Node *)malloc(sizeof(Node));
    *copy = *node;
    copy->references = 1;
    if (!copy->leaf)
        for (int index = 0; index < 32; index++)
            if (copy->as.children[index] != NULL)
                copy->as.children[index]->references++;
    return copy;
}

/* Three levels: 32 * 32 * 32 positions, of which the kernel uses 4 096. */
static Node *assoc(const Node *node, int level, int64_t index, int64_t value) {
    Node *copy = node != NULL ? node_copy(node) : node_new(level == 0);
    if (level == 0) {
        copy->as.values[index & 31] = value;
        return copy;
    }
    int child = (int)((index >> (level * 5)) & 31);
    Node *replaced = assoc(copy->as.children[child], level - 1, index, value);
    node_release(copy->as.children[child]);
    copy->as.children[child] = replaced;
    return copy;
}

static int64_t lookup(const Node *node, int64_t index) {
    for (int level = 2; level > 0; level--)
        node = node->as.children[(index >> (level * 5)) & 31];
    return node->as.values[index & 31];
}

static Vector vector_set(Vector vector, int64_t index, int64_t value) {
    Vector result = { assoc(vector.root, 2, index, value), vector.count > index ? vector.count : index + 1 };
    return result;
}

int64_t hand_written_kernel(int64_t iterations, FrogletStatus *status) {
    Vector current = { NULL, 0 };
    for (int64_t index = 0; index < 4096; index++) {
        Vector grown = vector_set(current, index, index);
        node_release(current.root);
        current = grown;
    }
    Vector saved = current;
    saved.root->references++;
    int64_t checksum = 0;
    for (int64_t index = 0; index < iterations; index++) {
        int64_t position = froglet_rem_i64(froglet_mul_i64(index, 7919, status), 4096, status);
        Vector next = vector_set(current, position, index);
        node_release(current.root);
        current = next;
        int64_t read = lookup(current.root, froglet_rem_i64(froglet_mul_i64(index, 31, status), 4096, status));
        checksum = froglet_add_i64(checksum, froglet_add_i64(read, lookup(saved.root, position), status), status);
        if (froglet_rem_i64(index, 64, status) == 0) {
            node_release(saved.root);
            saved = current;
            saved.root->references++;
        }
        if (froglet_failed(status))
            break;
    }
    checksum = froglet_add_i64(checksum, current.count, status);
    node_release(saved.root);
    node_release(current.root);
    return froglet_failed(status) ? 0 : checksum;
}
