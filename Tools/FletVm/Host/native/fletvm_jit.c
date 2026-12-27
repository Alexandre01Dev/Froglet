/*
 * FletVm's copy-and-patch JIT (Host/JitTier.flet): turns the scalar functions of a module into x86-64 machine code in
 * microseconds, by copying the machine code of precompiled stencils (fletvm_jit_stencils.h, written by
 * Host/jit/stencils.py from clang's output) and patching their holes.
 *
 * Unlike a plain copy-and-patch tier, values do not go through a stack in memory: each stencil is a preserve_none
 * function whose arguments are the registers (the "slots": 11 Int, 8 Float), so a value stays in its register from one
 * stencil to the next, and a stencil exists for each combination of registers it reads and writes. This file is the
 * compiler around them:
 *
 *   1. lowering: the stack code of a function, with the kind of every stack slot at every instruction (TierFlow's
 *      abstract run, sent by JitTier.flet), becomes a three-address code over virtual registers; the stack is kept
 *      symbolic inside a block, constants are folded, a comparison followed by JumpIfFalse becomes one branch;
 *   2. liveness and linear-scan register allocation over the slots, with hints that coalesce moves (a two-address
 *      operation's result takes its left operand's register when that one dies there, a call's arguments go to the
 *      argument registers, a result to the return register);
 *   3. selection: one stencil per operation in the common case (a constant operand picks the immediate or pool form,
 *      a division by a constant the multiply-by-magic form); values live across a call are saved in the frame and
 *      reloaded after it;
 *   4. stitching: the stencils are copied in order, a trailing jump to the next stencil is dropped, `jcc next; jmp X`
 *      becomes `j!cc X`, and the holes are patched (branch targets, immediates, the constant pool, callees).
 *
 * Semantics are the machine's (FletVirtualMachine.flet), as TierEmitter.flet's C has them: checked Int arithmetic,
 * a division or remainder by zero fails, two Ints compare as doubles, Float equality holds for two NaNs. A failure
 * (also a frame that does not fit the shadow stack) leaves through the bail stub, and the machine runs the call again.
 *
 * Frames live on a shadow stack of 1 MiB per thread, aligned on its size, whose first word holds the machine stack
 * pointer the entry trampoline returns to on a bail. A call costs the machine stack 16 bytes (return address, saved
 * frame register), and every frame is at least 64 bytes, so the machine stack needs at most 256 KiB.
 */
#if defined(_WIN32) && !defined(_CRT_SECURE_NO_WARNINGS)
#define _CRT_SECURE_NO_WARNINGS /* getenv */
#endif
#if defined(__APPLE__) && !defined(_DARWIN_C_SOURCE)
#define _DARWIN_C_SOURCE /* MAP_ANONYMOUS with _XOPEN_SOURCE */
#endif
#if !defined(_WIN32) && !defined(_XOPEN_SOURCE)
#define _XOPEN_SOURCE 700
#endif
#include <stddef.h>
#include <stdint.h>
#include <stdlib.h>
#include <stdio.h>
#include <string.h>

#if !defined(__clang__)
#error "fletvm_jit.c needs clang: the entry trampolines are called through sysv_abi."
#endif

#if defined(_WIN32)
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#define FLETVM_JIT_API __declspec(dllexport)
#define JIT_THREAD __declspec(thread)
#else
#include <sys/mman.h>
#include <time.h>
#include <unistd.h>
#define FLETVM_JIT_API __attribute__((visibility("default")))
#define JIT_THREAD __thread
#endif

typedef struct JitStencil {
    uint32_t code_offset, code_length, data_offset, data_length, reloc_offset, reloc_count, flags;
} JitStencil;

typedef struct JitReloc {
    uint32_t offset;
    uint32_t hole;
    uint32_t type;
    int64_t addend;
} JitReloc;

#include "fletvm_jit_stencils.h"

enum { HOLE_CONTINUE = 1, HOLE_TARGET, HOLE_FAIL, HOLE_CALLEE, HOLE_IMM, HOLE_POOLI, HOLE_POOLF, HOLE_DATA, HOLE_SHIFT };
enum { R_64 = 1, R_PC32 = 2, R_PLT32 = 4, R_32 = 10, R_32S = 11, R_8 = 14 };

#define NI FLETVM_JIT_INT_SLOTS
#define NF FLETVM_JIT_FLOAT_SLOTS
/* The scratch slots: never allocated; SA/XA always reserved, SB/XB only in a function that spills. */
#define SA 9
#define SB 8
#define XA 7
#define XB 6
/* Where a JIT function returns its result. */
#define RET_I 10
#define RET_F 0
/* A vreg nothing reads has no location. */
#define LOC_NONE (-1000000)
#define TARGET_NONE_IR (-2)

/* ------------------------------------------------------------------------------------------------------------------
 * Small growable arrays
 * ---------------------------------------------------------------------------------------------------------------- */

#define VEC(T) struct { T *items; int count, capacity; }
#define VEC_PUSH(v, value) \
    do { \
        if ((v).count == (v).capacity) { \
            int grown = (v).capacity ? (v).capacity * 2 : 16; \
            void *more = realloc((v).items, sizeof(*(v).items) * (size_t)grown); \
            if (more == NULL) \
                abort(); \
            (v).items = more; \
            (v).capacity = grown; \
        } \
        (v).items[(v).count++] = (value); \
    } while (0)
#define VEC_FREE(v) (free((v).items), (v).items = NULL, (v).count = (v).capacity = 0)

/* ------------------------------------------------------------------------------------------------------------------
 * The program JitTier.flet sends: one record of ten Ints per reachable instruction.
 * ---------------------------------------------------------------------------------------------------------------- */

/* F_LISTS: bit k set when stack slot k holds a list. */
enum { F_IP, F_OP, F_A, F_B, F_DEPTH, F_TOP, F_LEFT, F_EXTRA, F_FLAGS, F_STACK, F_LISTS, RECORD };
/* Kinds, as TierFlow has them; K_VALUES is a return of several values (a record, flattened by JitTier.flet), K_LIST a
 * list of the JIT (a JitList pointer, in an Int register). */
enum { K_BOOL = 1, K_INT = 2, K_FLOAT = 3, K_NULL = 4, K_VALUES = 5, K_LIST = 6 };
#define MAX_RETURNS 16
/* Classes of a value: what register it needs. */
enum { C_INT = 0, C_FLOAT = 1, C_NULL = 2 };

typedef struct JitFunctionInput {
    int id;
    int param_count;
    int param_kinds[32];
    int return_kind;
    int ret_count; /* with K_VALUES: how many values, and their kinds */
    int ret_kinds[MAX_RETURNS];
    int local_count;
    int record_count;
    const int64_t *records;
} JitFunctionInput;

static int class_of_kind(int kind) {
    return kind == K_FLOAT ? C_FLOAT : kind == K_NULL ? C_NULL : C_INT;
}

/* ------------------------------------------------------------------------------------------------------------------
 * Three-address code
 * ---------------------------------------------------------------------------------------------------------------- */

enum { O_VREG, O_INT, O_FLOAT, O_NULL };

typedef struct Opnd {
    uint8_t kind;
    /* A list on the lowering's stack: owned (borrow 0, it holds a reference of its own) or borrowed from local
     * borrow - 1 (it reads that local's vreg and holds no reference). */
    uint8_t list;
    int borrow;
    int vreg;
    int64_t i;
    double f;
} Opnd;

enum {
    IR_MOV, IR_ADD, IR_SUB, IR_MUL, IR_DIV, IR_REM, IR_NEG, IR_NOT, IR_BOOL,
    IR_FADD, IR_FSUB, IR_FMUL, IR_FDIV, IR_FNEG, IR_I2F,
    IR_CMP, IR_JMP, IR_BR, IR_BRZ, IR_CHECKNZ, IR_CALL, IR_RET, IR_BAIL, IR_NOP,
    IR_STRET, /* returned value b.i of a K_VALUES function: a, into the frame's return area */
    IR_LDRET, /* after a call to a K_VALUES function: its value a.i */
    /* Lists (a is the list): */
    IR_RETAIN, IR_RELEASE,
    IR_LGET,   /* dst = a[b] */
    IR_LSET,   /* a[b] = args[0] */
    IR_LADDR,  /* dst = the address of a[b], elements of imm values; cc 1 when it is written (the version moves) */
    IR_LDM,    /* dst = memory at a + imm */
    IR_STM,    /* memory at a + imm = args[0] */
    IR_LADD,   /* a.add(args[0]) */
    IR_LPUSH,  /* dst = the address of a new last element of imm values */
    IR_LITCNT, /* dst = a's length when b is still its version, else bail */
    IR_LPOP,   /* dst = a.pop() */
    IR_LCLEAR, /* a.clear() */
    IR_LIDX,   /* dst = b as a position within a, else bail */
    IR_HCALL   /* dst = helper callee(args...), bailing on 0 when cc is 1 */
};
/* Comparison codes, and how the operands compare: two Ints as doubles, two Ints exactly (equality), two Floats, two
 * Ints exactly in order (narrow_compares proved it gives the same answer as doubles). */
enum { CC_LT, CC_LE, CC_GT, CC_GE, CC_EQ, CC_NE };
enum { CMP_II_D, CMP_II, CMP_FF, CMP_II_X };

typedef struct Ir {
    uint8_t op, cc, cmp;
    int dst;
    Opnd a, b;
    int target;
    int callee;
    int arg_start, arg_count;
    int call_index;
    int64_t imm;
} Ir;

typedef struct Block {
    int first_ir, end_ir;
    int ip;
    int succ[2], succ_count;
    uint64_t *live_in, *live_out, *use, *def;
} Block;

typedef struct Function Function;

typedef struct Unit Unit;

typedef struct Inst {
    uint16_t stencil;
    int8_t pool_kind; /* 0 none, 1 Int, 2 Float */
    int8_t elide;     /* a jump to the instruction right after it: no code */
    int8_t frame_plus; /* imm is added to the function's frame size */
    int target;       /* a block of the function, -1 the bail stub, -2 none */
    int callee;       /* a function index of the unit, -1 none */
    int64_t imm;
    int64_t pool_bits;
    int shift;
} Inst;

struct Function {
    JitFunctionInput in;
    VEC(Ir) ir;
    VEC(Opnd) args;
    VEC(Block) blocks;
    /* Per vreg: its class, its location (a slot, or -1 - spill index), a register hint, the vreg it would share a
     * register with, and its interval. */
    VEC(uint8_t) vclass;
    int *loc, *hint, *hint_vreg, *start, *end, *save_slot;
    int vreg_count;
    int spill_count;
    int has_spills;
    int frame_size;
    /* Per local and class: its vreg (-1 until used); per stack depth and class at block entries. */
    int *local_vreg;
    int *stack_vreg;
    int max_depth;
    /* Per call: the vregs live after it (bitset of the function's vregs). */
    VEC(uint64_t *) call_live;
    VEC(Inst) insts;
    int *block_inst; /* first instruction of each block */
    int entry_offset;
    int failed;
    /* Per local: 1 when it holds a list (it owns a reference, released when the function returns). */
    uint8_t *list_local;
};

struct Unit {
    unsigned char *memory;
    size_t size;
    int function_count;
    /* Per module function id: the unit's function index, or -1. */
    int *index_of_id;
    int id_count;
    Function *functions;
    unsigned char **entry;
    unsigned char *enter_i, *enter_f;
    const double *floats;
    int64_t float_count;
    int64_t compile_micros;
    int64_t code_bytes;
    int refused;
    /* The String constants (JitTier.flet's addStringSection), lists that are never freed. */
    int64_t *strings;
    int64_t string_count;
};

/* ------------------------------------------------------------------------------------------------------------------
 * Lists of the JIT
 *
 * A List that a compiled function makes never leaves compiled code (JitTier.flet sends the machine only functions of
 * scalars), so it lives here, as values of 8 bytes in a row: an Int or a Bool, a Float's bits, or the fields of a
 * record of those one after the other (`stride` values an element). It counts its references: a local or a slot of
 * the stack that owns one holds one (the lowering's rules, below). Every list is also on a list of the thread's, newest
 * first, so that a call that bails out, or one that left a list behind, frees what it made.
 * ---------------------------------------------------------------------------------------------------------------- */

typedef struct JitList {
    int64_t length;   /* elements */
    int64_t *data;
    int64_t refs;
    int64_t version;  /* moves at every change, as FletList.version does */
    int64_t capacity; /* elements */
    int64_t stride;   /* values an element */
    int64_t seq;
    struct JitList *prev, *next;
    int64_t small; /* 1 when data is the SMALL_WORDS values right after the list, in the same block */
    int64_t *index; /* a map's: positions + 1 of its keys, open addressing (NULL for a list) */
    int64_t index_size; /* slots of `index`, a power of two */
    int64_t head; /* a deque's: the position of its first value in `data`, a ring of `capacity` */
    int64_t string_keys; /* a map's whose keys are Strings it holds a reference of */
    int64_t owned; /* the positions of an element (bit k: value k) that hold a list it has a reference of */
    int64_t tag; /* an object's class, set when it becomes a value of an interface (pseudo-op 214) */
} JitList;

/* The offsets the stencils read (stencils.py's JitList has the same layout). */
#define LIST_LENGTH 0
#define LIST_DATA 8
#define LIST_VERSION 24
#define LIST_TAG ((int)offsetof(JitList, tag))
/* In the Floats mask of a list instruction (JitTier.elementFlags): the elements are objects the list holds. */
#define LIST_OWNS_ELEMENTS ((int64_t)1 << 40)

#define JIT_SYSV __attribute__((sysv_abi))

static JIT_THREAD JitList *jit_lists;
static JIT_THREAD int64_t jit_list_seq;
/* Lists made since the last fletvm_jit_call began: the machine's object identities move by as many. */
static JIT_THREAD int64_t jit_lists_made;

/* Small lists (an object, a short list) take one block with their values, and freed ones wait in a cache of the
 * thread's for the next: making and dropping an object in a loop costs no malloc. */
#define SMALL_WORDS 32
#define SMALL_CACHE 256
static JIT_THREAD JitList *jit_small_cache[SMALL_CACHE];
static JIT_THREAD int jit_small_cached;

/* The helpers stencils call (sysv_abi, five Ints; 0 is a failure where a result is expected). */
static JIT_SYSV int64_t jit_list_new(int64_t stride, int64_t capacity, int64_t u2, int64_t u3, int64_t u4) {
    (void)u2, (void)u3, (void)u4;
    if (stride < 1 || stride > 64 || capacity < 0 || capacity > ((int64_t)1 << 40) / stride)
        return 0;
    if (capacity < 4)
        capacity = 4;
    JitList *list;
    if (capacity * stride <= SMALL_WORDS) {
        list = jit_small_cached > 0 ? jit_small_cache[--jit_small_cached]
                                    : (JitList *)malloc(sizeof(JitList) + SMALL_WORDS * sizeof(int64_t));
        if (list == NULL)
            return 0;
        list->data = (int64_t *)(list + 1);
        list->small = 1;
        capacity = SMALL_WORDS / stride;
    } else {
        list = (JitList *)malloc(sizeof(JitList));
        if (list == NULL)
            return 0;
        list->data = (int64_t *)malloc((size_t)(capacity * stride) * sizeof(int64_t));
        if (list->data == NULL) {
            free(list);
            return 0;
        }
        list->small = 0;
    }
    list->length = 0;
    list->index = NULL;
    list->index_size = 0;
    list->head = 0;
    list->string_keys = 0;
    list->owned = 0;
    list->tag = 0;
    list->refs = 1;
    list->version = 0;
    list->capacity = capacity;
    list->stride = stride;
    list->seq = jit_list_seq++;
    list->prev = NULL;
    list->next = jit_lists;
    if (jit_lists != NULL)
        jit_lists->prev = list;
    jit_lists = list;
    jit_lists_made++;
    return (int64_t)(intptr_t)list;
}

/* A closure: a list of one element of `stride` values, the function's id then a cell (a list of one value) for each
 * capture, which it holds a reference of. */
static JIT_SYSV int64_t jit_closure_new(int64_t stride, int64_t u1, int64_t u2, int64_t u3, int64_t u4) {
    (void)u1, (void)u2, (void)u3, (void)u4;
    int64_t made = jit_list_new(stride, 1, 0, 0, 0);
    if (made != 0) {
        JitList *list = (JitList *)(intptr_t)made;
        list->owned = ((stride >= 63 ? (int64_t)0 : ((int64_t)1 << stride)) - 1) & ~(int64_t)1;
        /* The machine's closures take no object identity. */
        jit_lists_made--;
    }
    return made;
}

/* Errors (CreateError of a code and a message, pseudo-op 220): a list of one element, the two Strings, which it holds
 * a reference of. One thrown out of a compiled function waits in jit_error for its caller: a call in a try region takes
 * it (217) and goes to the catch, one out of any bails out (218), and so does fletvm_jit_call when one is left. */
static JIT_THREAD int64_t jit_error;

static JIT_SYSV int64_t jit_error_new(int64_t code, int64_t message, int64_t u2, int64_t u3, int64_t u4) {
    (void)u2, (void)u3, (void)u4;
    int64_t made = jit_list_new(2, 1, 0, 0, 0);
    if (made == 0)
        return 0;
    JitList *list = (JitList *)(intptr_t)made;
    list->owned = 3;
    list->data[0] = code;
    list->data[1] = message;
    list->length = 1;
    /* The machine's errors take no object identity. */
    jit_lists_made--;
    return made;
}

static JIT_SYSV int64_t jit_error_throw(int64_t error, int64_t u1, int64_t u2, int64_t u3, int64_t u4) {
    (void)u1, (void)u2, (void)u3, (void)u4;
    jit_error = error;
    return 1;
}

static JIT_SYSV int64_t jit_error_pending(int64_t u0, int64_t u1, int64_t u2, int64_t u3, int64_t u4) {
    (void)u0, (void)u1, (void)u2, (void)u3, (void)u4;
    return jit_error != 0;
}

static JIT_SYSV int64_t jit_error_take(int64_t u0, int64_t u1, int64_t u2, int64_t u3, int64_t u4) {
    (void)u0, (void)u1, (void)u2, (void)u3, (void)u4;
    int64_t error = jit_error;
    jit_error = 0;
    return error;
}

/* 0 (a bail) when an Error is pending. */
static JIT_SYSV int64_t jit_error_none(int64_t u0, int64_t u1, int64_t u2, int64_t u3, int64_t u4) {
    (void)u0, (void)u1, (void)u2, (void)u3, (void)u4;
    return jit_error == 0;
}

/* A list of objects (List<Shape>): it holds a reference of each element, released when it is freed. */
static JIT_SYSV int64_t jit_list_new_owned(int64_t stride, int64_t capacity, int64_t u2, int64_t u3, int64_t u4) {
    (void)u2, (void)u3, (void)u4;
    int64_t made = jit_list_new(stride, capacity, 0, 0, 0);
    if (made != 0)
        ((JitList *)(intptr_t)made)->owned = 1;
    return made;
}

/* An object replace_objects keeps in vregs still takes its object identity, as the list it stands for would. */
static JIT_SYSV int64_t jit_count_made(int64_t u0, int64_t u1, int64_t u2, int64_t u3, int64_t u4) {
    (void)u0, (void)u1, (void)u2, (void)u3, (void)u4;
    jit_lists_made++;
    return 1;
}

/* A cell of a captured local: a list of one value, which takes no object identity either. */
static JIT_SYSV int64_t jit_cell_new(int64_t u0, int64_t u1, int64_t u2, int64_t u3, int64_t u4) {
    (void)u0, (void)u1, (void)u2, (void)u3, (void)u4;
    int64_t made = jit_list_new(1, 1, 0, 0, 0);
    if (made != 0)
        jit_lists_made--;
    return made;
}

static JIT_SYSV int64_t jit_list_grow(int64_t handle, int64_t u1, int64_t u2, int64_t u3, int64_t u4) {
    (void)u1, (void)u2, (void)u3, (void)u4;
    JitList *list = (JitList *)(intptr_t)handle;
    int64_t capacity = list->capacity * 2;
    if (capacity > ((int64_t)1 << 40) / list->stride)
        return 0;
    int64_t *data;
    if (list->small) {
        data = (int64_t *)malloc((size_t)(capacity * list->stride) * sizeof(int64_t));
        if (data == NULL)
            return 0;
        memcpy(data, list->data, (size_t)(list->length * list->stride) * sizeof(int64_t));
        list->small = 0;
    } else {
        data = (int64_t *)realloc(list->data, (size_t)(capacity * list->stride) * sizeof(int64_t));
        if (data == NULL)
            return 0;
    }
    list->data = data;
    list->capacity = capacity;
    return 1;
}

/* Set while a call that bailed out frees every list it made: a map's String keys are among them. */
static JIT_THREAD int jit_freeing_all;

static void jit_list_unlink_free(JitList *list);

static void jit_release_slot(int64_t value) {
    JitList *held = (JitList *)(intptr_t)value;
    if (held != NULL && --held->refs == 0)
        jit_list_unlink_free(held);
}

/* The index has already been checked and normalized by LIDX. Retain before releasing for self-assignment. */
static JIT_SYSV int64_t jit_list_store_owned(int64_t handle, int64_t at, int64_t value, int64_t u3, int64_t u4) {
    (void)u3, (void)u4;
    JitList *list = (JitList *)(intptr_t)handle;
    int64_t old = list->data[at];
    ((JitList *)(intptr_t)value)->refs++;
    list->data[at] = value;
    list->version++;
    jit_release_slot(old);
    return 1;
}

static JIT_SYSV int64_t jit_list_clear_owned(int64_t handle, int64_t u1, int64_t u2, int64_t u3, int64_t u4) {
    (void)u1, (void)u2, (void)u3, (void)u4;
    JitList *list = (JitList *)(intptr_t)handle;
    for (int64_t p = 0; p < list->length; p++)
        jit_release_slot(list->data[p]);
    list->length = 0;
    list->version++;
    return 1;
}

static void jit_list_unlink_free(JitList *list) {
    if (list->string_keys && !jit_freeing_all) {
        for (int64_t p = 0; p < list->length; p++) {
            JitList *key = (JitList *)(intptr_t)list->data[2 * p];
            if (--key->refs == 0)
                jit_list_unlink_free(key);
        }
    }
    if (list->owned && !jit_freeing_all) {
        for (int64_t p = 0; p < list->length; p++)
            for (int64_t j = 0; j < list->stride && j < 63; j++) {
                if (!((list->owned >> j) & 1))
                    continue;
                jit_release_slot(list->data[p * list->stride + j]);
            }
    }
    if (list->prev != NULL)
        list->prev->next = list->next;
    else
        jit_lists = list->next;
    if (list->next != NULL)
        list->next->prev = list->prev;
    free(list->index);
    list->index = NULL;
    if (!list->small) {
        free(list->data);
        free(list);
    } else if (jit_small_cached < SMALL_CACHE) {
        jit_small_cache[jit_small_cached++] = list;
    } else {
        free(list);
    }
}

static JIT_SYSV int64_t jit_list_free(int64_t handle, int64_t u1, int64_t u2, int64_t u3, int64_t u4) {
    (void)u1, (void)u2, (void)u3, (void)u4;
    jit_list_unlink_free((JitList *)(intptr_t)handle);
    return 1;
}

/* SliceList (FletVirtualMachine.executeSliceList): bit 0, 1, 2 of `nulls` set when the start, the end, the step is
 * null. A new list, or 0 for a step of 0. */
static int64_t slice_forward(int64_t value, int given, int64_t count, int64_t fallback) {
    if (!given)
        return fallback;
    if (value < 0)
        value += count;
    return value < 0 ? 0 : value > count ? count : value;
}

static int64_t slice_reverse(int64_t value, int given, int64_t count, int64_t fallback) {
    if (!given)
        return fallback;
    if (value < 0)
        value += count;
    return value < -1 ? -1 : value > count - 1 ? count - 1 : value;
}

static JIT_SYSV int64_t jit_list_slice(int64_t handle, int64_t start, int64_t end, int64_t step, int64_t nulls) {
    JitList *source = (JitList *)(intptr_t)handle;
    if (nulls & 4)
        step = 1;
    if (step == 0)
        return 0;
    int64_t count = source->length, s = source->stride, from, to;
    if (step > 0) {
        from = slice_forward(start, !(nulls & 1), count, 0);
        to = slice_forward(end, !(nulls & 2), count, count);
    } else {
        from = slice_reverse(start, !(nulls & 1), count, count - 1);
        to = slice_reverse(end, !(nulls & 2), count, -1);
    }
    int64_t taken = 0;
    if (step > 0 && from < to)
        taken = 1 + (to - from - 1) / step;
    else if (step < 0 && from > to)
        taken = 1 + (to - from + 1) / step;
    int64_t made = jit_list_new(s, taken, 0, 0, 0);
    if (made == 0)
        return 0;
    JitList *list = (JitList *)(intptr_t)made;
    if (step == 1) {
        if (taken > 0)
            memcpy(list->data, source->data + from * s, (size_t)(taken * s) * sizeof(int64_t));
    } else {
        for (int64_t k = 0; k < taken; k++) {
            int64_t at = from + k * step;
            memcpy(list->data + k * s, source->data + at * s, (size_t)s * sizeof(int64_t));
        }
    }
    list->length = taken;
    return made;
}

/* Keep this helper distinct: replace_views may only elide slices of plain values. */
static JIT_SYSV int64_t jit_list_slice_owned(int64_t handle, int64_t start, int64_t end, int64_t step, int64_t nulls) {
    int64_t made = jit_list_slice(handle, start, end, step, nulls);
    if (!made)
        return 0;
    JitList *list = (JitList *)(intptr_t)made;
    list->owned = 1;
    for (int64_t k = 0; k < list->length; k++)
        ((JitList *)(intptr_t)list->data[k])->refs++;
    return made;
}

/* A slice of step 1 read in place (replace_views): its first position minus one, taking the identity the slice would
 * take, and its length. */
static int64_t view_from(JitList *source, int64_t start, int64_t nulls) {
    return slice_forward(start, !(nulls & 1), source->length, 0);
}

static JIT_SYSV int64_t jit_view_base(int64_t handle, int64_t start, int64_t end, int64_t step, int64_t nulls) {
    (void)end, (void)step;
    jit_lists_made++;
    return view_from((JitList *)(intptr_t)handle, start, nulls) - 1;
}

static JIT_SYSV int64_t jit_view_length(int64_t handle, int64_t start, int64_t end, int64_t step, int64_t nulls) {
    (void)step;
    JitList *source = (JitList *)(intptr_t)handle;
    int64_t from = view_from(source, start, nulls);
    int64_t to = slice_forward(end, !(nulls & 2), source->length, source->length);
    return from < to ? to - from : 0;
}

/* An index into a view of `length` elements: its position plus one, or 0 (a bail) outside, as GetIndex fails. */
static JIT_SYSV int64_t jit_view_index(int64_t length, int64_t index, int64_t u2, int64_t u3, int64_t u4) {
    (void)u2, (void)u3, (void)u4;
    if (index < 0)
        index += length;
    return index < 0 || index >= length ? 0 : index + 1;
}

/* removeAt of a position already checked, in a list of one value an element: the value removed. */
static JIT_SYSV int64_t jit_list_remove_at(int64_t handle, int64_t index, int64_t u2, int64_t u3, int64_t u4) {
    (void)u2, (void)u3, (void)u4;
    JitList *list = (JitList *)(intptr_t)handle;
    int64_t value = list->data[index];
    memmove(list->data + index, list->data + index + 1, (size_t)(list->length - index - 1) * sizeof(int64_t));
    list->length--;
    list->version++;
    return value;
}

/*
 * Maps of Int keys (JitTier.flet's mapKindOf): a list of [key, value] elements in the order the keys came, as
 * FletMap's entries, and an index of the keys (positions + 1, linear probing). No entry is ever removed.
 */
static uint64_t map_hash(int64_t key) {
    uint64_t x = (uint64_t)key + 0x9e3779b97f4a7c15ULL;
    x = (x ^ (x >> 30)) * 0xbf58476d1ce4e5b9ULL;
    x = (x ^ (x >> 27)) * 0x94d049bb133111ebULL;
    return x ^ (x >> 31);
}

/* A key's hash and equality: an Int's own, or a String's text (a map of String keys). */
static uint64_t key_hash(const JitList *map, int64_t key) {
    if (!map->string_keys)
        return map_hash(key);
    const JitList *text = (const JitList *)(intptr_t)key;
    const unsigned char *bytes = (const unsigned char *)text->data;
    uint64_t h = 0xcbf29ce484222325ULL;
    for (int64_t k = 0; k < text->length; k++)
        h = (h ^ bytes[k]) * 0x100000001b3ULL;
    return map_hash((int64_t)h);
}

static int key_equal(const JitList *map, int64_t a, int64_t b) {
    if (a == b)
        return 1;
    if (!map->string_keys)
        return 0;
    const JitList *x = (const JitList *)(intptr_t)a, *y = (const JitList *)(intptr_t)b;
    return x->length == y->length && memcmp(x->data, y->data, (size_t)x->length) == 0;
}

static int64_t map_find(JitList *map, int64_t key) {
    if (map->index == NULL)
        return -1;
    uint64_t mask = (uint64_t)map->index_size - 1;
    for (uint64_t h = key_hash(map, key) & mask;; h = (h + 1) & mask) {
        int64_t at = map->index[h];
        if (at == 0)
            return -1;
        if (key_equal(map, map->data[2 * (at - 1)], key))
            return at - 1;
    }
}

static int map_file(JitList *map, int64_t key, int64_t position) {
    if (map->index == NULL || 2 * (map->length + 1) > map->index_size) {
        int64_t size = map->index_size < 16 ? 16 : map->index_size * 2;
        int64_t *index = (int64_t *)calloc((size_t)size, sizeof(int64_t));
        if (index == NULL)
            return 0;
        free(map->index);
        map->index = index;
        map->index_size = size;
        for (int64_t p = 0; p < map->length; p++)
            if (p != position)
                map_file(map, map->data[2 * p], p);
    }
    uint64_t mask = (uint64_t)map->index_size - 1;
    uint64_t h = key_hash(map, key) & mask;
    while (map->index[h] != 0)
        h = (h + 1) & mask;
    map->index[h] = position + 1;
    return 1;
}

/* The address of the value of `key`, or 0 when the map has no such key (a GetIndex then fails, as the machine's). */
static JIT_SYSV int64_t jit_map_get(int64_t handle, int64_t key, int64_t strings, int64_t u3, int64_t u4) {
    (void)u3, (void)u4;
    JitList *map = (JitList *)(intptr_t)handle;
    map->string_keys |= strings;
    int64_t at = map_find(map, key);
    return at < 0 ? 0 : (int64_t)(intptr_t)(map->data + 2 * at + 1);
}

static JIT_SYSV int64_t jit_map_has(int64_t handle, int64_t key, int64_t strings, int64_t u3, int64_t u4) {
    (void)u3, (void)u4;
    JitList *map = (JitList *)(intptr_t)handle;
    map->string_keys |= strings;
    return map_find(map, key) >= 0;
}

/* The address of the value of `key`, a new entry at the end when the map has none; the version moves, as
 * FletVirtualMachine.mapSet's. 0 when memory runs out. */
static JIT_SYSV int64_t jit_map_put(int64_t handle, int64_t key, int64_t strings, int64_t u3, int64_t u4) {
    (void)u3, (void)u4;
    JitList *map = (JitList *)(intptr_t)handle;
    map->string_keys |= strings;
    int64_t at = map_find(map, key);
    if (at < 0) {
        if (map->length == map->capacity && !jit_list_grow(handle, 0, 0, 0, 0))
            return 0;
        at = map->length;
        map->data[2 * at] = key;
        map->data[2 * at + 1] = 0;
        if (!map_file(map, key, at))
            return 0;
        map->length++;
        if (map->string_keys)
            ((JitList *)(intptr_t)key)->refs++;
    }
    map->version++;
    return (int64_t)(intptr_t)(map->data + 2 * at + 1);
}

