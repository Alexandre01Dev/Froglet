/* persistent-map, idiomatic: a persistent hash array mapped trie of int64_t keys and values — each node a bitmap
   and a packed array of entries and children — with reference-counted nodes and path copying on `set` and
   `remove`, the key hashed by MurmurHash3's finaliser. */
#include "froglet-rt.h"

typedef struct Node Node;

typedef struct Slot {
    /* A child when `child` is not NULL, else a key and its value. */
    Node *child;
    int64_t key;
    int64_t value;
} Slot;

struct Node {
    int32_t references;
    uint32_t bitmap;
    int32_t count;
    Slot slots[];
};

static uint32_t hash_of(int64_t key) {
    uint64_t hash = (uint64_t)key;
    hash ^= hash >> 33;
    hash *= 0xff51afd7ed558ccdull;
    hash ^= hash >> 33;
    return (uint32_t)hash;
}

static Node *node_new(int32_t count) {
    Node *node = (Node *)malloc(sizeof(Node) + (size_t)count * sizeof(Slot));
    node->references = 1;
    node->bitmap = 0;
    node->count = count;
    return node;
}

static void node_release(Node *node) {
    if (node == NULL || --node->references > 0)
        return;
    for (int32_t index = 0; index < node->count; index++)
        node_release(node->slots[index].child);
    free(node);
}

/* A copy with room for `extra` more slots (or one fewer when negative), children retained. */
static Node *node_copy(const Node *node, int32_t extra) {
    Node *copy = node_new(node->count + extra);
    copy->bitmap = node->bitmap;
    int32_t kept = extra < 0 ? node->count + extra : node->count;
    memcpy(copy->slots, node->slots, (size_t)kept * sizeof(Slot));
    for (int32_t index = 0; index < kept; index++)
        if (copy->slots[index].child != NULL)
            copy->slots[index].child->references++;
    return copy;
}

static int32_t position_of(uint32_t bitmap, uint32_t bit) { return __builtin_popcount(bitmap & (bit - 1)); }

static Node *pair(int64_t key1, int64_t value1, uint32_t hash1, int64_t key2, int64_t value2, uint32_t hash2,
        int shift) {
    uint32_t bit1 = 1u << ((hash1 >> shift) & 31);
    uint32_t bit2 = 1u << ((hash2 >> shift) & 31);
    if (bit1 == bit2) {
        Node *node = node_new(1);
        node->bitmap = bit1;
        node->slots[0] = (Slot){ pair(key1, value1, hash1, key2, value2, hash2, shift + 5), 0, 0 };
        return node;
    }
    Node *node = node_new(2);
    node->bitmap = bit1 | bit2;
    Slot first = { NULL, key1, value1 };
    Slot second = { NULL, key2, value2 };
    node->slots[0] = bit1 < bit2 ? first : second;
    node->slots[1] = bit1 < bit2 ? second : first;
    return node;
}

static Node *set(const Node *node, int64_t key, int64_t value, uint32_t hash, int shift) {
    uint32_t bit = 1u << ((hash >> shift) & 31);
    int32_t position = position_of(node->bitmap, bit);
    if (!(node->bitmap & bit)) {
        Node *copy = node_new(node->count + 1);
        copy->bitmap = node->bitmap | bit;
        memcpy(copy->slots, node->slots, (size_t)position * sizeof(Slot));
        memcpy(copy->slots + position + 1, node->slots + position, (size_t)(node->count - position) * sizeof(Slot));
        copy->slots[position] = (Slot){ NULL, key, value };
        for (int32_t index = 0; index < copy->count; index++)
            if (index != position && copy->slots[index].child != NULL)
                copy->slots[index].child->references++;
        return copy;
    }
    Node *copy = node_copy(node, 0);
    Slot *slot = &copy->slots[position];
    if (slot->child != NULL) {
        Node *replaced = set(slot->child, key, value, hash, shift + 5);
        node_release(slot->child);
        slot->child = replaced;
    } else if (slot->key == key) {
        slot->value = value;
    } else {
        *slot = (Slot){ pair(slot->key, slot->value, hash_of(slot->key), key, value, hash, shift + 5), 0, 0 };
    }
    return copy;
}