/*
 * Sets of Ints (JitTier.flet's setKindOf): [key, live] elements in the order the keys came, `head` of them used and
 * `length` live, as FletSet's table; a removed key leaves a dead element until the dead outnumber the live (or a for
 * reads the keys by position), when the live close up in their order. The index holds the live keys only.
 */
static int set_reindex(JitList *set, int64_t size) {
    int64_t *index = (int64_t *)calloc((size_t)size, sizeof(int64_t));
    if (index == NULL)
        return 0;
    free(set->index);
    set->index = index;
    set->index_size = size;
    uint64_t mask = (uint64_t)size - 1;
    for (int64_t p = 0; p < set->head; p++) {
        if (!set->data[2 * p + 1])
            continue;
        uint64_t h = map_hash(set->data[2 * p]) & mask;
        while (index[h] != 0)
            h = (h + 1) & mask;
        index[h] = p + 1;
    }
    return 1;
}

static int set_compact(JitList *set) {
    int64_t kept = 0;
    for (int64_t p = 0; p < set->head; p++) {
        if (!set->data[2 * p + 1])
            continue;
        set->data[2 * kept] = set->data[2 * p];
        set->data[2 * kept + 1] = 1;
        kept++;
    }
    set->head = kept;
    return set_reindex(set, set->index_size < 16 ? 16 : set->index_size);
}

/* Takes position `at` out of the index (backward-shift deletion, linear probing stays whole). */
static void set_unfile(JitList *set, int64_t at) {
    uint64_t mask = (uint64_t)set->index_size - 1;
    uint64_t i = map_hash(set->data[2 * at]) & mask;
    while (set->index[i] != at + 1)
        i = (i + 1) & mask;
    uint64_t j = i;
    for (;;) {
        j = (j + 1) & mask;
        if (set->index[j] == 0)
            break;
        uint64_t k = map_hash(set->data[2 * (set->index[j] - 1)]) & mask;
        if (i <= j ? (i < k && k <= j) : (i < k || k <= j))
            continue;
        set->index[i] = set->index[j];
        i = j;
    }
    set->index[i] = 0;
}

/* add (code 1), contains (2), remove (3) of `key`: 1 + the Bool; the version moves when the set changes. -1 when
 * memory runs out. */
static JIT_SYSV int64_t jit_set_method(int64_t code, int64_t handle, int64_t key, int64_t u3, int64_t u4) {
    (void)u3, (void)u4;
    JitList *set = (JitList *)(intptr_t)handle;
    int64_t at = map_find(set, key);
    if (code == 2)
        return 1 + (at >= 0);
    if (code == 3) {
        if (at < 0)
            return 1;
        set_unfile(set, at);
        set->data[2 * at + 1] = 0;
        set->length--;
        set->version++;
        if (set->head - set->length > set->length && !set_compact(set))
            return -1;
        return 2;
    }
    if (at >= 0)
        return 1;
    if (set->head == set->capacity) {
        if (set->head != set->length && !set_compact(set))
            return -1;
        if (set->head == set->capacity) {
            int64_t live = set->length;
            set->length = set->head;
            int grown = (int)jit_list_grow(handle, 0, 0, 0, 0);
            set->length = live;
            if (!grown)
                return -1;
        }
    }
    at = set->head++;
    set->data[2 * at] = key;
    set->data[2 * at + 1] = 1;
    set->length++;
    set->version++;
    if (set->index == NULL || 2 * set->head > set->index_size) {
        if (!set_reindex(set, set->index_size < 16 ? 16 : set->index_size * 2))
            return -1;
    } else {
        uint64_t mask = (uint64_t)set->index_size - 1;
        uint64_t h = map_hash(key) & mask;
        while (set->index[h] != 0)
            h = (h + 1) & mask;
        set->index[h] = at + 1;
    }
    return 2;
}

/* The key at live position `index` (a for over the set, which closes the dead up first, as FletMap.compact). */
static JIT_SYSV int64_t jit_set_item(int64_t handle, int64_t index, int64_t u2, int64_t u3, int64_t u4) {
    (void)u2, (void)u3, (void)u4;
    JitList *set = (JitList *)(intptr_t)handle;
    if (set->head != set->length)
        set_compact(set);
    return set->data[2 * index];
}

/*
 * Deques of Ints or Bools (JitTier.flet's dequeKindOf): a ring of `capacity` values from `head`, `length` of them, as
 * FletDeque's; every change moves the version.
 */
static JIT_SYSV int64_t jit_deque_push(int64_t handle, int64_t value, int64_t front, int64_t u3, int64_t u4) {
    (void)u3, (void)u4;
    JitList *deque = (JitList *)(intptr_t)handle;
    if (deque->length == deque->capacity) {
        int64_t capacity = deque->capacity * 2;
        int64_t *data = (int64_t *)malloc((size_t)capacity * sizeof(int64_t));
        if (data == NULL)
            return 0;
        for (int64_t k = 0; k < deque->length; k++)
            data[k] = deque->data[(deque->head + k) % deque->capacity];
        if (!deque->small)
            free(deque->data);
        deque->small = 0;
        deque->data = data;
        deque->capacity = capacity;
        deque->head = 0;
    }
    if (front) {
        deque->head = deque->head == 0 ? deque->capacity - 1 : deque->head - 1;
        deque->data[deque->head] = value;
    } else {
        deque->data[(deque->head + deque->length) % deque->capacity] = value;
    }
    deque->length++;
    deque->version++;
    return 1;
}

/* popFront (front 1) or popBack of a deque the code checked is not empty: the value. */
static JIT_SYSV int64_t jit_deque_pop(int64_t handle, int64_t front, int64_t u2, int64_t u3, int64_t u4) {
    (void)u2, (void)u3, (void)u4;
    JitList *deque = (JitList *)(intptr_t)handle;
    int64_t value;
    if (front) {
        value = deque->data[deque->head];
        deque->head = deque->head + 1 == deque->capacity ? 0 : deque->head + 1;
    } else {
        value = deque->data[(deque->head + deque->length - 1) % deque->capacity];
    }
    deque->length--;
    if (deque->length == 0)
        deque->head = 0;
    deque->version++;
    return value;
}

/*
 * Strings (JitTier.flet's stringKind): ASCII text in a list of bytes, `length` bytes at `data`; a String is no object,
 * so making one moves no identity. Nothing changes one once made, so one is shared by reference.
 */
#define STR_BYTES(s) ((char *)(s)->data)

static JitList *str_new(int64_t length) {
    if (length < 0 || length > ((int64_t)1 << 40))
        return NULL;
    int64_t handle = jit_list_new(1, length / 8 + 1, 0, 0, 0);
    if (handle == 0)
        return NULL;
    jit_lists_made--;
    JitList *text = (JitList *)(intptr_t)handle;
    text->length = length;
    return text;
}

static int64_t str_handle(JitList *text) {
    return (int64_t)(intptr_t)text;
}

static int64_t str_share(JitList *text) {
    text->refs++;
    return str_handle(text);
}

static JitList *str_of(int64_t handle) {
    return (JitList *)(intptr_t)handle;
}

static JitList *str_range(JitList *text, int64_t start, int64_t length) {
    JitList *made = str_new(length);
    if (made != NULL && length > 0)
        memcpy(STR_BYTES(made), STR_BYTES(text) + start, (size_t)length);
    return made;
}

static JIT_SYSV int64_t jit_str_concat(int64_t a, int64_t b, int64_t u2, int64_t u3, int64_t u4) {
    (void)u2, (void)u3, (void)u4;
    JitList *x = str_of(a), *y = str_of(b);
    if (y->length == 0)
        return str_share(x);
    if (x->length == 0)
        return str_share(y);
    JitList *made = str_new(x->length + y->length);
    if (made == NULL)
        return 0;
    memcpy(STR_BYTES(made), STR_BYTES(x), (size_t)x->length);
    memcpy(STR_BYTES(made) + x->length, STR_BYTES(y), (size_t)y->length);
    return str_handle(made);
}

/* str() of an Int (kind 2) or a Bool (kind 1), as the machine writes them. */
static JIT_SYSV int64_t jit_str_of_value(int64_t value, int64_t kind, int64_t u2, int64_t u3, int64_t u4) {
    (void)u2, (void)u3, (void)u4;
    char buffer[32];
    char *end = buffer + sizeof buffer, *at = end;
    if (kind == 1) {
        const char *word = value ? "true" : "false";
        size_t size = strlen(word);
        at -= size;
        memcpy(at, word, size);
    } else {
        /* The digits from the last, on the magnitude as unsigned (the most negative Int has no positive). */
        uint64_t magnitude = value < 0 ? (uint64_t)0 - (uint64_t)value : (uint64_t)value;
        do {
            *--at = (char)('0' + magnitude % 10);
            magnitude /= 10;
        } while (magnitude != 0);
        if (value < 0)
            *--at = '-';
    }
    int64_t length = end - at;
    JitList *made = str_new(length);
    if (made == NULL)
        return 0;
    memcpy(STR_BYTES(made), at, (size_t)length);
    return str_handle(made);
}

static JIT_SYSV int64_t jit_str_equal(int64_t a, int64_t b, int64_t u2, int64_t u3, int64_t u4) {
    (void)u2, (void)u3, (void)u4;
    JitList *x = str_of(a), *y = str_of(b);
    return x == y || (x->length == y->length && memcmp(STR_BYTES(x), STR_BYTES(y), (size_t)x->length) == 0);
}

static int64_t str_find(JitList *text, JitList *search, int64_t from) {
    int64_t n = search->length, last = text->length - n;
    const char *bytes = STR_BYTES(text), *wanted = STR_BYTES(search);
    for (int64_t at = from; at <= last; at++) {
        const char *hit = memchr(bytes + at, wanted[0], (size_t)(last - at + 1));
        if (hit == NULL)
            return -1;
        at = hit - bytes;
        if (memcmp(bytes + at, wanted, (size_t)n) == 0)
            return at;
    }
    return -1;
}

/* String methods (case 244): `code` as stringMethodCode, the result as `result` says, 0 for the machine to run the
 * call again (an empty search, a range outside the string). contains, startsWith and endsWith answer 1 + their
 * Bool, indexOf 2 + the position (1 for none), the others a String. */
static JIT_SYSV int64_t jit_str_method(int64_t code, int64_t receiver, int64_t a, int64_t b, int64_t count) {
    JitList *text = str_of(receiver);
    switch (code) {
    case 1:
    case 4: {
        JitList *search = str_of(a);
        if (search->length == 0)
            return 0;
        int64_t at = str_find(text, search, 0);
        return code == 1 ? 1 + (at >= 0) : at + 2;
    }
    case 2:
    case 3: {
        JitList *affix = str_of(a);
        if (affix->length > text->length)
            return 1;
        int64_t from = code == 2 ? 0 : text->length - affix->length;
        return 1 + (memcmp(STR_BYTES(text) + from, STR_BYTES(affix), (size_t)affix->length) == 0);
    }
    case 5: { /* substring(start), substring(start, length): FletVirtualMachine.fastStringMember's checks */
        int64_t start = a;
        if (start < 0 || start > INT32_MAX || start > text->length)
            return 0;
        int64_t length = text->length - start;
        if (count == 2) {
            length = b;
            if (length < 0 || length > INT32_MAX || length > text->length - start)
                return 0;
        }
        if (start == 0 && length == text->length)
            return str_share(text);
        JitList *made = str_range(text, start, length);
        return made == NULL ? 0 : str_handle(made);
    }
    case 6: { /* trim: char.IsWhiteSpace's ASCII part */
        int64_t start = 0, end = text->length;
        const unsigned char *bytes = (const unsigned char *)STR_BYTES(text);
        while (start < end && (bytes[start] == 0x20 || (bytes[start] >= 0x09 && bytes[start] <= 0x0D)))
            start++;
        while (end > start && (bytes[end - 1] == 0x20 || (bytes[end - 1] >= 0x09 && bytes[end - 1] <= 0x0D)))
            end--;
        if (start == 0 && end == text->length)
            return str_share(text);
        JitList *made = str_range(text, start, end - start);
        return made == NULL ? 0 : str_handle(made);
    }
    case 7:
    case 8: { /* toUpper, toLower: the invariant mapping of ASCII */
        JitList *made = str_new(text->length);
        if (made == NULL)
            return 0;
        const char *from = STR_BYTES(text);
        char *to = STR_BYTES(made);
        for (int64_t k = 0; k < text->length; k++) {
            char c = from[k];
            if (code == 7 && c >= 'a' && c <= 'z')
                c = (char)(c - 32);
            else if (code == 8 && c >= 'A' && c <= 'Z')
                c = (char)(c + 32);
            to[k] = c;
        }
        return str_handle(made);
    }
    case 9: { /* replace: every occurrence, left to right, none overlapping */
        JitList *search = str_of(a), *replacement = str_of(b);
        if (search->length == 0)
            return 0;
        int64_t matches = 0;
        for (int64_t at = str_find(text, search, 0); at >= 0; at = str_find(text, search, at + search->length))
            matches++;
        if (matches == 0)
            return str_share(text);
        JitList *made = str_new(text->length + matches * (replacement->length - search->length));
        if (made == NULL)
            return 0;
        int64_t read = 0, written = 0;
        for (int64_t at = str_find(text, search, 0); at >= 0; at = str_find(text, search, at + search->length)) {
            memcpy(STR_BYTES(made) + written, STR_BYTES(text) + read, (size_t)(at - read));
            written += at - read;
            memcpy(STR_BYTES(made) + written, STR_BYTES(replacement), (size_t)replacement->length);
            written += replacement->length;
            read = at + search->length;
        }
        memcpy(STR_BYTES(made) + written, STR_BYTES(text) + read, (size_t)(text->length - read));
        return str_handle(made);
    }
    }
    return 0;
}

/* Frees the thread's lists made since `seq` (a call that bailed out, or one that left some): how many. */
static int64_t jit_lists_free_since(int64_t seq) {
    int64_t freed = 0;
    jit_freeing_all = 1;
    while (jit_lists != NULL && jit_lists->seq >= seq) {
        jit_list_unlink_free(jit_lists);
        freed++;
    }
    jit_freeing_all = 0;
    return freed;
}

static int64_t helper_bits(JIT_SYSV int64_t (*helper)(int64_t, int64_t, int64_t, int64_t, int64_t)) {
    return (int64_t)(intptr_t)helper;
}

static int words(int bits) {
    return (bits + 63) / 64;
}

static int new_vreg(Function *fn, int cls) {
    VEC_PUSH(fn->vclass, (uint8_t)cls);
    return fn->vclass.count - 1;
}

static Opnd vreg_opnd(int vreg) {
    Opnd o;
    memset(&o, 0, sizeof o);
    o.kind = O_VREG;
    o.vreg = vreg;
    return o;
}

static Opnd int_opnd(int64_t value) {
    Opnd o;
    memset(&o, 0, sizeof o);
    o.kind = O_INT;
    o.vreg = -1;
    o.i = value;
    return o;
}

static Opnd float_opnd(double value) {
    Opnd o;
    memset(&o, 0, sizeof o);
    o.kind = O_FLOAT;
    o.vreg = -1;
    o.f = value;
    return o;
}

static Opnd null_opnd(void) {
    Opnd o;
    memset(&o, 0, sizeof o);
    o.kind = O_NULL;
    o.vreg = -1;
    return o;
}

static int opnd_class(Function *fn, Opnd o) {
    if (o.kind == O_VREG)
        return fn->vclass.items[o.vreg];
    return o.kind == O_FLOAT ? C_FLOAT : o.kind == O_NULL ? C_NULL : C_INT;
}

static Ir *emit(Function *fn, int op) {
    Ir ir;
    memset(&ir, 0, sizeof ir);
    ir.op = (uint8_t)op;
    ir.dst = -1;
    ir.target = -2;
    ir.callee = -1;
    ir.a = null_opnd();
    ir.b = null_opnd();
    VEC_PUSH(fn->ir, ir);
    return &fn->ir.items[fn->ir.count - 1];
}

static int local_vreg(Function *fn, int local, int cls) {
    int *slot = &fn->local_vreg[local * 2 + cls];
    if (*slot < 0)
        *slot = new_vreg(fn, cls);
    return *slot;
}

static int stack_vreg(Function *fn, int depth, int cls) {
    int *slot = &fn->stack_vreg[depth * 2 + cls];
    if (*slot < 0)
        *slot = new_vreg(fn, cls);
    return *slot;
}

/* ------------------------------------------------------------------------------------------------------------------
 * Lowering
 * ---------------------------------------------------------------------------------------------------------------- */

typedef struct Lowering {
    Function *fn;
    Opnd stack[64];
    int depth;
    int *block_of_ip; /* ip - min_ip -> block, -1 */
    int min_ip, ip_span;
    int block;
} Lowering;

static int block_at(Lowering *lw, int64_t ip) {
    if (ip < lw->min_ip || ip >= lw->min_ip + lw->ip_span)
        return -1;
    return lw->block_of_ip[ip - lw->min_ip];
}

static void push(Lowering *lw, Opnd o) {
    if (lw->depth >= 64) {
        lw->fn->failed = 1;
        return;
    }
    lw->stack[lw->depth++] = o;
}

static Opnd pop(Lowering *lw) {
    if (lw->depth <= 0) {
        lw->fn->failed = 1;
        return null_opnd();
    }
    return lw->stack[--lw->depth];
}

static int mov_into(Function *fn, int dst, Opnd src) {
    Ir *ir = emit(fn, IR_MOV);
    ir->dst = dst;
    ir->a = src;
    return dst;
}

/* An Int operand as a Float one: a constant is converted here, a vreg by an i2f. */
static Opnd to_float(Function *fn, Opnd o) {
    if (o.kind == O_INT)
        return float_opnd((double)o.i);
    if (o.kind == O_VREG && fn->vclass.items[o.vreg] == C_INT) {
        int t = new_vreg(fn, C_FLOAT);
        Ir *ir = emit(fn, IR_I2F);
        ir->dst = t;
        ir->a = o;
        return vreg_opnd(t);
    }
    return o;
}

/* Gives the stack entries that read vreg `v` a copy of their own, before `v` is written. */
static void detach(Lowering *lw, int v) {
    int copy = -1;
    for (int k = 0; k < lw->depth; k++) {
        if (lw->stack[k].kind == O_VREG && lw->stack[k].vreg == v) {
            if (copy < 0)
                copy = mov_into(lw->fn, new_vreg(lw->fn, lw->fn->vclass.items[v]), vreg_opnd(v));
            Opnd moved = vreg_opnd(copy);
            moved.list = lw->stack[k].list;
            moved.borrow = lw->stack[k].borrow;
            lw->stack[k] = moved;
        }
    }
}

/*
 * References of lists. A list on the stack is owned (it holds a reference) or borrowed from a local (LoadLocal pushes
 * the local's vreg and takes none). A borrowed list read by an instruction that only looks at it (an index, a length,
 * an append) costs nothing; one that is kept (stored, returned, passed, left on the stack across a block) is retained
 * first; an owned one an instruction is done with is released. A local's old list is released when it is overwritten,
 * and every list local when the function returns; a call's arguments become the callee's (its parameters are owned).
 */
static void emit_rc(Function *fn, int op, Opnd o) {
    if (o.kind != O_VREG)
        return;
    Ir *ir = emit(fn, op);
    ir->a = o;
}

static Opnd own(Lowering *lw, Opnd o) {
    if (o.list && o.borrow) {
        emit_rc(lw->fn, IR_RETAIN, o);
        o.borrow = 0;
    }
    return o;
}

/* An instruction is done with `o`. */
static void drop(Lowering *lw, Opnd o) {
    if (o.list && !o.borrow)
        emit_rc(lw->fn, IR_RELEASE, o);
}

/* `o` once more on the stack: a second reference when it is owned. */
static Opnd dup_value(Lowering *lw, Opnd o) {
    if (o.list && !o.borrow)
        emit_rc(lw->fn, IR_RETAIN, o);
    return o;
}

/* The lists on the stack that borrow local `local` take a reference of their own: the local is about to change. */
static void own_borrowers(Lowering *lw, int local) {
    for (int k = 0; k < lw->depth; k++)
        if (lw->stack[k].list && lw->stack[k].borrow == local + 1) {
            emit_rc(lw->fn, IR_RETAIN, lw->stack[k]);
            lw->stack[k].borrow = 0;
        }
}

/* Before a return: the lists left on the stack and every list local let go of their references. */
static void release_all(Lowering *lw) {
    Function *fn = lw->fn;
    while (lw->depth > 0)
        drop(lw, pop(lw));
    for (int j = 0; j < fn->in.local_count; j++)
        if (fn->list_local[j])
            emit_rc(fn, IR_RELEASE, vreg_opnd(local_vreg(fn, j, C_INT)));
}

/* A call of helper `helper` with Int arguments (a null is 0): its result in a new vreg, or -1 when `result` is 0. */
static int emit_hcall(Function *fn, JIT_SYSV int64_t (*helper)(int64_t, int64_t, int64_t, int64_t, int64_t),
    int check, int result, const Opnd *args, int count) {
    int arg_start = fn->args.count;
    for (int k = 0; k < count; k++)
        VEC_PUSH(fn->args, args[k].kind == O_NULL ? int_opnd(0) : args[k]);
    int t = result ? new_vreg(fn, C_INT) : -1;
    Ir *ir = emit(fn, IR_HCALL);
    ir->dst = t;
    ir->imm = helper_bits(helper);
    ir->cc = (uint8_t)check;
    ir->arg_start = arg_start;
    ir->arg_count = count;
    return t;
}

/* An instruction reading list `list` and operand `b`, with one more operand in `extra` when it is not null. */
static Ir *emit_list(Function *fn, int op, int dst, Opnd list, Opnd b, const Opnd *extra) {
    int arg_start = fn->args.count;
    if (extra != NULL)
        VEC_PUSH(fn->args, *extra);
    Ir *ir = emit(fn, op);
    ir->dst = dst;
    ir->a = list;
    ir->a.list = 0;
    ir->a.borrow = 0;
    ir->b = b;
    if (extra != NULL) {
        ir->arg_start = arg_start;
        ir->arg_count = 1;
    }
    return ir;
}

/* Pushes the `stride` values of the element at `addr` (Floats where `mask` has a bit). */
static void push_fields(Lowering *lw, int addr, int stride, int64_t mask) {
    Function *fn = lw->fn;
    for (int f = 0; f < stride; f++) {
        int t = new_vreg(fn, (mask >> f) & 1 ? C_FLOAT : C_INT);
        Ir *ir = emit_list(fn, IR_LDM, t, vreg_opnd(addr), null_opnd(), NULL);
        ir->imm = 8 * f;
        push(lw, vreg_opnd(t));
    }
}

/* Writes `stride` values into the element at `addr` (Floats where `mask` has a bit). */
static void store_fields(Function *fn, int addr, const Opnd *values, int stride, int64_t mask) {
    for (int f = 0; f < stride; f++) {
        Opnd v = (mask >> f) & 1 ? to_float(fn, values[f]) : values[f];
        Ir *ir = emit_list(fn, IR_STM, -1, vreg_opnd(addr), null_opnd(), &v);
        ir->imm = 8 * f;
    }
}

/* Appends an element of `stride` values to `list`. */
static void append_element(Function *fn, Opnd list, const Opnd *values, int stride, int64_t mask) {
    if (stride == 1) {
        Opnd v = mask & 1 ? to_float(fn, values[0]) : values[0];
        emit_list(fn, IR_LADD, -1, list, null_opnd(), &v);
        return;
    }
    int addr = new_vreg(fn, C_INT);
    emit_list(fn, IR_LPUSH, addr, list, null_opnd(), NULL)->imm = stride;
    store_fields(fn, addr, values, stride, mask);
}

/* The list instructions of JitTier.flet: false when the record is not one. */
static int lower_list(Lowering *lw, int op, int64_t a, int64_t b, int64_t extra) {
    Function *fn = lw->fn;
    Opnd values[32];
    switch (op) {
    case 41: { /* CreateList: a elements of b values each (extra: the Floats among them) */
        int stride = (int)b;
        if (a < 0 || stride < 1 || stride > 16 || a * stride > lw->depth) {
            fn->failed = 1;
            return 1;
        }
        int count = (int)(a * stride);
        Opnd items[32];
        for (int k = count - 1; k >= 0; k--)
            items[k] = pop(lw);
        Opnd args[2] = {int_opnd(stride), int_opnd(a)};
        int owns = (extra & LIST_OWNS_ELEMENTS) != 0;
        if (owns && stride != 1) {
            fn->failed = 1;
            return 1;
        }
        Opnd list = vreg_opnd(emit_hcall(fn, owns ? jit_list_new_owned : jit_list_new, 1, 1, args, 2));
        for (int e = 0; e < a; e++) {
            if (owns)
                items[e] = own(lw, items[e]);
            append_element(fn, list, items + e * stride, stride, extra);
        }
        list.list = 1;
        push(lw, list);
        return 1;
    }
    case 43:   /* GetIndex, LoadReference: [list, index] -> the element's a values (b: its Floats) */
    case 48: { /* GetIterationItem: [list, index, version] */
        int stride = (int)a;
        Opnd version = op == 48 ? pop(lw) : null_opnd();
        Opnd index = pop(lw);
        Opnd list = pop(lw);
        if (stride < 1 || stride > 16) {
            fn->failed = 1;
            return 1;
        }
        if (op == 48)
            emit_list(fn, IR_LITCNT, new_vreg(fn, C_INT), list, version, NULL);
        if (stride == 1) {
            int t = new_vreg(fn, (b & 1) ? C_FLOAT : C_INT);
            emit_list(fn, IR_LGET, t, list, index, NULL);
            Opnd element = vreg_opnd(t);
            if (b & LIST_OWNS_ELEMENTS) {
                /* An object: a reference of its own, the list may let it go. */
                emit_rc(fn, IR_RETAIN, element);
                element.list = 1;
            }
            push(lw, element);
        } else {
            int addr = new_vreg(fn, C_INT);
            emit_list(fn, IR_LADDR, addr, list, index, NULL)->imm = stride;
            push_fields(lw, addr, stride, b);
        }
        drop(lw, list);
        return 1;
    }
    case 11:   /* StoreReference, SetIndex: [list, index, the a values] -> the values */
    case 12: { /* StoreReferenceDiscard */
        int stride = (int)a;
        if (stride < 1 || stride > 16 || stride + 2 > lw->depth) {
            fn->failed = 1;
            return 1;
        }
        for (int k = stride - 1; k >= 0; k--)
            values[k] = pop(lw);
        Opnd index = pop(lw);
        Opnd list = pop(lw);
        if (stride == 1 && (b & LIST_OWNS_ELEMENTS)) {
            int position = new_vreg(fn, C_INT);
            emit_list(fn, IR_LIDX, position, list, index, NULL);
            Opnd args[3] = {list, vreg_opnd(position), values[0]};
            emit_hcall(fn, jit_list_store_owned, 0, 0, args, 3);
            if (op == 12)
                drop(lw, values[0]);
        } else if (stride == 1) {
            Opnd v = (b & 1) ? to_float(fn, values[0]) : values[0];
            emit_list(fn, IR_LSET, -1, list, index, &v);
        } else {
            int addr = new_vreg(fn, C_INT);
            Ir *ir = emit_list(fn, IR_LADDR, addr, list, index, NULL);
            ir->imm = stride;
            ir->cc = 1;
            store_fields(fn, addr, values, stride, b);
        }
        drop(lw, list);
        if (op == 11)
            for (int k = 0; k < stride; k++)
                push(lw, values[k]);
        return 1;
    }
    case 54:   /* GetNativeProperty `length` */
    case 46: { /* GetIterationVersion */
        Opnd list = pop(lw);
        int t = new_vreg(fn, C_INT);
        emit_list(fn, IR_LDM, t, list, null_opnd(), NULL)->imm = op == 54 ? LIST_LENGTH : LIST_VERSION;
        drop(lw, list);
        push(lw, vreg_opnd(t));
        return 1;
    }
    case 47: { /* GetIterationCount: [list, version] */
        Opnd version = pop(lw);
        Opnd list = pop(lw);
        int t = new_vreg(fn, C_INT);
        emit_list(fn, IR_LITCNT, t, list, version, NULL);
        drop(lw, list);
        push(lw, vreg_opnd(t));
        return 1;
    }
    case 55: { /* a list method: a = 2 add, 13 pop, 26 removeAt, 27 clear; b values an element, extra its Floats */
        int stride = (int)b;
        if (stride < 1 || stride > 16) {
            fn->failed = 1;
            return 1;
        }
        if (a == 2) {
            for (int k = stride - 1; k >= 0; k--)
                values[k] = pop(lw);
            if (extra & LIST_OWNS_ELEMENTS)
                values[0] = own(lw, values[0]); /* the list takes the reference */
            Opnd list = pop(lw);
            append_element(fn, list, values, stride, extra);
            drop(lw, list);
            push(lw, null_opnd());
        } else if (a == 13 && stride == 1) {
            Opnd list = pop(lw);
            int t = new_vreg(fn, (extra & 1) ? C_FLOAT : C_INT);
            emit_list(fn, IR_LPOP, t, list, null_opnd(), NULL);
            drop(lw, list);
            push(lw, vreg_opnd(t));
        } else if (a == 26 && stride == 1 && !(extra & 1)) {
            Opnd index = pop(lw);
            Opnd list = pop(lw);
            int position = new_vreg(fn, C_INT);
            emit_list(fn, IR_LIDX, position, list, index, NULL);
            Opnd args[2] = {list, vreg_opnd(position)};
            int t = emit_hcall(fn, jit_list_remove_at, 0, 1, args, 2);
            drop(lw, list);
            push(lw, vreg_opnd(t));
        } else if (a == 27) {
            Opnd list = pop(lw);
            if (extra & LIST_OWNS_ELEMENTS)
                emit_hcall(fn, jit_list_clear_owned, 0, 0, &list, 1);
            else
                emit_list(fn, IR_LCLEAR, -1, list, null_opnd(), NULL);
            drop(lw, list);
            push(lw, null_opnd());
        } else {
            fn->failed = 1;
        }
        return 1;
    }
    case 45: { /* SliceList: [list, start, end, step], each bound an Int or null */
        Opnd step = pop(lw), end = pop(lw), start = pop(lw), list = pop(lw);
        int64_t nulls = (start.kind == O_NULL ? 1 : 0) | (end.kind == O_NULL ? 2 : 0) | (step.kind == O_NULL ? 4 : 0);
        Opnd args[5] = {list, start, end, step, int_opnd(nulls)};
        args[0].list = 0;
        args[0].borrow = 0;
        Opnd made = vreg_opnd(emit_hcall(fn, (extra & LIST_OWNS_ELEMENTS) ? jit_list_slice_owned : jit_list_slice,
            1, 1, args, 5));
        drop(lw, list);
        made.list = 1;
        push(lw, made);
        return 1;
    }
    }
    return 0;
}

/*
 * Moves the stack into the canonical vregs of the block entries (one per depth and class), as a parallel move. The
 * operands in `keep` (a branch's condition) that a move would overwrite are copied first.
 */
static void materialize(Lowering *lw, Opnd *keep, int keep_count) {
    Function *fn = lw->fn;
    int dst[64];
    Opnd src[64];
    int n = 0;
    /* Lists cross into the next block owned. */
    for (int k = 0; k < lw->depth; k++)
        lw->stack[k] = own(lw, lw->stack[k]);
    for (int k = 0; k < lw->depth; k++) {
        Opnd o = lw->stack[k];
        int cls = opnd_class(fn, o);
        if (cls == C_NULL)
            continue;
        int d = stack_vreg(fn, k, cls);
        if (o.kind == O_VREG && o.vreg == d)
            continue;
        dst[n] = d;
        src[n] = o;
        n++;
    }
    for (int j = 0; j < keep_count; j++) {
        if (keep[j].kind != O_VREG)
            continue;
        for (int k = 0; k < n; k++) {
            if (dst[k] == keep[j].vreg) {
                keep[j] = vreg_opnd(mov_into(fn, new_vreg(fn, fn->vclass.items[keep[j].vreg]), keep[j]));
                break;
            }
        }
    }
    int done[64] = {0};
    int left = n;
    while (left > 0) {
        int progressed = 0;
        for (int k = 0; k < n; k++) {
            if (done[k])
                continue;
            int blocked = 0;
            for (int j = 0; j < n; j++) {
                if (!done[j] && j != k && src[j].kind == O_VREG && src[j].vreg == dst[k]) {
                    blocked = 1;
                    break;
                }
            }
            if (blocked)
                continue;
            mov_into(fn, dst[k], src[k]);
            done[k] = 1;
            left--;
            progressed = 1;
        }
        if (!progressed) {
            /* A cycle: copy one source aside. */
            for (int k = 0; k < n; k++) {
                if (!done[k] && src[k].kind == O_VREG) {
                    int saved = mov_into(fn, new_vreg(fn, fn->vclass.items[src[k].vreg]), src[k]);
                    int old = src[k].vreg;
                    for (int j = 0; j < n; j++)
                        if (!done[j] && src[j].kind == O_VREG && src[j].vreg == old)
                            src[j] = vreg_opnd(saved);
                    break;
                }
            }
        }
    }
    for (int k = 0; k < lw->depth; k++) {
        int cls = opnd_class(fn, lw->stack[k]);
        if (cls != C_NULL) {
            int list = lw->stack[k].list;
            lw->stack[k] = vreg_opnd(stack_vreg(fn, k, cls));
            lw->stack[k].list = (uint8_t)list;
        }
    }
}

static int fits32(int64_t v) {
    return v >= INT32_MIN && v <= INT32_MAX;
}

/* Two Ints compare in order exactly, as int64, as the machines and the C backend do (they compared as doubles until
 * 2026-12-13); fletvm_jit_set_exact_ints(0) or FLETVM_JIT_EXACT_INTS=0 brings the comparison as doubles back. */
static int jit_exact_ints = 1;

static int compare_ints(int cc, int64_t x, int64_t y) {
    switch (cc) {
    case CC_LT: return x < y;
    case CC_LE: return x <= y;
    case CC_GT: return x > y;
    case CC_GE: return x >= y;
    case CC_EQ: return x == y;
    default: return x != y;
    }
}

static int compare_doubles(int cc, double x, double y) {
    switch (cc) {
    case CC_LT: return x < y;
    case CC_LE: return x <= y;
    case CC_GT: return x > y;
    case CC_GE: return x >= y;
    case CC_EQ: return x == y || (x != x && y != y);
    default: return !(x == y || (x != x && y != y));
    }
}

static int swap_cc(int cc) {
    switch (cc) {
    case CC_LT: return CC_GT;
    case CC_LE: return CC_GE;
    case CC_GT: return CC_LT;
    case CC_GE: return CC_LE;
    default: return cc;
    }
}

/* Folds two Int constants: 1 with the result, 0 when the machine would fail (left to the code at run time). */
static int fold_int(int op, int64_t x, int64_t y, int64_t *out) {
    switch (op) {
    case IR_ADD: return !__builtin_add_overflow(x, y, out);
    case IR_SUB: return !__builtin_sub_overflow(x, y, out);
    case IR_MUL: return !__builtin_mul_overflow(x, y, out);
    case IR_DIV:
        if (y == 0 || (x == INT64_MIN && y == -1))
            return 0;
        *out = x / y;
        return 1;
    case IR_REM:
        if (y == 0 || (x == INT64_MIN && y == -1))
            return 0;
        *out = x % y;
        return 1;
    }
    return 0;
}

static void lower_arith(Lowering *lw, int bop, int left_kind, int top_kind) {
    Function *fn = lw->fn;
    Opnd b = pop(lw);
    Opnd a = pop(lw);
    static const int int_ops[] = {IR_ADD, IR_SUB, IR_MUL, IR_DIV, IR_REM};
    static const int float_ops[] = {IR_FADD, IR_FSUB, IR_FMUL, IR_FDIV, -1};
    if (left_kind == K_INT && top_kind == K_INT) {
        int op = int_ops[bop];
        int64_t folded;
        if (a.kind == O_INT && b.kind == O_INT && fold_int(op, a.i, b.i, &folded)) {
            push(lw, int_opnd(folded));
            return;
        }
        int t = new_vreg(fn, C_INT);
        Ir *ir = emit(fn, op);
        ir->dst = t;
        ir->a = a;
        ir->b = b;
        push(lw, vreg_opnd(t));
        return;
    }
    if (float_ops[bop] < 0) {
        fn->failed = 1;
        return;
    }
    a = to_float(fn, a);
    b = to_float(fn, b);
    if (a.kind == O_FLOAT && b.kind == O_FLOAT && !(bop == 3 && b.f == 0.0)) {
        double x = a.f, y = b.f;
        push(lw, float_opnd(bop == 0 ? x + y : bop == 1 ? x - y : bop == 2 ? x * y : x / y));
        return;
    }
    int t = new_vreg(fn, C_FLOAT);
    Ir *ir = emit(fn, float_ops[bop]);
    ir->dst = t;
    ir->a = a;
    ir->b = b;
    push(lw, vreg_opnd(t));
}

/*
 * A comparison (op 24..29). When `fuse` is set, the next instruction is a JumpIfFalse to block `target`: the branch is
 * emitted here (after the stack moves of the block's end) and 1 is answered.
 */
static int lower_compare(Lowering *lw, int op, int left_kind, int top_kind, int fuse, int target) {
    Function *fn = lw->fn;
    Opnd b = pop(lw);
    Opnd a = pop(lw);
    int cc = op == 24 ? CC_EQ : op == 25 ? CC_NE : op == 26 ? CC_LT : op == 27 ? CC_LE : op == 28 ? CC_GT : CC_GE;
    int cmp;
    if (cc == CC_EQ || cc == CC_NE) {
        int fl = left_kind == K_FLOAT || top_kind == K_FLOAT;
        int any_bool = left_kind == K_BOOL || top_kind == K_BOOL;
        if (fl && !any_bool) {
            cmp = CMP_FF;
        } else if (!fl && left_kind == top_kind) {
            cmp = CMP_II;
        } else {
            /* Values of two kinds are never equal. */
            Opnd result = int_opnd(cc == CC_NE);
            if (fuse) {
                materialize(lw, NULL, 0);
                if (!result.i) {
                    Ir *ir = emit(fn, IR_JMP);
                    ir->target = target;
                }
                return 1;
            }
            push(lw, result);
            return 0;
        }
    } else {
        cmp = left_kind == K_INT && top_kind == K_INT ? (jit_exact_ints ? CMP_II_X : CMP_II_D) : CMP_FF;
    }
    if (cmp == CMP_FF) {
        a = to_float(fn, a);
        b = to_float(fn, b);
    }
    /* Both constant: folded. */
    if (a.kind != O_VREG && b.kind != O_VREG) {
        int truth;
        if (cmp == CMP_II)
            truth = cc == CC_EQ ? a.i == b.i : a.i != b.i;
        else if (cmp == CMP_II_D)
            truth = compare_doubles(cc, (double)a.i, (double)b.i);
        else if (cmp == CMP_II_X)
            truth = compare_ints(cc, a.i, b.i);
        else
            truth = compare_doubles(cc, a.f, b.f);
        if (fuse) {
            materialize(lw, NULL, 0);
            if (!truth) {
                Ir *ir = emit(fn, IR_JMP);
                ir->target = target;
            }
            return 1;
        }
        push(lw, int_opnd(truth));
        return 0;
    }
    /* A constant on the left goes right. */
    if (a.kind != O_VREG) {
        Opnd t = a;
        a = b;
        b = t;
        cc = swap_cc(cc);
    }
    if (fuse) {
        Opnd keep[2] = {a, b};
        materialize(lw, keep, 2);
        Ir *ir = emit(fn, IR_BR);
        ir->cc = (uint8_t)cc;
        ir->cmp = (uint8_t)cmp;
        ir->a = keep[0];
        ir->b = keep[1];
        ir->target = target;
        return 1;
    }
    int t = new_vreg(fn, C_INT);
    Ir *ir = emit(fn, IR_CMP);
    ir->cc = (uint8_t)cc;
    ir->cmp = (uint8_t)cmp;
    ir->dst = t;
    ir->a = a;
    ir->b = b;
    push(lw, vreg_opnd(t));
    return 0;
}

static int record_is_leader(const int64_t *r) {
    return (r[F_FLAGS] & 1) != 0;
}

static int ends_block(int op) {
    return op == 31 || op == 32 || op == 56;
}

static Function *find_function(Unit *unit, int64_t id) {
    if (id < 0 || id >= unit->id_count || unit->index_of_id[id] < 0)
        return NULL;
    return &unit->functions[unit->index_of_id[id]];
}

/* The successors of every block, from its last instructions (NOPs skipped): a block ends in a jump, a return, a bail, a
 * conditional branch (then it falls through too), a conditional branch then a jump (jump threading makes those), or
 * falls into the next block. */
static void compute_succ(Function *fn) {
    int block_count = fn->blocks.count;
    for (int b = 0; b < block_count; b++) {
        Block *block = &fn->blocks.items[b];
        block->succ_count = 0;
        int falls = 1;
        int last = -1, before = -1;
        for (int i = block->end_ir - 1; i >= block->first_ir; i--) {
            if (fn->ir.items[i].op == IR_NOP)
                continue;
            if (last < 0) {
                last = i;
            } else {
                before = i;
                break;
            }
        }
        if (last >= 0) {
            Ir *ir = &fn->ir.items[last];
            if (ir->op == IR_JMP) {
                Ir *br = before >= 0 ? &fn->ir.items[before] : NULL;
                if (br != NULL && (br->op == IR_BR || br->op == IR_BRZ))
                    block->succ[block->succ_count++] = br->target;
                if (block->succ_count == 0 || block->succ[0] != ir->target)
                    block->succ[block->succ_count++] = ir->target;
                falls = 0;
            } else if (ir->op == IR_BR || ir->op == IR_BRZ) {
                block->succ[block->succ_count++] = ir->target;
            } else if (ir->op == IR_RET || ir->op == IR_BAIL) {
                falls = 0;
            }
        }
        if (falls && b + 1 < block_count && (block->succ_count == 0 || block->succ[0] != b + 1))
            block->succ[block->succ_count++] = b + 1;
        for (int k = 0; k < block->succ_count; k++)
            if (block->succ[k] < 0 || block->succ[k] >= block_count)
                fn->failed = 1;
    }
}

static void lower_function(Unit *unit, Function *fn) {
    JitFunctionInput *in = &fn->in;
    int n = in->record_count;
    const int64_t *rec = in->records;
    if (n == 0) {
        fn->failed = 1;
        return;
    }
    Lowering lw;
    memset(&lw, 0, sizeof lw);
    lw.fn = fn;
    int64_t min_ip = rec[F_IP], max_ip = rec[F_IP];
    for (int k = 0; k < n; k++) {
        int64_t ip = rec[k * RECORD + F_IP];
        if (ip < min_ip)
            min_ip = ip;
        if (ip > max_ip)
            max_ip = ip;
        if (rec[k * RECORD + F_DEPTH] > 31 || rec[k * RECORD + F_DEPTH] < 0)
            fn->failed = 1;
    }
    if (fn->failed || max_ip - min_ip > 1000000)
        return;
    lw.min_ip = (int)min_ip;
    lw.ip_span = (int)(max_ip - min_ip + 1);
    lw.block_of_ip = (int *)malloc(sizeof(int) * (size_t)lw.ip_span);
    for (int k = 0; k < lw.ip_span; k++)
        lw.block_of_ip[k] = -1;
    fn->local_vreg = (int *)malloc(sizeof(int) * (size_t)(in->local_count * 2 + 2));
    for (int k = 0; k < in->local_count * 2 + 2; k++)
        fn->local_vreg[k] = -1;
    fn->stack_vreg = (int *)malloc(sizeof(int) * 64 * 2);
    for (int k = 0; k < 128; k++)
        fn->stack_vreg[k] = -1;

    /* Blocks: a record starts one when a jump goes there, when it is the first, or when the one before ended one or
     * is not the instruction just before it. */
    int *first_record = (int *)malloc(sizeof(int) * (size_t)(n + 1));
    int block_count = 0;
    for (int k = 0; k < n; k++) {
        const int64_t *r = rec + k * RECORD;
        int leader = k == 0 || record_is_leader(r) || ends_block((int)rec[(k - 1) * RECORD + F_OP]) ||
            rec[(k - 1) * RECORD + F_IP] != r[F_IP] - 1;
        if (leader) {
            first_record[block_count++] = k;
            lw.block_of_ip[r[F_IP] - lw.min_ip] = block_count - 1;
        }
    }
    first_record[block_count] = n;
    /* The entry must be the first block: the function's entry point is its lowest reachable ip only when the
     * compiler put it first, which JitTier.flet checks. */
    for (int b = 0; b < block_count; b++) {
        Block block;
        memset(&block, 0, sizeof block);
        block.ip = (int)rec[first_record[b] * RECORD + F_IP];
        VEC_PUSH(fn->blocks, block);
    }

    /* Parameters arrive as locals 0..param_count-1. */
    for (int p = 0; p < in->param_count; p++)
        local_vreg(fn, p, class_of_kind(in->param_kinds[p]));
    /* The locals that hold lists: they own a reference each. */
    fn->list_local = (uint8_t *)calloc((size_t)in->local_count + 1, 1);
    for (int p = 0; p < in->param_count; p++)
        if (in->param_kinds[p] == K_LIST)
            fn->list_local[p] = 1;
    for (int k = 0; k < n; k++) {
        const int64_t *r = rec + k * RECORD;
        int64_t local = r[F_A];
        if (((r[F_OP] == 3 && r[F_EXTRA] == K_LIST) || (r[F_OP] == 4 && r[F_TOP] == K_LIST)) && local >= 0 &&
            local < in->local_count)
            fn->list_local[local] = 1;
    }

    for (int b = 0; b < block_count && !fn->failed; b++) {
        Block *block = &fn->blocks.items[b];
        block->first_ir = fn->ir.count;
        lw.block = b;
        const int64_t *head = rec + first_record[b] * RECORD;
        lw.depth = (int)head[F_DEPTH];
        for (int k = 0; k < lw.depth; k++) {
            int cls = (int)((head[F_STACK] >> (2 * k)) & 3);
            lw.stack[k] = cls == C_NULL ? null_opnd() : vreg_opnd(stack_vreg(fn, k, cls));
            lw.stack[k].list = (uint8_t)((head[F_LISTS] >> k) & 1);
        }
        int terminated = 0;
        for (int k = first_record[b]; k < first_record[b + 1] && !fn->failed; k++) {
            const int64_t *r = rec + k * RECORD;
            int op = (int)r[F_OP];
            int64_t a = r[F_A], bb = r[F_B], extra = r[F_EXTRA];
            int top = (int)r[F_TOP], left = (int)r[F_LEFT];
            const int64_t *next = k + 1 < first_record[b + 1] ? rec + (k + 1) * RECORD : NULL;
            switch (op) {
            case 0: /* LoadConstant: a = kind, extra = the value (an Int, a Bool, or a Float's index in the floats) */
                if (a == K_FLOAT) {
                    if (extra < 0 || extra >= unit->float_count) {
                        fn->failed = 1;
                        break;
                    }
                    push(&lw, float_opnd(unit->floats[extra]));
                } else if (a == K_NULL) {
                    push(&lw, null_opnd());
                } else {
                    push(&lw, int_opnd(a == K_BOOL ? extra != 0 : extra));
                }
                break;
            case 3: { /* LoadLocal: extra = the local's kind */
                int cls = class_of_kind((int)extra);
                if (a < 0 || a >= in->local_count || cls == C_NULL) {
                    fn->failed = 1;
                    break;
                }
                Opnd o = vreg_opnd(local_vreg(fn, (int)a, cls));
                if (extra == K_LIST) {
                    o.list = 1;
                    o.borrow = (int)a + 1;
                }
                push(&lw, o);
                break;
            }
            case 4: { /* StoreLocal */
                Opnd v = pop(&lw);
                int cls = opnd_class(fn, v);
                if (a < 0 || a >= in->local_count || cls == C_NULL) {
                    fn->failed = 1;
                    break;
                }
                int dst = local_vreg(fn, (int)a, cls);
                if (v.list) {
                    /* x = x keeps x as it is; else the new list is owned, the old one released. */
                    if (v.borrow == (int)a + 1)
                        break;
                    v = own(&lw, v);
                    own_borrowers(&lw, (int)a);
                    detach(&lw, dst);
                    emit_rc(fn, IR_RELEASE, vreg_opnd(dst));
                    mov_into(fn, dst, v);
                    break;
                }
                detach(&lw, dst);
                /* The value just computed into a temporary nobody else reads: computed into the local instead. */
                Ir *last = fn->ir.count > block->first_ir ? &fn->ir.items[fn->ir.count - 1] : NULL;
                int shared = 0;
                for (int j = 0; j < lw.depth; j++)
                    if (lw.stack[j].kind == O_VREG && v.kind == O_VREG && lw.stack[j].vreg == v.vreg)
                        shared = 1;
                if (v.kind == O_VREG && last != NULL && last->dst == v.vreg && !shared && last->op != IR_CALL &&
                    v.vreg != dst) {
                    int is_local = 0;
                    for (int j = 0; j < in->local_count * 2; j++)
                        if (fn->local_vreg[j] == v.vreg)
                            is_local = 1;
                    for (int j = 0; j < 128; j++)
                        if (fn->stack_vreg[j] == v.vreg)
                            is_local = 1;
                    if (!is_local) {
                        last->dst = dst;
                        break;
                    }
                }
                mov_into(fn, dst, v);
                break;
            }
            case 13:
            case 80: /* CheckType, CastType: extra = the kind checked; a Float check of an Int converts it */
                if (extra == K_FLOAT && top == K_INT) {
                    Opnd v = pop(&lw);
                    push(&lw, to_float(fn, v));
                }
                break;
            case 15: /* CopyValue: a scalar is its own copy */
                break;
            case 16: { /* Duplicate */
                if (lw.depth < 1) {
                    fn->failed = 1;
                    break;
                }
                push(&lw, dup_value(&lw, lw.stack[lw.depth - 1]));
                break;
            }
            case 17: case 18: case 19: case 20: case 21:
                lower_arith(&lw, op - 17, left, top);
                break;
            case 22: { /* Negate */
                Opnd v = pop(&lw);
                if (top == K_FLOAT) {
                    if (v.kind == O_FLOAT) {
                        push(&lw, float_opnd(-v.f));
                        break;
                    }
                    int t = new_vreg(fn, C_FLOAT);
                    Ir *ir = emit(fn, IR_FNEG);
                    ir->dst = t;
                    ir->a = v;
                    push(&lw, vreg_opnd(t));
                } else {
                    if (v.kind == O_INT && v.i != INT64_MIN) {
                        push(&lw, int_opnd(-v.i));
                        break;
                    }
                    int t = new_vreg(fn, C_INT);
                    Ir *ir = emit(fn, IR_NEG);
                    ir->dst = t;
                    ir->a = v;
                    push(&lw, vreg_opnd(t));
                }
                break;
            }
            case 23: /* Not */
            case 30: { /* ToBoolean */
                if (op == 23 && next != NULL && next[F_OP] == 32 && !record_is_leader(next)) {
                    /* `!x` then JumpIfFalse: jump when x is not 0. */
                    Opnd v = pop(&lw);
                    int target = block_at(&lw, next[F_A]);
                    if (v.kind == O_INT) {
                        materialize(&lw, NULL, 0);
                        if (v.i != 0) {
                            Ir *ir = emit(fn, IR_JMP);
                            ir->target = target;
                        }
                    } else {
                        Opnd keep[1] = {v};
                        materialize(&lw, keep, 1);
                        Ir *ir = emit(fn, IR_BR);
                        ir->cc = CC_EQ;
                        ir->cmp = CMP_II;
                        ir->a = keep[0];
                        ir->b = int_opnd(0);
                        ir->target = target;
                    }
                    k++;
                    terminated = 1;
                    break;
                }
                Opnd v = pop(&lw);
                if (v.kind == O_INT) {
                    push(&lw, int_opnd(op == 23 ? v.i == 0 : v.i != 0));
                    break;
                }
                int t = new_vreg(fn, C_INT);
                Ir *ir = emit(fn, op == 23 ? IR_NOT : IR_BOOL);
                ir->dst = t;
                ir->a = v;
                push(&lw, vreg_opnd(t));
                break;
            }
            case 24: case 25: case 26: case 27: case 28: case 29: {
                int fuse = next != NULL && next[F_OP] == 32 && !record_is_leader(next);
                int target = fuse ? block_at(&lw, next[F_A]) : -1;
                if (lower_compare(&lw, op, left, top, fuse, target)) {
                    k++;
                    terminated = 1;
                }
                break;
            }
            case 31: { /* Jump */
                materialize(&lw, NULL, 0);
                int target = block_at(&lw, a);
                if (target < 0)
                    fn->failed = 1;
                if (target != b + 1) {
                    Ir *ir = emit(fn, IR_JMP);
                    ir->target = target;
                }
                terminated = 1;
                break;
            }
            case 32: { /* JumpIfFalse */
                Opnd v = pop(&lw);
                int target = block_at(&lw, a);
                if (target < 0) {
                    fn->failed = 1;
                    break;
                }
                if (v.kind == O_INT) {
                    materialize(&lw, NULL, 0);
                    if (v.i == 0) {
                        Ir *ir = emit(fn, IR_JMP);
                        ir->target = target;
                    }
                } else {
                    Opnd keep[1] = {v};
                    materialize(&lw, keep, 1);
                    Ir *ir = emit(fn, IR_BRZ);
                    ir->a = keep[0];
                    ir->target = target;
                }
                terminated = 1;
                break;
            }
            case 33: { /* CallFlet: a = callee id, b = argument count */
                Function *callee = find_function(unit, a);
                if (callee == NULL || bb != callee->in.param_count || bb > lw.depth) {
                    fn->failed = 1;
                    break;
                }
                Opnd argv[32];
                for (int j = (int)bb - 1; j >= 0; j--)
                    argv[j] = pop(&lw);
                int arg_start = fn->args.count;
                for (int j = 0; j < bb; j++) {
                    Opnd o = argv[j];
                    if (callee->in.param_kinds[j] == K_FLOAT)
                        o = to_float(fn, o);
                    /* The callee owns its list parameters. */
                    o = own(&lw, o);
                    VEC_PUSH(fn->args, o);
                }
                int rk = callee->in.return_kind;
                Ir *ir = emit(fn, IR_CALL);
                ir->callee = unit->index_of_id[a];
                ir->arg_start = arg_start;
                ir->arg_count = (int)bb;
                if (rk == K_VALUES) {
                    for (int k = 0; k < callee->in.ret_count; k++) {
                        int t = new_vreg(fn, class_of_kind(callee->in.ret_kinds[k]));
                        Ir *load = emit(fn, IR_LDRET);
                        load->dst = t;
                        load->a = int_opnd(k);
                        push(&lw, vreg_opnd(t));
                    }
                } else if (rk == K_NULL) {
                    push(&lw, null_opnd());
                } else {
                    int t = new_vreg(fn, class_of_kind(rk));
                    ir->dst = t;
                    Opnd result = vreg_opnd(t);
                    result.list = rk == K_LIST;
                    push(&lw, result);
                }
                break;
            }
            case 49: { /* CheckRangeStep: a step of 0 fails */
                Opnd v = lw.depth > 0 ? lw.stack[lw.depth - 1] : null_opnd();
                if (v.kind == O_INT) {
                    if (v.i == 0)
                        emit(fn, IR_BAIL);
                } else {
                    Ir *ir = emit(fn, IR_CHECKNZ);
                    ir->a = v;
                }
                break;
            }
            case 56: /* Return */
                if (in->return_kind == K_VALUES) {
                    Opnd values[MAX_RETURNS];
                    for (int k = in->ret_count - 1; k >= 0; k--)
                        values[k] = pop(&lw);
                    for (int k = 0; k < in->ret_count; k++) {
                        Ir *st = emit(fn, IR_STRET);
                        st->a = in->ret_kinds[k] == K_FLOAT ? to_float(fn, values[k]) : values[k];
                        st->b = int_opnd(k);
                    }
                    release_all(&lw);
                    Ir *ir = emit(fn, IR_RET);
                    ir->a = null_opnd();
                    terminated = 1;
                    break;
                }
                {
                Opnd v = pop(&lw);
                if (in->return_kind == K_FLOAT)
                    v = to_float(fn, v);
                v = own(&lw, v);
                release_all(&lw);
                Ir *ir = emit(fn, IR_RET);
                ir->a = in->return_kind == K_NULL ? null_opnd() : v;
                terminated = 1;
                break;
            }
            case 57: /* Pop */
                drop(&lw, pop(&lw));
                break;
            case 41: case 43: case 48: case 11: case 12: case 54: case 46: case 47: case 55: case 45:
                lower_list(&lw, op, a, bb, extra);
                break;
            /* JitTier.flet's stack moves for records it flattens into their fields. */
            case 200: { /* PICK: of the top a values keep the extra (at least one) from the b-th on */
                int w = extra < 1 ? 1 : (int)extra;
                if (a < 1 || bb < 0 || bb + w > a || a > lw.depth) {
                    fn->failed = 1;
                    break;
                }
                Opnd keep[32];
                for (int j = 0; j < w; j++)
                    keep[j] = lw.stack[lw.depth - a + bb + j];
                for (int j = 0; j < a; j++)
                    if (j < bb || j >= bb + w)
                        drop(&lw, lw.stack[lw.depth - a + j]);
                lw.depth -= (int)a;
                for (int j = 0; j < w; j++)
                    push(&lw, keep[j]);
                break;
            }
            case 201: { /* REPLACE: the extra (at least one) values on top become the b-th on of the a values under them */
                int w = extra < 1 ? 1 : (int)extra;
                if (a < 1 || bb < 0 || bb + w > a || a + w > lw.depth) {
                    fn->failed = 1;
                    break;
                }
                int base = lw.depth - w - (int)a + (int)bb;
                for (int j = 0; j < w; j++) {
                    drop(&lw, lw.stack[base + j]);
                    lw.stack[base + j] = lw.stack[lw.depth - w + j];
                }
                lw.depth -= w;
                break;
            }
            case 202: /* DUPN: the top a values again */
                if (a < 1 || a > lw.depth || lw.depth + a > 31) {
                    fn->failed = 1;
                    break;
                }
                for (int j = 0; j < a; j++)
                    push(&lw, dup_value(&lw, lw.stack[lw.depth - a]));
                break;
            case 203: /* POPN */
                if (a < 0 || a > lw.depth) {
                    fn->failed = 1;
                    break;
                }
                for (int j = 0; j < a; j++)
                    drop(&lw, pop(&lw));
                break;
            case 204: /* CONV: the Int a below the top becomes its Float */
                if (a < 0 || a >= lw.depth) {
                    fn->failed = 1;
                    break;
                }
                lw.stack[lw.depth - 1 - a] = to_float(fn, lw.stack[lw.depth - 1 - a]);
                break;
            case 205: /* nothing (a record copy or check) */
                break;
            /* Objects of classes the JIT keeps: lists of one element, its fields. */
            case 210: { /* GetObjectField: a = the field, b = its kind */
                Opnd object = pop(&lw);
                int data = new_vreg(fn, C_INT);
                emit_list(fn, IR_LDM, data, object, null_opnd(), NULL)->imm = LIST_DATA;
                int t = new_vreg(fn, bb == K_FLOAT ? C_FLOAT : C_INT);
                emit_list(fn, IR_LDM, t, vreg_opnd(data), null_opnd(), NULL)->imm = 8 * a;
                drop(&lw, object);
                push(&lw, vreg_opnd(t));
                break;
            }
            /* Enums JitTier.flet flattens: the variant, then a value per payload position. */
            case 221: { /* MakeEnum: a = the variant, b = its payload count, extra = Floats mask * 64 + values */
                int total = (int)(extra % 64);
                int64_t mask = extra / 64;
                if (bb < 0 || bb + 1 > total || total > 16 || bb > lw.depth) {
                    fn->failed = 1;
                    break;
                }
                Opnd payload[16];
                for (int j = (int)bb - 1; j >= 0; j--)
                    payload[j] = pop(&lw);
                push(&lw, int_opnd(a));
                for (int j = 1; j < total; j++) {
                    int is_float = (int)((mask >> j) & 1);
                    if (j - 1 < bb)
                        push(&lw, is_float ? to_float(fn, payload[j - 1]) : payload[j - 1]);
                    else
                        push(&lw, is_float ? float_opnd(0.0) : int_opnd(0));
                }
                break;
            }
            case 216: /* whether an Error is pending (after a call in a try region) */
                push(&lw, vreg_opnd(emit_hcall(fn, jit_error_pending, 0, 1, NULL, 0)));
                break;
            case 217: { /* the pending Error, taken (the catch's value) */
                Opnd error = vreg_opnd(emit_hcall(fn, jit_error_take, 0, 1, NULL, 0));
                error.list = 1;
                push(&lw, error);
                break;
            }
            case 218: /* a bail when an Error is pending (a call out of any try region) */
                emit_hcall(fn, jit_error_none, 1, 0, NULL, 0);
                break;
            case 219: { /* Throw out of any try region: the Error waits for the caller */
                Opnd error = own(&lw, pop(&lw));
                error.list = 0;
                emit_hcall(fn, jit_error_throw, 0, 0, &error, 1);
                break;
            }
            case 220: { /* CreateError: [code, message] -> an Error holding both */
                Opnd args[2];
                args[1] = own(&lw, pop(&lw));
                args[0] = own(&lw, pop(&lw));
                args[0].list = args[1].list = 0;
                Opnd error = vreg_opnd(emit_hcall(fn, jit_error_new, 1, 1, args, 2));
                error.list = 1;
                push(&lw, error);
                break;
            }
            case 226: { /* an Error's code (a = 0) or message (1): a String of its own */
                Opnd error = pop(&lw);
                int data = new_vreg(fn, C_INT);
                emit_list(fn, IR_LDM, data, error, null_opnd(), NULL)->imm = LIST_DATA;
                int t = new_vreg(fn, C_INT);
                emit_list(fn, IR_LDM, t, vreg_opnd(data), null_opnd(), NULL)->imm = 8 * (int)a;
                Opnd text = vreg_opnd(t);
                emit_rc(fn, IR_RETAIN, text);
                text.list = 1;
                drop(&lw, error);
                push(&lw, text);
                break;
            }
            case 214: { /* Tag: the object b slots below the top becomes a value of an interface. */
                if (bb < 0 || bb >= lw.depth) {
                    fn->failed = 1;
                    break;
                }
                Opnd object = lw.stack[lw.depth - 1 - bb];
                Opnd tag = int_opnd(a);
                emit_list(fn, IR_STM, -1, object, null_opnd(), &tag)->imm = LIST_TAG;
                break;
            }
            case 215: { /* the tag of the object on top (an interface's dispatcher compares it with each class) */
                Opnd object = pop(&lw);
                int t = new_vreg(fn, C_INT);
                emit_list(fn, IR_LDM, t, object, null_opnd(), NULL)->imm = LIST_TAG;
                drop(&lw, object);
                push(&lw, vreg_opnd(t));
                break;
            }
            case 213: { /* SETF under: [value, object] -> the value, stored in field a (of kind b) of the object */
                Opnd object = pop(&lw);
                Opnd v = pop(&lw);
                if (bb == K_FLOAT)
                    v = to_float(fn, v);
                if (v.kind == O_NULL || a < 0 || a > 63) {
                    fn->failed = 1;
                    break;
                }
                int data = new_vreg(fn, C_INT);
                emit_list(fn, IR_LDM, data, object, null_opnd(), NULL)->imm = LIST_DATA;
                emit_list(fn, IR_STM, -1, vreg_opnd(data), null_opnd(), &v)->imm = 8 * a;
                drop(&lw, object);
                push(&lw, v);
                break;
            }
            case 260: { /* MakeClosure: a = the function's id, b = its cells on the stack (lists of one value) */
                if (bb < 0 || bb > 15 || bb > lw.depth) {
                    fn->failed = 1;
                    break;
                }
                Opnd items[16];
                for (int j = (int)bb; j >= 1; j--)
                    items[j] = own(&lw, pop(&lw));
                items[0] = int_opnd(a);
                Opnd args[1] = {int_opnd(bb + 1)};
                Opnd closure = vreg_opnd(emit_hcall(fn, jit_closure_new, 1, 1, args, 1));
                append_element(fn, closure, items, (int)bb + 1, 0);
                closure.list = 1;
                push(&lw, closure);
                break;
            }
            case 261: { /* MakeCell: the top value (of kind b) becomes the one value of a new cell */
                if (lw.depth < 1) {
                    fn->failed = 1;
                    break;
                }
                Opnd v = pop(&lw);
                if (bb == K_FLOAT)
                    v = to_float(fn, v);
                Opnd cell = vreg_opnd(emit_hcall(fn, jit_cell_new, 1, 1, NULL, 0));
                append_element(fn, cell, &v, 1, bb == K_FLOAT ? 1 : 0);
                cell.list = 1;
                push(&lw, cell);
                break;
            }
            case 225: { /* MakeEnum of one payload value at position b: a = the variant, extra = Floats mask * 64 + values */
                int total = (int)(extra % 64);
                int64_t mask = extra / 64;
                if (bb < 1 || bb >= total || total > 16 || lw.depth < 1) {
                    fn->failed = 1;
                    break;
                }
                Opnd payload = pop(&lw);
                push(&lw, int_opnd(a));
                for (int j = 1; j < total; j++) {
                    int is_float = (int)((mask >> j) & 1);
                    if (j == bb)
                        push(&lw, is_float ? to_float(fn, payload) : payload);
                    else
                        push(&lw, is_float ? float_opnd(0.0) : int_opnd(0));
                }
                break;
            }
            case 224: { /* Equality of two enum values: a = values each, b = Floats mask, extra 1 for != */
                if (a < 1 || a > 16 || 2 * a > lw.depth) {
                    fn->failed = 1;
                    break;
                }
                Opnd right[16], left[16];
                for (int j = (int)a - 1; j >= 0; j--)
                    right[j] = pop(&lw);
                for (int j = (int)a - 1; j >= 0; j--)
                    left[j] = pop(&lw);
                /* The count of positions that differ, then compared with 0. */
                for (int j = 0; j < a; j++) {
                    int kind = ((bb >> j) & 1) ? K_FLOAT : K_INT;
                    push(&lw, left[j]);
                    push(&lw, right[j]);
                    lower_compare(&lw, 25, kind, kind, 0, -1);
                    if (j > 0)
                        lower_arith(&lw, 0, K_INT, K_INT);
                }
                push(&lw, int_opnd(0));
                lower_compare(&lw, extra ? 25 : 24, K_INT, K_INT, 0, -1);
                break;
            }
            case 222:   /* IsEnumVariant: a = the enum's values, b = the variant */
            case 223: { /* GetEnumPayload: a = the enum's values, b = the position, extra = the variants without it */
                if (a < 1 || a > 16 || a > lw.depth || (op == 223 && (bb < 0 || bb + 1 >= a))) {
                    fn->failed = 1;
                    break;
                }
                Opnd values[16];
                for (int j = (int)a - 1; j >= 0; j--)
                    values[j] = pop(&lw);
                Opnd tag = values[0];
                if (op == 222) {
                    if (tag.kind == O_INT) {
                        push(&lw, int_opnd(tag.i == bb));
                        break;
                    }
                    int t = new_vreg(fn, C_INT);
                    Ir *c = emit(fn, IR_CMP);
                    c->dst = t;
                    c->a = tag;
                    c->b = int_opnd(bb);
                    c->cc = CC_EQ;
                    c->cmp = CMP_II;
                    push(&lw, vreg_opnd(t));
                    break;
                }
                for (int v = 0; v < 62; v++) {
                    if (!((extra >> v) & 1))
                        continue;
                    if (tag.kind == O_INT) {
                        if (tag.i == v)
                            emit(fn, IR_BAIL);
                        continue;
                    }
                    int t = new_vreg(fn, C_INT);
                    Ir *c = emit(fn, IR_CMP);
                    c->dst = t;
                    c->a = tag;
                    c->b = int_opnd(v);
                    c->cc = CC_NE;
                    c->cmp = CMP_II;
                    Ir *check = emit(fn, IR_CHECKNZ);
                    check->a = vreg_opnd(t);
                }
                /* The values not taken (a String of the other variant of a Result) are let go. */
                for (int j = 1; j < a; j++)
                    if (j != bb + 1)
                        drop(&lw, values[j]);
                push(&lw, values[bb + 1]);
                break;
            }
            /* Sets (jit_set_*). */
            case 252: { /* CreateCollection of a Set */
                Opnd args[2] = {int_opnd(2), int_opnd(4)};
                Opnd set = vreg_opnd(emit_hcall(fn, jit_list_new, 1, 1, args, 2));
                set.list = 1;
                push(&lw, set);
                break;
            }
            case 253: { /* add (a = 1), contains (2), remove (3): [set, key] -> Bool */
                if (a < 1 || a > 3) {
                    fn->failed = 1;
                    break;
                }
                Opnd key = pop(&lw);
                Opnd set = pop(&lw);
                Opnd args[3] = {int_opnd(a), set, key};
                args[1].list = 0;
                args[1].borrow = 0;
                int t = emit_hcall(fn, jit_set_method, 0, 1, args, 3);
                /* -1 (memory ran out) fails the CHECKNZ of t + 1. */
                int ok = new_vreg(fn, C_INT);
                Ir *sum = emit(fn, IR_ADD);
                sum->dst = ok;
                sum->a = vreg_opnd(t);
                sum->b = int_opnd(1);
                Ir *check = emit(fn, IR_CHECKNZ);
                check->a = vreg_opnd(ok);
                drop(&lw, set);
                push(&lw, vreg_opnd(t));
                push(&lw, int_opnd(1));
                lower_arith(&lw, 1, K_INT, K_INT);
                break;
            }
            case 254: { /* GetIterationItem of a set: [set, index, version] -> the key */
                Opnd version = pop(&lw);
                Opnd index = pop(&lw);
                Opnd set = pop(&lw);
                emit_list(fn, IR_LITCNT, new_vreg(fn, C_INT), set, version, NULL);
                Opnd args[2] = {set, index};
                args[0].list = 0;
                args[0].borrow = 0;
                int t = emit_hcall(fn, jit_set_item, 0, 1, args, 2);
                drop(&lw, set);
                push(&lw, vreg_opnd(t));
                break;
            }
            /* Deques (jit_deque_*). */
            case 250: { /* CreateCollection of a Deque */
                Opnd args[2] = {int_opnd(1), int_opnd(4)};
                Opnd deque = vreg_opnd(emit_hcall(fn, jit_list_new, 1, 1, args, 2));
                deque.list = 1;
                push(&lw, deque);
                break;
            }
            case 251: { /* a Deque method: a = 1 pushBack, 2 pushFront, 3 popFront, 4 popBack */
                if (a < 1 || a > 4) {
                    fn->failed = 1;
                    break;
                }
                Opnd value = a <= 2 ? pop(&lw) : int_opnd(0);
                Opnd deque = pop(&lw);
                Opnd target = deque;
                target.list = 0;
                target.borrow = 0;
                if (a <= 2) {
                    Opnd args[3] = {target, value, int_opnd(a == 2)};
                    emit_hcall(fn, jit_deque_push, 1, 1, args, 3);
                    drop(&lw, deque);
                    push(&lw, null_opnd());
                    break;
                }
                /* An empty deque fails the pop on the machine: the code bails out first. */
                int length = new_vreg(fn, C_INT);
                emit_list(fn, IR_LDM, length, deque, null_opnd(), NULL)->imm = LIST_LENGTH;
                Ir *check = emit(fn, IR_CHECKNZ);
                check->a = vreg_opnd(length);
                Opnd args[2] = {target, int_opnd(a == 3)};
                int t = emit_hcall(fn, jit_deque_pop, 0, 1, args, 2);
                drop(&lw, deque);
                push(&lw, vreg_opnd(t));
                break;
            }
            /* Strings (jit_str_*). */
            case 240: { /* LoadConstant of a String: a = its place among the unit's */
                if (a < 0 || a >= unit->string_count) {
                    fn->failed = 1;
                    break;
                }
                int t = new_vreg(fn, C_INT);
                mov_into(fn, t, int_opnd(unit->strings[a]));
                Opnd text = vreg_opnd(t);
                text.list = 1;
                push(&lw, text);
                break;
            }
            case 241:   /* + of two Strings */
            case 242: { /* == (a = 0) and != (a = 1) of two Strings */
                Opnd right = pop(&lw);
                Opnd left = pop(&lw);
                Opnd args[2] = {left, right};
                for (int j = 0; j < 2; j++) {
                    args[j].list = 0;
                    args[j].borrow = 0;
                }
                int t = emit_hcall(fn, op == 241 ? jit_str_concat : jit_str_equal, op == 241, 1, args, 2);
                drop(&lw, left);
                drop(&lw, right);
                Opnd result = vreg_opnd(t);
                if (op == 241) {
                    result.list = 1;
                    push(&lw, result);
                } else if (a) {
                    push(&lw, result);
                    push(&lw, int_opnd(0));
                    lower_compare(&lw, 24, K_INT, K_INT, 0, -1);
                } else {
                    push(&lw, result);
                }
                break;
            }
            case 243: { /* str() of an Int (a = 2) or a Bool (a = 1) */
                Opnd value = pop(&lw);
                Opnd args[2] = {value, int_opnd(a)};
                Opnd made = vreg_opnd(emit_hcall(fn, jit_str_of_value, 1, 1, args, 2));
                made.list = 1;
                push(&lw, made);
                break;
            }
            case 244: { /* a String method: a = its code (stringMethodCode), b = its arguments */
                if (bb < 0 || bb > 2 || bb + 1 > lw.depth || a < 1 || a > 9) {
                    fn->failed = 1;
                    break;
                }
                Opnd given[2] = {int_opnd(0), int_opnd(0)};
                for (int j = (int)bb - 1; j >= 0; j--)
                    given[j] = pop(&lw);
                Opnd receiver = pop(&lw);
                Opnd args[5] = {int_opnd(a), receiver, given[0], given[1], int_opnd(bb)};
                for (int j = 1; j < 4; j++) {
                    args[j].list = 0;
                    args[j].borrow = 0;
                }
                int t = emit_hcall(fn, jit_str_method, 1, 1, args, 5);
                drop(&lw, receiver);
                for (int j = 0; j < bb; j++)
                    drop(&lw, given[j]);
                Opnd result = vreg_opnd(t);
                if (a <= 4) {
                    push(&lw, result);
                    push(&lw, int_opnd(a == 4 ? 2 : 1));
                    lower_arith(&lw, 1, K_INT, K_INT);
                } else {
                    result.list = 1;
                    push(&lw, result);
                }
                break;
            }
            /* Maps (jit_map_*): a = 1 when the values are Floats. */
            case 230: { /* CreateMap: a [key, value] pairs on the stack, b 1 when the values are Floats */
                if (a < 0 || a > 16 || 2 * a > lw.depth) {
                    fn->failed = 1;
                    break;
                }
                Opnd pairs[32];
                for (int j = (int)(2 * a) - 1; j >= 0; j--)
                    pairs[j] = pop(&lw);
                Opnd args[2] = {int_opnd(2), int_opnd(a)};
                Opnd map = vreg_opnd(emit_hcall(fn, jit_list_new, 1, 1, args, 2));
                for (int j = 0; j < a; j++) {
                    Opnd put[3] = {map, pairs[2 * j], int_opnd(0)};
                    int addr = emit_hcall(fn, jit_map_put, 1, 1, put, 3);
                    Opnd v = bb ? to_float(fn, pairs[2 * j + 1]) : pairs[2 * j + 1];
                    emit_list(fn, IR_STM, -1, vreg_opnd(addr), null_opnd(), &v)->imm = 0;
                }
                map.list = 1;
                push(&lw, map);
                break;
            }
            case 231: { /* GetIndex, LoadReference: [map, key] -> the value; b 1 for String keys */
                Opnd key = pop(&lw);
                Opnd map = pop(&lw);
                Opnd args[3] = {map, key, int_opnd(bb)};
                for (int j = 0; j < 2; j++) {
                    args[j].list = 0;
                    args[j].borrow = 0;
                }
                int addr = emit_hcall(fn, jit_map_get, 1, 1, args, 3);
                int t = new_vreg(fn, a ? C_FLOAT : C_INT);
                emit_list(fn, IR_LDM, t, vreg_opnd(addr), null_opnd(), NULL)->imm = 0;
                drop(&lw, map);
                drop(&lw, key);
                push(&lw, vreg_opnd(t));
                break;
            }
            case 232: { /* SetIndex, StoreReference: [map, key, value]; b 1 when the value stays, extra 1 for String
                         * keys (a new one takes a reference of the map's) */
                Opnd value = pop(&lw);
                Opnd key = pop(&lw);
                Opnd map = pop(&lw);
                Opnd args[3] = {map, key, int_opnd(extra)};
                for (int j = 0; j < 2; j++) {
                    args[j].list = 0;
                    args[j].borrow = 0;
                }
                int addr = emit_hcall(fn, jit_map_put, 1, 1, args, 3);
                Opnd v = a ? to_float(fn, value) : value;
                emit_list(fn, IR_STM, -1, vreg_opnd(addr), null_opnd(), &v)->imm = 0;
                drop(&lw, map);
                drop(&lw, key);
                if (bb)
                    push(&lw, v);
                break;
            }
            case 233: { /* containsKey: [map, key] -> Bool; a 1 for String keys */
                Opnd key = pop(&lw);
                Opnd map = pop(&lw);
                Opnd args[3] = {map, key, int_opnd(a)};
                for (int j = 0; j < 2; j++) {
                    args[j].list = 0;
                    args[j].borrow = 0;
                }
                int t = emit_hcall(fn, jit_map_has, 0, 1, args, 3);
                drop(&lw, map);
                drop(&lw, key);
                push(&lw, vreg_opnd(t));
                break;
            }
            case 234: { /* GetIterationItem of a map: [map, index, version] -> the key */
                Opnd version = pop(&lw);
                Opnd index = pop(&lw);
                Opnd map = pop(&lw);
                emit_list(fn, IR_LITCNT, new_vreg(fn, C_INT), map, version, NULL);
                int addr = new_vreg(fn, C_INT);
                emit_list(fn, IR_LADDR, addr, map, index, NULL)->imm = 2;
                int t = new_vreg(fn, C_INT);
                emit_list(fn, IR_LDM, t, vreg_opnd(addr), null_opnd(), NULL)->imm = 0;
                drop(&lw, map);
                Opnd key = vreg_opnd(t);
                if (a) {
                    /* A String key of the map's: the stack takes a reference of its own. */
                    emit_rc(fn, IR_RETAIN, key);
                    key.list = 1;
                }
                push(&lw, key);
                break;
            }
            case 212: { /* CopyValue of a struct: a copy of the list of one element */
                Opnd object = pop(&lw);
                Opnd args[5] = {object, int_opnd(0), int_opnd(0), int_opnd(0), int_opnd(7)};
                args[0].list = 0;
                args[0].borrow = 0;
                Opnd made = vreg_opnd(emit_hcall(fn, jit_list_slice, 1, 1, args, 5));
                drop(&lw, object);
                made.list = 1;
                push(&lw, made);
                break;
            }
            case 211: { /* SetObjectField, InitializeObjectField: [object, value], the value stays */
                Opnd v = pop(&lw);
                Opnd object = pop(&lw);
                if (bb == K_FLOAT)
                    v = to_float(fn, v);
                if (v.kind == O_NULL || a < 0 || a > 63) {
                    fn->failed = 1;
                    break;
                }
                int data = new_vreg(fn, C_INT);
                emit_list(fn, IR_LDM, data, object, null_opnd(), NULL)->imm = LIST_DATA;
                emit_list(fn, IR_STM, -1, vreg_opnd(data), null_opnd(), &v)->imm = 8 * a;
                drop(&lw, object);
                push(&lw, v);
                break;
            }
            default:
                fn->failed = 1;
                break;
            }
            if (fn->failed && getenv("FLETVM_JIT_DUMP") != NULL) {
                fprintf(stderr, "#fletvm-jit lowering failed: function %d record %d op %d a %lld b %lld depth %d\n",
                    in->id, k, op, (long long)a, (long long)bb, lw.depth);
                for (int j = first_record[b]; j <= k; j++)
                    fprintf(stderr, "  record %d: op %lld a %lld b %lld depth %lld extra %lld\n", j,
                        (long long)rec[j * RECORD + F_OP], (long long)rec[j * RECORD + F_A],
                        (long long)rec[j * RECORD + F_B], (long long)rec[j * RECORD + F_DEPTH],
                        (long long)rec[j * RECORD + F_EXTRA]);
                break;
            }
            if (terminated)
                break;
        }
        if (!terminated && !fn->failed) {
            /* Falls into the next block. */
            materialize(&lw, NULL, 0);
            if (b + 1 >= block_count)
                fn->failed = 1;
        }
        block = &fn->blocks.items[b];
        block->end_ir = fn->ir.count;
    }
    if (!fn->failed)
        compute_succ(fn);
    free(first_record);
    free(lw.block_of_ip);
}