static const Slot *find(const Node *node, int64_t key) {
    uint32_t hash = hash_of(key);
    for (int shift = 0; node != NULL; shift += 5) {
        uint32_t bit = 1u << ((hash >> shift) & 31);
        if (!(node->bitmap & bit))
            return NULL;
        const Slot *slot = &node->slots[position_of(node->bitmap, bit)];
        if (slot->child == NULL)
            return slot->key == key ? slot : NULL;
        node = slot->child;
    }
    return NULL;
}

/* The node without the key, or the same node retained when the key is absent; NULL when it empties. */
static Node *erase(Node *node, int64_t key, uint32_t hash, int shift, int *removed) {
    uint32_t bit = 1u << ((hash >> shift) & 31);
    if (!(node->bitmap & bit)) {
        node->references++;
        return node;
    }
    int32_t position = position_of(node->bitmap, bit);
    const Slot *slot = &node->slots[position];
    if (slot->child != NULL) {
        Node *child = erase(slot->child, key, hash, shift + 5, removed);
        if (!*removed) {
            node_release(child);
            node->references++;
            return node;
        }
        Node *copy = node_copy(node, 0);
        node_release(copy->slots[position].child);
        if (child == NULL) {
            copy->bitmap &= ~bit;
            memmove(copy->slots + position, copy->slots + position + 1, (size_t)(copy->count - position - 1) * sizeof(Slot));
            copy->count--;
        } else {
            copy->slots[position].child = child;
        }
        return copy;
    }
    if (slot->key != key) {
        node->references++;
        return node;
    }
    *removed = 1;
    if (node->count == 1)
        return NULL;
    Node *copy = node_new(node->count - 1);
    copy->bitmap = node->bitmap & ~bit;
    memcpy(copy->slots, node->slots, (size_t)position * sizeof(Slot));
    memcpy(copy->slots + position, node->slots + position + 1, (size_t)(node->count - position - 1) * sizeof(Slot));
    for (int32_t index = 0; index < copy->count; index++)
        if (copy->slots[index].child != NULL)
            copy->slots[index].child->references++;
    return copy;
}

typedef struct Map {
    Node *root;
    int64_t count;
} Map;

static Map map_set(Map map, int64_t key, int64_t value) {
    if (map.root == NULL) {
        Node *root = node_new(1);
        root->bitmap = 1u << (hash_of(key) & 31);
        root->slots[0] = (Slot){ NULL, key, value };
        return (Map){ root, 1 };
    }
    int64_t count = map.count + (find(map.root, key) == NULL ? 1 : 0);
    return (Map){ set(map.root, key, value, hash_of(key), 0), count };
}

static Map map_remove(Map map, int64_t key) {
    if (map.root == NULL)
        return map;
    int removed = 0;
    Node *root = erase(map.root, key, hash_of(key), 0, &removed);
    return (Map){ root, map.count - removed };
}

int64_t hand_written_kernel(int64_t iterations, FrogletStatus *status) {
    Map current = { NULL, 0 };
    Map saved = current;
    int64_t checksum = 0;
    for (int64_t index = 0; index < iterations; index++) {
        int64_t key = froglet_rem_i64(froglet_mul_i64(index, 7919, status), 2048, status);
        Map next = map_set(current, key, index);
        node_release(current.root);
        current = next;
        const Slot *read = find(current.root, froglet_rem_i64(froglet_mul_i64(index, 31, status), 2048, status));
        checksum = froglet_add_i64(checksum, read != NULL ? read->value : 0, status);
        const Slot *old = find(saved.root, key);
        checksum = froglet_add_i64(checksum, old != NULL ? old->value : 0, status);
        if (froglet_rem_i64(index, 4, status) == 0) {
            next = map_remove(current, froglet_rem_i64(froglet_mul_i64(index, 13, status), 2048, status));
            if (next.root != current.root || next.count != current.count) {
                node_release(current.root);
                current = next;
            } else {
                node_release(next.root);
            }
        }
        if (froglet_rem_i64(index, 64, status) == 0) {
            node_release(saved.root);
            saved = current;
            if (saved.root != NULL)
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