/* ------------------------------------------------------------------------------------------------------------------
 * Inlining
 *
 * A call to a small function of the unit that calls nothing becomes a copy of its code: its parameters are copies of
 * the arguments, each of its returns a jump to the rest of the caller's block, its returned values moves into the
 * call's. The values then stay in registers where the call was (nothing is spilled around it, nothing goes through the
 * return area in memory). A bail inside the copy is a bail of the caller, which the machine reruns from the start, as
 * it reruns any compiled call that bails. The copy keeps the callee's reference counting: it owns its list parameters
 * and releases its list locals, as the callee does.
 * ---------------------------------------------------------------------------------------------------------------- */

static void free_block_sets(Function *fn);

enum { INLINE_MAX_IR = 64, INLINE_MAX_BLOCKS = 16, INLINE_MAX_GROWTH = 2048 };

/* The callee's size, or -1 when it is not copied. */
static int inline_size(Function *fn, Function *callee) {
    if (callee == fn || callee->failed || callee->blocks.count == 0 || callee->blocks.count > INLINE_MAX_BLOCKS ||
        callee->local_vreg == NULL)
        return -1;
    int size = 0;
    for (int i = 0; i < callee->ir.count; i++) {
        int op = callee->ir.items[i].op;
        if (op == IR_NOP)
            continue;
        if (op == IR_CALL || op == IR_LDRET)
            return -1;
        size++;
    }
    return size <= INLINE_MAX_IR ? size : -1;
}

static int inline_vreg(Function *fn, Function *callee, int *map, int v) {
    if (v < 0)
        return v;
    if (map[v] < 0)
        map[v] = new_vreg(fn, callee->vclass.items[v]);
    return map[v];
}

static Opnd inline_opnd(Function *fn, Function *callee, int *map, Opnd o) {
    if (o.kind == O_VREG)
        o.vreg = inline_vreg(fn, callee, map, o.vreg);
    return o;
}

static int is_jump(int op) {
    return op == IR_JMP || op == IR_BR || op == IR_BRZ;
}

/* A callee of one block without jumps is copied into the caller's block itself: no block of its own. */
static int inline_flat(Function *callee) {
    if (callee->blocks.count != 1)
        return 0;
    for (int i = 0; i < callee->ir.count; i++)
        if (is_jump(callee->ir.items[i].op))
            return 0;
    return 1;
}

/* Copies the small callees of fn into it; 1 when it copied one. */
static int inline_calls(Unit *unit, Function *fn) {
    if (fn->failed || fn->blocks.count == 0)
        return 0;
    uint8_t *copy = (uint8_t *)calloc((size_t)fn->ir.count + 1, 1);
    int any = 0, growth = 0;
    for (int i = 0; i < fn->ir.count; i++) {
        Ir *ir = &fn->ir.items[i];
        if (ir->op != IR_CALL || ir->callee < 0)
            continue;
        int size = inline_size(fn, &unit->functions[ir->callee]);
        if (size < 0 || growth + size > INLINE_MAX_GROWTH)
            continue;
        growth += size;
        copy[i] = 1;
        any = 1;
    }
    if (!any) {
        free(copy);
        return 0;
    }
    free_block_sets(fn);
    int old_count = fn->blocks.count;
    Block *old_blocks = fn->blocks.items;
    Ir *old_ir = fn->ir.items;
    int old_ir_count = fn->ir.count;
    /* Where each block of the caller goes: after the callees' blocks copied before it, and one more block per call
     * (the rest of the block the call was in). */
    int *new_index = (int *)malloc(sizeof(int) * (size_t)(old_count + 1));
    int shift = 0;
    for (int b = 0; b < old_count; b++) {
        new_index[b] = b + shift;
        for (int i = old_blocks[b].first_ir; i < old_blocks[b].end_ir; i++)
            if (copy[i] && !inline_flat(&unit->functions[old_ir[i].callee]))
                shift += unit->functions[old_ir[i].callee].blocks.count + 1;
    }
    memset(&fn->blocks, 0, sizeof fn->blocks);
    memset(&fn->ir, 0, sizeof fn->ir);
    for (int b = 0; b < old_count && !fn->failed; b++) {
        Block *ob = &old_blocks[b];
        Block nb;
        memset(&nb, 0, sizeof nb);
        nb.ip = ob->ip;
        nb.first_ir = fn->ir.count;
        for (int i = ob->first_ir; i < ob->end_ir; i++) {
            Ir ir = old_ir[i];
            if (!copy[i]) {
                if (is_jump(ir.op))
                    ir.target = new_index[ir.target];
                VEC_PUSH(fn->ir, ir);
                continue;
            }
            Function *callee = &unit->functions[ir.callee];
            int *map = (int *)malloc(sizeof(int) * (size_t)(callee->vreg_count + 1));
            for (int v = 0; v < callee->vreg_count; v++)
                map[v] = -1;
            /* The parameters, then the list locals the callee reads before it sets them (no list). */
            for (int p = 0; p < callee->in.param_count; p++) {
                int v = callee->local_vreg[p * 2 + class_of_kind(callee->in.param_kinds[p])];
                if (v < 0)
                    continue;
                Ir *m = emit(fn, IR_MOV);
                m->dst = inline_vreg(fn, callee, map, v);
                m->a = fn->args.items[ir.arg_start + p];
                m->a.list = 0;
                m->a.borrow = 0;
            }
            for (int j = callee->in.param_count; j < callee->in.local_count; j++) {
                int v = callee->list_local != NULL && callee->list_local[j] ? callee->local_vreg[j * 2 + C_INT] : -1;
                if (v < 0)
                    continue;
                Ir *m = emit(fn, IR_MOV);
                m->dst = inline_vreg(fn, callee, map, v);
                m->a = int_opnd(0);
            }
            int flat = inline_flat(callee);
            if (!flat) {
                nb.end_ir = fn->ir.count;
                VEC_PUSH(fn->blocks, nb);
            }
            /* The values the call returns: its result, or the vregs its loads of the return area define. */
            int ret_v[MAX_RETURNS];
            for (int k = 0; k < MAX_RETURNS; k++)
                ret_v[k] = -1;
            while (i + 1 < ob->end_ir && old_ir[i + 1].op == IR_LDRET) {
                Ir *load = &old_ir[i + 1];
                if (load->a.i >= 0 && load->a.i < MAX_RETURNS)
                    ret_v[load->a.i] = load->dst;
                i++;
            }
            int base = fn->blocks.count;
            int post = flat ? base : base + callee->blocks.count;
            for (int cb = 0; cb < callee->blocks.count; cb++) {
                Block *cblock = &callee->blocks.items[cb];
                Block copied;
                memset(&copied, 0, sizeof copied);
                copied.ip = cblock->ip;
                copied.first_ir = fn->ir.count;
                for (int ci = cblock->first_ir; ci < cblock->end_ir; ci++) {
                    Ir c = callee->ir.items[ci];
                    if (c.op == IR_NOP)
                        continue;
                    if (c.op == IR_STRET) {
                        int k = (int)c.b.i;
                        if (k >= 0 && k < MAX_RETURNS && ret_v[k] >= 0) {
                            Ir *m = emit(fn, IR_MOV);
                            m->dst = ret_v[k];
                            m->a = inline_opnd(fn, callee, map, c.a);
                        }
                        continue;
                    }
                    if (c.op == IR_RET) {
                        if (ir.dst >= 0 && c.a.kind != O_NULL) {
                            Ir *m = emit(fn, IR_MOV);
                            m->dst = ir.dst;
                            m->a = inline_opnd(fn, callee, map, c.a);
                        }
                        if (!flat) {
                            Ir *j = emit(fn, IR_JMP);
                            j->target = post;
                        }
                        continue;
                    }
                    c.dst = inline_vreg(fn, callee, map, c.dst);
                    c.a = inline_opnd(fn, callee, map, c.a);
                    c.b = inline_opnd(fn, callee, map, c.b);
                    if (is_jump(c.op))
                        c.target = base + c.target;
                    if (c.arg_count > 0) {
                        int start = fn->args.count;
                        for (int u = 0; u < c.arg_count; u++) {
                            Opnd o = inline_opnd(fn, callee, map, callee->args.items[c.arg_start + u]);
                            VEC_PUSH(fn->args, o);
                        }
                        c.arg_start = start;
                    }
                    VEC_PUSH(fn->ir, c);
                }
                if (!flat) {
                    copied.end_ir = fn->ir.count;
                    VEC_PUSH(fn->blocks, copied);
                }
            }
            free(map);
            if (flat)
                continue;
            /* The rest of the caller's block. */
            memset(&nb, 0, sizeof nb);
            nb.ip = ob->ip;
            nb.first_ir = fn->ir.count;
            if (fn->blocks.count != post)
                fn->failed = 1;
        }
        nb.end_ir = fn->ir.count;
        VEC_PUSH(fn->blocks, nb);
        if (b + 1 < old_count && fn->blocks.count != new_index[b + 1])
            fn->failed = 1;
    }
    (void)old_ir_count;
    free(old_blocks);
    free(old_ir);
    free(new_index);
    free(copy);
    fn->vreg_count = fn->vclass.count;
    compute_succ(fn);
    return 1;
}

/* ------------------------------------------------------------------------------------------------------------------
 * Liveness and register allocation
 * ---------------------------------------------------------------------------------------------------------------- */

static void bit_set(uint64_t *set, int k) {
    set[k >> 6] |= 1ULL << (k & 63);
}

static void bit_clear(uint64_t *set, int k) {
    set[k >> 6] &= ~(1ULL << (k & 63));
}

static int bit_has(const uint64_t *set, int k) {
    return (int)((set[k >> 6] >> (k & 63)) & 1);
}

/* Calls `visit(fn, vreg, context)` for every vreg instruction `ir` reads. */
#define FOR_USES(fn, ir, v, BODY) \
    do { \
        if ((ir)->a.kind == O_VREG) { int v = (ir)->a.vreg; BODY; } \
        if ((ir)->b.kind == O_VREG) { int v = (ir)->b.vreg; BODY; } \
        if ((ir)->arg_count > 0) \
            for (int u_ = 0; u_ < (ir)->arg_count; u_++) \
                if ((fn)->args.items[(ir)->arg_start + u_].kind == O_VREG) { \
                    int v = (fn)->args.items[(ir)->arg_start + u_].vreg; BODY; \
                } \
    } while (0)

/* ------------------------------------------------------------------------------------------------------------------
 * Simplification: constant and copy propagation, folding, jump threading, dead code
 * ---------------------------------------------------------------------------------------------------------------- */

static void block_liveness(Function *fn);
static void free_block_sets(Function *fn);

static int pure_op(int op) {
    return op == IR_MOV || op == IR_CMP || op == IR_NOT || op == IR_BOOL || op == IR_I2F || op == IR_FADD ||
           op == IR_FSUB || op == IR_FMUL || op == IR_FNEG;
}

static void make_nop(Ir *ir) {
    ir->op = IR_NOP;
    ir->dst = -1;
    ir->a = null_opnd();
    ir->b = null_opnd();
}

static void make_mov_int(Ir *ir, int64_t value) {
    ir->op = IR_MOV;
    ir->a = int_opnd(value);
    ir->b = null_opnd();
}

static int int_truth(int cmp, int cc, int64_t x, int64_t y) {
    if (cmp == CMP_II)
        return cc == CC_EQ ? x == y : x != y;
    if (cmp == CMP_II_X)
        return compare_ints(cc, x, y);
    return compare_doubles(cc, (double)x, (double)y);
}

/* Folds an instruction whose operands are Int constants: 1 when it changed. */
static int fold_ir(Ir *ir) {
    Opnd a = ir->a, b = ir->b;
    int64_t out;
    if (ir->op == IR_SUB && a.kind == O_INT && a.i == 0 && b.kind == O_VREG) {
        /* 0 - x is -x: both fail for the smallest Int. */
        ir->op = IR_NEG;
        ir->a = b;
        ir->b = null_opnd();
        return 1;
    }
    switch (ir->op) {
    case IR_ADD: case IR_SUB: case IR_MUL: case IR_DIV: case IR_REM:
        if (a.kind == O_INT && b.kind == O_INT && fold_int(ir->op, a.i, b.i, &out)) {
            make_mov_int(ir, out);
            return 1;
        }
        return 0;
    case IR_NEG:
        if (a.kind == O_INT && a.i != INT64_MIN) {
            make_mov_int(ir, -a.i);
            return 1;
        }
        return 0;
    case IR_NOT: case IR_BOOL:
        if (a.kind == O_INT) {
            make_mov_int(ir, ir->op == IR_NOT ? a.i == 0 : a.i != 0);
            return 1;
        }
        return 0;
    case IR_CMP:
        if (ir->cmp != CMP_FF && a.kind == O_INT && b.kind == O_INT) {
            make_mov_int(ir, int_truth(ir->cmp, ir->cc, a.i, b.i));
            return 1;
        }
        return 0;
    case IR_BR:
        if (ir->cmp != CMP_FF && a.kind == O_INT && b.kind == O_INT) {
            /* Jumps when the condition is false. */
            if (int_truth(ir->cmp, ir->cc, a.i, b.i))
                make_nop(ir);
            else
                ir->op = IR_JMP;
            return 1;
        }
        return 0;
    case IR_BRZ:
        if (a.kind == O_INT) {
            if (a.i == 0)
                ir->op = IR_JMP;
            else
                make_nop(ir);
            return 1;
        }
        return 0;
    case IR_CHECKNZ:
        if (a.kind == O_INT && a.i != 0) {
            make_nop(ir);
            return 1;
        }
        return 0;
    default:
        return 0;
    }
}

/* The only non-NOP instruction of block `b`, or -1. */
static int sole_ir(Function *fn, int b) {
    Block *block = &fn->blocks.items[b];
    int found = -1;
    for (int i = block->first_ir; i < block->end_ir; i++) {
        if (fn->ir.items[i].op == IR_NOP)
            continue;
        if (found >= 0)
            return -1;
        found = i;
    }
    return found;
}

/* A range `for` and an `if` both leave a Bool for a block that holds a lone `brz`: B ends `v = cmp ...; s = v; jmp C`
 * and C is `brz s -> T`, falling into C+1. When s is not live into T nor C+1, B branches itself: `br cmp -> T; jmp C+1`.
 * Needs the block sets of block_liveness. */
static int thread_jumps(Function *fn) {
    int changed = 0;
    for (int b = 0; b < fn->blocks.count; b++) {
        Block *block = &fn->blocks.items[b];
        int jmp = -1, mov = -1;
        for (int i = block->end_ir - 1; i >= block->first_ir; i--) {
            if (fn->ir.items[i].op == IR_NOP)
                continue;
            if (jmp < 0) {
                jmp = i;
            } else {
                mov = i;
                break;
            }
        }
        if (jmp < 0 || mov < 0 || fn->ir.items[jmp].op != IR_JMP || fn->ir.items[mov].op != IR_MOV)
            continue;
        int c = fn->ir.items[jmp].target;
        if (c <= 0 || c + 1 >= fn->blocks.count)
            continue;
        int brz = sole_ir(fn, c);
        if (brz < 0 || fn->ir.items[brz].op != IR_BRZ)
            continue;
        Ir *m = &fn->ir.items[mov];
        Ir *z = &fn->ir.items[brz];
        if (z->a.kind != O_VREG || z->a.vreg != m->dst || m->a.kind != O_VREG)
            continue;
        int s = m->dst, t = z->target;
        if (bit_has(fn->blocks.items[t].live_in, s) || bit_has(fn->blocks.items[c + 1].live_in, s))
            continue;
        /* The comparison that made the value, in B, with its operands unchanged since. */
        int cmp = -1;
        for (int i = mov - 1; i >= block->first_ir; i--) {
            if (fn->ir.items[i].dst == m->a.vreg) {
                cmp = i;
                break;
            }
        }
        if (cmp < 0 || fn->ir.items[cmp].op != IR_CMP)
            continue;
        Ir *k = &fn->ir.items[cmp];
        int clobbered = 0;
        for (int i = cmp + 1; i < mov; i++) {
            int d = fn->ir.items[i].dst;
            if (d >= 0 && ((k->a.kind == O_VREG && k->a.vreg == d) || (k->b.kind == O_VREG && k->b.vreg == d)))
                clobbered = 1;
        }
        if (clobbered)
            continue;
        Ir br = *k;
        br.op = IR_BR;
        br.dst = -1;
        br.target = t;
        *m = br;
        fn->ir.items[jmp].target = c + 1;
        changed = 1;
    }
    return changed;
}

/* Runs after lowering, before liveness: the machine's code keeps constants in locals (a range's step and end), so
 * propagating them lets the branches on them fold away. */
/* Copies: after `mov s <- x`, a read of s is a read of x until either is set again, on every path (copies available
 * at a block's entry are those available at the end of all its predecessors). A copy of a copy reads the first.
 * `mov x <- x` goes, and so does a pure definition set again in its block before anything reads it. 1 when it changed
 * something. */
enum { COPY_NONE = -1 };

/* Runs a block over cur (copy_of per vreg); with apply, rewrites its reads and drops dead copies. */
static int copy_block(Function *fn, Block *block, int *cur, int *last_def, int apply) {
    int n = fn->vreg_count;
    int changed = 0;
    for (int i = block->first_ir; i < block->end_ir; i++) {
        Ir *ir = &fn->ir.items[i];
        if (ir->op == IR_NOP)
            continue;
        if (apply) {
            if (ir->a.kind == O_VREG && ir->a.vreg >= 0 && cur[ir->a.vreg] >= 0) {
                ir->a.vreg = cur[ir->a.vreg];
                changed = 1;
            }
            if (ir->b.kind == O_VREG && ir->b.vreg >= 0 && cur[ir->b.vreg] >= 0) {
                ir->b.vreg = cur[ir->b.vreg];
                changed = 1;
            }
            for (int u = 0; u < ir->arg_count; u++) {
                Opnd *o = &fn->args.items[ir->arg_start + u];
                if (o->kind == O_VREG && o->vreg >= 0 && cur[o->vreg] >= 0) {
                    o->vreg = cur[o->vreg];
                    changed = 1;
                }
            }
            FOR_USES(fn, ir, v, if (v >= 0) last_def[v] = -1);
        }
        int d = ir->dst;
        if (d < 0)
            continue;
        int x = ir->op == IR_MOV && ir->a.kind == O_VREG ? ir->a.vreg : -1;
        if (x >= 0 && cur[x] >= 0)
            x = cur[x];
        if (apply) {
            if (x == d) {
                make_nop(ir);
                changed = 1;
                continue;
            }
            if (last_def[d] >= 0 && pure_op(fn->ir.items[last_def[d]].op)) {
                make_nop(&fn->ir.items[last_def[d]]);
                changed = 1;
            }
            last_def[d] = i;
        } else if (x == d) {
            continue;
        }
        for (int s = 0; s < n; s++)
            if (cur[s] == d)
                cur[s] = COPY_NONE;
        cur[d] = x >= 0 && fn->vclass.items[x] == fn->vclass.items[d] ? x : COPY_NONE;
    }
    if (apply)
        for (int i = block->first_ir; i < block->end_ir; i++)
            if (fn->ir.items[i].dst >= 0)
                last_def[fn->ir.items[i].dst] = -1;
    return changed;
}

static int propagate_copies(Function *fn) {
    int n = fn->vreg_count, nb = fn->blocks.count;
    /* Each definition looks at every vreg: not done on huge functions. */
    if (n == 0 || nb == 0 || (int64_t)n * fn->ir.count > 40000000)
        return 0;
    /* Over every path when it is cheap enough, else within blocks. */
    int global = (int64_t)n * nb <= 4000000;
    int *in = (int *)malloc(sizeof(int) * (size_t)n * (size_t)(global ? nb : 1));
    int *out = global ? (int *)malloc(sizeof(int) * (size_t)n * (size_t)nb) : NULL;
    uint8_t *seen = (uint8_t *)calloc((size_t)nb, 1);
    int *cur = (int *)malloc(sizeof(int) * (size_t)n);
    int *last_def = (int *)malloc(sizeof(int) * (size_t)n);
    for (int v = 0; v < n; v++)
        last_def[v] = -1;
    if (global) {
        int moved = 1;
        for (int pass = 0; moved && pass < 50; pass++) {
            moved = 0;
            for (int b = 0; b < nb; b++) {
                int *bin = in + (size_t)b * n;
                if (b == 0) {
                    for (int v = 0; v < n; v++)
                        cur[v] = COPY_NONE;
                } else {
                    int any = 0;
                    for (int p = 0; p < nb; p++) {
                        if (!seen[p])
                            continue;
                        Block *pb = &fn->blocks.items[p];
                        int is_pred = 0;
                        for (int k = 0; k < pb->succ_count; k++)
                            is_pred |= pb->succ[k] == b;
                        if (!is_pred)
                            continue;
                        const int *pout = out + (size_t)p * n;
                        if (!any) {
                            memcpy(cur, pout, sizeof(int) * (size_t)n);
                            any = 1;
                        } else {
                            for (int v = 0; v < n; v++)
                                if (cur[v] != pout[v])
                                    cur[v] = COPY_NONE;
                        }
                    }
                    if (!any)
                        continue; /* not reached yet */
                }
                if (seen[b] && memcmp(cur, bin, sizeof(int) * (size_t)n) == 0)
                    continue;
                memcpy(bin, cur, sizeof(int) * (size_t)n);
                copy_block(fn, &fn->blocks.items[b], cur, last_def, 0);
                memcpy(out + (size_t)b * n, cur, sizeof(int) * (size_t)n);
                seen[b] = 1;
                moved = 1;
            }
        }
        if (moved)
            global = 0; /* no fixpoint: fall back to blocks alone */
    }
    int changed = 0;
    for (int b = 0; b < nb; b++) {
        if (global && seen[b])
            memcpy(cur, in + (size_t)b * n, sizeof(int) * (size_t)n);
        else
            for (int v = 0; v < n; v++)
                cur[v] = COPY_NONE;
        changed |= copy_block(fn, &fn->blocks.items[b], cur, last_def, 1);
    }
    free(in);
    free(out);
    free(seen);
    free(cur);
    free(last_def);
    return changed;
}

static void simplify(Function *fn) {
    int n = fn->vreg_count;
    if (n == 0 || fn->blocks.count == 0)
        return;
    int *defs = (int *)malloc(sizeof(int) * (size_t)n);
    int *def_at = (int *)malloc(sizeof(int) * (size_t)n);
    int *uses = (int *)malloc(sizeof(int) * (size_t)n);
    Opnd *repl = (Opnd *)malloc(sizeof(Opnd) * (size_t)n);
    uint8_t *reach = (uint8_t *)malloc((size_t)fn->blocks.count);
    int *work = (int *)malloc(sizeof(int) * (size_t)fn->blocks.count);
    for (int round = 0; round < 8 && !fn->failed; round++) {
        int changed = propagate_copies(fn);
        memset(defs, 0, sizeof(int) * (size_t)n);
        for (int i = 0; i < fn->ir.count; i++) {
            Ir *ir = &fn->ir.items[i];
            if (ir->dst >= 0) {
                defs[ir->dst]++;
                def_at[ir->dst] = i;
            }
        }
        block_liveness(fn);
        const uint64_t *entry = fn->blocks.items[0].live_in;
        /* A vreg defined once and not live on entry: that definition reaches every use. */
        for (int v = 0; v < n; v++) {
            repl[v].kind = O_NULL;
            if (defs[v] != 1 || bit_has(entry, v) || fn->vclass.items[v] != C_INT)
                continue;
            Ir *d = &fn->ir.items[def_at[v]];
            if (d->op != IR_MOV)
                continue;
            if (d->a.kind == O_INT)
                repl[v] = d->a;
            else if (d->a.kind == O_VREG && d->a.vreg >= 0 && d->a.vreg != v && defs[d->a.vreg] == 0)
                repl[v] = d->a; /* a copy of a parameter that is never assigned */
        }
        for (int i = 0; i < fn->ir.count; i++) {
            Ir *ir = &fn->ir.items[i];
            if (ir->a.kind == O_VREG && ir->a.vreg >= 0 && repl[ir->a.vreg].kind != O_NULL) {
                ir->a = repl[ir->a.vreg];
                changed = 1;
            }
            if (ir->b.kind == O_VREG && ir->b.vreg >= 0 && repl[ir->b.vreg].kind != O_NULL) {
                ir->b = repl[ir->b.vreg];
                changed = 1;
            }
        }
        changed |= thread_jumps(fn);
        free_block_sets(fn);
        for (int i = 0; i < fn->ir.count; i++) {
            Ir *ir = &fn->ir.items[i];
            changed |= fold_ir(ir);
            /* A constant on the left of a comparison goes right. */
            if ((ir->op == IR_CMP || ir->op == IR_BR) && ir->a.kind == O_INT && ir->b.kind == O_VREG) {
                Opnd t = ir->a;
                ir->a = ir->b;
                ir->b = t;
                ir->cc = (uint8_t)swap_cc(ir->cc);
            }
        }
        /* Blocks no longer reached lose their code. */
        compute_succ(fn);
        memset(reach, 0, (size_t)fn->blocks.count);
        int top = 0;
        work[top++] = 0;
        reach[0] = 1;
        while (top > 0) {
            Block *block = &fn->blocks.items[work[--top]];
            for (int k = 0; k < block->succ_count; k++)
                if (!reach[block->succ[k]]) {
                    reach[block->succ[k]] = 1;
                    work[top++] = block->succ[k];
                }
        }
        for (int b = 0; b < fn->blocks.count; b++) {
            if (reach[b])
                continue;
            Block *block = &fn->blocks.items[b];
            for (int i = block->first_ir; i < block->end_ir; i++)
                if (fn->ir.items[i].op != IR_NOP) {
                    make_nop(&fn->ir.items[i]);
                    changed = 1;
                }
        }
        /* Pure definitions nobody reads. */
        int removed = 1;
        while (removed) {
            removed = 0;
            memset(uses, 0, sizeof(int) * (size_t)n);
            for (int i = 0; i < fn->ir.count; i++) {
                Ir *ir = &fn->ir.items[i];
                FOR_USES(fn, ir, v, if (v >= 0) uses[v]++);
            }
            for (int i = 0; i < fn->ir.count; i++) {
                Ir *ir = &fn->ir.items[i];
                if (ir->dst >= 0 && uses[ir->dst] == 0 && pure_op(ir->op)) {
                    make_nop(ir);
                    removed = 1;
                    changed = 1;
                }
            }
        }
        if (!changed)
            break;
    }
    compute_succ(fn);
    free(defs);
    free(def_at);
    free(uses);
    free(repl);
    free(reach);
    free(work);
}

/* ------------------------------------------------------------------------------------------------------------------
 * Scalar replacement: an object (a list of one element, jit_list_new) that never leaves the function, once small
 * callees are inlined, lives in vregs, one per field, and takes no memory.
 *
 * The vregs an object goes through (the list made, the locals it is stored in) form a group, joined by MOVs. A group
 * is replaced when every definition of its vregs is an allocation of one element of the same stride, a MOV of one of
 * them or a MOV of 0, and every use is a MOV into another, a retain or release, the load of its data, or the one
 * append that fills it; the data is only read and written at fields, in the block that loads it. Each vreg of the
 * group gets its own fields, and a MOV copies them: that is the object itself only when the vreg copied from, or the
 * one copied to, is dead after the MOV, which is checked, so no two live vregs ever stand for one object. Its identity is still taken
 * (jit_count_made), so the machine numbers the objects it makes after the call the same.
 * ------------------------------------------------------------------------------------------------------------------ */
/* A copy of a struct: jit_list_slice of a whole list of one element (CopyValue, pseudo-op 212). */
static int is_struct_copy(Function *fn, const Ir *ir) {
    if (ir->op != IR_HCALL || ir->imm != helper_bits(jit_list_slice) || ir->arg_count != 5 || ir->dst < 0)
        return 0;
    const Opnd *a = &fn->args.items[ir->arg_start];
    return a[0].kind == O_VREG && a[0].vreg >= 0 && a[1].kind == O_INT && a[1].i == 0 && a[2].kind == O_INT &&
           a[2].i == 0 && a[3].kind == O_INT && a[3].i == 0 && a[4].kind == O_INT && a[4].i == 7;
}

static int uf_find(int *parent, int v) {
    while (parent[v] != v) {
        parent[v] = parent[parent[v]];
        v = parent[v];
    }
    return v;
}

static int replace_group(Function *fn, int root, int *parent, const int *defs, int *data_base, int *field_class);

static Opnd old_ir_arg(Function *fn, Ir ir, int k) {
    return fn->args.items[ir.arg_start + k];
}

static int replace_objects_once(Function *fn);

/* One group per round: a replacement adds vregs, which the tables of the next round must cover. */
static int replace_objects(Function *fn) {
    const char *mode = getenv("FLETVM_JIT_SCALARS");
    if (fn->failed || fn->blocks.count == 0 || (mode != NULL && strcmp(mode, "off") == 0))
        return 0;
    int changed = 0;
    for (int round = 0; round < 16 && !fn->failed && replace_objects_once(fn); round++)
        changed = 1;
    return changed;
}

static int replace_objects_once(Function *fn) {
    int n = fn->vclass.count;
    fn->vreg_count = n;
    int any = 0;
    for (int i = 0; i < fn->ir.count && !any; i++)
        if (fn->ir.items[i].op == IR_HCALL && fn->ir.items[i].imm == helper_bits(jit_list_new))
            any = 1;
    if (!any)
        return 0;
    int *parent = (int *)malloc(sizeof(int) * (size_t)n);
    int *defs = (int *)calloc((size_t)n, sizeof(int));
    int *data_base = (int *)malloc(sizeof(int) * (size_t)n);
    int *field_class = (int *)malloc(sizeof(int) * 16);
    for (int v = 0; v < n; v++) {
        parent[v] = v;
        data_base[v] = -1;
    }
    for (int i = 0; i < fn->ir.count; i++) {
        Ir *ir = &fn->ir.items[i];
        if (ir->dst >= 0)
            defs[ir->dst]++;
        int from = ir->op == IR_MOV && ir->dst >= 0 && ir->a.kind == O_VREG ? ir->a.vreg
                   : is_struct_copy(fn, ir)                                 ? fn->args.items[ir->arg_start].vreg
                                                                            : -1;
        if (from >= 0) {
            int x = uf_find(parent, ir->dst), y = uf_find(parent, from);
            if (x != y)
                parent[x] = y;
        }
    }
    int changed = 0;
    uint8_t *tried = (uint8_t *)calloc((size_t)n, 1);
    for (int i = 0; i < fn->ir.count; i++) {
        Ir *ir = &fn->ir.items[i];
        if (ir->op != IR_HCALL || ir->imm != helper_bits(jit_list_new) || ir->dst < 0)
            continue;
        int root = uf_find(parent, ir->dst);
        if (tried[root])
            continue;
        tried[root] = 1;
        if (replace_group(fn, root, parent, defs, data_base, field_class)) {
            changed = 1;
            break;
        }
        if (fn->failed)
            break;
    }
    free(tried);
    free(parent);
    free(defs);
    free(data_base);
    free(field_class);
    fn->vreg_count = fn->vclass.count;
    return changed;
}

static int replace_group(Function *fn, int root, int *parent, const int *defs, int *data_base, int *field_class) {
    int n = fn->vreg_count;
    /* The group's vregs, numbered for bit sets. */
    int members[64], count = 0;
    int *ordinal = (int *)malloc(sizeof(int) * (size_t)n);
    for (int v = 0; v < n; v++) {
        ordinal[v] = -1;
        if (uf_find(parent, v) == root) {
            if (count == 64 || fn->vclass.items[v] != C_INT) {
                free(ordinal);
                return 0;
            }
            ordinal[v] = count;
            members[count++] = v;
        }
    }
    int ok = 1, stride = -1;
    int fills[64], made[64];
    for (int k = 0; k < count; k++)
        fills[k] = made[k] = 0;
    for (int k = 0; k < 16; k++)
        field_class[k] = -1;
    int data_vregs[256], data_count = 0;
    /* Definitions and uses of the group. */
    for (int i = 0; i < fn->ir.count && ok; i++) {
        Ir *ir = &fn->ir.items[i];
        if (ir->op == IR_NOP)
            continue;
        if (ir->dst >= 0 && ordinal[ir->dst] >= 0) {
            if (ir->op == IR_HCALL && ir->imm == helper_bits(jit_list_new) && ir->arg_count == 2 &&
                fn->args.items[ir->arg_start].kind == O_INT && fn->args.items[ir->arg_start + 1].kind == O_INT) {
                int64_t s = fn->args.items[ir->arg_start].i;
                if (s < 1 || s > 16 || fn->args.items[ir->arg_start + 1].i != 1 || (stride >= 0 && stride != s))
                    ok = 0;
                stride = (int)s;
                made[ordinal[ir->dst]] = 1;
            } else if (is_struct_copy(fn, ir) && ordinal[fn->args.items[ir->arg_start].vreg] >= 0) {
                /* A copy of an object of the group: a new object, its fields copied. */
            } else if (ir->op == IR_MOV && ((ir->a.kind == O_VREG && ir->a.vreg >= 0 && ordinal[ir->a.vreg] >= 0) ||
                       (ir->a.kind == O_INT && ir->a.i == 0))) {
                /* A MOV of the group or of 0. */
            } else {
                ok = 0;
            }
        }
        /* Uses. */
        int used = 0;
        FOR_USES(fn, ir, v, if (v >= 0 && ordinal[v] >= 0) used = 1);
        if (!used)
            continue;
        if (is_struct_copy(fn, ir) && ordinal[ir->dst] >= 0)
            continue;
        int base = ir->a.kind == O_VREG && ir->a.vreg >= 0 ? ir->a.vreg : -1;
        int base_in = base >= 0 && ordinal[base] >= 0;
        int others = 0; /* a use of the group anywhere but as `a` */
        if (ir->b.kind == O_VREG && ir->b.vreg >= 0 && ordinal[ir->b.vreg] >= 0)
            others = 1;
        for (int u = 0; u < ir->arg_count; u++) {
            Opnd o = fn->args.items[ir->arg_start + u];
            if (o.kind == O_VREG && o.vreg >= 0 && ordinal[o.vreg] >= 0)
                others = 1;
        }
        if (others || !base_in) {
            ok = 0;
            break;
        }
        switch (ir->op) {
        case IR_MOV:
            if (ir->dst < 0 || ordinal[ir->dst] < 0)
                ok = 0;
            break;
        case IR_RETAIN:
        case IR_RELEASE:
            break;
        case IR_LDM:
            if (ir->imm != LIST_DATA || ir->dst < 0 || defs[ir->dst] != 1 || data_count == 256)
                ok = 0;
            else {
                data_base[ir->dst] = base;
                data_vregs[data_count++] = ir->dst;
            }
            break;
        case IR_LPUSH:
            if (ir->dst < 0 || defs[ir->dst] != 1 || data_count == 256 || !made[ordinal[base]] || fills[ordinal[base]]++ > 0)
                ok = 0;
            else {
                if (stride >= 0 && ir->imm != stride)
                    ok = 0;
                data_base[ir->dst] = base;
                data_vregs[data_count++] = ir->dst;
            }
            break;
        case IR_LADD:
            if (!made[ordinal[base]] || fills[ordinal[base]]++ > 0 || ir->arg_count != 1)
                ok = 0;
            else {
                int cls = opnd_class(fn, fn->args.items[ir->arg_start]);
                if (field_class[0] >= 0 && field_class[0] != cls)
                    ok = 0;
                field_class[0] = cls;
            }
            break;
        default:
            ok = 0;
        }
    }
    if (ok && stride < 1)
        ok = 0;
    /* Every allocation is filled once (its one element). */
    for (int i = 0; i < fn->ir.count && ok; i++) {
        Ir *ir = &fn->ir.items[i];
        if (ir->op == IR_HCALL && ir->imm == helper_bits(jit_list_new) && ir->dst >= 0 && ordinal[ir->dst] >= 0 &&
            fills[ordinal[ir->dst]] != 1)
            ok = 0;
        if ((ir->op == IR_LADD && stride != 1 && ir->a.kind == O_VREG && ir->a.vreg >= 0 && ordinal[ir->a.vreg] >= 0))
            ok = 0;
    }
    /* The data: read and written at fields only, in the block that loads it, its object not changed meanwhile. */
    for (int b = 0; b < fn->blocks.count && ok; b++) {
        Block *block = &fn->blocks.items[b];
        for (int i = block->first_ir; i < block->end_ir && ok; i++) {
            Ir *ir = &fn->ir.items[i];
            if (ir->dst < 0 || data_base[ir->dst] < 0 || ordinal[data_base[ir->dst]] < 0)
                continue;
            int d = ir->dst, owner = data_base[d], open = 1;
            for (int j = i + 1; j < fn->ir.count && ok; j++) {
                Ir *u = &fn->ir.items[j];
                int uses_d = 0;
                FOR_USES(fn, u, v, if (v == d) uses_d = 1);
                if (uses_d) {
                    if (j >= block->end_ir || !open)
                        ok = 0;
                    else if (!((u->op == IR_LDM || u->op == IR_STM) && u->a.kind == O_VREG && u->a.vreg == d &&
                               u->imm >= 0 && u->imm < 8 * stride && u->imm % 8 == 0 &&
                               (u->b.kind != O_VREG || u->b.vreg != d)))
                        ok = 0;
                    else {
                        for (int a = 0; a < u->arg_count; a++) {
                            Opnd o = fn->args.items[u->arg_start + a];
                            if (o.kind == O_VREG && o.vreg >= 0 && (o.vreg == d || ordinal[o.vreg] >= 0))
                                ok = 0;
                        }
                        int k = (int)(u->imm / 8);
                        int cls = u->op == IR_LDM ? (u->dst >= 0 ? fn->vclass.items[u->dst] : C_INT)
                                                  : opnd_class(fn, fn->args.items[u->arg_start]);
                        if (field_class[k] >= 0 && field_class[k] != cls)
                            ok = 0;
                        field_class[k] = cls;
                    }
                }
                if (u->dst == owner && j < block->end_ir)
                    open = 0;
            }
        }
    }
    if (!ok) {
        for (int k = 0; k < data_count; k++)
            data_base[data_vregs[k]] = -1;
        free(ordinal);
        return 0;
    }
    /* Liveness of the group's objects (retains and releases left out; a use of the data is a use of its object). */
    compute_succ(fn);
    int bc = fn->blocks.count;
    uint64_t *gen = (uint64_t *)calloc((size_t)bc, sizeof(uint64_t));
    uint64_t *kill = (uint64_t *)calloc((size_t)bc, sizeof(uint64_t));
    uint64_t *in = (uint64_t *)calloc((size_t)bc, sizeof(uint64_t));
    uint64_t *out = (uint64_t *)calloc((size_t)bc, sizeof(uint64_t));
#define GROUP_USES(ir, MASK)     do {         MASK = 0;         if ((ir)->op != IR_RETAIN && (ir)->op != IR_RELEASE)             FOR_USES(fn, (ir), v, if (v >= 0) {                 int o_ = ordinal[v] >= 0 ? v : (data_base[v] >= 0 ? data_base[v] : -1);                 if (o_ >= 0 && ordinal[o_] >= 0) MASK |= (uint64_t)1 << ordinal[o_];             });     } while (0)
    for (int b = 0; b < bc; b++) {
        Block *block = &fn->blocks.items[b];
        for (int i = block->first_ir; i < block->end_ir; i++) {
            Ir *ir = &fn->ir.items[i];
            uint64_t use;
            GROUP_USES(ir, use);
            gen[b] |= use & ~kill[b];
            if (ir->dst >= 0 && ordinal[ir->dst] >= 0)
                kill[b] |= (uint64_t)1 << ordinal[ir->dst];
        }
    }
    int moving = 1;
    while (moving) {
        moving = 0;
        for (int b = bc - 1; b >= 0; b--) {
            Block *block = &fn->blocks.items[b];
            uint64_t o = 0;
            for (int k = 0; k < block->succ_count; k++)
                o |= in[block->succ[k]];
            uint64_t ni = gen[b] | (o & ~kill[b]);
            if (o != out[b] || ni != in[b]) {
                out[b] = o;
                in[b] = ni;
                moving = 1;
            }
        }
    }
    if (in[0] != 0)
        ok = 0;
    /* Vregs joined by MOVs share their fields (a MOV copies a reference, not the object). That holds while every live
     * vreg of a class stands for the same object, which a MOV keeps; a new object (an allocation or a copy) put in
     * one of them must find the others dead. */
    int slot[64];
    for (int k = 0; k < count; k++)
        slot[k] = k;
    for (int i = 0; i < fn->ir.count; i++) {
        Ir *ir = &fn->ir.items[i];
        if (ir->op == IR_MOV && ir->dst >= 0 && ordinal[ir->dst] >= 0 && ir->a.kind == O_VREG) {
            int x = uf_find(slot, ordinal[ir->dst]), y = uf_find(slot, ordinal[ir->a.vreg]);
            if (x != y)
                slot[x] = y;
        }
    }
    uint64_t class_mask[64];
    for (int k = 0; k < count; k++)
        class_mask[k] = 0;
    for (int k = 0; k < count; k++)
        class_mask[uf_find(slot, k)] |= (uint64_t)1 << k;
    for (int b = 0; b < bc && ok; b++) {
        Block *block = &fn->blocks.items[b];
        uint64_t live = out[b];
        for (int i = block->end_ir - 1; i >= block->first_ir && ok; i--) {
            Ir *ir = &fn->ir.items[i];
            if (ir->op == IR_HCALL && ir->dst >= 0 && ordinal[ir->dst] >= 0) {
                int k = ordinal[ir->dst];
                if (live & class_mask[uf_find(slot, k)] & ~((uint64_t)1 << k))
                    ok = 0;
            }
            if (ir->dst >= 0 && ordinal[ir->dst] >= 0)
                live &= ~((uint64_t)1 << ordinal[ir->dst]);
            uint64_t use;
            GROUP_USES(ir, use);
            live |= use;
        }
    }
#undef GROUP_USES
    free(gen);
    free(kill);
    free(in);
    free(out);
    if (!ok) {
        for (int k = 0; k < data_count; k++)
            data_base[data_vregs[k]] = -1;
        free(ordinal);
        return 0;
    }
    /* The fields of each vreg of the group. */
    int *fields = (int *)malloc(sizeof(int) * (size_t)(count * stride));
    for (int m = 0; m < count; m++)
        for (int k = 0; k < stride; k++)
            fields[m * stride + k] = uf_find(slot, m) == m ? new_vreg(fn, field_class[k] == C_FLOAT ? C_FLOAT : C_INT) : -1;
#define FIELD_OF(vreg, k) fields[uf_find(slot, ordinal[vreg]) * stride + (k)]
    free_block_sets(fn);
    Ir *old_ir = fn->ir.items;
    int old_count = fn->ir.count;
    memset(&fn->ir, 0, sizeof fn->ir);
    for (int b = 0; b < fn->blocks.count; b++) {
        Block *block = &fn->blocks.items[b];
        int first = fn->ir.count;
        for (int i = block->first_ir; i < block->end_ir; i++) {
            Ir ir = old_ir[i];
            int d = ir.dst;
            if (ir.op == IR_HCALL && d >= 0 && ordinal[d] >= 0) {
                /* The allocation or the copy: only its identity is taken, and a copy copies the fields. */
                int from = is_struct_copy(fn, &ir) ? old_ir_arg(fn, ir, 0).vreg : -1;
                ir.imm = helper_bits(jit_count_made);
                ir.dst = -1;
                ir.arg_count = 0;
                ir.cc = 0;
                VEC_PUSH(fn->ir, ir);
                for (int k = 0; from >= 0 && FIELD_OF(from, 0) != FIELD_OF(d, 0) && k < stride; k++) {
                    Ir m;
                    memset(&m, 0, sizeof m);
                    m.op = IR_MOV;
                    m.dst = FIELD_OF(d, k);
                    m.a = vreg_opnd(FIELD_OF(from, k));
                    m.b = null_opnd();
                    m.target = TARGET_NONE_IR;
                    m.callee = -1;
                    VEC_PUSH(fn->ir, m);
                }
                continue;
            }
            if ((ir.op == IR_LDM || ir.op == IR_LPUSH) && d >= 0 && data_base[d] >= 0 && ordinal[data_base[d]] >= 0)
                continue;
            if ((ir.op == IR_RETAIN || ir.op == IR_RELEASE) && ir.a.kind == O_VREG && ir.a.vreg >= 0 &&
                ordinal[ir.a.vreg] >= 0)
                continue;
            if (ir.op == IR_LADD && ir.a.kind == O_VREG && ir.a.vreg >= 0 && ordinal[ir.a.vreg] >= 0) {
                Ir m;
                memset(&m, 0, sizeof m);
                m.op = IR_MOV;
                m.dst = FIELD_OF(ir.a.vreg, 0);
                m.a = old_ir_arg(fn, ir, 0);
                m.b = null_opnd();
                m.target = TARGET_NONE_IR;
                m.callee = -1;
                VEC_PUSH(fn->ir, m);
                continue;
            }
            if ((ir.op == IR_LDM || ir.op == IR_STM) && ir.a.kind == O_VREG && ir.a.vreg >= 0 &&
                data_base[ir.a.vreg] >= 0 && ordinal[data_base[ir.a.vreg]] >= 0) {
                int field = FIELD_OF(data_base[ir.a.vreg], (int)(ir.imm / 8));
                Ir m;
                memset(&m, 0, sizeof m);
                m.op = IR_MOV;
                m.b = null_opnd();
                m.target = TARGET_NONE_IR;
                m.callee = -1;
                if (ir.op == IR_LDM) {
                    m.dst = ir.dst;
                    m.a = vreg_opnd(field);
                } else {
                    m.dst = field;
                    m.a = old_ir_arg(fn, ir, 0);
                }
                VEC_PUSH(fn->ir, m);
                continue;
            }
            if (ir.op == IR_MOV && d >= 0 && ordinal[d] >= 0)
                continue; /* the class shares its fields; a null is never read through */
            VEC_PUSH(fn->ir, ir);
        }
        block->first_ir = first;
        block->end_ir = fn->ir.count;
    }
#undef FIELD_OF
    (void)old_count;
    free(old_ir);
    free(fields);
    for (int k = 0; k < data_count; k++)
        data_base[data_vregs[k]] = -1;
    free(ordinal);
    fn->vreg_count = fn->vclass.count;
    return 1;
}

/* ------------------------------------------------------------------------------------------------------------------
 * Views: a slice of step 1 (jit_list_slice) only read at indices and measured, in the block that makes it, while
 * nothing could change or free the list sliced, is never made: its first position and length are computed
 * (jit_view_base, jit_view_length), each read checks its index (jit_view_index) and reads the list sliced. The vregs
 * it goes through (MOVs) and their retains and releases go away. FLETVM_JIT_VIEWS=off turns it off.
 * ------------------------------------------------------------------------------------------------------------------ */
static int view_once(Function *fn);

static int replace_views(Function *fn) {
    const char *mode = getenv("FLETVM_JIT_VIEWS");
    if (fn->failed || fn->blocks.count == 0 || (mode != NULL && strcmp(mode, "off") == 0))
        return 0;
    int changed = 0;
    for (int round = 0; round < 16 && !fn->failed && view_once(fn); round++)
        changed = 1;
    return changed;
}

static int view_candidate(Function *fn, const Ir *ir) {
    if (ir->op != IR_HCALL || ir->imm != helper_bits(jit_list_slice) || ir->arg_count != 5 || ir->dst < 0)
        return 0;
    const Opnd *a = &fn->args.items[ir->arg_start];
    if (a[0].kind != O_VREG || a[0].vreg < 0 || a[4].kind != O_INT || (a[4].i & 7) == 7)
        return 0;
    return (a[4].i & 4) || (a[3].kind == O_INT && a[3].i == 1);
}

static int view_once(Function *fn) {
    int n = fn->vclass.count;
    fn->vreg_count = n;
    int *parent = (int *)malloc(sizeof(int) * (size_t)n);
    for (int v = 0; v < n; v++)
        parent[v] = v;
    for (int i = 0; i < fn->ir.count; i++) {
        Ir *ir = &fn->ir.items[i];
        if (ir->op == IR_MOV && ir->dst >= 0 && ir->a.kind == O_VREG && ir->a.vreg >= 0) {
            int x = uf_find(parent, ir->dst), y = uf_find(parent, ir->a.vreg);
            if (x != y)
                parent[x] = y;
        }
    }
    uint8_t *group = (uint8_t *)calloc((size_t)n, 1);
    uint8_t *fresh = (uint8_t *)calloc((size_t)n, 1);
    int done = 0;
    for (int b = 0; b < fn->blocks.count && !done; b++) {
        Block *block = &fn->blocks.items[b];
        for (int h = block->first_ir; h < block->end_ir && !done; h++) {
            Ir *slice = &fn->ir.items[h];
            if (!view_candidate(fn, slice))
                continue;
            int root = uf_find(parent, slice->dst);
            int src = fn->args.items[slice->arg_start].vreg;
            for (int v = 0; v < n; v++)
                group[v] = (uint8_t)(uf_find(parent, v) == root);
            if (group[src])
                continue;
            /* Definitions and uses of the group, anywhere. */
            int ok = 1, reads = 0;
            for (int i = 0; i < fn->ir.count && ok; i++) {
                Ir *ir = &fn->ir.items[i];
                if (ir->op == IR_NOP)
                    continue;
                if (ir->dst >= 0 && group[ir->dst] && i != h &&
                    !(ir->op == IR_MOV && ((ir->a.kind == O_VREG && ir->a.vreg >= 0 && group[ir->a.vreg]) ||
                                           (ir->a.kind == O_INT && ir->a.i == 0))))
                    ok = 0;
                int used = 0;
                FOR_USES(fn, ir, v, if (v >= 0 && group[v]) used = 1);
                if (!used)
                    continue;
                int in_a = ir->a.kind == O_VREG && ir->a.vreg >= 0 && group[ir->a.vreg];
                int elsewhere = (ir->b.kind == O_VREG && ir->b.vreg >= 0 && group[ir->b.vreg]);
                for (int u = 0; u < ir->arg_count; u++) {
                    Opnd o = fn->args.items[ir->arg_start + u];
                    if (o.kind == O_VREG && o.vreg >= 0 && group[o.vreg])
                        elsewhere = 1;
                }
                if (!in_a || elsewhere)
                    ok = 0;
                else if (ir->op == IR_LGET || (ir->op == IR_LDM && ir->imm == LIST_LENGTH))
                    reads++;
                else if (ir->op != IR_MOV && ir->op != IR_RETAIN && ir->op != IR_RELEASE)
                    ok = 0;
            }
            /* The reads: after the slice in its block, through a vreg that holds it, nothing changing the list
             * sliced meanwhile. */
            memset(fresh, 0, (size_t)n);
            fresh[slice->dst] = 1;
            int found = 0;
            for (int i = h + 1; i < block->end_ir && ok && found < reads; i++) {
                Ir *ir = &fn->ir.items[i];
                if (ir->op == IR_LGET || (ir->op == IR_LDM && ir->imm == LIST_LENGTH)) {
                    if (ir->a.kind == O_VREG && ir->a.vreg >= 0 && group[ir->a.vreg]) {
                        if (!fresh[ir->a.vreg])
                            ok = 0;
                        found++;
                    }
                } else if (ir->op == IR_MOV && ir->dst >= 0 && group[ir->dst]) {
                    /* fresh when copied from a fresh vreg */
                } else if (ir->op == IR_RETAIN || (ir->op == IR_RELEASE && ir->a.kind == O_VREG && ir->a.vreg >= 0 &&
                                                   group[ir->a.vreg])) {
                } else if (ir->op == IR_LSET || ir->op == IR_LADD || ir->op == IR_LPUSH || ir->op == IR_LPOP ||
                           ir->op == IR_LCLEAR || ir->op == IR_STM || ir->op == IR_HCALL || ir->op == IR_CALL ||
                           ir->op == IR_RELEASE || (ir->op == IR_LADDR && ir->cc)) {
                    ok = 0;
                }
                if (ir->dst >= 0) {
                    if (ir->dst == src)
                        ok = 0;
                    fresh[ir->dst] = (uint8_t)(ir->op == IR_MOV && ir->a.kind == O_VREG && ir->a.vreg >= 0 &&
                                               fresh[ir->a.vreg]);
                }
            }
            if (!ok || found != reads)
                continue;
            /* The rewrite. */
            int base = new_vreg(fn, C_INT), length = new_vreg(fn, C_INT);
            free_block_sets(fn);
            Ir *old_ir = fn->ir.items;
            memset(&fn->ir, 0, sizeof fn->ir);
            for (int c = 0; c < fn->blocks.count; c++) {
                Block *cb = &fn->blocks.items[c];
                int first = fn->ir.count;
                for (int i = cb->first_ir; i < cb->end_ir; i++) {
                    Ir ir = old_ir[i];
                    if (i == h) {
                        Ir m = ir;
                        m.imm = helper_bits(jit_view_base);
                        m.dst = base;
                        m.cc = 0;
                        VEC_PUSH(fn->ir, m);
                        m.imm = helper_bits(jit_view_length);
                        m.dst = length;
                        VEC_PUSH(fn->ir, m);
                        continue;
                    }
                    if ((ir.op == IR_MOV && ir.dst >= 0 && group[ir.dst]) ||
                        ((ir.op == IR_RETAIN || ir.op == IR_RELEASE) && ir.a.kind == O_VREG && ir.a.vreg >= 0 &&
                         group[ir.a.vreg]))
                        continue;
                    if (ir.op == IR_LDM && ir.a.kind == O_VREG && ir.a.vreg >= 0 && group[ir.a.vreg]) {
                        Ir m;
                        memset(&m, 0, sizeof m);
                        m.op = IR_MOV;
                        m.dst = ir.dst;
                        m.a = vreg_opnd(length);
                        m.b = null_opnd();
                        m.target = TARGET_NONE_IR;
                        m.callee = -1;
                        VEC_PUSH(fn->ir, m);
                        continue;
                    }
                    if (ir.op == IR_LGET && ir.a.kind == O_VREG && ir.a.vreg >= 0 && group[ir.a.vreg] &&
                        ir.b.kind == O_INT && ir.b.i > -(1 << 30) && ir.b.i < (1 << 30)) {
                        /* A constant index: compared with the length here, no helper. */
                        int64_t k = ir.b.i;
                        int ok_v = new_vreg(fn, C_INT), position = new_vreg(fn, C_INT);
                        Ir m;
                        memset(&m, 0, sizeof m);
                        m.op = IR_CMP;
                        m.dst = ok_v;
                        m.a = vreg_opnd(length);
                        m.b = int_opnd(k >= 0 ? k : -k);
                        m.cc = k >= 0 ? CC_GT : CC_GE;
                        m.cmp = CMP_II_X;
                        m.target = TARGET_NONE_IR;
                        m.callee = -1;
                        VEC_PUSH(fn->ir, m);
                        memset(&m, 0, sizeof m);
                        m.op = IR_CHECKNZ;
                        m.dst = -1;
                        m.a = vreg_opnd(ok_v);
                        m.b = null_opnd();
                        m.target = TARGET_NONE_IR;
                        m.callee = -1;
                        VEC_PUSH(fn->ir, m);
                        Opnd from = vreg_opnd(base);
                        if (k < 0) {
                            int end = new_vreg(fn, C_INT);
                            memset(&m, 0, sizeof m);
                            m.op = IR_ADD;
                            m.dst = end;
                            m.a = vreg_opnd(base);
                            m.b = vreg_opnd(length);
                            m.target = TARGET_NONE_IR;
                            m.callee = -1;
                            VEC_PUSH(fn->ir, m);
                            from = vreg_opnd(end);
                        }
                        memset(&m, 0, sizeof m);
                        m.op = IR_ADD;
                        m.dst = position;
                        m.a = from;
                        m.b = int_opnd(k + 1);
                        m.target = TARGET_NONE_IR;
                        m.callee = -1;
                        VEC_PUSH(fn->ir, m);
                        ir.a = vreg_opnd(src);
                        ir.b = vreg_opnd(position);
                        VEC_PUSH(fn->ir, ir);
                        continue;
                    }
                    if (ir.op == IR_LGET && ir.a.kind == O_VREG && ir.a.vreg >= 0 && group[ir.a.vreg]) {
                        int at = new_vreg(fn, C_INT), position = new_vreg(fn, C_INT);
                        Ir m;
                        memset(&m, 0, sizeof m);
                        m.op = IR_HCALL;
                        m.dst = at;
                        m.cc = 1;
                        m.imm = helper_bits(jit_view_index);
                        m.a = null_opnd();
                        m.b = null_opnd();
                        m.target = TARGET_NONE_IR;
                        m.callee = -1;
                        m.arg_start = fn->args.count;
                        m.arg_count = 2;
                        VEC_PUSH(fn->args, vreg_opnd(length));
                        VEC_PUSH(fn->args, ir.b.kind == O_NULL ? int_opnd(0) : ir.b);
                        VEC_PUSH(fn->ir, m);
                        memset(&m, 0, sizeof m);
                        m.op = IR_ADD;
                        m.dst = position;
                        m.a = vreg_opnd(base);
                        m.b = vreg_opnd(at);
                        m.target = TARGET_NONE_IR;
                        m.callee = -1;
                        VEC_PUSH(fn->ir, m);
                        ir.a = vreg_opnd(src);
                        ir.b = vreg_opnd(position);
                        VEC_PUSH(fn->ir, ir);
                        continue;
                    }
                    VEC_PUSH(fn->ir, ir);
                }
                cb->first_ir = first;
                cb->end_ir = fn->ir.count;
            }
            free(old_ir);
            done = 1;
        }
    }
    free(parent);
    free(group);
    free(fresh);
    fn->vreg_count = fn->vclass.count;
    return done;
}

/* Two Ints compare as doubles on the machine. When one of them stays below 2^53 in magnitude its double is exact, and
 * the rounding of the other cannot change the order (rounding is monotone, and a value at or past 2^53 rounds to a
 * double at or past it): the comparison is an exact Int one, which costs no conversion. A vreg stays that small when
 * every definition is a constant of 32 bits, a copy of such a vreg, one plus or minus a constant of at most 8, a
 * remainder by a constant of 32 bits, a comparison, Not or Bool, and it is not live on entry (a parameter). Growing
 * past 2^53 by steps of 8 takes 2^50 executed instructions, days of running: never seen. */
static int small_step(Opnd o) {
    return o.kind == O_INT && o.i >= -8 && o.i <= 8;
}

static void narrow_compares(Function *fn) {
    int n = fn->vreg_count;
    if (n == 0 || fn->blocks.count == 0)
        return;
    uint8_t *small = (uint8_t *)calloc((size_t)n, 1);
    const uint64_t *entry_live = fn->blocks.items[0].live_in;
    for (int v = 0; v < n; v++)
        small[v] = fn->vclass.items[v] == C_INT && !bit_has(entry_live, v);
    int changed = 1;
    while (changed) {
        changed = 0;
        for (int i = 0; i < fn->ir.count; i++) {
            Ir *ir = &fn->ir.items[i];
            if (ir->dst < 0 || !small[ir->dst])
                continue;
            Opnd a = ir->a, b = ir->b;
            int va = a.kind == O_VREG && a.vreg >= 0 && small[a.vreg];
            int vb = b.kind == O_VREG && b.vreg >= 0 && small[b.vreg];
            int ok;
            switch (ir->op) {
            case IR_MOV: ok = (a.kind == O_INT && fits32(a.i)) || va; break;
            case IR_ADD: ok = (va && small_step(b)) || (vb && small_step(a)); break;
            case IR_SUB: ok = va && small_step(b); break;
            case IR_REM: ok = b.kind == O_INT && b.i != 0 && fits32(b.i); break;
            case IR_CMP: case IR_NOT: case IR_BOOL: ok = 1; break;
            default: ok = 0; break;
            }
            if (!ok) {
                small[ir->dst] = 0;
                changed = 1;
            }
        }
    }
    const int64_t exact = (int64_t)1 << 53;
    for (int i = 0; i < fn->ir.count; i++) {
        Ir *ir = &fn->ir.items[i];
        if ((ir->op != IR_CMP && ir->op != IR_BR) || ir->cmp != CMP_II_D)
            continue;
        Opnd a = ir->a, b = ir->b;
        int na = (a.kind == O_VREG && a.vreg >= 0 && small[a.vreg]) || (a.kind == O_INT && a.i > -exact && a.i < exact);
        int nb = (b.kind == O_VREG && b.vreg >= 0 && small[b.vreg]) || (b.kind == O_INT && b.i > -exact && b.i < exact);
        if (na || nb)
            ir->cmp = CMP_II_X;
    }
    free(small);
}

static void free_block_sets(Function *fn) {
    for (int b = 0; b < fn->blocks.count; b++) {
        Block *block = &fn->blocks.items[b];
        free(block->live_in);
        free(block->live_out);
        free(block->use);
        free(block->def);
        block->live_in = block->live_out = block->use = block->def = NULL;
    }
}

/* Live-in and live-out sets of every block (a backward fixpoint). */
static void block_liveness(Function *fn) {
    int nw = words(fn->vreg_count);
    int nb = fn->blocks.count;
    for (int b = 0; b < nb; b++) {
        Block *block = &fn->blocks.items[b];
        block->live_in = (uint64_t *)calloc((size_t)nw, 8);
        block->live_out = (uint64_t *)calloc((size_t)nw, 8);
        block->use = (uint64_t *)calloc((size_t)nw, 8);
        block->def = (uint64_t *)calloc((size_t)nw, 8);
        for (int i = block->first_ir; i < block->end_ir; i++) {
            Ir *ir = &fn->ir.items[i];
            FOR_USES(fn, ir, v, if (!bit_has(block->def, v)) bit_set(block->use, v));
            if (ir->dst >= 0)
                bit_set(block->def, ir->dst);
        }
    }
    int changed = 1;
    while (changed) {
        changed = 0;
        for (int b = nb - 1; b >= 0; b--) {
            Block *block = &fn->blocks.items[b];
            for (int s = 0; s < block->succ_count; s++) {
                uint64_t *in = fn->blocks.items[block->succ[s]].live_in;
                for (int w = 0; w < nw; w++)
                    block->live_out[w] |= in[w];
            }
            for (int w = 0; w < nw; w++) {
                uint64_t value = block->use[w] | (block->live_out[w] & ~block->def[w]);
                if (value != block->live_in[w]) {
                    block->live_in[w] = value;
                    changed = 1;
                }
            }
        }
    }
}

static void liveness(Function *fn) {
    int nb = fn->blocks.count;
    int nw = words(fn->vreg_count);
    block_liveness(fn);
    /* Intervals, and what is live after each call. */
    fn->start = (int *)malloc(sizeof(int) * (size_t)fn->vreg_count);
    fn->end = (int *)malloc(sizeof(int) * (size_t)fn->vreg_count);
    for (int v = 0; v < fn->vreg_count; v++) {
        fn->start[v] = INT32_MAX;
        fn->end[v] = -1;
    }
#define TOUCH(v, pos) \
    do { \
        if ((pos) < fn->start[v]) fn->start[v] = (pos); \
        if ((pos) > fn->end[v]) fn->end[v] = (pos); \
    } while (0)
    for (int p = 0; p < fn->in.param_count; p++) {
        int v = fn->local_vreg[p * 2 + class_of_kind(fn->in.param_kinds[p])];
        if (v >= 0 && bit_has(fn->blocks.items[0].live_in, v))
            TOUCH(v, -1);
    }
    uint64_t *live = (uint64_t *)calloc((size_t)nw, 8);
    for (int b = 0; b < nb; b++) {
        Block *block = &fn->blocks.items[b];
        int first = 2 * block->first_ir, last = 2 * block->end_ir;
        for (int v = 0; v < fn->vreg_count; v++) {
            if (bit_has(block->live_in, v))
                TOUCH(v, first);
            if (bit_has(block->live_out, v))
                TOUCH(v, last);
        }
        memcpy(live, block->live_out, (size_t)nw * 8);
        for (int i = block->end_ir - 1; i >= block->first_ir; i--) {
            Ir *ir = &fn->ir.items[i];
            if (ir->dst >= 0) {
                TOUCH(ir->dst, 2 * i + 1);
                bit_clear(live, ir->dst);
            }
            if (ir->op == IR_CALL || ir->op == IR_HCALL) {
                uint64_t *after = (uint64_t *)malloc((size_t)nw * 8);
                memcpy(after, live, (size_t)nw * 8);
                ir->call_index = fn->call_live.count;
                VEC_PUSH(fn->call_live, after);
            }
            FOR_USES(fn, ir, v, { TOUCH(v, 2 * i); bit_set(live, v); });
        }
    }
    free(live);
#undef TOUCH
}

static void set_hints(Function *fn) {
    fn->hint = (int *)malloc(sizeof(int) * (size_t)fn->vreg_count);
    fn->hint_vreg = (int *)malloc(sizeof(int) * (size_t)fn->vreg_count);
    for (int v = 0; v < fn->vreg_count; v++) {
        fn->hint[v] = -1;
        fn->hint_vreg[v] = -1;
    }
    int ints = 0, floats = 0;
    for (int p = 0; p < fn->in.param_count; p++) {
        int cls = class_of_kind(fn->in.param_kinds[p]);
        int v = fn->local_vreg[p * 2 + cls];
        int slot = cls == C_FLOAT ? floats++ : ints++;
        if (v >= 0)
            fn->hint[v] = slot;
    }
    for (int i = 0; i < fn->ir.count; i++) {
        Ir *ir = &fn->ir.items[i];
        if (ir->op == IR_CALL || ir->op == IR_HCALL) {
            int ai = 0, af = 0;
            for (int k = 0; k < ir->arg_count; k++) {
                Opnd o = fn->args.items[ir->arg_start + k];
                int cls = opnd_class(fn, o);
                int slot = cls == C_FLOAT ? af++ : ai++;
                if (o.kind == O_VREG && fn->hint[o.vreg] < 0)
                    fn->hint[o.vreg] = slot;
            }
            if (ir->dst >= 0 && fn->hint[ir->dst] < 0)
                fn->hint[ir->dst] = fn->vclass.items[ir->dst] == C_FLOAT ? RET_F : RET_I;
        } else if (ir->op == IR_RET) {
            if (ir->a.kind == O_VREG && fn->hint[ir->a.vreg] < 0)
                fn->hint[ir->a.vreg] = fn->vclass.items[ir->a.vreg] == C_FLOAT ? RET_F : RET_I;
        } else if (ir->dst >= 0 && ir->a.kind == O_VREG && fn->vclass.items[ir->a.vreg] == fn->vclass.items[ir->dst]) {
            if (fn->hint_vreg[ir->dst] < 0)
                fn->hint_vreg[ir->dst] = ir->a.vreg;
            /* The operand may also come to the result's register. */
            if (fn->hint_vreg[ir->a.vreg] < 0 && ir->a.vreg != ir->dst)
                fn->hint_vreg[ir->a.vreg] = ir->dst;
        }
    }
}

/* Linear scan over one class. Answers 1 when a vreg was spilled. */
static int scan(Function *fn, int cls, int reserve_b) {
    int count = 0;
    int *order = (int *)malloc(sizeof(int) * (size_t)(fn->vreg_count + 1));
    for (int v = 0; v < fn->vreg_count; v++)
        if (fn->vclass.items[v] == cls && fn->end[v] >= 0)
            order[count++] = v;
    /* Insertion sort by start: a function has a few hundred vregs at most. */
    for (int k = 1; k < count; k++) {
        int v = order[k], j = k - 1;
        while (j >= 0 && fn->start[order[j]] > fn->start[v]) {
            order[j + 1] = order[j];
            j--;
        }
        order[j + 1] = v;
    }
    int slots = cls == C_FLOAT ? NF : NI;
    int owner[16];
    int usable[16];
    for (int r = 0; r < slots; r++) {
        owner[r] = -1;
        usable[r] = 1;
    }
    if (cls == C_FLOAT) {
        usable[XA] = 0;
        if (reserve_b)
            usable[XB] = 0;
    } else {
        usable[SA] = 0;
        if (reserve_b)
            usable[SB] = 0;
    }
    int spilled = 0;
    for (int k = 0; k < count; k++) {
        int v = order[k];
        int here = fn->start[v];
        /* A use is at 2i and a definition at 2i + 1: an operand whose last use is this result's instruction leaves
         * its register to the result. */
        for (int r = 0; r < slots; r++)
            if (owner[r] >= 0 && fn->end[owner[r]] < here)
                owner[r] = -1;
        int chosen = -1;
        int hv = fn->hint_vreg[v];
        if (hv >= 0 && fn->loc[hv] >= 0 && fn->vclass.items[hv] == cls && usable[fn->loc[hv]] &&
            owner[fn->loc[hv]] < 0)
            chosen = fn->loc[hv];
        if (chosen < 0 && fn->hint[v] >= 0 && fn->hint[v] < slots && usable[fn->hint[v]] && owner[fn->hint[v]] < 0)
            chosen = fn->hint[v];
        if (chosen < 0) {
            /* Registers no argument takes first, and rdx and rax (I5, I10) last: a division needs them. */
            static const int INT_ORDER[NI] = {7, 8, 6, 4, 3, 2, 1, 0, 9, 5, 10};
            static const int FLOAT_ORDER[NF] = {7, 6, 5, 4, 3, 2, 1, 0};
            for (int k = 0; k < slots; k++) {
                int r = cls == C_FLOAT ? FLOAT_ORDER[k] : INT_ORDER[k];
                if (usable[r] && owner[r] < 0) {
                    chosen = r;
                    break;
                }
            }
        }
        if (chosen < 0) {
            /* Spill whichever ends last. */
            int victim = -1;
            for (int r = 0; r < slots; r++)
                if (usable[r] && (victim < 0 || fn->end[owner[r]] > fn->end[owner[victim]]))
                    victim = r;
            spilled = 1;
            if (victim >= 0 && fn->end[owner[victim]] > fn->end[v]) {
                int old = owner[victim];
                fn->loc[old] = -1 - fn->spill_count++;
                chosen = victim;
            } else {
                fn->loc[v] = -1 - fn->spill_count++;
                continue;
            }
        }
        fn->loc[v] = chosen;
        owner[chosen] = v;
    }
    free(order);
    return spilled;
}

static void allocate(Function *fn) {
    fn->loc = (int *)malloc(sizeof(int) * (size_t)fn->vreg_count);
    fn->save_slot = (int *)malloc(sizeof(int) * (size_t)fn->vreg_count);
    for (int attempt = 0; attempt < 2; attempt++) {
        for (int v = 0; v < fn->vreg_count; v++) {
            fn->loc[v] = LOC_NONE;
            fn->save_slot[v] = -1;
        }
        /* A K_VALUES function's frame starts with its return area. */
        fn->spill_count = fn->in.return_kind == K_VALUES ? fn->in.ret_count : 0;
        fn->has_spills = attempt;
        int spilled = scan(fn, C_INT, attempt) | scan(fn, C_FLOAT, attempt);
        if (!spilled || attempt == 1)
            break;
    }
}

/* ------------------------------------------------------------------------------------------------------------------
 * Selection: stencils with their registers
 * ---------------------------------------------------------------------------------------------------------------- */

#define TARGET_NONE (-2)
#define TARGET_BAIL (-1)
/* Inst.imm of a call or of the entry check: the frame size, known once the function's selection is done. */
#define IMM_FRAME INT64_MIN

static Inst *put(Function *fn, int stencil) {
    Inst inst;
    memset(&inst, 0, sizeof inst);
    inst.stencil = (uint16_t)stencil;
    inst.target = TARGET_NONE;
    inst.callee = -1;
    VEC_PUSH(fn->insts, inst);
    return &fn->insts.items[fn->insts.count - 1];
}

static int64_t bits_of(double value) {
    int64_t bits;
    memcpy(&bits, &value, sizeof bits);
    return bits;
}

static int spill_offset(Function *fn, int v) {
    return (-1 - fn->loc[v]) * 8;
}

static int save_offset(Function *fn, int v) {
    if (fn->save_slot[v] < 0)
        fn->save_slot[v] = fn->spill_count++;
    return fn->save_slot[v] * 8;
}

static int is_reg(Function *fn, int v) {
    return fn->loc[v] >= 0;
}

static int is_spilled(Function *fn, int v) {
    return fn->loc[v] < 0 && fn->loc[v] != LOC_NONE;
}

static void load_int_const(Function *fn, int slot, int64_t value) {
    if (fits32(value)) {
        put(fn, JIT_LDK_I + slot)->imm = value;
    } else {
        Inst *inst = put(fn, JIT_LDP_I + slot);
        inst->pool_kind = 1;
        inst->pool_bits = value;
    }
}

static void load_float_const(Function *fn, int slot, double value) {
    Inst *inst = put(fn, JIT_LDP_F + slot);
    inst->pool_kind = 2;
    inst->pool_bits = bits_of(value);
}

/* The slot holding operand `o` (an Int class), loading it into `scratch` when it is a constant or spilled. */
static int use_int(Function *fn, Opnd o, int scratch) {
    if (o.kind == O_INT) {
        load_int_const(fn, scratch, o.i);
        return scratch;
    }
    if (o.kind != O_VREG)
        return scratch;
    if (is_reg(fn, o.vreg))
        return fn->loc[o.vreg];
    put(fn, JIT_LD_I + scratch)->imm = spill_offset(fn, o.vreg);
    return scratch;
}

static int use_float(Function *fn, Opnd o, int scratch) {
    if (o.kind == O_FLOAT) {
        load_float_const(fn, scratch, o.f);
        return scratch;
    }
    if (o.kind != O_VREG)
        return scratch;
    if (is_reg(fn, o.vreg))
        return fn->loc[o.vreg];
    put(fn, JIT_LD_F + scratch)->imm = spill_offset(fn, o.vreg);
    return scratch;
}

/* Where the result of an instruction is computed: its register, else a scratch one (stored back by finish_def). */
static int def_slot(Function *fn, int v) {
    if (v >= 0 && is_reg(fn, v))
        return fn->loc[v];
    int cls = v >= 0 ? fn->vclass.items[v] : C_INT;
    if (cls == C_FLOAT)
        return fn->has_spills ? XB : XA;
    return fn->has_spills ? SB : SA;
}

static void finish_def(Function *fn, int v, int slot) {
    if (v < 0 || !is_spilled(fn, v))
        return;
    if (fn->vclass.items[v] == C_FLOAT)
        put(fn, JIT_ST_F + slot)->imm = spill_offset(fn, v);
    else
        put(fn, JIT_ST_I + slot)->imm = spill_offset(fn, v);
}

static void move_int(Function *fn, int to, int from) {
    if (to != from)
        put(fn, JIT_MOV_I + to * NI + from);
}

static void move_float(Function *fn, int to, int from) {
    if (to != from)
        put(fn, JIT_MOV_F + to * NF + from);
}

/* Brings Int operand `o` into slot `to`. */
static void load_int_into(Function *fn, int to, Opnd o) {
    if (o.kind == O_INT)
        load_int_const(fn, to, o.i);
    else if (o.kind == O_VREG && is_reg(fn, o.vreg))
        move_int(fn, to, fn->loc[o.vreg]);
    else if (o.kind == O_VREG)
        put(fn, JIT_LD_I + to)->imm = spill_offset(fn, o.vreg);
}

static void load_float_into(Function *fn, int to, Opnd o) {
    if (o.kind == O_FLOAT)
        load_float_const(fn, to, o.f);
    else if (o.kind == O_VREG && is_reg(fn, o.vreg))
        move_float(fn, to, fn->loc[o.vreg]);
    else if (o.kind == O_VREG)
        put(fn, JIT_LD_F + to)->imm = spill_offset(fn, o.vreg);
}

static int reg_of(Function *fn, Opnd o) {
    return o.kind == O_VREG && is_reg(fn, o.vreg) ? fn->loc[o.vreg] : -1;
}

/* The magic number and shift of a signed division by d >= 2 (Hacker's Delight, figure 10-1, 64 bits). */
static void magic_of(int64_t d, int64_t *magic, int *shift) {
    const uint64_t two63 = 1ULL << 63;
    uint64_t ad = (uint64_t)d;
    uint64_t t = two63;
    uint64_t anc = t - 1 - t % ad;
    int p = 63;
    uint64_t q1 = two63 / anc, r1 = two63 - q1 * anc;
    uint64_t q2 = two63 / ad, r2 = two63 - q2 * ad;
    uint64_t delta;
    do {
        p++;
        q1 = 2 * q1;
        r1 = 2 * r1;
        if (r1 >= anc) {
            q1++;
            r1 -= anc;
        }
        q2 = 2 * q2;
        r2 = 2 * r2;
        if (r2 >= ad) {
            q2++;
            r2 -= ad;
        }
        delta = ad - r2;
    } while (q1 < delta || (q1 == delta && r1 == 0));
    *magic = (int64_t)(q2 + 1);
    *shift = p - 64;
}

static void select_binary_int(Function *fn, Ir *ir) {
    int op = ir->op;
    int commutative = op == IR_ADD || op == IR_MUL;
    Opnd a = ir->a, b = ir->b;
    if (a.kind != O_VREG && b.kind == O_VREG && commutative) {
        Opnd t = a;
        a = b;
        b = t;
    }
    int d = def_slot(fn, ir->dst);
    if ((op == IR_DIV || op == IR_REM) && b.kind == O_INT && b.i >= 1 && b.i <= INT32_MAX) {
        if (b.i == 1) {
            if (op == IR_DIV)
                load_int_into(fn, d, a);
            else
                load_int_const(fn, d, 0);
            finish_def(fn, ir->dst, d);
            return;
        }
        load_int_into(fn, d, a);
        if ((b.i & (b.i - 1)) == 0 && b.i <= ((int64_t)1 << 30)) {
            int k = 0;
            while (((int64_t)1 << k) < b.i)
                k++;
            Inst *inst = put(fn, (op == IR_DIV ? JIT_DIV2_I : JIT_REM2_I) + d);
            inst->imm = b.i - 1;
            inst->shift = k;
            finish_def(fn, ir->dst, d);
            return;
        }
        int64_t magic;
        int shift;
        magic_of(b.i, &magic, &shift);
        int add = magic < 0;
        int base = op == IR_DIV ? (add ? JIT_DIVMA_I : JIT_DIVM_I) : (add ? JIT_REMMA_I : JIT_REMM_I);
        Inst *inst = put(fn, base + d);
        inst->pool_kind = 1;
        inst->pool_bits = magic;
        inst->shift = shift;
        inst->imm = b.i;
        finish_def(fn, ir->dst, d);
        return;
    }
    int rb = reg_of(fn, b);
    int same = a.kind == O_VREG && b.kind == O_VREG && a.vreg == b.vreg;
    if (rb == d && !same) {
        if (commutative) {
            Opnd t = a;
            a = b;
            b = t;
            rb = reg_of(fn, b);
        } else {
            move_int(fn, SA, rb);
            b = vreg_opnd(-1);
            rb = SA;
        }
    }
    if ((op == IR_DIV || op == IR_REM) && same) {
        /* x / x: the stencil needs two registers. */
        load_int_into(fn, SA, b);
        rb = SA;
        b = vreg_opnd(-1);
        same = 0;
    }
    load_int_into(fn, d, a);
    int k_base = op == IR_ADD ? JIT_ADDK_I : op == IR_SUB ? JIT_SUBK_I : op == IR_MUL ? JIT_MULK_I : -1;
    int r_base = op == IR_ADD ? JIT_ADD_I : op == IR_SUB ? JIT_SUB_I : op == IR_MUL ? JIT_MUL_I :
        op == IR_DIV ? JIT_DIV_I : JIT_REM_I;
    if (b.kind == O_INT && k_base >= 0 && fits32(b.i)) {
        put(fn, k_base + d)->imm = b.i;
    } else {
        if (b.kind == O_INT || (b.kind == O_VREG && b.vreg >= 0 && !is_reg(fn, b.vreg)))
            rb = use_int(fn, b, SA);
        else if (same)
            rb = d;
        put(fn, r_base + d * NI + rb);
    }
    finish_def(fn, ir->dst, d);
}

static void select_binary_float(Function *fn, Ir *ir) {
    int op = ir->op;
    int commutative = op == IR_FADD || op == IR_FMUL;
    Opnd a = ir->a, b = ir->b;
    if (a.kind != O_VREG && b.kind == O_VREG && commutative) {
        Opnd t = a;
        a = b;
        b = t;
    }
    int d = def_slot(fn, ir->dst);
    int rb = reg_of(fn, b);
    int same = a.kind == O_VREG && b.kind == O_VREG && a.vreg == b.vreg;
    if (rb == d && !same) {
        if (commutative) {
            Opnd t = a;
            a = b;
            b = t;
            rb = reg_of(fn, b);
        } else {
            move_float(fn, XA, rb);
            b = vreg_opnd(-1);
            rb = XA;
        }
    }
    load_float_into(fn, d, a);
    int p_base = op == IR_FADD ? JIT_ADDP_F : op == IR_FSUB ? JIT_SUBP_F : op == IR_FMUL ? JIT_MULP_F : JIT_DIVP_F;
    int r_base = op == IR_FADD ? JIT_ADD_F : op == IR_FSUB ? JIT_SUB_F : op == IR_FMUL ? JIT_MUL_F : JIT_DIV_F;
    if (b.kind == O_FLOAT && !(op == IR_FDIV && b.f == 0.0)) {
        Inst *inst = put(fn, p_base + d);
        inst->pool_kind = 2;
        inst->pool_bits = bits_of(b.f);
    } else {
        if (b.kind == O_FLOAT || (b.kind == O_VREG && b.vreg >= 0 && !is_reg(fn, b.vreg)))
            rb = use_float(fn, b, XA);
        else if (same)
            rb = d;
        put(fn, r_base + d * NF + rb);
    }
    finish_def(fn, ir->dst, d);
}

static const int CMP_II_FAMILIES[4] = {JIT_CMPLT_II, JIT_CMPLE_II, JIT_CMPGT_II, JIT_CMPGE_II};
static const int CMPP_II_FAMILIES[4] = {JIT_CMPLTP_II, JIT_CMPLEP_II, JIT_CMPGTP_II, JIT_CMPGEP_II};
static const int ICMP_II_FAMILIES[4] = {JIT_ICMPLT_II, JIT_ICMPLE_II, JIT_ICMPGT_II, JIT_ICMPGE_II};
static const int ICMPK_II_FAMILIES[4] = {JIT_ICMPLTK_II, JIT_ICMPLEK_II, JIT_ICMPGTK_II, JIT_ICMPGEK_II};
static const int IBRN_II_FAMILIES[4] = {JIT_IBRNLT_II, JIT_IBRNLE_II, JIT_IBRNGT_II, JIT_IBRNGE_II};
static const int IBRNK_II_FAMILIES[4] = {JIT_IBRNLTK_II, JIT_IBRNLEK_II, JIT_IBRNGTK_II, JIT_IBRNGEK_II};
static const int CMP_FF_FAMILIES[6] = {JIT_CMPLT_FF, JIT_CMPLE_FF, JIT_CMPGT_FF, JIT_CMPGE_FF, JIT_CMPEQ_FF, JIT_CMPNE_FF};
static const int CMPP_FF_FAMILIES[6] = {JIT_CMPLTP_FF, JIT_CMPLEP_FF, JIT_CMPGTP_FF, JIT_CMPGEP_FF, JIT_CMPEQP_FF,
    JIT_CMPNEP_FF};
static const int BRN_II_FAMILIES[4] = {JIT_BRNLT_II, JIT_BRNLE_II, JIT_BRNGT_II, JIT_BRNGE_II};
static const int BRNP_II_FAMILIES[4] = {JIT_BRNLTP_II, JIT_BRNLEP_II, JIT_BRNGTP_II, JIT_BRNGEP_II};
static const int BRN_FF_FAMILIES[6] = {JIT_BRNLT_FF, JIT_BRNLE_FF, JIT_BRNGT_FF, JIT_BRNGE_FF, JIT_BRNEQ_FF, JIT_BRNNE_FF};
static const int BRNP_FF_FAMILIES[6] = {JIT_BRNLTP_FF, JIT_BRNLEP_FF, JIT_BRNGTP_FF, JIT_BRNGEP_FF, JIT_BRNEQP_FF,
    JIT_BRNNEP_FF};

static void select_compare(Function *fn, Ir *ir) {
    Opnd a = ir->a, b = ir->b;
    int cc = ir->cc;
    int d = def_slot(fn, ir->dst);
    int same = a.kind == O_VREG && b.kind == O_VREG && a.vreg == b.vreg;
    if (ir->cmp == CMP_FF) {
        int xa = use_float(fn, a, XA);
        if (b.kind == O_FLOAT) {
            Inst *inst = put(fn, CMPP_FF_FAMILIES[cc] + d * NF + xa);
            inst->pool_kind = 2;
            inst->pool_bits = bits_of(b.f);
        } else {
            int xb = same ? xa : use_float(fn, b, xa == XA ? XB : XA);
            put(fn, CMP_FF_FAMILIES[cc] + (d * NF + xa) * NF + xb);
        }
        finish_def(fn, ir->dst, d);
        return;
    }
    if (ir->cmp == CMP_II && same) {
        load_int_const(fn, d, cc == CC_EQ);
        finish_def(fn, ir->dst, d);
        return;
    }
    int rb = reg_of(fn, b);
    if (rb == d && !same) {
        move_int(fn, SA, rb);
        rb = SA;
        b = vreg_opnd(-1);
    }
    load_int_into(fn, d, a);
    if (ir->cmp == CMP_II) {
        if (b.kind == O_INT && fits32(b.i)) {
            put(fn, (cc == CC_EQ ? JIT_CMPEQK_II : JIT_CMPNEK_II) + d)->imm = b.i;
            finish_def(fn, ir->dst, d);
            return;
        }
        if (b.kind == O_INT || (b.kind == O_VREG && b.vreg >= 0 && !is_reg(fn, b.vreg)))
            rb = use_int(fn, b, SA);
        put(fn, (cc == CC_EQ ? JIT_CMPEQ_II : JIT_CMPNE_II) + d * NI + rb);
        finish_def(fn, ir->dst, d);
        return;
    }
    if (ir->cmp == CMP_II_X) {
        if (b.kind == O_INT && fits32(b.i)) {
            put(fn, ICMPK_II_FAMILIES[cc] + d)->imm = b.i;
        } else {
            if (b.kind == O_INT || (b.kind == O_VREG && b.vreg >= 0 && !is_reg(fn, b.vreg)))
                rb = use_int(fn, b, SA);
            else if (same)
                rb = d;
            put(fn, ICMP_II_FAMILIES[cc] + d * NI + rb);
        }
        finish_def(fn, ir->dst, d);
        return;
    }
    if (b.kind == O_INT) {
        Inst *inst = put(fn, CMPP_II_FAMILIES[cc] + d);
        inst->pool_kind = 2;
        inst->pool_bits = bits_of((double)b.i);
    } else {
        if (b.kind == O_VREG && b.vreg >= 0 && !is_reg(fn, b.vreg))
            rb = use_int(fn, b, SA);
        else if (same)
            rb = d;
        put(fn, CMP_II_FAMILIES[cc] + d * NI + rb);
    }
    finish_def(fn, ir->dst, d);
}

static void select_branch(Function *fn, Ir *ir) {
    Opnd a = ir->a, b = ir->b;
    int cc = ir->cc;
    int same = a.kind == O_VREG && b.kind == O_VREG && a.vreg == b.vreg;
    Inst *inst = NULL;
    if (ir->cmp == CMP_FF) {
        int xa = use_float(fn, a, XA);
        if (b.kind == O_FLOAT) {
            inst = put(fn, BRNP_FF_FAMILIES[cc] + xa);
            inst->pool_kind = 2;
            inst->pool_bits = bits_of(b.f);
        } else {
            int xb = use_float(fn, b, xa == XA ? XB : XA);
            if (xb == xa) {
                xb = xa == XA ? XB : XA;
                move_float(fn, xb, xa);
            }
            inst = put(fn, BRN_FF_FAMILIES[cc] + xa * NF + xb);
        }
    } else if (same) {
        /* x compared with itself (Ints, as doubles or exactly): never NaN. */
        int truth = cc == CC_LE || cc == CC_GE || cc == CC_EQ;
        if (!truth)
            inst = put(fn, JIT_JMP);
    } else {
        int ra = use_int(fn, a, SA);
        if (ir->cmp == CMP_II && b.kind == O_INT && fits32(b.i)) {
            if (b.i == 0 && cc == CC_NE)
                inst = put(fn, JIT_BRZ + ra);
            else if (b.i == 0)
                inst = put(fn, JIT_BRNZ + ra);
            else
                inst = put(fn, (cc == CC_EQ ? JIT_BRNEQK_II : JIT_BRNNEK_II) + ra);
            inst->imm = b.i;
        } else if (ir->cmp == CMP_II_X && b.kind == O_INT && fits32(b.i)) {
            inst = put(fn, IBRNK_II_FAMILIES[cc] + ra);
            inst->imm = b.i;
        } else if (ir->cmp == CMP_II_D && b.kind == O_INT) {
            inst = put(fn, BRNP_II_FAMILIES[cc] + ra);
            inst->pool_kind = 2;
            inst->pool_bits = bits_of((double)b.i);
        } else {
            int rb = use_int(fn, b, ra == SA ? (fn->has_spills ? SB : SA) : SA);
            if (rb == ra) {
                /* Two scratch values in one register: only without SB, impossible (a constant b was handled). */
                fn->failed = 1;
                return;
            }
            if (ir->cmp == CMP_II)
                inst = put(fn, (cc == CC_EQ ? JIT_BRNEQ_II : JIT_BRNNE_II) + ra * NI + rb);
            else if (ir->cmp == CMP_II_X)
                inst = put(fn, IBRN_II_FAMILIES[cc] + ra * NI + rb);
            else
                inst = put(fn, BRN_II_FAMILIES[cc] + ra * NI + rb);
        }
    }
    if (inst != NULL)
        inst->target = ir->target;
}

/* A parallel move of registers (from[k] -> to[k], one class), breaking cycles through `scratch`. */
static void parallel_move(Function *fn, int *to, int *from, int n, int cls, int scratch) {
    int done[32] = {0};
    int left = n;
    for (int k = 0; k < n; k++) {
        if (to[k] == from[k]) {
            done[k] = 1;
            left--;
        }
    }
    while (left > 0) {
        int progressed = 0;
        for (int k = 0; k < n; k++) {
            if (done[k])
                continue;
            int blocked = 0;
            for (int j = 0; j < n; j++)
                if (!done[j] && j != k && from[j] == to[k])
                    blocked = 1;
            if (blocked)
                continue;
            if (cls == C_FLOAT)
                move_float(fn, to[k], from[k]);
            else
                move_int(fn, to[k], from[k]);
            done[k] = 1;
            left--;
            progressed = 1;
        }
        if (!progressed) {
            for (int k = 0; k < n; k++) {
                if (done[k])
                    continue;
                if (cls == C_FLOAT)
                    move_float(fn, scratch, from[k]);
                else
                    move_int(fn, scratch, from[k]);
                int old = from[k];
                for (int j = 0; j < n; j++)
                    if (!done[j] && from[j] == old)
                        from[j] = scratch;
                break;
            }
        }
    }
}

static void select_call(Unit *unit, Function *fn, Ir *ir) {
    Function *callee = &unit->functions[ir->callee];
    uint64_t *live = fn->call_live.items[ir->call_index];
    /* Values live after the call, in registers: saved now, reloaded after it. */
    int saved[256];
    int saved_count = 0;
    for (int v = 0; v < fn->vreg_count; v++) {
        if (bit_has(live, v) && is_reg(fn, v) && v != ir->dst) {
            if (saved_count == 256) {
                fn->failed = 1;
                return;
            }
            saved[saved_count++] = v;
            int offset = save_offset(fn, v);
            if (fn->vclass.items[v] == C_FLOAT)
                put(fn, JIT_ST_F + fn->loc[v])->imm = offset;
            else
                put(fn, JIT_ST_I + fn->loc[v])->imm = offset;
        }
    }
    /* Arguments: register to register first (they read registers), then loads and constants. */
    int to_i[16], from_i[16], ni = 0, to_f[16], from_f[16], nf = 0;
    int ai = 0, af = 0;
    for (int k = 0; k < ir->arg_count; k++) {
        Opnd o = fn->args.items[ir->arg_start + k];
        int cls = opnd_class(fn, o);
        int slot = cls == C_FLOAT ? af++ : ai++;
        int r = reg_of(fn, o);
        if (r < 0)
            continue;
        if (cls == C_FLOAT) {
            to_f[nf] = slot;
            from_f[nf++] = r;
        } else {
            to_i[ni] = slot;
            from_i[ni++] = r;
        }
    }
    parallel_move(fn, to_i, from_i, ni, C_INT, SA);
    parallel_move(fn, to_f, from_f, nf, C_FLOAT, XA);
    ai = af = 0;
    for (int k = 0; k < ir->arg_count; k++) {
        Opnd o = fn->args.items[ir->arg_start + k];
        int cls = opnd_class(fn, o);
        int slot = cls == C_FLOAT ? af++ : ai++;
        if (reg_of(fn, o) >= 0)
            continue;
        if (cls == C_FLOAT)
            load_float_into(fn, slot, o);
        else
            load_int_into(fn, slot, o);
    }
    Inst *inst = put(fn, callee->in.return_kind == K_FLOAT ? JIT_CALL_F : JIT_CALL_I);
    inst->callee = ir->callee;
    inst->imm = IMM_FRAME;
    if (ir->dst >= 0) {
        if (fn->vclass.items[ir->dst] == C_FLOAT) {
            if (is_reg(fn, ir->dst))
                move_float(fn, fn->loc[ir->dst], RET_F);
            else if (is_spilled(fn, ir->dst))
                put(fn, JIT_ST_F + RET_F)->imm = spill_offset(fn, ir->dst);
        } else {
            if (is_reg(fn, ir->dst))
                move_int(fn, fn->loc[ir->dst], RET_I);
            else if (is_spilled(fn, ir->dst))
                put(fn, JIT_ST_I + RET_I)->imm = spill_offset(fn, ir->dst);
        }
    }
    for (int k = 0; k < saved_count; k++) {
        int v = saved[k];
        if (fn->vclass.items[v] == C_FLOAT)
            put(fn, JIT_LD_F + fn->loc[v])->imm = save_offset(fn, v);
        else
            put(fn, JIT_LD_I + fn->loc[v])->imm = save_offset(fn, v);
    }
}

/* A helper call (IR_HCALL): as a JIT call, values live after it saved and reloaded, Int arguments in I0..I4. */
static void select_hcall(Function *fn, Ir *ir) {
    uint64_t *live = fn->call_live.items[ir->call_index];
    int saved[256];
    int saved_count = 0;
    for (int v = 0; v < fn->vreg_count; v++) {
        if (bit_has(live, v) && is_reg(fn, v) && v != ir->dst) {
            if (saved_count == 256 || ir->arg_count > 5) {
                fn->failed = 1;
                return;
            }
            saved[saved_count++] = v;
            int offset = save_offset(fn, v);
            if (fn->vclass.items[v] == C_FLOAT)
                put(fn, JIT_ST_F + fn->loc[v])->imm = offset;
            else
                put(fn, JIT_ST_I + fn->loc[v])->imm = offset;
        }
    }
    int to_i[16], from_i[16], ni = 0;
    for (int k = 0; k < ir->arg_count; k++) {
        int r = reg_of(fn, fn->args.items[ir->arg_start + k]);
        if (r >= 0) {
            to_i[ni] = k;
            from_i[ni++] = r;
        }
    }
    parallel_move(fn, to_i, from_i, ni, C_INT, SA);
    for (int k = 0; k < ir->arg_count; k++) {
        Opnd o = fn->args.items[ir->arg_start + k];
        if (reg_of(fn, o) < 0)
            load_int_into(fn, k, o);
    }
    Inst *inst = put(fn, ir->cc ? JIT_HCALLN : JIT_HCALL);
    inst->pool_kind = 1;
    inst->pool_bits = ir->imm;
    if (ir->dst >= 0) {
        if (is_reg(fn, ir->dst))
            move_int(fn, fn->loc[ir->dst], RET_I);
        else if (is_spilled(fn, ir->dst))
            put(fn, JIT_ST_I + RET_I)->imm = spill_offset(fn, ir->dst);
    }
    for (int k = 0; k < saved_count; k++) {
        int v = saved[k];
        if (fn->vclass.items[v] == C_FLOAT)
            put(fn, JIT_LD_F + fn->loc[v])->imm = save_offset(fn, v);
        else
            put(fn, JIT_LD_I + fn->loc[v])->imm = save_offset(fn, v);
    }
}

/* A stencil reading a list's element: the index goes to SA, the list stays in its register (SB when spilled, which
 * reserves SB). */
static int list_and_index(Function *fn, Opnd list, Opnd index) {
    load_int_into(fn, SA, index);
    return use_int(fn, list, SB);
}

/* A stencil whose result {0} is also its first operand (litcnt, lidx): `first` into the result's slot, `list` read
 * from its own. */
static void select_in_place(Function *fn, Ir *ir, int family) {
    int d = def_slot(fn, ir->dst);
    int lr = reg_of(fn, ir->a);
    if (lr == d || lr < 0) {
        /* The list in the result's register, or not in a register: the first operand goes to SA. */
        int listr = lr == d ? d : use_int(fn, ir->a, SB);
        load_int_into(fn, SA, ir->b);
        put(fn, family + SA * NI + listr)->imm = 0;
        if (ir->dst >= 0 && fn->loc[ir->dst] != LOC_NONE) {
            if (is_reg(fn, ir->dst))
                move_int(fn, fn->loc[ir->dst], SA);
            else
                finish_def(fn, ir->dst, SA);
        }
        return;
    }
    load_int_into(fn, d, ir->b);
    put(fn, family + d * NI + lr);
    finish_def(fn, ir->dst, d);
}

static void select_list(Function *fn, Ir *ir) {
    switch (ir->op) {
    case IR_RETAIN:
    case IR_RELEASE: {
        int r = use_int(fn, ir->a, SA);
        Inst *inst = put(fn, (ir->op == IR_RETAIN ? JIT_RETAIN : JIT_RELEASE) + r);
        if (ir->op == IR_RELEASE) {
            inst->pool_kind = 1;
            inst->pool_bits = helper_bits(jit_list_free);
        }
        break;
    }
    case IR_LGET: {
        int lr = list_and_index(fn, ir->a, ir->b);
        int d = def_slot(fn, ir->dst);
        if (fn->vclass.items[ir->dst] == C_FLOAT)
            put(fn, JIT_LGET_F + d * NI + lr);
        else
            put(fn, JIT_LGET_I + d * NI + lr);
        finish_def(fn, ir->dst, d);
        break;
    }
    case IR_LADDR: {
        int lr = list_and_index(fn, ir->a, ir->b);
        int d = def_slot(fn, ir->dst);
        put(fn, (ir->cc ? JIT_LADDRW : JIT_LADDR) + d * NI + lr)->imm = ir->imm;
        finish_def(fn, ir->dst, d);
        break;
    }
    case IR_LSET: {
        Opnd value = fn->args.items[ir->arg_start];
        if (opnd_class(fn, value) == C_FLOAT) {
            int lr = list_and_index(fn, ir->a, ir->b);
            int vr = use_float(fn, value, XA);
            put(fn, JIT_LSET_F + lr * NF + vr);
            break;
        }
        int vr = reg_of(fn, value);
        if (vr >= 0) {
            int lr = list_and_index(fn, ir->a, ir->b);
            put(fn, JIT_LSET_I + lr * NI + vr);
            break;
        }
        if (value.kind == O_INT && fits32(value.i)) {
            int lr = list_and_index(fn, ir->a, ir->b);
            put(fn, JIT_LSETK_I + lr)->imm = value.i;
            break;
        }
        if (!fn->has_spills) {
            /* A constant: SB is free for it only when the function reserves it. */
            fn->failed = 1;
            break;
        }
        if (reg_of(fn, ir->a) >= 0) {
            int lr = list_and_index(fn, ir->a, ir->b);
            load_int_into(fn, SB, value);
            put(fn, JIT_LSET_I + lr * NI + SB);
            break;
        }
        /* The list and the value both spilled: the element's address in SB, the value in SA. */
        int lr = list_and_index(fn, ir->a, ir->b);
        put(fn, JIT_LADDRW + SB * NI + lr)->imm = 1;
        load_int_into(fn, SA, value);
        put(fn, JIT_STM_I + SB * NI + SA)->imm = 0;
        break;
    }
    case IR_LDM: {
        int ar = use_int(fn, ir->a, SA);
        if (ir->dst < 0 || fn->loc[ir->dst] == LOC_NONE)
            break;
        int d = def_slot(fn, ir->dst);
        if (fn->vclass.items[ir->dst] == C_FLOAT)
            put(fn, JIT_LDM_F + d * NI + ar)->imm = ir->imm;
        else
            put(fn, JIT_LDM_I + d * NI + ar)->imm = ir->imm;
        finish_def(fn, ir->dst, d);
        break;
    }
    case IR_STM: {
        Opnd value = fn->args.items[ir->arg_start];
        if (opnd_class(fn, value) == C_FLOAT) {
            int ar = use_int(fn, ir->a, SA);
            int vr = use_float(fn, value, XA);
            put(fn, JIT_STM_F + ar * NF + vr)->imm = ir->imm;
            break;
        }
        int ar = reg_of(fn, ir->a);
        int vr = reg_of(fn, value);
        if (ar < 0 && vr < 0 && !fn->has_spills) {
            fn->failed = 1;
            break;
        }
        if (ar < 0)
            ar = use_int(fn, ir->a, vr == SB || !fn->has_spills ? SA : SB);
        if (vr < 0)
            vr = use_int(fn, value, ar == SA ? SB : SA);
        put(fn, JIT_STM_I + ar * NI + vr)->imm = ir->imm;
        break;
    }
    case IR_LADD: {
        Opnd value = fn->args.items[ir->arg_start];
        Inst *inst;
        if (opnd_class(fn, value) == C_FLOAT) {
            int lr = use_int(fn, ir->a, SA);
            int vr = use_float(fn, value, XA);
            inst = put(fn, JIT_LADD_F + lr * NF + vr);
        } else {
            int lr = reg_of(fn, ir->a);
            int vr = reg_of(fn, value);
            if (lr < 0 && vr < 0 && !fn->has_spills) {
                fn->failed = 1;
                break;
            }
            if (lr < 0)
                lr = use_int(fn, ir->a, vr == SB || !fn->has_spills ? SA : SB);
            if (vr < 0)
                vr = use_int(fn, value, lr == SA ? SB : SA);
            inst = put(fn, JIT_LADD_I + lr * NI + vr);
        }
        inst->pool_kind = 1;
        inst->pool_bits = helper_bits(jit_list_grow);
        break;
    }
    case IR_LPUSH: {
        int lr = use_int(fn, ir->a, SA);
        int d = def_slot(fn, ir->dst);
        Inst *inst = put(fn, JIT_LPUSH + d * NI + lr);
        inst->imm = ir->imm;
        inst->pool_kind = 1;
        inst->pool_bits = helper_bits(jit_list_grow);
        finish_def(fn, ir->dst, d);
        break;
    }
    case IR_LITCNT:
        select_in_place(fn, ir, JIT_LITCNT);
        break;
    case IR_LIDX:
        select_in_place(fn, ir, JIT_LIDX);
        break;
    case IR_LPOP: {
        int lr = use_int(fn, ir->a, SA);
        int d = def_slot(fn, ir->dst);
        if (fn->vclass.items[ir->dst] == C_FLOAT)
            put(fn, JIT_LPOP_F + d * NI + lr);
        else
            put(fn, JIT_LPOP_I + d * NI + lr);
        finish_def(fn, ir->dst, d);
        break;
    }
    case IR_LCLEAR:
        put(fn, JIT_LCLEAR + use_int(fn, ir->a, SA));
        break;
    case IR_HCALL:
        select_hcall(fn, ir);
        break;
    default:
        fn->failed = 1;
    }
}

static void select_function(Unit *unit, Function *fn) {
    put(fn, JIT_CHECK)->imm = IMM_FRAME;
    /* Parameters, from the registers they arrive in to their own. */
    int to_i[16], from_i[16], ni = 0, to_f[16], from_f[16], nf = 0;
    int ints = 0, floats = 0;
    for (int p = 0; p < fn->in.param_count; p++) {
        int cls = class_of_kind(fn->in.param_kinds[p]);
        int slot = cls == C_FLOAT ? floats++ : ints++;
        int v = fn->local_vreg[p * 2 + cls];
        if (v < 0 || fn->loc[v] == LOC_NONE)
            continue;
        if (is_spilled(fn, v)) {
            if (cls == C_FLOAT)
                put(fn, JIT_ST_F + slot)->imm = spill_offset(fn, v);
            else
                put(fn, JIT_ST_I + slot)->imm = spill_offset(fn, v);
            continue;
        }
        if (cls == C_FLOAT) {
            to_f[nf] = fn->loc[v];
            from_f[nf++] = slot;
        } else {
            to_i[ni] = fn->loc[v];
            from_i[ni++] = slot;
        }
    }
    parallel_move(fn, to_i, from_i, ni, C_INT, SA);
    parallel_move(fn, to_f, from_f, nf, C_FLOAT, XA);
    /* A list local read before the function sets it (its old value released) starts as no list. */
    for (int j = fn->in.param_count; j < fn->in.local_count; j++) {
        if (!fn->list_local[j])
            continue;
        int v = fn->local_vreg[j * 2 + C_INT];
        if (v < 0 || fn->loc[v] == LOC_NONE || !bit_has(fn->blocks.items[0].live_in, v))
            continue;
        if (is_reg(fn, v)) {
            load_int_const(fn, fn->loc[v], 0);
        } else {
            load_int_const(fn, SA, 0);
            put(fn, JIT_ST_I + SA)->imm = spill_offset(fn, v);
        }
    }
    fn->block_inst = (int *)malloc(sizeof(int) * (size_t)(fn->blocks.count + 1));
    for (int b = 0; b < fn->blocks.count && !fn->failed; b++) {
        Block *block = &fn->blocks.items[b];
        fn->block_inst[b] = fn->insts.count;
        for (int i = block->first_ir; i < block->end_ir && !fn->failed; i++) {
            Ir *ir = &fn->ir.items[i];
            switch (ir->op) {
            case IR_MOV: {
                int cls = fn->vclass.items[ir->dst];
                if (fn->loc[ir->dst] == LOC_NONE)
                    break;
                if (is_spilled(fn, ir->dst)) {
                    int slot = cls == C_FLOAT ? use_float(fn, ir->a, XA) : use_int(fn, ir->a, SA);
                    finish_def(fn, ir->dst, slot);
                } else if (cls == C_FLOAT) {
                    load_float_into(fn, fn->loc[ir->dst], ir->a);
                } else {
                    load_int_into(fn, fn->loc[ir->dst], ir->a);
                }
                break;
            }
            case IR_ADD: case IR_SUB: case IR_MUL: case IR_DIV: case IR_REM:
                select_binary_int(fn, ir);
                break;
            case IR_FADD: case IR_FSUB: case IR_FMUL: case IR_FDIV:
                select_binary_float(fn, ir);
                break;
            case IR_NEG: case IR_NOT: case IR_BOOL: {
                int d = def_slot(fn, ir->dst);
                load_int_into(fn, d, ir->a);
                put(fn, (ir->op == IR_NEG ? JIT_NEG_I : ir->op == IR_NOT ? JIT_NOT_I : JIT_BOOL_I) + d);
                finish_def(fn, ir->dst, d);
                break;
            }
            case IR_FNEG: {
                int d = def_slot(fn, ir->dst);
                load_float_into(fn, d, ir->a);
                put(fn, JIT_NEG_F + d);
                finish_def(fn, ir->dst, d);
                break;
            }
            case IR_I2F: {
                int d = def_slot(fn, ir->dst);
                int r = use_int(fn, ir->a, SA);
                put(fn, JIT_I2F + d * NI + r);
                finish_def(fn, ir->dst, d);
                break;
            }
            case IR_CMP:
                select_compare(fn, ir);
                break;
            case IR_BR:
                select_branch(fn, ir);
                break;
            case IR_BRZ: {
                int r = use_int(fn, ir->a, SA);
                put(fn, JIT_BRZ + r)->target = ir->target;
                break;
            }
            case IR_CHECKNZ: {
                int r = use_int(fn, ir->a, SA);
                put(fn, JIT_BRZ + r)->target = TARGET_BAIL;
                break;
            }
            case IR_BAIL:
                put(fn, JIT_JMP)->target = TARGET_BAIL;
                break;
            case IR_JMP:
                put(fn, JIT_JMP)->target = ir->target;
                break;
            case IR_CALL:
                select_call(unit, fn, ir);
                break;
            case IR_NOP:
                break;
            case IR_RETAIN: case IR_RELEASE: case IR_LGET: case IR_LSET: case IR_LADDR: case IR_LDM: case IR_STM:
            case IR_LADD: case IR_LPUSH: case IR_LITCNT: case IR_LPOP: case IR_LCLEAR: case IR_LIDX: case IR_HCALL:
                select_list(fn, ir);
                break;
            case IR_STRET: {
                int k = (int)ir->b.i;
                if (fn->in.ret_kinds[k] == K_FLOAT)
                    put(fn, JIT_ST_F + use_float(fn, ir->a, XA))->imm = k * 8;
                else
                    put(fn, JIT_ST_I + use_int(fn, ir->a, SA))->imm = k * 8;
                break;
            }
            case IR_LDRET: {
                if (fn->loc[ir->dst] == LOC_NONE)
                    break;
                int d = def_slot(fn, ir->dst);
                Inst *inst = put(fn, (fn->vclass.items[ir->dst] == C_FLOAT ? JIT_LD_F : JIT_LD_I) + d);
                inst->imm = ir->a.i * 8;
                inst->frame_plus = 1;
                finish_def(fn, ir->dst, d);
                break;
            }
            case IR_RET:
                if (fn->in.return_kind == K_NULL || fn->in.return_kind == K_VALUES)
                    put(fn, JIT_RET_V);
                else if (fn->in.return_kind == K_FLOAT)
                    put(fn, JIT_RET_F + use_float(fn, ir->a, XA));
                else
                    put(fn, JIT_RET_I + use_int(fn, ir->a, SA));
                break;
            default:
                fn->failed = 1;
            }
        }
    }
    fn->block_inst[fn->blocks.count] = fn->insts.count;
    for (int k = 0; k < fn->insts.count && !fn->failed; k++) {
        Inst *inst = &fn->insts.items[k];
        if (inst->stencil == JIT_JMP && inst->target >= 0 && fn->block_inst[inst->target] == k + 1)
            inst->elide = 1;
    }
    int bytes = fn->spill_count * 8;
    bytes = (bytes + 15) & ~15;
    fn->frame_size = bytes < 64 ? 64 : bytes;
}

/* ------------------------------------------------------------------------------------------------------------------
 * Stitching
 * ---------------------------------------------------------------------------------------------------------------- */

static int inst_size(const Inst *inst) {
    if (inst->elide)
        return 0;
    const JitStencil *s = &jit_stencils[inst->stencil];
    return (int)s->code_length - (s->flags ? 5 : 0);
}

typedef struct Pool {
    VEC(int64_t) values;
} Pool;

static int pool_index(Pool *pool, int64_t bits) {
    for (int k = 0; k < pool->values.count; k++)
        if (pool->values.items[k] == bits)
            return k;
    VEC_PUSH(pool->values, bits);
    return pool->values.count - 1;
}

/* Writes `value` into a field of relocation type `type`: 0 when it does not fit. */
static int patch(unsigned char *at, uint32_t type, int64_t value) {
    switch (type) {
    case R_PC32:
    case R_PLT32:
    case R_32S:
        if (value < INT32_MIN || value > INT32_MAX)
            return 0;
        {
            int32_t v = (int32_t)value;
            memcpy(at, &v, 4);
        }
        return 1;
    case R_32:
        if (value < 0 || value > (int64_t)UINT32_MAX)
            return 0;
        {
            uint32_t v = (uint32_t)value;
            memcpy(at, &v, 4);
        }
        return 1;
    case R_8:
        if (value < 0 || value > 255)
            return 0;
        *at = (unsigned char)value;
        return 1;
    case R_64:
        memcpy(at, &value, 8);
        return 1;
    }
    return 0;
}

static void *alloc_code(size_t size) {
#if defined(_WIN32)
    return VirtualAlloc(NULL, size, MEM_COMMIT | MEM_RESERVE, PAGE_READWRITE);
#else
    void *memory = mmap(NULL, size, PROT_READ | PROT_WRITE, MAP_PRIVATE | MAP_ANONYMOUS, -1, 0);
    return memory == MAP_FAILED ? NULL : memory;
#endif
}

static int seal_code(void *memory, size_t size) {
#if defined(_WIN32)
    DWORD old;
    if (!VirtualProtect(memory, size, PAGE_EXECUTE_READ, &old))
        return 0;
    FlushInstructionCache(GetCurrentProcess(), memory, size);
    return 1;
#else
    return mprotect(memory, size, PROT_READ | PROT_EXEC) == 0;
#endif
}

static void free_code(void *memory, size_t size) {
    if (memory == NULL)
        return;
#if defined(_WIN32)
    (void)size;
    VirtualFree(memory, 0, MEM_RELEASE);
#else
    munmap(memory, size);
#endif
}

/* Lays out and writes the unit: the bail stub and the entry trampolines, every function, the stencils' data, the
 * constant pool. 0 on failure. */
static int stitch(Unit *unit) {
    Pool pool;
    memset(&pool, 0, sizeof pool);
    /* Code offsets. */
    int64_t offset = 0;
    int64_t bail_at = offset;
    offset += jit_stencils[JIT_BAIL].code_length;
    offset = (offset + 15) & ~15;
    int64_t enter_i_at = offset;
    offset += jit_stencils[JIT_ENTER_I].code_length;
    offset = (offset + 15) & ~15;
    int64_t enter_f_at = offset;
    offset += jit_stencils[JIT_ENTER_F].code_length;
    int64_t **inst_at = (int64_t **)calloc((size_t)unit->function_count, sizeof(int64_t *));
    for (int f = 0; f < unit->function_count; f++) {
        Function *fn = &unit->functions[f];
        if (fn->failed)
            continue;
        offset = (offset + 15) & ~15;
        fn->entry_offset = (int)offset;
        inst_at[f] = (int64_t *)malloc(sizeof(int64_t) * (size_t)(fn->insts.count + 1));
        for (int k = 0; k < fn->insts.count; k++) {
            inst_at[f][k] = offset;
            offset += inst_size(&fn->insts.items[k]);
        }
        inst_at[f][fn->insts.count] = offset;
    }
    int64_t code_size = offset;
    /* Data of the stencils used, once each; then the pool. */
    /* Only a few stencils have data (a sign mask): where each one's goes, found by a short search. */
    VEC(int) with_data;
    VEC(int64_t) with_data_at;
    memset(&with_data, 0, sizeof with_data);
    memset(&with_data_at, 0, sizeof with_data_at);
#define DATA_AT(stencil, out) \
    do { \
        (out) = -1; \
        for (int d_ = 0; d_ < with_data.count; d_++) \
            if (with_data.items[d_] == (stencil)) \
                (out) = with_data_at.items[d_]; \
    } while (0)
    offset = (offset + 15) & ~15;
    for (int f = 0; f < unit->function_count; f++) {
        Function *fn = &unit->functions[f];
        if (fn->failed)
            continue;
        for (int k = 0; k < fn->insts.count; k++) {
            Inst *inst = &fn->insts.items[k];
            const JitStencil *s = &jit_stencils[inst->stencil];
            if (s->data_length > 0) {
                int64_t known;
                DATA_AT(inst->stencil, known);
                if (known < 0) {
                    offset = (offset + 15) & ~15;
                    VEC_PUSH(with_data, (int)inst->stencil);
                    VEC_PUSH(with_data_at, offset);
                    offset += s->data_length;
                }
            }
            if (inst->pool_kind)
                pool_index(&pool, inst->pool_bits);
        }
    }
    offset = (offset + 15) & ~15;
    int64_t pool_at = offset;
    offset += 8 * (int64_t)pool.values.count;
    size_t size = (size_t)offset;
    if (size == 0)
        size = 16;
    unsigned char *memory = (unsigned char *)alloc_code(size);
    if (memory == NULL) {
        VEC_FREE(with_data);
        VEC_FREE(with_data_at);
        for (int f = 0; f < unit->function_count; f++)
            free(inst_at[f]);
        free(inst_at);
        VEC_FREE(pool.values);
        return 0;
    }
    memset(memory, 0xCC, (size_t)code_size);
    memcpy(memory + bail_at, jit_code + jit_stencils[JIT_BAIL].code_offset, jit_stencils[JIT_BAIL].code_length);
    memcpy(memory + enter_i_at, jit_code + jit_stencils[JIT_ENTER_I].code_offset,
        jit_stencils[JIT_ENTER_I].code_length);
    memcpy(memory + enter_f_at, jit_code + jit_stencils[JIT_ENTER_F].code_offset,
        jit_stencils[JIT_ENTER_F].code_length);
    for (int k = 0; k < with_data.count; k++) {
        const JitStencil *s = &jit_stencils[with_data.items[k]];
        memcpy(memory + with_data_at.items[k], jit_data + s->data_offset, s->data_length);
    }
    for (int k = 0; k < pool.values.count; k++)
        memcpy(memory + pool_at + 8 * k, &pool.values.items[k], 8);
    int ok = 1;
    for (int f = 0; f < unit->function_count && ok; f++) {
        Function *fn = &unit->functions[f];
        if (fn->failed)
            continue;
        for (int k = 0; k < fn->insts.count && ok; k++) {
            Inst *inst = &fn->insts.items[k];
            const JitStencil *s = &jit_stencils[inst->stencil];
            unsigned char *at = memory + inst_at[f][k];
            int size_here = inst_size(inst);
            memcpy(at, jit_code + s->code_offset, (size_t)size_here);
            int64_t next = inst_at[f][k + 1];
            int64_t imm = inst->imm == IMM_FRAME ? fn->frame_size : inst->frame_plus ? fn->frame_size + inst->imm : inst->imm;
            /* `jcc next; jmp X` -> `j!cc X`: the jcc takes the jmp's hole. */
            int invert_hole = 0;
            int64_t invert_addend = 0;
            if (s->flags == 2) {
                at[s->code_length - 10] ^= 1;
                for (uint32_t r = 0; r < s->reloc_count; r++) {
                    const JitReloc *reloc = &jit_relocs[s->reloc_offset + r];
                    if (reloc->offset == s->code_length - 4) {
                        invert_hole = (int)reloc->hole;
                        invert_addend = reloc->addend;
                    }
                }
            }
            for (uint32_t r = 0; r < s->reloc_count && ok; r++) {
                const JitReloc *reloc = &jit_relocs[s->reloc_offset + r];
                if ((int)reloc->offset >= size_here)
                    continue;
                uint32_t hole = reloc->hole;
                int64_t addend = reloc->addend;
                if (s->flags == 2 && reloc->offset == s->code_length - 9) {
                    hole = (uint32_t)invert_hole;
                    addend = invert_addend;
                }
                int64_t place = inst_at[f][k] + reloc->offset;
                int64_t value;
                int relative = reloc->type == R_PC32 || reloc->type == R_PLT32;
                switch (hole) {
                case HOLE_CONTINUE:
                    value = next;
                    break;
                case HOLE_TARGET:
                    if (inst->target == TARGET_BAIL)
                        value = bail_at;
                    else if (inst->target >= 0 && inst->target < fn->blocks.count)
                        value = inst_at[f][fn->block_inst[inst->target]];
                    else
                        value = -1, ok = 0;
                    break;
                case HOLE_FAIL:
                    value = bail_at;
                    break;
                case HOLE_CALLEE:
                    value = inst->callee >= 0 ? unit->functions[inst->callee].entry_offset : -1;
                    if (inst->callee < 0 || unit->functions[inst->callee].failed)
                        ok = 0;
                    break;
                case HOLE_IMM:
                    value = imm;
                    relative = 0;
                    break;
                case HOLE_SHIFT:
                    value = inst->shift;
                    relative = 0;
                    break;
                case HOLE_POOLI:
                case HOLE_POOLF:
                    value = pool_at + 8 * pool_index(&pool, inst->pool_bits);
                    break;
                case HOLE_DATA:
                    DATA_AT(inst->stencil, value);
                    break;
                default:
                    value = 0;
                    ok = 0;
                }
                if (!ok)
                    break;
                int64_t field;
                if (relative)
                    field = value + addend - place;
                else if (hole == HOLE_IMM || hole == HOLE_SHIFT)
                    field = value + addend;
                else
                    field = (int64_t)(intptr_t)memory + value + addend;
                if (!patch(at + reloc->offset, reloc->type, field))
                    ok = 0;
                if (!ok && getenv("FLETVM_JIT_DUMP") != NULL)
                    fprintf(stderr, "#fletvm-jit stitch failed: function %d inst %d stencil %d hole %d type %d\n", f, k,
                        inst->stencil, hole, (int)reloc->type);
            }
        }
    }
    VEC_FREE(with_data);
    VEC_FREE(with_data_at);
#undef DATA_AT
    for (int f = 0; f < unit->function_count; f++)
        free(inst_at[f]);
    free(inst_at);
    VEC_FREE(pool.values);
    if (!ok || !seal_code(memory, size)) {
        free_code(memory, size);
        return 0;
    }
    unit->memory = memory;
    unit->size = size;
    unit->code_bytes = code_size;
    unit->enter_i = memory + enter_i_at;
    unit->enter_f = memory + enter_f_at;
    for (int f = 0; f < unit->function_count; f++)
        unit->entry[f] = unit->functions[f].failed ? NULL : memory + unit->functions[f].entry_offset;
    return 1;
}


/* ------------------------------------------------------------------------------------------------------------------
 * FLETVM_JIT_DUMP=1: the three-address code, the registers and the stencils of every function, on the standard error.
 * ---------------------------------------------------------------------------------------------------------------- */

#include <stdio.h>

static const char *const IR_NAMES[] = {"mov", "add", "sub", "mul", "div", "rem", "neg", "not", "bool", "fadd", "fsub",
    "fmul", "fdiv", "fneg", "i2f", "cmp", "jmp", "br", "brz", "checknz", "call", "ret", "bail", "nop", "stret", "ldret",
    "retain", "release", "lget", "lset", "laddr", "ldm", "stm", "ladd", "lpush", "litcnt", "lpop", "lclear", "lidx",
    "hcall"};
static const char *const CC_NAMES[] = {"lt", "le", "gt", "ge", "eq", "ne"};

static void dump_opnd(Function *fn, Opnd o) {
    if (o.kind == O_VREG) {
        int l = fn->loc != NULL ? fn->loc[o.vreg] : LOC_NONE;
        if (l >= 0)
            fprintf(stderr, " v%d(%s%d)", o.vreg, fn->vclass.items[o.vreg] == C_FLOAT ? "x" : "i", l);
        else if (l == LOC_NONE)
            fprintf(stderr, " v%d(-)", o.vreg);
        else
            fprintf(stderr, " v%d([%d])", o.vreg, (-1 - l) * 8);
    } else if (o.kind == O_INT) {
        fprintf(stderr, " #%lld", (long long)o.i);
    } else if (o.kind == O_FLOAT) {
        fprintf(stderr, " #%g", o.f);
    } else {
        fprintf(stderr, " null");
    }
}

static void dump_function(Function *fn) {
    fprintf(stderr, "#fletvm-jit function %d: %d vregs, frame %d%s\n", fn->in.id, fn->vreg_count, fn->frame_size,
        fn->failed ? " FAILED" : "");
    for (int b = 0; b < fn->blocks.count; b++) {
        Block *block = &fn->blocks.items[b];
        fprintf(stderr, "  block %d (ip %d):\n", b, block->ip);
        for (int i = block->first_ir; i < block->end_ir; i++) {
            Ir *ir = &fn->ir.items[i];
            if (ir->op == IR_NOP)
                continue;
            fprintf(stderr, "    %3d %s", i, IR_NAMES[ir->op]);
            if (ir->op == IR_CMP || ir->op == IR_BR)
                fprintf(stderr, ".%s%s", CC_NAMES[ir->cc], ir->cmp == CMP_FF ? "f" : ir->cmp == CMP_II_D ? "d" : ir->cmp == CMP_II_X ? "x" : "");
            if (ir->dst >= 0) {
                dump_opnd(fn, vreg_opnd(ir->dst));
                fprintf(stderr, " <-");
            }
            if (ir->op == IR_CALL || ir->op == IR_HCALL) {
                if (ir->op == IR_CALL)
                    fprintf(stderr, " f%d(", ir->callee);
                else
                    fprintf(stderr, " %llx(", (unsigned long long)ir->imm);
                for (int k = 0; k < ir->arg_count; k++)
                    dump_opnd(fn, fn->args.items[ir->arg_start + k]);
                fprintf(stderr, " )");
            } else {
                if (ir->a.kind != O_NULL || ir->op == IR_RET)
                    dump_opnd(fn, ir->a);
                if (ir->b.kind != O_NULL)
                    dump_opnd(fn, ir->b);
                for (int k = 0; k < ir->arg_count; k++)
                    dump_opnd(fn, fn->args.items[ir->arg_start + k]);
                if (ir->imm != 0)
                    fprintf(stderr, " imm=%lld", (long long)ir->imm);
            }
            if (ir->target != TARGET_NONE_IR)
                fprintf(stderr, " -> block %d", ir->target);
            fprintf(stderr, "\n");
        }
    }
    for (int k = 0; k < fn->insts.count; k++) {
        Inst *inst = &fn->insts.items[k];
        int family = 0;
        for (int f = 0; f < JIT_FAMILY_COUNT; f++)
            if (jit_family_bases[f] <= inst->stencil)
                family = f;
        for (int b = 0; b < fn->blocks.count; b++)
            if (fn->block_inst != NULL && fn->block_inst[b] == k)
                fprintf(stderr, "  L%d:\n", b);
        fprintf(stderr, "    %s+%d", jit_family_names[family], inst->stencil - jit_family_bases[family]);
        if (inst->imm != 0)
            fprintf(stderr, " imm=%lld", inst->imm == IMM_FRAME ? (long long)fn->frame_size : (long long)inst->imm);
        if (inst->pool_kind)
            fprintf(stderr, " pool=%llx", (unsigned long long)inst->pool_bits);
        if (inst->target != TARGET_NONE)
            fprintf(stderr, " -> L%d", inst->target);
        if (inst->callee >= 0)
            fprintf(stderr, " call f%d", inst->callee);
        fprintf(stderr, " (%d bytes)\n", inst_size(inst));
    }
}

/* ------------------------------------------------------------------------------------------------------------------
 * The host's interface (Host/JitTier.flet)
 * ---------------------------------------------------------------------------------------------------------------- */

static int64_t micros_now(void) {
#if defined(_WIN32)
    LARGE_INTEGER count, frequency;
    QueryPerformanceCounter(&count);
    QueryPerformanceFrequency(&frequency);
    return (int64_t)(count.QuadPart * 1000000 / frequency.QuadPart);
#else
    struct timespec now;
    clock_gettime(CLOCK_MONOTONIC, &now);
    return (int64_t)now.tv_sec * 1000000 + now.tv_nsec / 1000;
#endif
}

static void free_function(Function *fn) {
    VEC_FREE(fn->ir);
    VEC_FREE(fn->args);
    for (int b = 0; b < fn->blocks.count; b++) {
        free(fn->blocks.items[b].live_in);
        free(fn->blocks.items[b].live_out);
        free(fn->blocks.items[b].use);
        free(fn->blocks.items[b].def);
    }
    VEC_FREE(fn->blocks);
    VEC_FREE(fn->vclass);
    free(fn->loc);
    free(fn->hint);
    free(fn->hint_vreg);
    free(fn->start);
    free(fn->end);
    free(fn->save_slot);
    free(fn->local_vreg);
    free(fn->stack_vreg);
    for (int k = 0; k < fn->call_live.count; k++)
        free(fn->call_live.items[k]);
    VEC_FREE(fn->call_live);
    VEC_FREE(fn->insts);
    free(fn->block_inst);
    free(fn->list_local);
}

/* The version of this file's functions; JitTier.flet checks it before it uses any other. */
FLETVM_JIT_API int64_t fletvm_jit_version(void) {
#if defined(__x86_64__) || defined(_M_X64)
    return 1;
#else
    return 0;
#endif
}

static int int_params(const JitFunctionInput *in, int *floats) {
    int ints = 0;
    *floats = 0;
    for (int p = 0; p < in->param_count; p++) {
        if (in->param_kinds[p] == K_FLOAT)
            (*floats)++;
        else
            ints++;
    }
    return ints;
}

/*
 * Compiles a module's program (JitTier.flet writes it: a header [1, function count, id count], then per function
 * [id, parameter count, parameter kinds..., return kind, local count, record count, records of eleven Ints]), whose Float
 * constants are in `floats`. A unit,
 * or NULL when nothing could be compiled. A function that calls one that failed fails too.
 */
FLETVM_JIT_API void *fletvm_jit_compile(const int64_t *program, int64_t length, const double *floats,
    int64_t float_count) {
    int64_t started = micros_now();
    const char *exact = getenv("FLETVM_JIT_EXACT_INTS");
    if (exact != NULL)
        jit_exact_ints = exact[0] == '1';
    if (program == NULL || length < 3 || program[0] != 1 || program[1] < 0 || program[2] < 0 || program[2] > 10000000)
        return NULL;
    Unit *unit = (Unit *)calloc(1, sizeof(Unit));
    unit->floats = floats;
    unit->float_count = floats == NULL ? 0 : float_count;
    unit->function_count = (int)program[1];
    unit->id_count = (int)program[2];
    unit->functions = (Function *)calloc((size_t)(unit->function_count + 1), sizeof(Function));
    unit->entry = (unsigned char **)calloc((size_t)(unit->function_count + 1), sizeof(unsigned char *));
    unit->index_of_id = (int *)malloc(sizeof(int) * (size_t)(unit->id_count + 1));
    for (int k = 0; k < unit->id_count; k++)
        unit->index_of_id[k] = -1;
    int64_t at = 3;
    int bad = 0;
    for (int f = 0; f < unit->function_count && !bad; f++) {
        Function *fn = &unit->functions[f];
        JitFunctionInput *in = &fn->in;
        if (at + 2 > length) {
            bad = 1;
            break;
        }
        in->id = (int)program[at++];
        in->param_count = (int)program[at++];
        if (in->param_count < 0 || in->param_count > 32 || at + in->param_count + 3 > length || in->id < 0 ||
            in->id >= unit->id_count) {
            bad = 1;
            break;
        }
        for (int p = 0; p < in->param_count; p++)
            in->param_kinds[p] = (int)program[at++];
        in->return_kind = (int)program[at++];
        if (in->return_kind == K_VALUES) {
            in->ret_count = at < length ? (int)program[at++] : -1;
            if (in->ret_count < 1 || in->ret_count > MAX_RETURNS || at + in->ret_count + 2 > length) {
                bad = 1;
                break;
            }
            for (int k = 0; k < in->ret_count; k++)
                in->ret_kinds[k] = (int)program[at++];
        }
        in->local_count = (int)program[at++];
        in->record_count = (int)program[at++];
        if (in->local_count < in->param_count || in->local_count > 100000 || in->record_count < 0 ||
            at + (int64_t)in->record_count * RECORD > length) {
            bad = 1;
            break;
        }
        in->records = program + at;
        at += (int64_t)in->record_count * RECORD;
        unit->index_of_id[in->id] = f;
        int floats;
        int ints = int_params(in, &floats);
        if (ints > 8 || floats > 6)
            fn->failed = 1;
    }
    /* The String constants: never freed, they hold a reference nothing lets go of. */
    if (!bad && at < length) {
        int64_t count = program[at++];
        if (count < 0 || count > 1000000)
            bad = 1;
        else
            unit->strings = (int64_t *)calloc((size_t)count + 1, sizeof(int64_t));
        for (int64_t k = 0; k < count && !bad; k++) {
            int64_t size = at < length ? program[at++] : -1;
            int64_t words = (size + 6) / 7;
            if (size < 0 || at + words > length) {
                bad = 1;
                break;
            }
            JitList *text = (JitList *)calloc(1, sizeof(JitList) + (size_t)size + 8);
            text->data = (int64_t *)(text + 1);
            text->length = size;
            text->capacity = size / 8 + 1;
            text->stride = 1;
            text->refs = (int64_t)1 << 60;
            text->small = 2;
            for (int64_t b = 0; b < size; b++)
                STR_BYTES(text)[b] = (char)((program[at + b / 7] >> (8 * (b % 7))) & 0xFF);
            at += words;
            unit->strings[k] = (int64_t)(intptr_t)text;
            unit->string_count = k + 1;
        }
    }
    if (bad) {
        free(unit->functions);
        free(unit->entry);
        free(unit->index_of_id);
        free(unit);
        return NULL;
    }
    for (int f = 0; f < unit->function_count; f++) {
        Function *fn = &unit->functions[f];
        if (fn->failed)
            continue;
        lower_function(unit, fn);
        fn->vreg_count = fn->vclass.count;
        if (fn->failed)
            continue;
        simplify(fn);
    }
    /* Small callees copied into their callers (twice: a function that only called those is a callee then). */
    int inline_off = getenv("FLETVM_JIT_INLINE") != NULL && strcmp(getenv("FLETVM_JIT_INLINE"), "off") == 0;
    for (int round = 0; round < 2 && !inline_off; round++)
        for (int f = 0; f < unit->function_count; f++) {
            Function *fn = &unit->functions[f];
            if (inline_calls(unit, fn) && !fn->failed)
                simplify(fn);
        }
    for (int f = 0; f < unit->function_count; f++) {
        Function *fn = &unit->functions[f];
        if (!fn->failed && replace_objects(fn) && !fn->failed)
            simplify(fn);
        if (!fn->failed && replace_views(fn) && !fn->failed)
            simplify(fn);
    }
    for (int f = 0; f < unit->function_count; f++) {
        Function *fn = &unit->functions[f];
        if (fn->failed)
            continue;
        liveness(fn);
        narrow_compares(fn);
        set_hints(fn);
        allocate(fn);
        select_function(unit, fn);
    }
    const char *dump = getenv("FLETVM_JIT_DUMP");
    if (dump != NULL && dump[0] == '1')
        for (int f = 0; f < unit->function_count; f++)
            dump_function(&unit->functions[f]);
    /* A function that calls one that failed fails too, until nothing changes. */
    int changed = 1;
    while (changed) {
        changed = 0;
        for (int f = 0; f < unit->function_count; f++) {
            Function *fn = &unit->functions[f];
            if (fn->failed)
                continue;
            for (int k = 0; k < fn->insts.count; k++) {
                int callee = fn->insts.items[k].callee;
                if (callee >= 0 && unit->functions[callee].failed) {
                    fn->failed = 1;
                    changed = 1;
                    break;
                }
            }
        }
    }
    int compiled = 0;
    for (int f = 0; f < unit->function_count; f++) {
        if (unit->functions[f].failed)
            unit->refused++;
        else
            compiled++;
    }
    if (compiled == 0 || !stitch(unit)) {
        for (int f = 0; f < unit->function_count; f++)
            free_function(&unit->functions[f]);
        free(unit->functions);
        free(unit->entry);
        free(unit->index_of_id);
        free(unit);
        return NULL;
    }
    for (int f = 0; f < unit->function_count; f++) {
        Function *fn = &unit->functions[f];
        int frame = fn->frame_size;
        JitFunctionInput keep = fn->in;
        free_function(fn);
        memset(fn, 0, sizeof *fn);
        fn->in = keep;
        fn->in.records = NULL;
        fn->frame_size = frame;
        fn->failed = unit->entry[f] == NULL;
    }
    unit->floats = NULL;
    unit->float_count = 0;
    unit->compile_micros = micros_now() - started;
    return unit;
}

/* Units compiled after this compare two Ints exactly, as int64 (the default), when `on` is not 0, as doubles
 * otherwise. Float equality needs nothing: NaN equals NaN in the machine, the C backend (froglet_eq_f64) and here
 * alike. */
FLETVM_JIT_API int64_t fletvm_jit_set_exact_ints(int64_t on) {
    int64_t was = jit_exact_ints;
    jit_exact_ints = on != 0;
    return was;
}

/* One `#fletvm-jit` line on the standard error at once (FLETVM_JIT_VERBOSE). */
FLETVM_JIT_API void fletvm_jit_say(const char *line) {
    if (line == NULL)
        return;
    fputs(line, stderr);
    fputc('\n', stderr);
    fflush(stderr);
}

/* 1 when function `id` has machine code in the unit. */
FLETVM_JIT_API int64_t fletvm_jit_has(void *handle, int64_t id) {
    Unit *unit = (Unit *)handle;
    if (unit == NULL || id < 0 || id >= unit->id_count || unit->index_of_id[id] < 0)
        return 0;
    return unit->entry[unit->index_of_id[id]] != NULL;
}

/* 0 code bytes, 1 compile microseconds, 2 functions compiled, 3 functions refused. */
FLETVM_JIT_API int64_t fletvm_jit_stat(void *handle, int64_t what) {
    Unit *unit = (Unit *)handle;
    if (unit == NULL)
        return 0;
    if (what == 0)
        return unit->code_bytes;
    if (what == 1)
        return unit->compile_micros;
    if (what == 2)
        return unit->function_count - unit->refused;
    if (what == 3)
        return unit->refused;
    return 0;
}

typedef __attribute__((sysv_abi)) int64_t (*JitEnterInt)(void *fn, const int64_t *ints, const double *floats,
    int64_t *out, char *fp0);
typedef __attribute__((sysv_abi)) int64_t (*JitEnterFloat)(void *fn, const int64_t *ints, const double *floats,
    double *out, char *fp0);

static JIT_THREAD char *shadow_block;

static char *shadow_stack(void) {
    if (shadow_block == NULL) {
        size_t size = (size_t)1 << FLETVM_JIT_SHADOW_SHIFT;
#if defined(_WIN32)
        shadow_block = (char *)_aligned_malloc(size, size);
#else
        void *memory = NULL;
        if (posix_memalign(&memory, size, size) != 0)
            memory = NULL;
        shadow_block = (char *)memory;
#endif
        if (shadow_block != NULL)
            memset(shadow_block, 0, 64);
    }
    return shadow_block;
}

/*
 * Calls function `id` with argument k in ints[k] (Int, Bool) or floats[k] (Float), as the native tier's entries take
 * them: 0 with the result in ints[0] or floats[0], 1 when the call failed (the machine runs it again), 2 when the
 * function has no machine code.
 */
FLETVM_JIT_API int64_t fletvm_jit_call(void *handle, int64_t id, int64_t *ints, double *floats) {
    Unit *unit = (Unit *)handle;
    if (unit == NULL || id < 0 || id >= unit->id_count || unit->index_of_id[id] < 0)
        return 2;
    int f = unit->index_of_id[id];
    unsigned char *entry = unit->entry[f];
    if (entry == NULL || unit->functions[f].in.return_kind == K_VALUES)
        return 2;
    char *shadow = shadow_stack();
    if (shadow == NULL)
        return 1;
    JitFunctionInput *in = &unit->functions[f].in;
    int64_t a[NI];
    double b[NF];
    memset(a, 0, sizeof a);
    memset(b, 0, sizeof b);
    int ni = 0, nf = 0;
    for (int p = 0; p < in->param_count; p++) {
        if (in->param_kinds[p] == K_FLOAT)
            b[nf++] = floats[p];
        else if (in->param_kinds[p] == K_BOOL)
            a[ni++] = ints[p] != 0;
        else
            a[ni++] = ints[p];
    }
    char *fp0 = shadow + 64;
    /* The lists of this call: all freed when it bails out; on a return none is left, unless a reference was lost. */
    int64_t mark = jit_list_seq;
    jit_lists_made = 0;
    if (in->return_kind == K_FLOAT) {
        double out = 0.0;
        jit_error = 0;
        int64_t status = ((JitEnterFloat)(void *)unit->enter_f)(entry, a, b, &out, fp0);
        if (jit_error != 0) {
            /* An Error thrown out of the call: the machine runs it again and throws it. */
            jit_error = 0;
            status = 1;
        }
        if (jit_lists_free_since(mark) != 0 && status == 0 && getenv("FLETVM_JIT_LEAKS") != NULL)
            fprintf(stderr, "#fletvm-jit lists left behind by function %d\n", in->id);
        if (status != 0) {
            if (getenv("FLETVM_JIT_BAILS") != NULL)
                fprintf(stderr, "#fletvm-jit fallback in function %d\n", in->id);
            return 1;
        }
        floats[0] = out;
        return 0;
    }
    int64_t out = 0;
    jit_error = 0;
    int64_t status = ((JitEnterInt)(void *)unit->enter_i)(entry, a, b, &out, fp0);
    if (jit_error != 0) {
        jit_error = 0;
        status = 1;
    }
    if (jit_lists_free_since(mark) != 0 && status == 0 && getenv("FLETVM_JIT_LEAKS") != NULL)
        fprintf(stderr, "#fletvm-jit lists left behind by function %d\n", in->id);
    if (status != 0) {
        if (getenv("FLETVM_JIT_BAILS") != NULL)
            fprintf(stderr, "#fletvm-jit fallback in function %d\n", in->id);
        return 1;
    }
    if (in->return_kind == K_BOOL)
        ints[0] = out != 0;
    else if (in->return_kind == K_NULL)
        ints[0] = 0;
    else
        ints[0] = out;
    return 0;
}

/* How many lists the last fletvm_jit_call of this thread made: the machine's object identities move by as many, as
 * if it had made them (FletVirtualMachine.newList takes one each). */
FLETVM_JIT_API int64_t fletvm_jit_lists_made(void) {
    return jit_lists_made;
}

/* Frees the unit and its machine code. */
FLETVM_JIT_API void fletvm_jit_free(void *handle) {
    Unit *unit = (Unit *)handle;
    if (unit == NULL)
        return;
    free_code(unit->memory, unit->size);
    free(unit->functions);
    free(unit->entry);
    free(unit->index_of_id);
    free(unit);
}
