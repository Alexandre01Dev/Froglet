/* fletobj: from the LLVM IR that FletLlvm's FullEmitter writes to objects, without LLVM.
 * The code writer of `frog build` (Cli/NativeToolchain.flet), which compiles this file once with clang.
 *
 * It reads only the shapes FullEmitter writes. A unit with any other is refused with a message, never guessed at: frog
 * gives that unit to clang. For each function, in order:
 *   read       the text into blocks of nodes; a local's alloca is a variable, a phi one its predecessors set; an
 *              always-inline helper's text is read again at each call;
 *   shape      blocks joined, tests of one or two values copied into the blocks that jump to them (so a loop tests at its
 *              end), dominators, loops, a block before each loop;
 *   walk       variables become values; what is constant, already computed, already loaded or already tested is not done
 *              again; what a loop does not change is done before it. The fields of an object that turned out to live in
 *              the frame alone are then variables too, and this is done again (promote);
 *   choose     which nodes an instruction does together: an address, a load, a test and its branch;
 *   scan       registers, by a linear scan that splits lives, the cold blocks last;
 *   write      the code, of x86-64 or of ARM64, in an object for Windows (COFF), for Linux (ELF) or for macOS (Mach-O).
 *
 *   fletobj -j <at once> -list <file> -report <file> [-link <file>]
 *       the list: one "<unit.ll><tab><object.o>" a line; the report: one line a unit, in the list's order,
 *       "ok <SHA-256 of the object>", "refused <why>" (a shape it does not read) or "failed <why>" (a file).
 *       Exit code 0 when the report is written, whatever it says. With -link, whose file names the program and then its
 *       objects, one a line, the program is made too when every unit is ok (its last part, "The program"): the report's
 *       last line is "linked" or "unlinked <why>".
 *   fletobj -j <threads> -link <file> [-report <file>]
 *       the program alone, of objects that are there; the report is that one line.
 *   fletobj -j <threads> -digest <file> -report <file>
 *       "ok <SHA-256>" or "failed", one line for each file named in the list.
 *   fletobj unit.ll object.o
 *       one unit, for trying it by hand; exit code 0, 3 when refused, 1 when failed.
 *   -target <windows-x64 | linux-x64 | linux-arm64 | macos-arm64>, first
 *       objects for that machine instead of this one.
 */
#if defined(_WIN32)
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#else
#include <pthread.h>
#include <sys/mman.h>
#include <sys/stat.h>
#include <sys/wait.h>
#include <unistd.h>
#endif
#include <errno.h>
#include <setjmp.h>
#include <stdatomic.h>
#include <stdbool.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#if defined(__ARM_FEATURE_SHA2)
#include <arm_neon.h>
#endif

/* What belongs to the unit being written. Windows writes several at once in as many threads; the other systems in as many processes,
 * where it is plain memory: on a Mac each look at a thread's own variable is a call, a fifth of the whole time. */
#if defined(_WIN32)
#define TLS static _Thread_local
#else
#define TLS static
#endif
typedef uint8_t u8;
typedef uint16_t u16;
typedef uint32_t u32;
typedef int32_t i32;
typedef int16_t i16;
typedef uint64_t u64;
typedef int64_t i64;

/* -DFRAMES=1, for a profiler (ARM64): each function that calls keeps x29 and x30 side by side and x29 on them, as the
 * sampling tools of macOS and Linux follow the calls. */
#ifndef FRAMES
#define FRAMES 0
#endif
#ifdef DUMP
static int offBits;
#define OFF(b) (offBits & (b))
#else
#define OFF(b) 0
#endif
TLS const char *fnName;
TLS int fnLen;
/* Why the unit being read is refused; die() goes back to unit(), which leaves the other units alone. */
TLS jmp_buf refused;
TLS char why[512];
static _Noreturn void die(const char *what, const char *at) {
    int n = 0;
    while (at && at[n] && at[n] != '\n' && n < 160) n++;
    snprintf(why, sizeof why, "%.*s: %s: %.*s", fnLen < 200 ? fnLen : 200, fnName ? fnName : "", what, n, at ? at : "");
    longjmp(refused, 1);
}
/* Out of memory ends the process: what was growing is no longer consistent. */
static void *mem(void *p, size_t n) {
    void *q = realloc(p, n ? n : 1);
    if (!q) {
        fprintf(stderr, "fletobj: out of memory\n");
        exit(1);
    }
    return q;
}

#define MAX_ARGS 1024 /* of a call */
/* A signed displacement must also reach the caller's last argument, past the saved registers and padding. */
#define MAX_FRAME (INT32_MAX - 8 * MAX_ARGS - 4096)
#define LEN(a) ((u32)(sizeof(a) / sizeof *(a)))
#ifdef DUMP
/* POISON=<byte>: what the arrays held before a function is overwritten, to find what depends on it. */
static _Thread_local struct { void **at; size_t n; const char *s; } tracked[256];
static _Thread_local int nTracked;
static int poison = -1;
static void track(void *at, size_t n, const char *s) {
    int i = 0;
    while (i < nTracked && tracked[i].at != at) i++;
    if (i == 256) return;
    if (i == nTracked) nTracked++;
    tracked[i].at = at;
    tracked[i].n = n;
    tracked[i].s = s;
}
#else
#define track(a, n, s) (void)0
#endif
#define GROW(a, n, cap)                                                                                                \
    do {                                                                                                               \
        if ((n) >= (cap)) {                                                                                            \
            (cap) = (cap) ? (cap) * 2 : 256;                                                                           \
            (a) = mem((a), (size_t)(cap) * sizeof *(a));                                                               \
            track(&(a), (size_t)(cap) * sizeof *(a), #a);                                                              \
        }                                                                                                              \
    } while (0)
/* Room for n elements, whatever they held lost or not. */
#define ROOM(a, n, cap)                                                                                                \
    do {                                                                                                               \
        if ((i64)(n) > (cap)) {                                                                                        \
            (cap) = (int)(n) + (int)(n) / 2 + 64;                                                                      \
            (a) = mem((a), (size_t)(cap) * sizeof *(a));                                                               \
            track(&(a), (size_t)(cap) * sizeof *(a), #a);                                                              \
        }                                                                                                              \
    } while (0)

/* ── Nodes and blocks ───────────────────────────────────────────────────────────────────────────────────── */
enum { T_VOID, T_I1, T_I8, T_I16, T_I32, T_I64, T_PTR, T_DBL, T_FV, T_II, T_IO, T_ARR, T_REC };
/* A narrow value's register holds anything above it, unless clean() says it is zero there. An i1 is 0 or 1 in the whole
 * register, always. */
enum {
    N_NONE,
    /* Values that are written again wherever they are needed. */
    N_CONST, /* k */
    N_DCONST, /* k: the double's bits */
    N_SYM, /* x: the symbol, k */
    N_FRAME, /* x: the place in the frame, k */
    /* Values that arrive. */
    N_PARAM, /* x: where it arrives (nextArg) */
    N_PHI, /* x, y: its arguments in PA; a: the variable */
    /* Gone after walk(). */
    N_LDV, /* x: the variable */
    N_STV, /* x, a */
    N_ASSUME, /* a: an i1; b: its value, 0 or 1 */
    /* Values made from others only. */
    N_ADD, /* a, b */
    N_SUB,
    N_MUL,
    N_AND,
    N_OR,
    N_XOR,
    N_SHL,
    N_SHR,
    N_SAR,
    N_MULH, /* the high half of the signed product */
    N_DIV,
    N_REM,
    N_IMM, /* choose(): the constant a, in a register */
    N_ADDR, /* a + b * y + k; b can be none */
    N_ZX, /* from type y */
    N_SX, /* from i32 */
    N_SET, /* a cc b, of type y */
    N_FSET,
    N_NOT, /* of an i1 */
    N_SEL, /* a ? b : c */
    N_I2D,
    N_BITSD, /* the double with these bits */
    N_BITSI,
    N_FADD,
    N_FSUB,
    N_FMUL,
    N_FDIV,
    N_FNEG, /* cc: 0 negated, 1 its square root, 2 its absolute value */
    N_OADD, /* the sum; N_OFLAG(it): whether it overflowed */
    N_OSUB,
    N_OMUL,
    N_OFLAG,
    N_LD, /* the t at a + b * y + k; x: what memory */
    /* Done where they are. */
    N_ST, /* c there */
    N_ZERO, /* x bytes from a + k */
    N_CALL, /* the symbol x, or a when x < 0; b, k: its arguments in A; y: the most of them on the stack */
    N_RES2, /* the second word a call returns */
    N_JMP, /* x */
    N_BR, /* a ? x : y */
    N_RET /* a, b */
};
typedef struct {
    u8 op, t, cc, fl;
    i32 a, b, c;
    i32 blk, prev, next;
    i32 x, y;
    i64 k;
    i32 to; /* walk(): the node this one turned out to be, itself when it stands */
    i32 fact; /* walk(): what the branches taken say of it, in Fa */
    i32 seen; /* walk(): the places read and written from this base, in seen */
} Node;
/* fl, by phase: CROSS (read): used in another block; LIKELY and UNLIKELY: a branch's first way; then FOLD: done by the
 * instruction that uses it; SEEN (choose): a test wanted as a value; FLAGS: a test whose answer the instruction before the
 * branch leaves in the flags. */
enum { CROSS = 1, LIKELY = 2, UNLIKELY = 4, FOLD = 8, LIVE = 16, SEEN = 32, FLAGS = 64 };
TLS Node *N;
TLS int nN, cN;
TLS i32 *A; /* the arguments of the calls */
TLS int nA, cA;

typedef struct {
    i32 first, last;
    i32 text; /* its place in the text */
    i32 p0, np; /* its predecessors, in Pr */
    i32 rpo, idom, din, dout, loop;
    i32 exit; /* reading: the block its code ends in */
    i32 phis; /* chained by next */
    i32 into; /* the block it was joined to, or itself */
    i32 more; /* copyTests(): the ways to it added since the predecessors were listed */
    u8 placed, cold, reach, head;
    u8 turns; /* freeTests(): the test of a loop, to be copied to its end */
} Blk;
TLS Blk *B;
TLS int nB, cB;
TLS i32 *Pr, *order;
TLS int cPr, nO, cO;

/* A local whose address goes nowhere is a variable until walk(). */
TLS struct Var {
    u8 t;
    i32 sets; /* the first N_STV of it, the next in its k */
} *V;
TLS int nVar, cVar;
TLS struct Frame {
    i32 size, off, var;
    u8 t;
    bool escapes, used;
    bool loose; /* its address goes where the walk does not follow it: what is read from any address may be there */
    u32 kinds; /* those its own loads and stores say */
} *F;
TLS int nF, cF;
/* The phis of the text: at the end of block `pred`, variable `var` is `val`. */
TLS struct PhiE {
    i32 var, pred, scope;
    i32 val;
    const char *name;
    int len;
} *E;
TLS int nE, cE;
TLS int cur;

static int newB(void) {
    GROW(B, nB, cB);
    Blk *b = &B[nB];
    memset(b, 0, sizeof *b);
    b->first = b->last = b->phis = b->loop = -1;
    b->exit = b->into = nB;
    return nB++;
}
static int newN(int op, int t) {
    GROW(N, nN, cN);
    Node *n = &N[nN];
    memset(n, 0, sizeof *n);
    n->op = (u8)op;
    n->t = (u8)t;
    n->a = n->b = n->c = n->blk = n->prev = n->next = n->fact = n->seen = -1;
    n->to = nN;
    return nN++;
}
/* Puts node n in block b before node `at` (-1: at the end). */
static void insert(int n, int b, int at) {
    N[n].blk = b;
    N[n].next = at;
    N[n].prev = at < 0 ? B[b].last : N[at].prev;
    if (N[n].prev >= 0) N[N[n].prev].next = n;
    else B[b].first = n;
    if (at >= 0) N[at].prev = n;
    else B[b].last = n;
}
static void unlinkN(int n) {
    Node *i = &N[n];
    if (i->prev >= 0) N[i->prev].next = i->next;
    else B[i->blk].first = i->next;
    if (i->next >= 0) N[i->next].prev = i->prev;
    else B[i->blk].last = i->prev;
}
static int mk(int op, int t, int a, int b) {
    int n = newN(op, t);
    N[n].a = a;
    N[n].b = b;
    insert(n, cur, -1);
    return n;
}
static Node *made1(int op, int t, int a, int b) {
    int n = mk(op, t, a, b);
    return &N[n]; /* where it is now that it is made */
}
static int newVar(int t) {
    GROW(V, nVar, cVar);
    V[nVar].t = (u8)t;
    V[nVar].sets = -1;
    return nVar++;
}

/* The values written again wherever they are needed: one node for each. */
TLS i32 *pool;
TLS u32 *poolGen, genNow, walkNow; /* the function, the walk */
TLS int cPool, nPool;
static u32 mix(u64 h) {
    h ^= h >> 33;
    h *= 0xff51afd7ed558ccdull;
    h ^= h >> 29;
    return (u32)(h ^ h >> 32);
}
static int same(int op, int x, i64 k) {
    if (nPool * 2 >= cPool) {
        int old = cPool;
        i32 *p = pool;
        u32 *g = poolGen;
        cPool = cPool ? cPool * 2 : 1024;
        pool = mem(0, (size_t)cPool * 4);
        poolGen = mem(0, (size_t)cPool * 4);
        memset(poolGen, 0, (size_t)cPool * 4);
        for (int i = 0; i < old; i++)
            if (g[i] == genNow) {
                Node *n = &N[p[i]];
                u32 j = mix((u64)n->k * 31 + (u64)(n->op * 64 + n->x)) & (u32)(cPool - 1);
                while (poolGen[j] == genNow) j = (j + 1) & (u32)(cPool - 1);
                pool[j] = p[i];
                poolGen[j] = genNow;
            }
        free(p);
        free(g);
    }
    u32 j = mix((u64)k * 31 + (u64)(op * 64 + x)) & (u32)(cPool - 1);
    while (poolGen[j] == genNow) {
        Node *n = &N[pool[j]];
        if (n->op == op && n->x == x && n->k == k) return pool[j];
        j = (j + 1) & (u32)(cPool - 1);
    }
    int n = newN(op, op == N_CONST ? T_I64 : op == N_DCONST ? T_DBL : T_PTR);
    N[n].x = x;
    N[n].k = k;
    pool[j] = n;
    poolGen[j] = genNow;
    nPool++;
    return n;
}
static int cst(i64 k) { return same(N_CONST, 0, k); }
static bool isC(int n) { return n >= 0 && N[n].op == N_CONST; }
static bool isK(int n, i64 k) { return isC(n) && N[n].k == k; }

/* ── Names ──────────────────────────────────────────────────────────────────────────────────────────────── */
typedef struct {
    u8 t;
    i32 lo, hi;
} Val;
typedef struct {
    const char *s;
    u32 h;
    i32 len, scope, gen;
    Val val;
    int blk;
} Name;
TLS Name *names;
TLS int capN, usedN, gen;
static u32 hash(const char *s, int n, u32 h) {
    h ^= 2166136261u;
    for (int i = 0; i < n; i++) h = (h ^ (u8)s[i]) * 16777619u;
    return h ^ (h >> 15);
}
TLS Name *temps; /* %t12 of the function itself, by its number: nearly all its names */
TLS int cTemps;
static Name *nameOf(const char *s, int len, int scope, bool label) {
    if (!label && !scope && *s == 't' && len > 1 && len < 8 && s[1] != '0') {
        int k = 0, i = 1;
        for (; i < len && s[i] >= '0' && s[i] <= '9'; i++) k = k * 10 + s[i] - '0';
        if (i == len) {
            if (k >= cTemps) {
                int had = cTemps;
                cTemps = k * 2 + 1024;
                temps = mem(temps, (size_t)cTemps * sizeof *temps);
                memset(temps + had, 0, (size_t)(cTemps - had) * sizeof *temps);
            }
            Name *n = &temps[k];
            if (n->gen != gen) {
                n->gen = gen;
                n->blk = -1;
                n->val = (Val){255, 0, 0};
            }
            return n;
        }
    }
    if (usedN * 2 >= capN) {
        int old = capN;
        Name *o = names;
        capN = capN ? capN * 2 : 8192;
        names = mem(0, (size_t)capN * sizeof *names);
        memset(names, 0, (size_t)capN * sizeof *names);
        for (int i = 0; i < old; i++)
            if (o[i].gen == gen) {
                u32 j = o[i].h & (u32)(capN - 1);
                while (names[j].gen == gen) j = (j + 1) & (u32)(capN - 1);
                names[j] = o[i];
            }
        free(o);
    }
    if (label) scope = ~scope;
    u32 h = hash(s, len, (u32)scope * 2654435761u), j = h & (u32)(capN - 1);
    while (names[j].gen == gen) {
        if (names[j].h == h && names[j].len == len && names[j].scope == scope && !memcmp(names[j].s, s, (size_t)len))
            return &names[j];
        j = (j + 1) & (u32)(capN - 1);
    }
    usedN++;
    Name *n = &names[j];
    memset(n, 0, sizeof *n);
    n->s = s;
    n->h = h;
    n->len = len;
    n->scope = scope;
    n->gen = gen;
    n->blk = -1;
    n->val.t = 255;
    return n;
}

/* What memory a load reads or a store writes, by the number of its !tbaa less 10; the emitter's (memoryNote), which gives
 * two places the same number whenever they can be the same place. M_ANY: any but the frame's; M_FRAME: this function's
 * own; M_FIXED: never written once a program can read it (!invariant.load), like M_CELL, which a cell's end takes away.
 * M_FREED is no place: what may give memory back writes it. The fields of objects come from M_FIELD on, by number.
 *   An object may be in the frame: a place there has the number it would have elsewhere, M_FRAME when its loads and stores
 * say none, and the one place may be read both ways (writesOf). What an object there never changes is written again when the
 * next one takes its place, so M_CELL is written like the others when it is the frame's (unchanging). */
enum {
    M_ANY, M_FRAME, M_FIXED, M_FIRST, M_COUNT = M_FIRST, M_VERSION, M_LENGTH, M_SHAPE, M_ELEMENT, M_GLOBAL, M_CAPTURE,
    M_STATUS, M_CELL, M_FREED, M_FIELD, NM = 32
};
#define BIT(k) (1u << (k))
#define NEVER (BIT(M_FIXED) | BIT(M_CELL)) /* what nothing writes */
#define ALL_MEM (~NEVER)
#define FIELDS (~(BIT(M_FIELD) - 1))
#define OUTSIDE(kinds) (((kinds) & ~(NEVER | BIT(M_FRAME) | BIT(M_FREED))) != 0)
typedef struct {
    const char *s;
    u32 h;
    int len, sec, coff, inl;
    int small; /* of inl[], a function that calls of it can be replaced by; -1: none */
    u32 off;
    u32 writes; /* a function: the kinds of memory a call of it can change */
    bool ext, cold;
    bool hidden; /* seen by the other objects of its program or library, not outside it */
} Sym; /* sec: 0 undefined, else 1.. */
TLS Sym *S;
TLS int nS, cS, *symTab, capS;
static void known(Sym *y);
static int symOf(const char *s, int len) {
    if (nS * 2 >= capS) {
        capS = capS ? capS * 2 : 4096;
        symTab = mem(symTab, (size_t)capS * sizeof *symTab);
        memset(symTab, 255, (size_t)capS * sizeof *symTab);
        for (int i = 0; i < nS; i++) {
            u32 j = S[i].h & (u32)(capS - 1);
            while (symTab[j] >= 0) j = (j + 1) & (u32)(capS - 1);
            symTab[j] = i;
        }
    }
    u32 h = hash(s, len, 0), j = h & (u32)(capS - 1);
    while (symTab[j] >= 0) {
        Sym *y = &S[symTab[j]];
        if (y->h == h && y->len == len && !memcmp(y->s, s, (size_t)len)) return symTab[j];
        j = (j + 1) & (u32)(capS - 1);
    }
    GROW(S, nS, cS);
    Sym *y = &S[nS];
    memset(y, 0, sizeof *y);
    y->s = s;
    y->h = h;
    y->len = len;
    y->ext = true;
    y->inl = y->small = -1;
    y->coff = -1;
    known(y);
    symTab[j] = nS;
    return nS++;
}
/* The unit's program calls other languages (FullEmitter.tellOthers): the end of one of their objects, or an operator on it,
 * can call the program back, so whatever lets a value go or runs an operator can write anything. */
TLS bool others;
/* The runtime's functions the code writer knows something of. */
static void known(Sym *y) {
    static const struct {
        const char *name;
        u32 writes;
        bool cold;
    } fn[] = {
#define RESULT (BIT(M_FRAME) | BIT(M_ANY)) /* its result goes to a slot of the frame */
#define MAKES (RESULT | BIT(M_STATUS) | BIT(M_COUNT) | BIT(M_FREED))
        {"fletllvm_fail_", MAKES, true},
        {"fletllvm_unreached", MAKES, true},
        {"fletllvm_dropped", BIT(M_COUNT) | BIT(M_FREED), true},
        {"fletllvm_drop", BIT(M_COUNT) | BIT(M_FREED), true},
        {"fletllvm_dropped_text", BIT(M_COUNT) | BIT(M_FREED), true},
        {"fletllvm_drop_text", BIT(M_COUNT) | BIT(M_FREED), true},
        {"fletllvm_keep", BIT(M_COUNT), true},
        {"fletllvm_val_release", RESULT | BIT(M_COUNT) | BIT(M_FREED), false},
        {"fletllvm_same_text", 0, false},
        {"fletllvm_truth", 0, false},
        {"fletllvm_math_", 0, false},
        {"fletllvm_text_has", 0, false},
        {"fletllvm_text_has_start", 0, false},
        {"fletllvm_text_has_end", 0, false},
        {"fletllvm_text_is", 0, false},
        {"fletllvm_text_has_start_units", 0, false},
        {"fletllvm_text_has_end_units", 0, false},
        {"fletllvm_direct_of", 0, false},
        {"fletllvm_text_find", 0, false},
        {"fletllvm_text_unit", BIT(M_STATUS), true},
        {"fletllvm_text_part", BIT(M_STATUS) | BIT(M_COUNT), false},
        {"fletllvm_text_rest", BIT(M_STATUS) | BIT(M_COUNT), false},
        {"fletllvm_text_trim", BIT(M_STATUS) | BIT(M_COUNT), false},
        {"fletllvm_text_at", BIT(M_STATUS) | BIT(M_COUNT), false},
        {"fletllvm_text_of_int", BIT(M_STATUS), false},
        {"fletllvm_int_of_real", BIT(M_STATUS), false},
        {"fletllvm_map_get", 0, false},
        {"fletllvm_map_has", 0, false},
        {"fletllvm_map_at", BIT(M_STATUS), false},
        {"fletllvm_is_type", BIT(M_ANY), false},
        {"fletllvm_check_type", RESULT | BIT(M_STATUS), true},
        {"fletllvm_check_type_at", RESULT | BIT(M_STATUS), true},
        {"fletllvm_method_miss", BIT(M_ANY), true},
        {"fletllvm_text_join", MAKES, false},
        {"fletllvm_text_append", MAKES, false},
        {"fletllvm_op_add", ALL_MEM, false}, /* a String and an instance: its toString is the program's */
        {"fletllvm_op_sub", MAKES, false},
        {"fletllvm_op_mul", MAKES, false},
        {"fletllvm_op_div", MAKES, false},
        {"fletllvm_op_rem", MAKES, false},
        {"fletllvm_op_neg", MAKES, false},
        {"fletllvm_op_lt", MAKES, false},
        {"fletllvm_op_le", MAKES, false},
        {"fletllvm_op_gt", MAKES, false},
        {"fletllvm_op_ge", MAKES, false},
        {"fletllvm_create_object", MAKES, false},
        {"fletllvm_new_", BIT(M_STATUS), false},
        {"fletllvm_create_list", MAKES, false},
        {"fletllvm_make_record", MAKES, false},
        {"fletllvm_make_enum", MAKES, false},
        {"fletllvm_list_get", MAKES, true},
        {"fletllvm_list_item", MAKES, true},
        {"fletllvm_list_set", MAKES | BIT(M_ELEMENT) | BIT(M_VERSION), true},
        {"fletllvm_list_add", MAKES | BIT(M_ELEMENT) | BIT(M_VERSION) | BIT(M_LENGTH) | BIT(M_SHAPE), false},
        {"fletllvm_get_field", MAKES, true},
        {"fletllvm_set_field", MAKES | FIELDS, true},
    };
    y->writes = ALL_MEM;
    if (y->len < 12 || memcmp(y->s, "fletllvm_", 9)) return;
    for (int k = 0; k < (int)(sizeof fn / sizeof *fn); k++) {
        size_t n = strlen(fn[k].name);
        if ((size_t)y->len < n || memcmp(y->s, fn[k].name, n)) continue;
        if ((size_t)y->len > n && fn[k].name[n - 1] != '_') continue;
        y->writes = others && (fn[k].writes & BIT(M_FREED)) ? ALL_MEM : fn[k].writes;
        y->cold = fn[k].cold;
        return;
    }
}

/* ── Sections ───────────────────────────────────────────────────────────────────────────────────────────── */
enum { TEXT = 1, RDATA, DATA, XDATA, PDATA, NSEC };
typedef struct {
    u8 *b;
    u32 n, cap;
    struct Rel {
        u32 at;
        i32 sym;
        i64 add; /* ARM64: what to add to the symbol; elsewhere the bytes there say it */
        u16 type;
    } *r;
    int nr, cr;
} Sec;
TLS Sec sec[NSEC];
static void room(Sec *s, u32 n) {
    if (s->n + n > s->cap) {
        s->cap = (s->n + n) * 2 + 4096;
        s->b = mem(s->b, s->cap);
    }
}
static void put(Sec *s, const void *p, u32 n) {
    room(s, n);
    memcpy(s->b + s->n, p, n);
    s->n += n;
}
static void put4(Sec *s, u32 v) { put(s, &v, 4); }
static void alignSec(Sec *s, u32 a, u8 fill) {
    while (s->n % a) {
        room(s, 1);
        s->b[s->n++] = fill;
    }
}
static void rel(Sec *s, u32 at, int sym, int type) {
    GROW(s->r, s->nr, s->cr);
    s->r[s->nr].at = at;
    s->r[s->nr].sym = sym;
    s->r[s->nr].add = 0;
    s->r[s->nr++].type = (u16)type;
}

/* ── Reading ────────────────────────────────────────────────────────────────────────────────────────────── */
/* (Written in place, so that a word known here is compared as a number. A text has room after its end for the longest: bytesOf.) */
static inline __attribute__((always_inline)) bool eat(const char **p, const char *w) {
    size_t n = strlen(w);
    if (memcmp(*p, w, n)) return false;
    *p += n;
    return true;
}
static void need(const char **p, const char *w) {
    if (!eat(p, w)) die(w, *p);
}
/* Sizes must fit before conversion; an i64 operand can spell all 64 bits as an unsigned decimal. */
static u64 digits(const char **p, u64 limit) {
    const char *s = *p;
    if (*s < '0' || *s > '9') die("a number expected", s);
    u64 v = 0;
    do {
        u64 d = (u64)(*(*p)++ - '0');
        if (v > limit / 10 || (v == limit / 10 && d > limit % 10)) die("number out of range", s);
        v = v * 10 + d;
    } while (**p >= '0' && **p <= '9');
    return v;
}
static i64 number(const char **p) {
    bool neg = eat(p, "-");
    u64 v = digits(p, neg ? (u64)INT64_MAX + 1 : UINT64_MAX);
    return neg ? (i64)(0 - v) : (i64)v;
}
/* What may follow an instruction on its line, nothing it does not know being passed over in silence: the likely way of a
 * branch (!prof), the kind of memory of a load or a store, and of a `ret`, whether the status then says that something
 * failed (!fails; !either: it may; without, it does not), which it returns. */
enum { AFTER_LIKELY = 100, AFTER_UNLIKELY, AFTER_FAILS, AFTER_EITHER };
static int tail(const char *p) {
    int said = 0;
    bool aligned = false;
    for (;;) {
        if (*p == '\n') return said;
        if (said == AFTER_FAILS || said == AFTER_EITHER) die("the end of a return", p);
        if (eat(&p, ", !prof !")) {
            u64 id = digits(&p, INT32_MAX);
            said = id == 0 ? AFTER_UNLIKELY : id == 1 ? AFTER_LIKELY : 0;
            continue;
        }
        if (eat(&p, ", !invariant.load !")) said = M_FIXED;
        else if (eat(&p, ", !fails !")) said = AFTER_FAILS;
        else if (eat(&p, ", !either !")) said = AFTER_EITHER;
        else if (eat(&p, ", !tbaa !")) {
            const char *id = p;
            said = (int)digits(&p, INT32_MAX) - 10;
            if (said == M_FREED) said = M_ELEMENT; /* an entry of a table, here one of the elements */
            if (said < M_FIRST || said >= NM) die("a kind of memory", id);
            continue;
        } else if (eat(&p, ", align ")) {
            const char *where = p;
            u64 a = digits(&p, INT32_MAX);
            if (aligned || !a || a > 16 || (a & (a - 1))) die("alignment", where);
            aligned = true;
            continue;
        } else if (!eat(&p, ", !invariant.group !")) die("the end of a line", p);
        digits(&p, INT32_MAX);
    }
}
static bool nameCh(char c) {
    return (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '_' || c == '.' ||
           c == '$' || c == '-';
}
static const char *ident(const char **p, int *len) {
    const char *s = *p;
    if (*s == '"') {
        s++;
        const char *e = s + strcspn(s, "\"\n");
        if (*e != '"') die("a quoted name", s);
        *len = (int)(e - s);
        *p = e + 1;
        return s;
    }
    while (nameCh(**p)) (*p)++;
    *len = (int)(*p - s);
    return s;
}
static i64 doubleBits(const char **p) {
    if ((*p)[0] == '0' && (*p)[1] == 'x') {
        char *e;
        u64 v = strtoull(*p + 2, &e, 16);
        *p = e;
        return (i64)v;
    }
    char *e;
    double d = strtod(*p, &e);
    if (e == *p) die("a double expected", *p);
    *p = e;
    i64 r;
    memcpy(&r, &d, 8);
    return r;
}
TLS i64 arrSize; /* the size in bytes of the last array type read */
static int sizeOf(int t) { return t == T_I1 || t == T_I8 ? 1 : t == T_I16 ? 2 : t == T_I32 ? 4 : 8; }
static i64 arrayBytes(int t, i64 count, const char *where) {
    if (t != T_FV && (t < T_I1 || t > T_DBL)) die("array element", where);
    int bytes = t == T_FV ? 16 : sizeOf(t);
    if (count < 0 || count > (INT32_MAX - 15) / bytes) die("array size", where);
    return count * bytes;
}
static int type(const char **p) {
    const char *q = *p;
    switch (*q) {
    case 'p':
        if (eat(p, "ptr")) return T_PTR;
        break;
    case 'v':
        if (eat(p, "void")) return T_VOID;
        break;
    case 'd':
        if (eat(p, "double")) return T_DBL;
        break;
    case 'i':
        if (eat(p, "i64")) return T_I64;
        if (eat(p, "i8")) return T_I8;
        if (eat(p, "i32")) return T_I32;
        if (eat(p, "i16")) return T_I16;
        if (eat(p, "i1")) return T_I1;
        break;
    case '%':
        if (eat(p, "%FrogletValue")) return T_FV;
        break;
    case '{':
        if (eat(p, "{ i64, i64 }")) return T_II;
        if (eat(p, "{ i64, i1 }")) return T_IO;
        if (eat(p, "{ ptr, ptr, i32, i32, ptr }")) return T_REC;
        break;
    case '[': {
        (*p)++;
        i64 n = (i64)digits(p, INT32_MAX);
        need(p, " x ");
        if (**p == '[') die("array element", *p);
        int t = type(p);
        need(p, "]");
        arrSize = arrayBytes(t, n, q);
        return T_ARR;
    }
    }
    die("type", q);
    return 0;
}
static Val word(int t, int lo) {
    Val v = {(u8)t, lo, -1};
    return v;
}
static Val operand(int t, const char **p, int scope) {
    char c = **p;
    if (c == '%') {
        (*p)++;
        int n;
        const char *s = ident(p, &n);
        Name *m = nameOf(s, n, scope, false);
        if (m->val.t == 255) die("a value used before it is made", s);
        Val v = m->val;
        if (v.lo >= 0 && N[v.lo].blk != cur) N[v.lo].fl |= CROSS;
        if (v.hi >= 0 && N[v.hi].blk != cur) N[v.hi].fl |= CROSS;
        return v;
    }
    if (c == '@') {
        (*p)++;
        int n;
        const char *s = ident(p, &n);
        return word(t, same(N_SYM, symOf(s, n), 0));
    }
    if (t == T_II || t == T_IO) {
        if (!eat(p, "undef") && !eat(p, "zeroinitializer")) die("a pair", *p);
        Val v = {(u8)t, cst(0), cst(0)};
        return v;
    }
    if (eat(p, "null") || eat(p, "false")) return word(t, cst(0));
    if (eat(p, "true")) return word(t, cst(1));
    if (t == T_DBL) return word(t, same(N_DCONST, 0, eat(p, "undef") ? 0 : doubleBits(p)));
    if (eat(p, "undef")) return word(t, cst(0));
    if (eat(p, "bitcast (double ")) {
        i64 v = doubleBits(p);
        need(p, " to i64)");
        return word(t, cst(v));
    }
    return word(t, cst(number(p)));
}
/* An address, d further. */
static int further(int a, i64 d) {
    if (!d) return a;
    Node *n = &N[a];
    if (n->op == N_FRAME || n->op == N_SYM) return same(n->op, n->x, n->k + d);
    if (n->op == N_CONST) return cst(n->k + d);
    int base = a;
    if (n->op == N_ADDR && n->b < 0) {
        base = n->a;
        d += n->k;
        if (!d) return base;
        if (N[base].blk != cur) N[base].fl |= CROSS;
    }
    int r = mk(N_ADDR, T_PTR, base, -1);
    N[r].k = d;
    return r;
}
/* Whether everything above type t is zero in the register of n. */
static bool clean(int n, int t) {
    Node *i = &N[n];
    int s = sizeOf(t);
    switch (i->op) {
    case N_CONST: return s == 8 || (u64)i->k >> 8 * s == 0;
    case N_LD: return i->t != T_DBL && sizeOf(i->t) <= s;
    case N_SET:
    case N_FSET:
    case N_NOT:
    case N_OFLAG: return true;
    case N_ZX: return sizeOf(i->y) <= s;
    case N_ADD:
    case N_SUB:
    case N_MUL:
    case N_OR:
    case N_XOR:
    case N_SHL:
    case N_SHR:
    case N_DIV:
    case N_REM: return (i->t == T_I32 && s >= 4) || i->t == T_I1;
    case N_AND:
        return i->t == T_I1 || (i->t == T_I32 && s >= 4) || (isC(i->b) && N[i->b].k >= 0 && (u64)N[i->b].k >> 8 * s == 0);
    default: return i->t == T_I1;
    }
}
static int zeroAbove(int n, int from) { return clean(n, from) ? n : mk(N_ZX, T_I64, n, -1); }
static int widen(int n, int from) {
    int r = zeroAbove(n, from);
    if (r != n) N[r].y = from;
    return r;
}

typedef struct {
    const char *body;
    int rets, np;
    int status; /* the index of the ptr %status parameter, or -1 */
    int fails; /* how many of the rets say so; -1: one may be either */
    struct {
        const char *s;
        int n;
    } param[16];
} Inline;
TLS Inline *inl;
TLS int nInl, cInl;
TLS int scopes;
static int label(const char **p, int scope) {
    int n;
    const char *s = ident(p, &n);
    Name *m = nameOf(s, n, scope, true);
    if (m->blk < 0) m->blk = newB();
    return m->blk;
}
TLS int placedN;
static void place(int b) {
    B[b].placed = true;
    B[b].text = placedN++;
    cur = b;
}
static int frameOf(const char **p, int scope) {
    int a = operand(T_PTR, p, scope).lo;
    return a;
}
/* A load or a store of type t at a: of a local variable? Else its address is used. */
static int varAt(int a, int t) {
    Node *n = &N[a];
    if (n->op != N_FRAME) return -1;
    struct Frame *f = &F[n->x];
    if (n->k || f->escapes || f->t != t) {
        f->escapes = true;
        return -1;
    }
    if (f->var < 0) f->var = newVar(t);
    return f->var;
}
static void address(int a) {
    if (a >= 0 && N[a].op == N_FRAME) F[N[a].x].escapes = true;
}
static int load(int t, int a) {
    if (t == T_PTR) t = T_I64;
    int v = varAt(a, t), n = mk(v >= 0 ? N_LDV : N_LD, t, v >= 0 ? -1 : a, -1);
    if (v >= 0) {
        N[n].x = v;
        N[n].y = N[a].x;
    }
    return n;
}
static int store(int t, int a, int c) {
    if (t == T_PTR) t = T_I64;
    address(c);
    int v = varAt(a, t), n = mk(v >= 0 ? N_STV : N_ST, t, v >= 0 ? c : a, -1);
    if (v >= 0) {
        N[n].x = v;
        N[n].y = N[a].x;
    } else N[n].c = c;
    return n;
}
/* What memory is at the address a, for a load or a store that says so. */
static int kindAt(int a, int said) {
    if (said < 0 || said >= NM) said = M_ANY;
    return N[a].op == N_FRAME && (said == M_ANY || said == M_FIXED) ? M_FRAME : said;
}
static void jump(int t) { made1(N_JMP, T_VOID, -1, -1)->x = t; }

/* Where the `ret`s of an inlined body go: on (-1: the only one is followed by what follows the call) with what it gives in
 * the variables var, or in result; `failed`, when not -1, those that say that something failed. */
typedef struct {
    int on, failed, var[2];
    Val result;
} Way;
static void body(const char *p, int scope, Way *way);
TLS int self, statusAt; /* the function's symbol, and its %status */
/* The functions being inlined, and the slots of the frame that those before them had: nothing reads one after its
 * function's end. */
TLS int inlining[8], nIn;
TLS int *took, nTook, cTook, *spare, nSpare, cSpare;
static bool worth(int sym) {
    if (S[sym].small < 0 || sym == self || nIn == 3 || B[cur].cold || nN > 6000) return false;
    for (int k = 0; k < nIn; k++)
        if (inlining[k] == sym) return false;
    return true;
}
/* After a call that ends at p, the test whether it failed: where it then goes, and else, and the end of the test. */
TLS struct {
    const char *end;
    int ok;
} asked;
static bool tested(const char *p, int scope, Val status, int *failed) {
    if (statusAt < 0 || status.t != T_PTR || status.lo != statusAt) return false;
    if (!eat(&p, "\n  %")) return false;
    int nl, nc, n;
    const char *loaded = ident(&p, &nl);
    if (!nl || !eat(&p, " = load ptr, ptr %status")) return false;
    eat(&p, ", !tbaa !20");
    if (!eat(&p, "\n  %")) return false;
    /* A nested call's %status is bound in the surrounding inline scope. */
    Val here = nameOf("status", 6, scope, false)->val;
    if (here.t != T_PTR || here.lo != status.lo) return false;
    const char *compared = ident(&p, &nc);
    if (!nc || !eat(&p, " = icmp ne ptr %")) return false;
    const char *value = ident(&p, &n);
    if (n != nl || memcmp(value, loaded, (size_t)n)) return false;
    if (!eat(&p, ", null\n  br i1 %")) return false;
    const char *condition = ident(&p, &n);
    if (n != nc || memcmp(condition, compared, (size_t)n)) return false;
    if (!eat(&p, ", label %")) return false;
    *failed = label(&p, scope);
    need(&p, ", label %");
    asked.ok = label(&p, scope);
    tail(p);
    asked.end = strchr(p, '\n');
    return true;
}
static Val inlined(Inline *f, int t, Val *args, int n, int failed) {
    int s = ++scopes, rets = f->rets - (failed >= 0 ? f->fails : 0);
    Way way = {-1, failed, {-1, -1}, {(u8)t, -1, -1}};
    if (failed >= 0 || f->rets != 1) way.on = newB();
    if (rets != 1 && t != T_VOID) {
        way.var[0] = newVar(t == T_PTR || t == T_II ? T_I64 : t);
        if (t == T_II) way.var[1] = newVar(T_I64);
    }
    if (n != f->np) die("a call with other arguments", f->body);
    for (int i = 0; i < n; i++) nameOf(f->param[i].s, f->param[i].n, s, false)->val = args[i];
    body(f->body, s, &way);
    if (way.on < 0) return way.result;
    place(way.on);
    Val r = way.result;
    r.t = (u8)t;
    for (int k = 0; k < 2; k++)
        if (way.var[k] >= 0) {
            int l = mk(N_LDV, V[way.var[k]].t, -1, -1);
            N[l].x = way.var[k];
            N[l].y = -1;
            if (k) r.hi = l;
            else r.lo = l;
        }
    return r;
}
struct Args;
static void checkArguments(const Val *args, int n);
static Val call(const char **p, int scope) {
    int t = type(p);
    need(p, " ");
    Val r = {(u8)t, -1, -1};
    int target = -1, sym = -1;
    if (**p == '@') {
        (*p)++;
        int n;
        const char *s = ident(p, &n);
        /* The IEEE minimum and maximum, which no instruction of SSE2 gives: the runtime's. */
        if (n == 16 && !memcmp(s, "llvm.minimum.f64", 16)) s = "fletllvm_math_min", n = 17;
        else if (n == 16 && !memcmp(s, "llvm.maximum.f64", 16)) s = "fletllvm_math_max", n = 17;
        if (n > 5 && !memcmp(s, "llvm.", 5)) {
            need(p, "(");
            if (!memcmp(s, "llvm.assume", 11)) { /* what is so, for another compiler */
                need(p, "i1 ");
                operand(T_I1, p, scope);
                need(p, ")");
                return r;
            }
            if (!memcmp(s, "llvm.memset", 11)) {
                need(p, "ptr ");
                int a = frameOf(p, scope);
                need(p, ", i8 0, i64 ");
                bool known = **p != '%'; /* else a length the program finds as it runs */
                i64 len = known ? number(p) : 0;
                int length = known ? -1 : operand(T_I64, p, scope).lo;
                need(p, ", i1 false)");
                address(a);
                if (!known || len > 256 || len % 8) {
                    int as[3] = {a, cst(0), known ? cst(len) : length}, a0 = nA;
                    for (int k = 0; k < 3; k++) {
                        GROW(A, nA, cA);
                        A[nA++] = as[k];
                    }
                    int c = mk(N_CALL, T_VOID, -1, a0);
                    N[c].x = symOf("memset", 6);
                    N[c].k = 3;
                } else made1(N_ZERO, T_VOID, a, -1)->x = (i32)len;
                return r;
            }
            if (!memcmp(s, "llvm.memcpy", 11)) {
                int as[3];
                need(p, "ptr ");
                as[0] = operand(T_PTR, p, scope).lo;
                need(p, ", ptr ");
                as[1] = operand(T_PTR, p, scope).lo;
                need(p, ", i64 ");
                as[2] = operand(T_I64, p, scope).lo;
                need(p, ", i1 false)");
                int a0 = nA;
                for (int k = 0; k < 3; k++) {
                    address(as[k]);
                    GROW(A, nA, cA);
                    A[nA++] = as[k];
                }
                int c = mk(N_CALL, T_VOID, -1, a0);
                N[c].x = symOf("memcpy", 6);
                N[c].k = 3;
                return r;
            }
            if (!memcmp(s, "llvm.sqrt", 9) || !memcmp(s, "llvm.fabs", 9)) {
                need(p, "double ");
                r.lo = mk(N_FNEG, T_DBL, operand(T_DBL, p, scope).lo, -1);
                N[r.lo].cc = s[5] == 's' ? 1 : 2;
                need(p, ")");
                return r;
            }
            int op = !memcmp(s, "llvm.sadd", 9)   ? N_OADD
                     : !memcmp(s, "llvm.ssub", 9) ? N_OSUB
                     : !memcmp(s, "llvm.smul", 9) ? N_OMUL
                                                  : 0;
            if (!op) die("intrinsic", s);
            need(p, "i64 ");
            int a = operand(T_I64, p, scope).lo;
            need(p, ", i64 ");
            int b = operand(T_I64, p, scope).lo;
            need(p, ")");
            r.lo = mk(op, T_I64, a, b);
            r.hi = mk(N_OFLAG, T_I1, r.lo, -1);
            return r;
        }
        sym = symOf(s, n);
    } else target = operand(T_PTR, p, scope).lo;
    need(p, "(");
    Val args[MAX_ARGS];
    int n = 0;
    while (**p != ')') {
        if (n) need(p, ", ");
        if (n == MAX_ARGS) die("too many arguments", *p);
        int at = type(p);
        need(p, " ");
        args[n++] = operand(at, p, scope);
        args[n - 1].t = (u8)at;
    }
    (*p)++;
    if (sym >= 0 && S[sym].inl >= 0) {
        Inline f = inl[S[sym].inl];
        return inlined(&f, t, args, n, -1);
    }
    if (sym >= 0 && worth(sym)) {
        Inline f = inl[S[sym].small];
        int failed = -1, mine = nTook;
        bool goesOn = f.fails >= 0 && f.status >= 0 && f.status < n && tested(*p, scope, args[f.status], &failed);
        const char *end = asked.end;
        int ok = asked.ok;
        asked.end = 0; /* the calls in it are asked for themselves */
        inlining[nIn++] = sym;
        r = inlined(&f, t, args, n, failed);
        nIn--;
        while (nTook > mine) {
            GROW(spare, nSpare, cSpare);
            spare[nSpare++] = took[--nTook];
        }
        asked.end = goesOn ? end : 0;
        asked.ok = ok;
        return r;
    }
    checkArguments(args, n);
    int a0 = nA;
    for (int i = 0; i < n; i++) {
        if (args[i].t == T_FV || args[i].t == T_II || args[i].t == T_IO) die("a value passed whole", *p);
        address(args[i].lo);
        int a = args[i].lo;
        if (args[i].t == T_I8 && isC(a)) a = cst(N[a].k & 255);
        GROW(A, nA, cA);
        A[nA++] = a;
    }
    if (t == T_FV || t == T_IO || t == T_I8 || t == T_I16) die("returned type", *p);
    int c = mk(N_CALL, t == T_II ? T_I64 : t, target, a0);
    N[c].x = sym;
    N[c].k = n;
    if (sym >= 0 && S[sym].cold) B[cur].cold = true;
    r.lo = c;
    if (t == T_II) r.hi = mk(N_RES2, T_I64, c, -1);
    if (t == T_I1) { /* the callee answers for the low bit only */
        N[c].t = T_I32;
        r.lo = mk(N_AND, T_I32, c, cst(1));
    }
    return r;
}

static Val value(const char **p, int scope) {
    const char *q = *p;
    int n;
    const char *op = ident(p, &n);
    Val r = {T_VOID, -1, -1};
    if (**p == ' ') (*p)++;
#define IS(w) (n == (int)sizeof(w) - 1 && !memcmp(op, w, sizeof(w) - 1))
    if (IS("load")) {
        if (!eat(p, "atomic ")) eat(p, "volatile ");
        int t = type(p);
        if (t < T_I1 || t > T_DBL) die("a load", q);
        need(p, ", ptr ");
        int a = frameOf(p, scope);
        if (!eat(p, " monotonic")) eat(p, " acquire"); /* both a plain load on x86-64 */
        if (t != T_I1) return word(t, load(t, a));
        int byte = load(T_I8, a); /* an i1 in memory is a byte that is 0 or 1 */
        if (N[byte].op == N_LD) N[byte].x = kindAt(a, M_ANY);
        r.t = T_I1;
        r.lo = mk(N_SET, T_I1, byte, cst(0));
        N[r.lo].cc = 5;
        N[r.lo].y = T_I8;
        return r;
    }
    if (IS("getelementptr")) {
        eat(p, "inbounds ");
        int t = type(p);
        if (t == T_II || t == T_IO || t == T_REC || t == T_VOID) die("elements", q);
        i64 size = t == T_FV ? 16 : t == T_ARR ? arrSize : sizeOf(t);
        need(p, ", ptr ");
        int a = frameOf(p, scope);
        need(p, ", ");
        int it = type(p);
        need(p, " ");
        int i = operand(it, p, scope).lo;
        if (isC(i)) a = further(a, N[i].k * size);
        else {
            if (it == T_I32) i = mk(N_SX, T_I64, i, -1); /* with its sign */
            else if (it != T_I64) die("a narrow index", q);
            address(a);
            i64 k = 0;
            if (N[a].op == N_ADDR && N[a].b < 0) {
                k = N[a].k;
                a = N[a].a;
            }
            if (size == 16) {
                i = mk(N_SHL, T_I64, i, cst(4));
                size = 1;
            }
            if (size != 1 && size != 2 && size != 4 && size != 8) {
                i = mk(N_MUL, T_I64, i, cst(size));
                size = 1;
            }
            a = mk(N_ADDR, T_PTR, a, i);
            N[a].y = (i32)size;
            N[a].k = k;
        }
        if (eat(p, ", i32 ")) {
            i64 f = number(p);
            if (t != T_FV) die("a field", q);
            a = further(a, f == 0 ? 0 : f == 1 ? 8 : 9);
        }
        return word(T_PTR, a);
    }
    if (IS("icmp")) {
        static const struct {
            const char *s;
            u8 cc;
        } cs[] = {{"eq ", 4}, {"ne ", 5}, {"ult ", 2}, {"ule ", 6}, {"ugt ", 7}, {"uge ", 3}, {"slt ", 12}, {"sle ", 14}, {"sgt ", 15}, {"sge ", 13}};
        int cc = -1;
        for (int i = 0; i < 10; i++)
            if (eat(p, cs[i].s)) {
                cc = cs[i].cc;
                break;
            }
        if (cc < 0) die("icmp", q);
        int t = type(p);
        need(p, " ");
        int a = operand(t, p, scope).lo;
        need(p, ", ");
        int b = operand(t, p, scope).lo;
        address(a);
        address(b);
        if (t == T_I16 || t == T_I1) die("icmp", q);
        r.t = T_I1;
        r.lo = mk(N_SET, T_I1, a, b);
        N[r.lo].cc = (u8)cc;
        N[r.lo].y = t == T_PTR ? T_I64 : t;
        return r;
    }
    if (IS("extractvalue")) {
        int t = type(p);
        need(p, " ");
        Val v = operand(t, p, scope);
        need(p, ", ");
        i64 k = number(p);
        return word(t == T_IO && k ? T_I1 : T_I64, k ? v.hi : v.lo);
    }
    if (IS("insertvalue")) {
        int t = type(p);
        need(p, " ");
        r = operand(t, p, scope);
        need(p, ", ");
        int et = type(p);
        need(p, " ");
        int e = operand(et, p, scope).lo;
        need(p, ", ");
        if (t != T_II) die("insertvalue", q);
        if (number(p)) r.hi = e;
        else r.lo = e;
        r.t = (u8)t;
        return r;
    }
    if (IS("zext")) {
        int t = type(p);
        need(p, " ");
        int a = operand(t, p, scope).lo;
        need(p, " to ");
        int to = type(p);
        if (isC(a)) return word(to, cst(t == T_I32 ? (i64)(u32)N[a].k : t == T_I16 ? N[a].k & 65535 : N[a].k & 255));
        return word(to, widen(a, t));
    }
    if (IS("sext")) {
        int t = type(p);
        if (t != T_I32 && t != T_I16 && t != T_I8) die("signed extension", q);
        need(p, " ");
        int a = operand(t, p, scope).lo;
        need(p, " to i64");
        if (t != T_I32) {
            /* A truncation can leave arbitrary high bits. Keep just the
             * source width and propagate its sign (including the null link). */
            int shift = cst(t == T_I8 ? 56 : 48);
            return word(T_I64, mk(N_SAR, T_I64, mk(N_SHL, T_I64, a, shift), shift));
        }
        return word(T_I64, isC(a) ? cst((i32)N[a].k) : mk(N_SX, T_I64, a, -1));
    }
    if (IS("trunc") || IS("inttoptr") || IS("ptrtoint") || IS("bitcast")) {
        int t = type(p);
        need(p, " ");
        r = operand(t, p, scope);
        need(p, " to ");
        int to = type(p);
        r.t = (u8)to;
        address(r.lo);
        if ((t == T_DBL) != (to == T_DBL)) {
            if (N[r.lo].op == N_CONST) r.lo = same(N_DCONST, 0, N[r.lo].k);
            else if (N[r.lo].op == N_DCONST) r.lo = cst(N[r.lo].k);
            else r.lo = mk(to == T_DBL ? N_BITSD : N_BITSI, to, r.lo, -1);
        }
        return r;
    }
    int bo = IS("or")     ? N_OR
             : IS("and")  ? N_AND
             : IS("shl")  ? N_SHL
             : IS("lshr") ? N_SHR
             : IS("ashr") ? N_SAR
             : IS("add")  ? N_ADD
             : IS("sub")  ? N_SUB
             : IS("mul")  ? N_MUL
             : IS("xor")  ? N_XOR
             /* The unsigned ones divide only numbers that are never below 0 (FullEmitter.integers). */
             : IS("sdiv") || IS("udiv") ? N_DIV
             : IS("srem") || IS("urem") ? N_REM
                          : 0;
    if (bo) {
        bool nsw = false;
        while (eat(p, "nsw ") || eat(p, "nuw ")) nsw |= (*p)[-3] == 's';
        int t = type(p);
        need(p, " ");
        int a = operand(t, p, scope).lo;
        need(p, ", ");
        int b = operand(t, p, scope).lo;
        if (t == T_I1) {
            if (bo == N_XOR) {
                if (!isK(b, 1)) die("xor i1", q);
                return word(t, mk(N_NOT, T_I1, a, -1));
            }
            if (bo != N_AND && bo != N_OR) die("i1", q);
        } else if (t != T_I32 && t != T_I64) die("a narrow operation", q);
        int n = mk(bo, t, a, b);
        if (nsw && (bo == N_ADD || bo == N_SUB)) N[n].cc = 1; /* it never wraps */
        return word(t, n);
    }
    if (IS("fcmp")) {
        static const char *cs[] = {"uno ", "oeq ", "one ", "une ", "olt ", "ole ", "ogt ", "oge "};
        int cc = -1;
        for (int i = 0; i < 8; i++)
            if (eat(p, cs[i])) {
                cc = i;
                break;
            }
        if (cc < 0) die("fcmp", q);
        need(p, "double ");
        int a = operand(T_DBL, p, scope).lo;
        need(p, ", ");
        int b = operand(T_DBL, p, scope).lo;
        r = word(T_I1, mk(N_FSET, T_I1, a, b));
        N[r.lo].cc = (u8)cc;
        return r;
    }
    int fo = IS("fadd") ? N_FADD : IS("fsub") ? N_FSUB : IS("fmul") ? N_FMUL : IS("fdiv") ? N_FDIV : 0;
    if (fo) {
        need(p, "double ");
        int a = operand(T_DBL, p, scope).lo;
        need(p, ", ");
        int b = operand(T_DBL, p, scope).lo;
        return word(T_DBL, mk(fo, T_DBL, a, b));
    }
    if (IS("fneg")) {
        need(p, "double ");
        return word(T_DBL, mk(N_FNEG, T_DBL, operand(T_DBL, p, scope).lo, -1));
    }
    if (IS("sitofp")) {
        need(p, "i64 ");
        int a = operand(T_I64, p, scope).lo;
        need(p, " to double");
        return word(T_DBL, mk(N_I2D, T_DBL, a, -1));
    }
    if (IS("alloca")) {
        int t = type(p);
        i64 z = t == T_ARR ? arrSize : arrayBytes(t, 1, q);
        if (eat(p, ", i64 ")) {
            i64 count = (i64)digits(p, INT32_MAX);
            z = arrayBytes(t, count, q);
            t = T_ARR; /* not a scalar variable, even when the count is one */
        }
        i32 size = (i32)((z + 15) & ~15ll);
        if (!size || size > MAX_FRAME) die("alloca size", q);
        if (nIn && (t == T_FV || t == T_ARR)) {
            GROW(took, nTook, cTook);
            for (int k = nSpare; k-- > 0;)
                if (F[spare[k]].size == size) {
                    took[nTook++] = spare[k];
                    spare[k] = spare[--nSpare];
                    return word(T_PTR, same(N_FRAME, took[nTook - 1], 0));
                }
            took[nTook++] = nF;
        }
        GROW(F, nF, cF);
        F[nF].used = false;
        F[nF].size = size;
        F[nF].t = (u8)(t == T_PTR ? T_I64 : t == T_I1 ? T_I8 : t);
        F[nF].var = -1;
        F[nF].escapes = t == T_FV || t == T_ARR;
        return word(T_PTR, same(N_FRAME, nF++, 0));
    }
    if (IS("select")) {
        need(p, "i1 ");
        int c = operand(T_I1, p, scope).lo;
        need(p, ", ");
        int t = type(p);
        need(p, " ");
        int a = operand(t, p, scope).lo;
        need(p, ", ");
        type(p);
        need(p, " ");
        int b = operand(t, p, scope).lo;
        if (t == T_DBL) die("a select of doubles", q);
        address(a);
        address(b);
        int s = mk(N_SEL, t, c, a);
        N[s].c = b;
        return word(t, s);
    }
    if (IS("call")) return call(p, scope);
    die("instruction", q);
    return r;
}

/* The lines after a `define ... {`, to its `}`. An inlined body goes on in the block that calls it. */
static void body(const char *p, int scope, Way *way) {
    int lab = -1;
    bool done = false;
    for (;;) {
        if (*p == '}') return;
        if (*p == '\n') {
            p++;
            continue;
        }
        if (*p != ' ') {
            const char *s = p;
            int n;
            ident(&p, &n);
            need(&p, ":");
            p = strchr(p, '\n') + 1;
            done = false;
            if (n == 5 && !memcmp(s, "entry", 5)) {
                Name *m = nameOf(s, n, scope, true);
                if (m->blk < 0) m->blk = newB();
                lab = m->blk;
                if (!scope && cur != lab) place(lab);
                continue;
            }
            const char *q = s;
            lab = label(&q, scope);
            place(lab);
            continue;
        }
        if (done) {
            p = strchr(p, '\n') + 1;
            continue;
        }
        p += 2;
        const char *line = p;
        if (*p == '%') {
            p++;
            int n;
            const char *s = ident(&p, &n);
            need(&p, " = ");
            Val v;
            if (eat(&p, "phi ")) {
                int t = type(&p), nv = newVar(t == T_PTR ? T_I64 : t);
                v = word(t, mk(N_LDV, t, -1, -1));
                N[v.lo].x = nv;
                N[v.lo].y = -1;
                if (*p == ' ') p++;
                for (;;) {
                    need(&p, "[ ");
                    GROW(E, nE, cE);
                    struct PhiE *e = &E[nE++];
                    memset(e, 0, sizeof *e);
                    e->var = nv;
                    e->scope = scope;
                    e->val = -1;
                    if (*p == '%') {
                        p++;
                        e->name = ident(&p, &e->len);
                    } else e->val = operand(t, &p, scope).lo;
                    need(&p, ", %");
                    int b = label(&p, scope);
                    E[nE - 1].pred = b;
                    need(&p, " ]");
                    if (!eat(&p, ", ")) break;
                }
                tail(p);
            } else {
                v = value(&p, scope);
                int said = tail(p);
                if (v.lo >= 0 && N[v.lo].op == N_LD) N[v.lo].x = kindAt(N[v.lo].a, said);
            }
            nameOf(s, n, scope, false)->val = v;
            if (asked.end) goto ended;
        } else if (eat(&p, "store ")) {
            eat(&p, "atomic ");
            int t = type(&p);
            need(&p, " ");
            int v = operand(t, &p, scope).lo;
            need(&p, ", ptr ");
            int a = frameOf(&p, scope);
            if (!eat(&p, " monotonic")) eat(&p, " release"); /* both a plain store on x86-64 */
            if (t < T_I1 || t > T_DBL) die("a store", line);
            if (t == T_I1) {
                v = isC(v) ? cst(N[v].k & 1) : widen(v, T_I1);
                t = T_I8;
            }
            int s = store(t, a, v), said = tail(p);
            if (N[s].op == N_ST) N[s].x = kindAt(a, said);
        } else if (eat(&p, "call ")) {
            call(&p, scope);
            tail(p);
            if (asked.end) goto ended;
        } else if (eat(&p, "br label %")) {
            int t = label(&p, scope);
            B[lab].exit = cur;
            jump(t);
            done = true;
            tail(p);
        } else if (eat(&p, "br i1 ")) {
            int c = operand(T_I1, &p, scope).lo;
            need(&p, ", label %");
            int t = label(&p, scope);
            need(&p, ", label %");
            int f = label(&p, scope);
            B[lab].exit = cur;
            int b = mk(N_BR, T_VOID, c, -1), said = tail(p);
            N[b].x = t;
            N[b].y = f;
            if (said == AFTER_LIKELY) N[b].fl |= LIKELY;
            if (said == AFTER_UNLIKELY) N[b].fl |= UNLIKELY;
            done = true;
        } else if (eat(&p, "ret ")) {
            int t = type(&p);
            Val v = {(u8)t, -1, -1};
            if (t != T_VOID) {
                need(&p, " ");
                v = operand(t, &p, scope);
            }
            if (!scope) {
                address(v.lo);
                made1(N_RET, t, v.lo, v.hi)->x = 0;
            } else if (tail(p) == AFTER_FAILS && way->failed >= 0) jump(way->failed);
            else {
                for (int k = 0; k < 2; k++)
                    if (way->var[k] >= 0) {
                        int from = k ? v.hi : v.lo;
                        address(from);
                        Node *set = made1(N_STV, V[way->var[k]].t, from, -1);
                        set->x = way->var[k];
                        set->y = -1;
                    }
                way->result = v;
                if (way->on >= 0) jump(way->on);
            }
            done = true;
            tail(p);
        } else die("line", line);
        p = strchr(p, '\n') + 1;
        continue;
    ended: /* the call was replaced by what it does, and the test after it by where that goes */
        p = asked.end + 1;
        asked.end = 0;
        B[lab].exit = cur;
        jump(asked.ok);
        done = true;
    }
}
static int termOf(int b) { return B[b].last; }
/* What the reading left open: the locals whose address is used after all, and the phis' values. */
static void settle(void) {
    for (int b = 0; b < nB; b++)
        for (int n = B[b].first; n >= 0; n = N[n].next) {
            Node *i = &N[n];
            if ((i->op != N_LDV && i->op != N_STV) || i->y < 0 || !F[i->y].escapes) continue;
            int place = same(N_FRAME, i->y, 0);
            i = &N[n];
            if (i->op == N_STV) i->c = i->a;
            i->op = i->op == N_LDV ? N_LD : N_ST;
            i->a = place;
            i->x = M_FRAME;
            i->y = 0;
        }
    for (int k = 0; k < nE; k++) {
        struct PhiE *e = &E[k];
        if (e->name) {
            Name *m = nameOf(e->name, e->len, e->scope, false);
            if (m->val.t == 255) die("a phi of an unknown value", e->name);
            e->val = m->val.lo;
        }
        int b = B[e->pred].exit;
        if (!B[b].placed && !B[b].first) die("a phi from an unknown block", e->name);
        if (B[b].last < 0) die("a phi from an unknown block", e->name);
        address(e->val);
        int s = newN(N_STV, V[e->var].t);
        N[s].a = e->val;
        N[s].x = e->var;
        N[s].y = -1;
        if (N[e->val].blk != b) N[e->val].fl |= CROSS;
        insert(s, b, termOf(b));
    }
}
#ifdef DUMP
static void dump(const char *when);
#else
#define dump(when) (void)0
#endif

/* ── The shape of the function: its blocks, their order, dominators, loops ──────────────────────────────── */
static bool isTerm(int op) { return op >= N_JMP; }
/* The blocks reached, in reverse postorder, and their predecessors. Of a branch's two ways, the one written first in
 * the text (or the likely one) comes first. */
TLS struct Visit {
    i32 b, k;
} *visit;
TLS int cVisit;
static int ways(int b, i32 s[2]) {
    Node *t = &N[termOf(b)];
    if (t->op == N_RET) return 0;
    s[0] = t->x;
    if (t->op == N_JMP) return 1;
    s[1] = t->y;
    return 2;
}
static void cfg(void) {
    for (int b = 0; b < nB; b++) {
        B[b].reach = 0;
        B[b].np = 0;
        B[b].rpo = -1;
    }
    ROOM(visit, nB + 1, cVisit);
    ROOM(order, nB, cO);
    int sp = 0, out = nB, edges = 0;
    visit[sp].b = 0;
    visit[sp++].k = 0;
    B[0].reach = 1;
    while (sp) {
        struct Visit *v = &visit[sp - 1];
        if (termOf(v->b) < 0) die("a block without an end", 0);
        i32 s[2];
        int n = ways(v->b, s);
        if (n == 2 && ((N[termOf(v->b)].fl & UNLIKELY) ||
                       (!(N[termOf(v->b)].fl & LIKELY) && B[s[0]].text > B[s[1]].text))) {
            i32 x = s[0];
            s[0] = s[1];
            s[1] = x;
        }
        if (v->k == n) {
            order[--out] = v->b;
            sp--;
            continue;
        }
        int t = s[n - 1 - v->k++];
        if (!B[t].placed) die("a jump to an unknown block", 0);
        B[t].np++;
        edges++;
        if (!B[t].reach) {
            B[t].reach = 1;
            visit[sp].b = t;
            visit[sp++].k = 0;
        }
    }
    nO = nB - out;
    memmove(order, order + out, (size_t)nO * 4);
    ROOM(Pr, edges, cPr);
    int at = 0;
    for (int o = 0; o < nO; o++) {
        Blk *b = &B[order[o]];
        b->rpo = o;
        b->p0 = at;
        at += b->np;
        b->np = 0;
    }
    for (int o = 0; o < nO; o++) {
        i32 s[2];
        int n = ways(order[o], s);
        for (int k = 0; k < n; k++) Pr[B[s[k]].p0 + B[s[k]].np++] = order[o];
    }
}
/* Block s goes to the end of b, which jumps to it and nothing else does. */
static void splice(int b, int s) {
    unlinkN(termOf(b));
    for (int n = B[s].first; n >= 0; n = N[n].next) N[n].blk = b;
    if (B[b].last >= 0) {
        N[B[b].last].next = B[s].first;
        N[B[s].first].prev = B[b].last;
    } else B[b].first = B[s].first;
    B[b].last = B[s].last;
    B[s].first = B[s].last = -1;
    B[s].into = b;
    B[s].reach = 0;
}
static bool joinBlocks(void) {
    bool any = false;
    for (int o = 0; o < nO; o++) {
        int b = order[o];
        if (!B[b].reach) continue;
        for (;;) {
            Node *t = &N[termOf(b)];
            if (t->op != N_JMP) break;
            int s = t->x;
            if (s == b || s == 0 || B[s].np != 1) break;
            splice(b, s);
            any = true;
        }
    }
    return any;
}
/* A jump to a block that only jumps goes where that one does. */
static int beyond(int b) {
    for (int k = 0; k < 8; k++) {
        int t = B[b].first;
        if (t < 0 || N[t].op != N_JMP || N[t].x == b) break;
        b = N[t].x;
    }
    return b;
}
static bool skipBlocks(void) {
    bool any = false;
    for (int o = 0; o < nO; o++) {
        Node *t = &N[termOf(order[o])];
        if (t->op == N_JMP || t->op == N_BR) {
            int x = beyond(t->x);
            if (x != t->x) any = true;
            t->x = x;
            if (t->op == N_BR) {
                int y = beyond(t->y);
                if (y != t->y) any = true;
                t->y = y;
                if (x == y) {
                    t->op = N_JMP;
                    t->a = -1;
                    any = true;
                }
            }
        }
    }
    return any;
}
static bool simpleValue(int op) { return op >= N_ADD && op <= N_OFLAG; }
TLS i32 *copyOf;
TLS int cCopy;
static int copied(int n) { return n < 0 || n >= cCopy || copyOf[n] < 0 ? n : copyOf[n]; }
static void setCopy(int n, int c) {
    int old = cCopy;
    ROOM(copyOf, n + 1, cCopy);
    for (int k = old; k < cCopy; k++) copyOf[k] = -1;
    copyOf[n] = c;
}
/* The nodes of block l, copied before node `at` of block b; its branch is not. */
static void copyInto(int l, int b, int at) {
    for (int n = B[l].first; n >= 0; n = N[n].next) {
        if (isTerm(N[n].op)) break;
        int c = newN(N[n].op, N[n].t);
        Node *o = &N[n], *i = &N[c];
        i->cc = o->cc;
        i->a = copied(o->a);
        i->b = copied(o->b);
        i->c = copied(o->c);
        i->x = o->x;
        i->y = o->y;
        i->k = o->k;
        insert(c, b, at);
        setCopy(n, c);
    }
}
static void forgetCopies(int l) {
    for (int n = B[l].first; n >= 0; n = N[n].next)
        if (n < cCopy) copyOf[n] = -1;
}
typedef struct {
    i32 head, parent, depth, pre;
    u32 writes; /* the kinds of memory it changes */
    i32 sets; /* the variables it sets: words of bits in setBits, from here */
    i32 held; /* choose(): the constants put in registers before it; -1: it calls functions */
} Loop;
TLS Loop *L;
TLS int nL, cL;
TLS i32 *room1, *room2, *room3;
TLS int cRoom1, cRoom2, cRoom3;
static bool dominates(int a, int b) { return B[a].din <= B[b].din && B[b].din <= B[a].dout; }
static void dominators(void) {
    for (int o = 0; o < nO; o++) B[order[o]].idom = -1;
    B[order[0]].idom = order[0];
    for (bool again = true; again;) {
        again = false;
        for (int o = 1; o < nO; o++) {
            Blk *b = &B[order[o]];
            int d = -1;
            for (int k = 0; k < b->np; k++) {
                int p = Pr[b->p0 + k];
                if (B[p].idom < 0) continue;
                if (d < 0) d = p;
                else
                    while (d != p) {
                        while (B[p].rpo > B[d].rpo) p = B[p].idom;
                        while (B[d].rpo > B[p].rpo) d = B[d].idom;
                    }
            }
            if (d != b->idom) {
                b->idom = d;
                again = true;
            }
        }
    }
    ROOM(room1, nB, cRoom1); /* the size of its subtree */
    ROOM(room2, nB, cRoom2); /* the next number under it */
    for (int o = 0; o < nO; o++) room1[order[o]] = 1;
    for (int o = nO - 1; o > 0; o--) room1[B[order[o]].idom] += room1[order[o]];
    for (int o = 0; o < nO; o++) {
        int b = order[o];
        B[b].din = o ? room2[B[b].idom] : 0;
        if (o) room2[B[b].idom] += room1[b];
        room2[b] = B[b].din + 1;
        B[b].dout = B[b].din + room1[b] - 1;
    }
}
static int outer(int l) { /* the outermost loop known so far around l */
    while (L[l].parent >= 0) l = L[l].parent;
    return l;
}
static void loops(void) {
    nL = 0;
    for (int o = 0; o < nO; o++) {
        B[order[o]].loop = -1;
        B[order[o]].head = 0;
    }
    for (int o = nO - 1; o >= 0; o--) {
        int h = order[o], l = -1, sp = 0;
        for (int k = 0; k < B[h].np; k++) {
            int p = Pr[B[h].p0 + k];
            if (B[p].rpo < o) continue;
            if (!dominates(h, p)) {
                B[h].head = 2;
                continue;
            }
            if (l < 0) {
                GROW(L, nL, cL);
                l = nL++;
                L[l].head = h;
                L[l].parent = -1;
                L[l].pre = -1;
                L[l].writes = 0;
                B[h].loop = l;
                if (!B[h].head) B[h].head = 1;
            }
            ROOM(room3, sp + nB + 1, cRoom3);
            room3[sp++] = p;
            while (sp) {
                int x = room3[--sp];
                if (B[x].loop >= 0) {
                    int in = outer(B[x].loop);
                    if (in == l) continue;
                    L[in].parent = l;
                    x = L[in].head;
                } else B[x].loop = l;
                ROOM(room3, sp + B[x].np + 1, cRoom3);
                for (int q = 0; q < B[x].np; q++) {
                    int y = Pr[B[x].p0 + q];
                    if (B[y].loop < 0 || outer(B[y].loop) != l) room3[sp++] = y;
                }
            }
        }
    }
    for (int l = nL - 1; l >= 0; l--) L[l].depth = L[l].parent < 0 ? 1 : L[L[l].parent].depth + 1;
}
static bool inLoop(int b, int l) {
    int x = B[b].loop;
    while (x >= 0 && x != l) x = L[x].parent;
    return x == l;
}
/* Whether block l only tests something, and that little enough to be copied; `crossed`: what it makes is of no use in another. */
static bool tests(int l, bool head, bool crossed) {
    Blk *b = &B[l];
    int cost = 0, most = head ? 14 : 5;
    for (int n = b->first; n != b->last && cost <= most; n = N[n].next) {
        Node *i = &N[n];
        if (crossed && i->fl & CROSS) return false;
        if (i->op == N_LDV || i->op == N_STV) continue;
        if ((!simpleValue(i->op) && i->op != N_LD) || (!crossed && i->op >= N_OADD && i->op <= N_OFLAG)) return false;
        cost++;
    }
    return cost <= most;
}
/* Block l tests whether its loop goes on. */
static bool leaves(int l) {
    Blk *b = &B[l];
    return b->head == 1 && b->reach && !b->cold && b->np > 1 && N[b->last].op == N_BR &&
           inLoop(N[b->last].x, b->loop) != inLoop(N[b->last].y, b->loop);
}
/* Whether variable v, read in the test l of a loop, is still the same where node n of block b reads it again: in that loop but in
 * none inside it, and before whatever the loop writes in v. */
static bool stillThere(int v, int l, int n, int b) {
    if (B[b].loop != B[l].loop) return false;
    for (int s = V[v].sets; s >= 0; s = (int)N[s].k) {
        int w = N[s].blk;
        if (w != b) {
            if (inLoop(w, B[l].loop) && !dominates(b, w)) return false;
            continue;
        }
        for (int m = N[s].next; m >= 0; m = N[m].next)
            if (m == n) return false;
    }
    return true;
}
TLS struct Via {
    i32 var, blk, node; /* the variable a node of a test goes through; where it was read last, and by which node */
} *via;
TLS int cVia;
/* The operand x of node n in block b, when a loop's test makes it: read there from a variable, so that the test can be copied. */
static int viaVar(int x, int n, int b, int count) {
    if (x < 0 || x >= count || N[x].blk < 0 || N[x].blk == b || !B[N[x].blk].turns) return x;
    struct Via *y = &via[x];
    if (y->blk == b) return y->node;
    int v = N[x].op == N_LDV && stillThere(N[x].x, N[x].blk, n, b) ? N[x].x : -1;
    if (v < 0) {
        if (y->var < 0) {
            y->var = newVar(N[x].t);
            int s = newN(N_STV, N[x].t);
            N[s].a = x;
            N[s].x = y->var;
            N[s].y = -1;
            insert(s, N[x].blk, N[x].next);
        }
        v = y->var;
    }
    int r = newN(N_LDV, N[x].t);
    N[r].x = v;
    N[r].y = -1;
    insert(r, b, n);
    y->blk = b;
    return y->node = r;
}
/* The tests of loops whose values their bodies use again, as a while does its index. */
static void freeTests(void) {
    bool any = false;
    for (int b = 0; b < nB; b++) B[b].turns = false;
    for (int o = 0; o < nO; o++) {
        int b = order[o];
        any |= B[b].turns = o && leaves(b) && tests(b, true, false);
    }
    if (!any) return;
    int count = nN;
    ROOM(via, count, cVia);
    for (int k = 0; k < count; k++) via[k].var = via[k].blk = -1;
    for (int v = 0; v < nVar; v++) V[v].sets = -1;
    for (int o = 0; o < nO; o++)
        for (int n = B[order[o]].first; n >= 0; n = N[n].next)
            if (N[n].op == N_STV) {
                N[n].k = V[N[n].x].sets;
                V[N[n].x].sets = n;
            }
    for (int o = 0; o < nO; o++) {
        int b = order[o];
        for (int n = B[b].first; n >= 0; n = N[n].next) {
            int a = viaVar(N[n].a, n, b, count);
            N[n].a = a;
            if (N[n].op == N_CALL)
                for (int k = 0; k < N[n].k; k++) {
                    int x = viaVar(A[N[n].b + k], n, b, count);
                    A[N[n].b + k] = x;
                }
            else if (N[n].op != N_ASSUME) {
                int x = viaVar(N[n].b, n, b, count);
                N[n].b = x;
            }
            int c = viaVar(N[n].c, n, b, count);
            N[n].c = c;
        }
    }
    for (int v = 0; v < nVar; v++) V[v].sets = -1;
}
/* Copies a block that only tests something into the blocks that jump to it: they go straight where it leads, which a
 * value they have just set can say (a && b), and a loop whose test it is tests at its end. */
static bool copyTests(void) {
    if (OFF(1)) return false;
    bool any = false;
    bool cycles = false;
    for (int o = 0; o < nO; o++)
        for (int k = 0; k < B[order[o]].np; k++) cycles |= B[Pr[B[order[o]].p0 + k]].rpo >= o;
    if (cycles) {
        dominators();
        loops();
        if (!OFF(16)) freeTests();
    }
    int count = nN;
    ROOM(copyOf, count * 2 + 64, cCopy);
    memset(copyOf, 255, (size_t)cCopy * 4);
    /* Which nodes are used in another block. */
    for (int o = 0; o < nO; o++) {
        B[order[o]].more = 0;
        for (int n = B[order[o]].first; n >= 0; n = N[n].next) N[n].fl &= (u8)~CROSS;
    }
    for (int o = 0; o < nO; o++)
        for (int n = B[order[o]].first; n >= 0; n = N[n].next) {
            Node *i = &N[n];
            if (i->a >= 0 && N[i->a].blk != i->blk) N[i->a].fl |= CROSS;
            if (i->b >= 0 && i->op != N_CALL && N[i->b].blk != i->blk) N[i->b].fl |= CROSS;
            if (i->c >= 0 && N[i->c].blk != i->blk) N[i->c].fl |= CROSS;
            if (i->op == N_CALL)
                for (int k = 0; k < i->k; k++)
                    if (N[A[i->b + k]].blk != i->blk) N[A[i->b + k]].fl |= CROSS;
        }
    for (int o = 1; o < nO; o++) {
        int l = order[o];
        Blk *b = &B[l];
        if (!b->reach || N[b->last].op != N_BR || b->np < 2 || b->cold) continue;
        bool head = false;
        int jumps = 0;
        for (int k = 0; k < b->np; k++) {
            int p = Pr[b->p0 + k];
            if (B[p].rpo >= o) head = true;
            if (N[termOf(p)].op == N_JMP && p != l) jumps++;
        }
        /* Only a test that leaves the loop: with both ways inside, the loop would be entered at two places. */
        if (b->head == 3) continue; /* the start of a loop turned in this pass */
        if (head && (b->head != 1 || inLoop(N[b->last].x, b->loop) == inLoop(N[b->last].y, b->loop))) continue;
        if (!jumps || (!head && jumps > 4)) continue;
        if (!tests(l, head, true)) continue;
        /* Where the loop's body starts, the test held: said there, since the test itself will be elsewhere. */
        if (head) {
            for (int way = 0; way < 2; way++) {
                int s = way ? N[b->last].y : N[b->last].x;
                if (B[s].np + B[s].more != 1 || s == l || N[b->last].x == N[b->last].y) continue;
                /* Done again, it must find what it found: no variable it reads and then sets. */
                bool again = true;
                for (int n = b->first; n != b->last; n = N[n].next)
                    if (N[n].op == N_LDV)
                        for (int m = N[n].next; m != b->last; m = N[m].next)
                            if (N[m].op == N_STV && N[m].x == N[n].x) again = false;
                if (!again) continue;
                int at = B[s].first;
                copyInto(l, s, at);
                int c = copied(N[b->last].a), as = newN(N_ASSUME, T_VOID);
                N[as].a = c;
                N[as].b = way ? 0 : 1;
                insert(as, s, at);
                forgetCopies(l);
            }
        }
        if (head) {
            int in = inLoop(N[b->last].x, b->loop) ? N[b->last].x : N[b->last].y;
            B[in].head = 3;
        }
        for (int k = 0; k < B[l].np; k++) {
            int p = Pr[B[l].p0 + k];
            if (p == l || N[termOf(p)].op != N_JMP || !B[p].reach) continue;
            int t = termOf(p);
            copyInto(l, p, t);
            Node *i = &N[t], *br = &N[B[l].last];
            i->op = N_BR;
            i->a = copied(br->a);
            i->x = br->x;
            i->y = br->y;
            i->fl = br->fl;
            B[i->x].more++;
            B[i->y].more++;
            forgetCopies(l);
            any = true;
        }
    }
    return any;
}

/* A block before each loop that runs just before it is entered. True when it made one. */
static bool preheaders(void) {
    bool made = false;
    for (int l = 0; l < nL; l++) {
        int h = L[l].head, entry = -1, n = 0;
        for (int k = 0; k < B[h].np; k++) {
            int p = Pr[B[h].p0 + k];
            if (inLoop(p, l)) continue;
            entry = p;
            n++;
        }
        if (n == 1 && N[termOf(entry)].op == N_JMP) {
            L[l].pre = entry;
            continue;
        }
        if (!n) die("a loop nothing enters", 0);
        int b = newB();
        B[b].placed = true;
        B[b].text = B[h].text;
        int j = newN(N_JMP, T_VOID);
        N[j].x = h;
        insert(j, b, -1);
        for (int k = 0; k < B[h].np; k++) {
            int p = Pr[B[h].p0 + k];
            if (inLoop(p, l)) continue;
            Node *t = &N[termOf(p)];
            if (t->x == h) t->x = b;
            if (t->op == N_BR && t->y == h) t->y = b;
        }
        made = true;
    }
    return made;
}
/* Cold: reached only by branches that say they are unlikely, or from such blocks. */
static void coldBlocks(void) {
    for (int o = 1; o < nO; o++) {
        Blk *b = &B[order[o]];
        if (b->cold) continue;
        bool cold = b->np > 0;
        for (int k = 0; k < b->np && cold; k++) {
            int p = Pr[b->p0 + k];
            if (B[p].rpo >= o) continue;
            Node *t = &N[termOf(p)];
            if (B[p].cold) continue;
            if (t->op == N_BR && t->x != t->y && (t->fl & (t->x == order[o] ? UNLIKELY : LIKELY))) continue;
            cold = false;
        }
        b->cold = cold;
    }
}
static void shape(bool first) {
    cfg();
    if (skipBlocks()) cfg();
    if (joinBlocks()) cfg();
    for (int k = 0; k < 3 && first; k++) {
        if (!copyTests()) break;
        cfg();
        if (skipBlocks()) cfg();
        if (joinBlocks()) cfg();
    }
    dominators();
    loops();
    if (nL && preheaders()) {
        cfg();
        dominators();
        loops();
        if (preheaders()) die("a loop without a block before it", 0);
    }
    coldBlocks();
}

/* ── The walk: values ───────────────────────────────────────────────────────────────────────────────────── */
static int find(int n) {
    if (n < 0) return n;
    int r = n;
    while (N[r].to != r) r = N[r].to;
    while (N[n].to != r) {
        int x = N[n].to;
        N[n].to = r;
        n = x;
    }
    return r;
}
/* The arguments of the phis: what comes from each block. */
TLS struct PhiArg {
    i32 blk, val;
} *PA;
TLS int nPA, cPA;
/* Variable v in block b, so far or at its end. */
TLS struct Def {
    i32 blk, var, val;
    u32 gen;
} *defs;
TLS int cDefs, nDefs;
static struct Def *defAt(int b, int v) {
    u32 j = mix((u64)(u32)b << 32 | (u32)v) & (u32)(cDefs - 1);
    while (defs[j].gen == walkNow && (defs[j].blk != b || defs[j].var != v)) j = (j + 1) & (u32)(cDefs - 1);
    return &defs[j];
}
static void define(int b, int v, int n) {
    if (nDefs * 2 >= cDefs) {
        int old = cDefs;
        struct Def *o = defs;
        cDefs = cDefs ? cDefs * 2 : 4096;
        defs = mem(0, (size_t)cDefs * sizeof *defs);
        memset(defs, 0, (size_t)cDefs * sizeof *defs);
        for (int i = 0; i < old; i++)
            if (o[i].gen == walkNow) *defAt(o[i].blk, o[i].var) = o[i];
        free(o);
    }
    struct Def *d = defAt(b, v);
    if (d->gen != walkNow) nDefs++;
    d->blk = b;
    d->var = v;
    d->val = n;
    d->gen = walkNow;
}
TLS u8 *done; /* the blocks walked; 2: not reached after all */
TLS int cDone;
TLS bool kept; /* a block was walked before the only one that still leads to it */
TLS u64 *setBits;
TLS int cSetBits;
TLS i32 *late; /* the phis of loops whose ends are not walked yet */
TLS int nLate, cLate;
static bool sets(int l, int v) { return setBits[L[l].sets + (v >> 6)] >> (v & 63) & 1; }
static bool goes(int p, int b) { /* whether p, walked, still goes to b */
    if (done[p] != 1) return false;
    Node *t = &N[termOf(p)];
    return (t->op == N_JMP || t->op == N_BR) && (t->x == b || (t->op == N_BR && t->y == b));
}
static int newPhi(int b, int v) {
    int n = newN(N_PHI, V[v].t);
    N[n].blk = b;
    N[n].a = v;
    N[n].x = nPA;
    N[n].next = B[b].phis;
    B[b].phis = n;
    return n;
}
static void phiArg(int blk, int val) {
    GROW(PA, nPA, cPA);
    PA[nPA].blk = blk;
    PA[nPA++].val = val;
}
static bool signedRange(int n, int b, i64 *lo, i64 *hi, int deep);
static int readVar(int b, int v);
/* Whether the code after an arithmetic node that is not walked yet, there in block b, runs only when it has not overflowed. */
static bool checked(int sum, int b) {
    Node *t = &N[termOf(N[sum].blk)];
    return t->op == N_BR && N[t->a].op == N_OFLAG && N[t->a].a == sum && t->x != t->y && B[t->y].np == 1 && dominates(t->y, b);
}
/* A variable a loop only ever adds to: it is at least what it starts with (1; at most, when it subtracts, 2), k. */
static int steady(int l, int v, int pre, i64 *k) {
    int only = -1;
    for (int s = V[v].sets; s >= 0; s = (int)N[s].k)
        if (inLoop(N[s].blk, l)) {
            if (only >= 0) return 0;
            only = s;
        }
    if (only < 0) return 0;
    int sum = N[only].a;
    if ((N[sum].op != N_OADD && N[sum].op != N_OSUB) || !checked(sum, N[only].blk)) return 0;
    int x = N[sum].a, by = N[sum].b;
    bool sub = N[sum].op == N_OSUB;
    if (N[x].op != N_LDV || N[x].x != v) {
        if (sub || N[by].op != N_LDV || N[by].x != v) return 0;
        by = x;
    }
    if (N[by].op == N_LDV) {
        if (sets(l, N[by].x)) return 0;
        by = readVar(pre, N[by].x);
    }
    by = find(by);
    i64 lo, hi;
    if (!isC(by) || !N[by].k || !signedRange(find(readVar(pre, v)), pre, &lo, &hi, 2)) return 0;
    bool up = (N[by].k > 0) != sub;
    *k = up ? lo : hi;
    return up ? 1 : 2;
}
/* Whether what the node x, not walked yet, of loop l makes is not negative, when the variable v is not. */
static bool staysPositive(int x, int l, int v, int pre, int deep) {
    Node *i = &N[x];
    i64 lo, hi;
    switch (i->op) {
    case N_CONST: return i->k >= 0;
    case N_LDV:
        if (i->x == v) return true;
        if (V[i->x].t != T_I64) return false;
        if (sets(l, i->x)) return steady(l, i->x, pre, &lo) == 1 && lo >= 0;
        return signedRange(find(readVar(pre, i->x)), pre, &lo, &hi, 2) && lo >= 0;
    case N_ZX: return true;
    case N_LD: return i->t == T_I8 || i->t == T_I16 || i->t == T_I32;
    case N_AND: return i->t == T_I64 && isC(i->b) && N[i->b].k >= 0;
    case N_OADD:
    case N_OMUL: {
        int b = i->b;
        return deep > 0 && staysPositive(i->a, l, v, pre, deep - 1) && staysPositive(b, l, v, pre, deep - 1);
    }
    case N_REM: return i->t == T_I64 && deep > 0 && staysPositive(i->a, l, v, pre, deep - 1);
    }
    return false;
}
/* Every sum and product that x is made of has been checked before block b. */
static bool allChecked(int x, int b) {
    int op = N[x].op;
    if (op == N_REM) return allChecked(N[x].a, b);
    if (op != N_OADD && op != N_OMUL) return true;
    return checked(x, b) && allChecked(N[x].a, b) && allChecked(N[x].b, b);
}
/* The phi n of variable v in loop l: steady, or only ever set to remainders by constants. */
static void phiRange(int n, int l, int v, int pre) {
    i64 k, lo, hi, most = 0;
    int way = steady(l, v, pre, &k);
    if (way) {
        N[n].cc = (u8)way;
        N[n].k = k;
        return;
    }
    if (V[v].t != T_I64) return;
    int many = 0;
    for (int s = V[v].sets; s >= 0; s = (int)N[s].k) {
        if (!inLoop(N[s].blk, l)) continue;
        int x = N[s].a;
        if (++many > 8 || N[x].op != N_REM || N[x].t != T_I64 || !isC(N[x].b) || !N[N[x].b].k || N[N[x].b].k == INT64_MIN) return;
        i64 d = N[N[x].b].k;
        if (d < 0) d = -d;
        if (d - 1 > most) most = d - 1;
    }
    if (!many || !signedRange(find(readVar(pre, v)), pre, &lo, &hi, 2)) return;
    bool positive = lo >= 0;
    for (int s = V[v].sets; s >= 0 && positive; s = (int)N[s].k)
        if (inLoop(N[s].blk, l)) positive = staysPositive(N[N[s].a].a, l, v, pre, 4) && allChecked(N[N[s].a].a, N[N[s].a].blk);
    if (hi < most) hi = most;
    if (positive) lo = 0;
    else if (lo > -most) lo = -most;
    int top = cst(hi);
    N[n].cc = 3;
    N[n].k = lo;
    N[n].b = top;
}
static int nothing(int v) { return V[v].t == T_DBL ? same(N_DCONST, 0, 0) : cst(0); }
/* The value of variable v at the start of block b. */
static int entryVar(int b, int v) {
    Blk *k = &B[b];
    if (k->head) {
        int l = k->head == 1 ? k->loop : -1;
        if (l >= 0 && !sets(l, v)) return readVar(L[l].pre, v);
        int n = newPhi(b, v);
        define(b, v, n); /* found by what phiRange reads */
        GROW(late, nLate, cLate);
        late[nLate++] = n;
        if (l >= 0) phiRange(n, l, v, L[l].pre);
        return n;
    }
    int one = -1;
    bool differ = false;
    int np = k->np, p0 = k->p0;
    for (int i = 0; i < np; i++) {
        int p = Pr[p0 + i];
        if (!goes(p, b)) continue;
        int x = find(readVar(p, v));
        if (one < 0) one = x;
        else if (x != one) differ = true;
    }
    if (one < 0) return nothing(v);
    if (!differ) return one;
    int n = newPhi(b, v), at = nPA;
    for (int i = 0; i < np; i++) {
        int p = Pr[p0 + i];
        if (goes(p, b)) phiArg(p, -1);
    }
    int many = nPA - at;
    N[n].x = at;
    N[n].y = many;
    for (int i = at; i < at + many; i++) {
        int x = find(readVar(PA[i].blk, v));
        PA[i].val = x;
    }
    return n;
}
static int readVar(int b, int v) {
    int at = b;
    for (;;) {
        struct Def *d = cDefs ? defAt(at, v) : 0;
        if (d && d->gen == walkNow) {
            int r = d->val;
            if (at != b) define(b, v, r);
            return r;
        }
        if (B[at].np != 1 || B[at].head) break;
        at = Pr[B[at].p0];
    }
    int r = entryVar(at, v);
    define(at, v, r);
    if (at != b) define(b, v, r);
    return r;
}

/* What the branches taken say: from block blk on, `the node` cc `rhs` (rhs -1: the i1 is cc). */
TLS struct Fact {
    i32 blk, rhs, next;
    u8 cc;
} *Fa;
TLS int nFa, cFa;
static void fact(int n, int cc, int rhs, int blk) {
    if (n < 0 || N[n].blk < 0) return;
    GROW(Fa, nFa, cFa);
    Fa[nFa].blk = blk;
    Fa[nFa].rhs = rhs;
    Fa[nFa].cc = (u8)cc;
    Fa[nFa].next = N[n].fact;
    N[n].fact = nFa++;
}
/* The conditions, by their x86 numbers: 2 <, 3 >=, 6 <=, 7 > of unsigned numbers; 4 ==, 5 !=; 12 <, 13 >=, 14 <=, 15 >
 * of signed ones. */
static int flip(int cc) { /* b flip(cc) a for a cc b */
    static const u8 f[16] = {0, 1, 7, 6, 4, 5, 3, 2, 8, 9, 10, 11, 15, 14, 13, 12};
    return f[cc];
}
static void learn(int c, bool holds, int blk) {
    if (OFF(8)) return;
    Node *i = &N[c];
    fact(c, holds, -1, blk);
    if (i->op == N_SET && (i->y == T_I64 || i->y == T_I32)) {
        int cc = holds ? i->cc : i->cc ^ 1, a = i->a, b = i->b;
        /* Of 32-bit values nothing is said but whether they are equal. */
        if (i->y == T_I32 && ((cc != 4 && cc != 5) || !clean(a, T_I32) || !clean(b, T_I32))) return;
        fact(a, cc, b, blk);
        fact(b, flip(cc), a, blk);
    } else if (i->op == N_NOT) learn(i->a, !holds, blk);
    else if ((i->op == N_AND && holds) || (i->op == N_OR && !holds)) {
        int b = i->b;
        learn(i->a, holds, blk);
        learn(b, holds, blk);
    } else if (i->op == N_ZX) learn(i->a, holds, blk);
}
/* Where the i64 (or clean narrower value) n lies, as a signed number, whenever block b runs. */
static bool signedRange(int n, int b, i64 *lo, i64 *hi, int deep) {
    *lo = INT64_MIN;
    *hi = INT64_MAX;
    Node *i = &N[n];
    switch (i->op) {
    case N_CONST: *lo = *hi = i->k; return true;
    case N_SET:
    case N_FSET:
    case N_NOT:
    case N_OFLAG:
        *lo = 0;
        *hi = 1;
        return true;
    case N_LD:
        if (i->t == T_I8 || i->t == T_I16 || i->t == T_I32) {
            *lo = 0;
            *hi = i->t == T_I8 ? 255 : i->t == T_I16 ? 65535 : (i64)UINT32_MAX;
        }
        break;
    case N_ZX:
        *lo = 0;
        *hi = i->y <= T_I8 ? 255 : i->y == T_I16 ? 65535 : (i64)UINT32_MAX;
        break;
    case N_AND:
        if (isC(i->b) && N[i->b].k >= 0 && i->t == T_I64) {
            *lo = 0;
            *hi = N[i->b].k;
        }
        break;
    case N_SHR:
        if (isC(i->b) && N[i->b].k > 0 && i->t == T_I64) {
            *lo = 0;
            *hi = (i64)(~0ull >> N[i->b].k);
        }
        break;
    case N_REM:
        if (i->t == T_I64 && isC(i->b) && N[i->b].k > 0) {
            i64 l, h;
            *hi = N[i->b].k - 1;
            *lo = deep > 0 && signedRange(i->a, b, &l, &h, deep - 1) && l >= 0 ? 0 : -*hi;
        }
        break;
    case N_PHI:
        if (i->cc & 1) *lo = i->k;
        if (i->cc == 2) *hi = i->k;
        if (i->cc == 3) *hi = N[i->b].k;
        break;
    case N_ADD:
        if (i->t == T_I64 && i->cc == 1 && isC(i->b) && deep > 0) { /* a sum that does not overflow */
            i64 l, h, k = N[i->b].k;
            if (signedRange(i->a, b, &l, &h, deep - 1)) {
                if (__builtin_add_overflow(l, k, lo)) *lo = k < 0 ? INT64_MIN : INT64_MAX;
                if (__builtin_add_overflow(h, k, hi)) *hi = k < 0 ? INT64_MIN : INT64_MAX;
            }
        }
        break;
    }
    int many = 0;
    for (int f = N[n].fact; f >= 0 && many < 12; f = Fa[f].next, many++) {
        struct Fact *a = &Fa[f];
        if (a->rhs < 0 || !dominates(a->blk, b)) continue;
        i64 l = INT64_MIN, h = INT64_MAX;
        int cc = a->cc;
        if (isC(a->rhs)) l = h = N[a->rhs].k;
        else if (deep > 0) signedRange(a->rhs, b, &l, &h, deep - 1);
        if (cc == 2 || cc == 6) { /* below, unsigned, a number that is not negative: neither is this one */
            if (l < 0) continue;
            if (*lo < 0) *lo = 0;
            cc = cc == 2 ? 12 : 14;
        }
        if (cc == 4) {
            if (l > *lo) *lo = l;
            if (h < *hi) *hi = h;
        } else if (cc == 5) {
            if (l == h && *lo == l && l < INT64_MAX) ++*lo;
            if (l == h && *hi == l && l > INT64_MIN) --*hi;
        } else if (cc == 12) {
            if (h > INT64_MIN && h - 1 < *hi) *hi = h - 1;
        } else if (cc == 14) {
            if (h < *hi) *hi = h;
        } else if (cc == 15) {
            if (l < INT64_MAX && l + 1 > *lo) *lo = l + 1;
        } else if (cc == 13) {
            if (l > *lo) *lo = l;
        }
    }
    return *lo != INT64_MIN || *hi != INT64_MAX;
}
/* The outcomes a condition holds for: 1 less, 2 equal, 4 greater. */
static int outcomes(int cc) {
    switch (cc) {
    case 4: return 2;
    case 5: return 5;
    case 2:
    case 12: return 1;
    case 6:
    case 14: return 3;
    case 7:
    case 15: return 4;
    default: return 6;
    }
}
static bool isUnsigned(int cc) { return cc == 2 || cc == 3 || cc == 6 || cc == 7; }
/* What the i64 comparison a cc b gives in block blk: 0, 1, or -1 when nothing says. */
static int decided(int cc, int a, int b, int blk) {
    int mask = outcomes(cc), can = 7;
    i64 al, ah, bl, bh;
    signedRange(a, blk, &al, &ah, 2);
    signedRange(b, blk, &bl, &bh, 2);
    if (!isUnsigned(cc) || (al >= 0 && bl >= 0)) {
        if (al >= bh) can &= al > bh ? 4 : 6;
        if (ah <= bl) can &= ah < bl ? 1 : 3;
    } else if (al >= 0 && bh < 0) can &= 1; /* unsigned, the negative one is the greater */
    else if (ah < 0 && bl >= 0) can &= 4;
    int many = 0;
    for (int f = N[a].fact; f >= 0 && many < 12; f = Fa[f].next, many++) {
        struct Fact *x = &Fa[f];
        if (x->rhs != b || !dominates(x->blk, blk)) continue;
        int o = outcomes(x->cc);
        if (x->cc != 4 && x->cc != 5 && isUnsigned(x->cc) != isUnsigned(cc)) {
            /* The other order is the same one when neither number is negative. That the smaller one is not says it of
             * both, in the signed order; that the greater one is not, in the unsigned order. */
            bool same_ = al >= 0 && bl >= 0;
            if (isUnsigned(cc)) same_ |= (al >= 0 && !(o & 4)) || (bl >= 0 && !(o & 1));
            else same_ |= (bl >= 0 && !(o & 4)) || (al >= 0 && !(o & 1));
            if (!same_) continue;
        }
        can &= o;
    }
    if (!(can & ~mask)) return 1;
    if (!(can & mask)) return 0;
    return -1;
}
/* What the i1 c is in block b: 0, 1, or -1. */
static int truth(int c, int b) {
    if (isC(c)) return N[c].k != 0;
    int many = 0;
    for (int f = N[c].fact; f >= 0 && many < 12; f = Fa[f].next, many++)
        if (Fa[f].rhs < 0 && dominates(Fa[f].blk, b)) return Fa[f].cc;
    return -1;
}

/* What was computed: by its node's fields, the node (or, for a load, the value found there); the latest first, whatever
 * the number of lists is. */
TLS struct Made {
    u32 h;
    i32 key, val, next;
} *made;
TLS int cMade, nMade;
TLS struct {
    u32 gen;
    i32 first;
} madeOf[1 << 13];
static u32 keyOf(Node *i) {
    u64 h = (u64)i->op | (u64)i->t << 8 | (u64)i->cc << 16 | (u64)(u32)i->x << 24;
    h = h * 0x9E3779B97F4A7C15ull ^ (u64)(u32)i->a << 32 ^ (u32)i->b;
    h = h * 0x9E3779B97F4A7C15ull ^ (u64)(u32)i->c << 32 ^ (u32)i->y ^ (u64)i->k * 0xD6E8FEB86659FD93ull;
    return mix(h);
}
static bool alike(Node *i, Node *j) {
    return i->op == j->op && i->t == j->t && i->cc == j->cc && i->a == j->a && i->b == j->b && i->c == j->c &&
           i->x == j->x && i->y == j->y && i->k == j->k;
}
static void remember(int key, int val) {
    GROW(made, nMade, cMade);
    u32 h = keyOf(&N[key]), j = h & (LEN(madeOf) - 1);
    struct Made *m = &made[nMade];
    m->h = h;
    m->key = key;
    m->val = val;
    m->next = madeOf[j].gen == walkNow ? madeOf[j].first : -1;
    madeOf[j].gen = walkNow;
    madeOf[j].first = nMade++;
}
static int recall(int n, int b) {
    if (OFF(4)) return -1;
    u32 h = keyOf(&N[n]), j = h & (LEN(madeOf) - 1);
    int tries = 0;
    for (int m = madeOf[j].gen == walkNow ? madeOf[j].first : -1; m >= 0 && tries < 32; m = made[m].next)
        if (made[m].h == h) {
            if (alike(&N[made[m].key], &N[n]) && dominates(N[made[m].key].blk, b)) return find(made[m].val);
            tries++;
        }
    return -1;
}

TLS u32 *memNow; /* of each block, NM numbers: which writes of each kind of memory its loads see */
TLS int cMemNow;
TLS u32 memN;
TLS bool loose; /* an address in the frame goes where the walk does not follow it (Frame.loose) */
/* With what else a write of these kinds writes: what a load that says none reads. */
static u32 withUnsaid(u32 kinds) { return OUTSIDE(kinds) ? kinds | BIT(M_ANY) | (loose ? BIT(M_FRAME) : 0) : kinds; }
static void wrote(int b, u32 kinds) {
    u32 *m = &memNow[b * NM];
    kinds = withUnsaid(kinds);
    for (int k = 0; kinds; k++, kinds >>= 1)
        if (kinds & 1) m[k] = ++memN;
}
/* The same for a store: each number then says which store made it, and what the number was before. */
TLS struct Back {
    i32 store; /* 0: not a store's */
    i32 was;
} *back;
TLS int cBack;
TLS u32 memNmax; /* how far back[] was used by the last function */
static void wroteBy(int b, u32 kinds, int store) {
    u32 *m = &memNow[b * NM], was[NM];
    memcpy(was, m, sizeof was);
    wrote(b, kinds);
    if (memN >= (u32)cBack) {
        int old = cBack;
        ROOM(back, memN + 1, cBack);
        memset(back + old, 0, (size_t)(cBack - old) * sizeof *back);
    }
    for (int k = 0; k < NM; k++)
        if (m[k] != was[k]) {
            back[m[k]].store = store;
            back[m[k]].was = (i32)was[k];
        }
}
static u32 writesOf(Node *i) {
    if (i->op == N_CALL) {
        u32 w = i->x >= 0 ? S[i->x].writes : ALL_MEM;
        u32 given = 0; /* what it can write of the places of the frame it is given */
        if (w & BIT(M_FRAME))
            for (int j = 0; j < i->k; j++)
                if (N[A[i->b + j]].op == N_FRAME) given |= F[N[A[i->b + j]].x].kinds | (w == ALL_MEM ? BIT(M_CELL) : 0);
        return w | given;
    }
    if (i->op != N_ST && i->op != N_ZERO) return 0;
    u32 all = (ALL_MEM & ~BIT(M_FREED)) | BIT(M_CELL);
    int kind = i->op == N_ST ? i->x : N[i->a].op == N_FRAME ? M_FRAME : M_ANY;
    if (kind == M_ANY) return all;
    if (N[i->a].op != N_FRAME) return BIT(kind) | (loose ? BIT(M_FRAME) | BIT(M_ANY) : 0);
    struct Frame *f = &F[N[i->a].x];
    u32 w = BIT(M_FRAME) | BIT(kind) | (f->loose ? BIT(M_ANY) : 0);
    if (kind != M_FRAME) return w;
    /* It says none: whatever is read there, which is a count or a version at the start of an object. */
    if (!f->loose) return w | f->kinds;
    return i->op == N_ST && N[i->a].k + i->k + sizeOf(i->t) <= 8 ? w | f->kinds | BIT(M_COUNT) | BIT(M_VERSION) : all;
}

static i64 fold(int op, i64 a, i64 b) {
    u64 x = (u64)a, y = (u64)b;
    switch (op) {
    case N_ADD: return (i64)(x + y);
    case N_SUB: return (i64)(x - y);
    case N_MUL: return (i64)(x * y);
    case N_AND: return a & b;
    case N_OR: return a | b;
    case N_XOR: return a ^ b;
    case N_SHL: return (i64)(x << (y & 63));
    case N_SHR: return (i64)(x >> (y & 63));
    default: return a >> (b & 63);
    }
}
static bool compare(int cc, i64 a, i64 b, int t) {
    if (t == T_I8) {
        a = (int8_t)a;
        b = (int8_t)b;
    } else if (t == T_I32) {
        a = (i32)a;
        b = (i32)b;
    }
    u64 m = t == T_I8 ? 255 : t == T_I32 ? 0xffffffffu : ~0ull, x = (u64)a & m, y = (u64)b & m;
    switch (cc) {
    case 4: return a == b;
    case 5: return a != b;
    case 2: return x < y;
    case 3: return x >= y;
    case 6: return x <= y;
    case 7: return x > y;
    case 12: return a < b;
    case 13: return a >= b;
    case 14: return a <= b;
    default: return a > b;
    }
}
enum { F_UNO, F_OEQ, F_ONE, F_UNE, F_OLT, F_OLE, F_OGT, F_OGE };
static bool fcompare(int cc, double a, double b) {
    switch (cc) {
    case F_UNO: return a != a || b != b;
    case F_OEQ: return a == b;
    case F_ONE: return a < b || a > b;
    case F_UNE: return a != b;
    case F_OLT: return a < b;
    case F_OLE: return a <= b;
    case F_OGT: return a > b;
    default: return a >= b;
    }
}
static double dbl(int n) {
    double d;
    memcpy(&d, &N[n].k, 8);
    return d;
}
static int dcst(double d) {
    i64 k;
    memcpy(&k, &d, 8);
    return same(N_DCONST, 0, k);
}
static bool isD(int n) { return n >= 0 && N[n].op == N_DCONST; }
static int low(i64 v) { return cst((i32)v); }
static bool symmetric(int op) {
    return op == N_ADD || op == N_MUL || op == N_AND || op == N_OR || op == N_XOR || op == N_OADD || op == N_OMUL ||
           op == N_FADD || op == N_FMUL;
}
TLS int here, before; /* where the walk is: the block, the node new ones go before */
static int settled(int n);
/* What simpler() knows of the number it gives, from this block on, besides what the node says. */
TLS struct {
    bool on;
    i64 lo, hi;
} bounds;
static void know(i64 lo, i64 hi) {
    bounds.on = true;
    bounds.lo = lo;
    bounds.hi = hi;
}
static int build(int op, int t, int a, int b) {
    int n = newN(op, t);
    N[n].a = a;
    N[n].b = b;
    return settled(n);
}
static bool notNegative(int a) {
    i64 lo, hi;
    return signedRange(a, here, &lo, &hi, 3) && lo >= 0;
}
/* Whether the low bits `mask` of a are known to be 0 here. */
static bool lowClear(int a, i64 mask) {
    int m = newN(N_AND, T_I64);
    N[m].a = a;
    N[m].b = cst(mask);
    int r = recall(m, here);
    return r >= 0 && (isC(r) ? !N[r].k : decided(4, r, cst(0), here) == 1);
}
/* The x of x % 2^s, as quotient() and simpler() write it: x - ((x + (x >> 63 >>> 64 - s)) >> s << s); -1: not that. */
static int remainderOf(int n, i64 *mask) {
    if (N[n].op != N_SUB || N[n].t != T_I64) return -1;
    int x = N[n].a, m = N[n].b;
    if (N[m].op != N_SHL || !isC(N[m].b)) return -1;
    int s = N[m].b, q = N[m].a;
    if (N[q].op != N_SAR || N[q].b != s || N[N[q].a].op != N_ADD) return -1;
    int j = N[q].a, up = N[j].a == x ? N[j].b : N[j].a;
    if ((N[j].a != x && N[j].b != x) || N[up].op != N_SHR || !isC(N[up].b) || N[N[up].b].k != 64 - N[s].k) return -1;
    if (N[N[up].a].op != N_SAR || N[N[up].a].a != x) return -1;
    *mask = (1ll << N[s].k) - 1;
    return x;
}
/* The signed quotient by a constant other than 0, 1 and -1: by shifts, or by the high half of a product and shifts
 * (Hacker's Delight, 10-1). */
static int quotient(int a, i64 d) {
    u64 ad = d < 0 ? 0 - (u64)d : (u64)d;
    if (!(ad & (ad - 1))) {
        int s = 0, q = a;
        while (ad >> s != 1) s++;
        if (!notNegative(a) && !lowClear(a, (i64)ad - 1)) {
            int sign = build(N_SAR, T_I64, a, cst(63));
            q = build(N_ADD, T_I64, a, build(N_SHR, T_I64, sign, cst(64 - s)));
        }
        q = build(N_SAR, T_I64, q, cst(s));
        return d < 0 ? build(N_SUB, T_I64, cst(0), q) : q;
    }
    const u64 two63 = 1ull << 63;
    u64 t = two63 + ((u64)d >> 63), anc = t - 1 - t % ad;
    int p = 63;
    u64 q1 = two63 / anc, r1 = two63 - q1 * anc, q2 = two63 / ad, r2 = two63 - q2 * ad, delta;
    do {
        p++;
        q1 *= 2;
        r1 *= 2;
        if (r1 >= anc) {
            q1++;
            r1 -= anc;
        }
        q2 *= 2;
        r2 *= 2;
        if (r2 >= ad) {
            q2++;
            r2 -= ad;
        }
        delta = ad - r2;
    } while (q1 < delta || (q1 == delta && r1 == 0));
    i64 m = (i64)(q2 + 1);
    if (d < 0) m = (i64)(0 - (u64)m);
    int q = build(N_MULH, T_I64, a, cst(m));
    if (d > 0 && m < 0) q = build(N_ADD, T_I64, q, a);
    if (d < 0 && m > 0) q = build(N_SUB, T_I64, q, a);
    if (p > 64) q = build(N_SAR, T_I64, q, cst(p - 64));
    if (d > 0 && notNegative(a)) return q;
    return build(N_ADD, T_I64, q, build(N_SHR, T_I64, q, cst(63)));
}
/* The node n stands for, its operands being settled: a constant, one of them, n itself perhaps changed, or another node
 * made on the way. Making a node can move N: no pointer into it lives across one. */
static int simpler(int n) {
    Node *i = &N[n];
    int op = i->op, t = i->t;
    if (symmetric(op)) { /* a constant last, else the older node first */
        bool ka = isC(i->a) || isD(i->a), kb = isC(i->b) || isD(i->b);
        if (ka != kb ? ka : i->a > i->b) {
            int x = i->a;
            i->a = i->b;
            i->b = x;
        }
    }
    int a = i->a, b = i->b;
    bool ca = isC(a), cb = isC(b);
    i64 ka = ca ? N[a].k : 0, kb = cb ? N[b].k : 0;
    switch (op) {
    case N_ADD:
    case N_SUB:
    case N_MUL:
    case N_AND:
    case N_OR:
    case N_XOR:
    case N_SHL:
    case N_SHR:
    case N_SAR:
        if (t == T_I1) {
            if (cb) return (op == N_AND) == (kb != 0) ? a : b;
            if (a == b) return a;
            break;
        }
        if (t == T_I32) {
            if (op == N_SHR || op == N_SAR) break;
            if (ca && cb) return low(fold(op, ka, kb));
            if (op == N_SUB && cb) {
                int m = low(-kb);
                N[n].op = N_ADD;
                N[n].b = m;
            }
            break;
        }
        if (ca && cb) return cst(fold(op, ka, kb));
        if (!cb) {
            if (a == b && (op == N_SUB || op == N_XOR)) return cst(0);
            if (a == b && (op == N_AND || op == N_OR)) return a;
            break;
        }
        if (!kb) return op == N_MUL || op == N_AND ? b : a;
        if (op == N_SUB) {
            int m = cst((i64)(0 - (u64)kb));
            N[n].op = N_ADD;
            N[n].b = m;
            return simpler(n);
        }
        if (op == N_ADD && N[a].op == N_ADD && N[a].t == T_I64 && isC(N[a].b)) {
            int m = cst(fold(N_ADD, N[N[a].b].k, kb));
            N[n].cc = 0;
            N[n].b = m;
            N[n].a = N[a].a;
            return simpler(n);
        }
        if (op == N_AND) {
            i64 lo, hi;
            if (kb == -1) return a;
            if (kb > 0 && !(kb & (kb + 1)) && signedRange(a, here, &lo, &hi, 0) && lo >= 0 && hi <= kb) return a;
            if (N[a].op == N_AND && isC(N[a].b)) {
                int m = cst(kb & N[N[a].b].k);
                N[n].b = m;
                N[n].a = N[a].a;
                return simpler(n);
            }
        }
        if (op == N_MUL) {
            if (kb == 1) return a;
            if (kb > 0 && !(kb & (kb - 1))) {
                int s = 0;
                while (kb >> s != 1) s++;
                int m = cst(s);
                N[n].op = N_SHL;
                N[n].b = m;
            }
        }
        break;
    case N_MULH:
        if (ca && cb) return cst((i64)(((__int128)ka * kb) >> 64));
        break;
    case N_DIV:
    case N_REM:
        if (t != T_I64 || !cb || !kb || kb == -1 || kb == INT64_MIN) break;
        if (ca) return cst(op == N_DIV ? ka / kb : ka % kb);
        if (kb == 1) return op == N_DIV ? a : cst(0);
        if (op == N_REM && kb > 0 && !(kb & (kb - 1)) && notNegative(a)) return build(N_AND, T_I64, a, cst(kb - 1));
        {
            i64 lo, hi, most = (kb < 0 ? -kb : kb) - 1;
            signedRange(a, here, &lo, &hi, 3);
            int q = quotient(a, kb);
            if (op == N_DIV) {
                know(kb < 0 ? hi / kb : lo / kb, kb < 0 ? lo / kb : hi / kb);
                return q;
            }
            int r = build(N_SUB, T_I64, a, build(N_MUL, T_I64, q, cst(kb)));
            know(lo >= 0 ? 0 : lo > -most ? lo : -most, hi <= 0 ? 0 : hi < most ? hi : most);
            return r;
        }
    case N_ADDR: {
        if (cb) {
            i->k += kb * i->y;
            i->b = -1;
            i->y = 0;
            return simpler(n);
        }
        if (N[a].op == N_ADDR && N[a].b < 0) {
            i->k += N[a].k;
            i->a = N[a].a;
            return simpler(n);
        }
        if (b < 0) {
            if (!i->k) return a;
            if (N[a].op == N_FRAME || N[a].op == N_SYM) return same(N[a].op, N[a].x, N[a].k + i->k);
            if (ca) return cst(ka + i->k);
            break;
        }
        if (N[b].op == N_ADD && N[b].t == T_I64 && isC(N[b].b)) {
            i->k += N[N[b].b].k * i->y;
            i->b = N[b].a;
            return simpler(n);
        }
        if (N[b].op == N_SHL && isC(N[b].b)) {
            int x = N[b].a, s = N[b].b;
            if (N[x].op == N_ADD && N[x].t == T_I64 && isC(N[x].b)) {
                i64 k = fold(N_SHL, N[N[x].b].k, N[s].k) * i->y;
                int by = build(N_SHL, T_I64, N[x].a, s);
                N[n].k += k;
                N[n].b = by;
                return simpler(n);
            }
        }
        break;
    }
    case N_ZX:
        if (ca) return cst(i->y == T_I32 ? (i64)(u32)ka : i->y == T_I16 ? ka & 65535 : ka & 255);
        if (clean(a, i->y)) return a;
        break;
    case N_SX:
        if (ca) return cst((i32)ka);
        break;
    case N_SET: {
        if (ca && !cb) {
            i->a = b;
            i->b = a;
            i->cc = (u8)flip(i->cc);
            return simpler(n);
        }
        int cc = i->cc, w = i->y;
        if (ca && cb) return cst(compare(cc, ka, kb, w));
        if (a == b) return cst((outcomes(cc) & 2) != 0);
        if (cb && (kb == 0 || kb == 1) && (cc == 4 || cc == 5) && N[a].t == T_I1)
            return (cc == 5) == (kb == 0) ? a : build(N_NOT, T_I1, a, -1);
        if (w == T_I64 && cb && !kb && (cc == 4 || cc == 5)) {
            i64 mask;
            int x = remainderOf(a, &mask);
            if (x >= 0) {
                int m = build(N_AND, T_I64, x, cst(mask));
                N[n].a = m;
                return simpler(n);
            }
        }
        if (w == T_I64 || (w == T_I32 && (cc == 4 || cc == 5) && clean(a, w) && clean(b, w))) {
            int d = decided(cc, a, b, here);
            if (d >= 0) return cst(d);
        }
        break;
    }
    case N_NOT:
        if (ca) return cst(!ka);
        if (N[a].op == N_NOT) return N[a].a;
        if (N[a].op == N_SET) {
            Node *s = &N[a];
            i->op = N_SET;
            i->a = s->a;
            i->b = s->b;
            i->y = s->y;
            i->cc = s->cc ^ 1;
        }
        break;
    case N_SEL:
        if (ca) return ka ? b : i->c;
        if (b == i->c) return b;
        break;
    case N_I2D:
        if (ca) return dcst((double)ka);
        break;
    case N_BITSD:
        if (ca) return same(N_DCONST, 0, ka);
        if (N[a].op == N_BITSI) return N[a].a;
        break;
    case N_BITSI:
        if (isD(a)) return cst(N[a].k);
        if (N[a].op == N_BITSD) return N[a].a;
        break;
    case N_FADD:
    case N_FSUB:
    case N_FMUL:
    case N_FDIV:
        if (isD(a) && isD(b)) {
            double x = dbl(a), y = dbl(b),
                   r = op == N_FADD ? x + y : op == N_FSUB ? x - y : op == N_FMUL ? x * y : x / y;
            if (r == r) return dcst(r); /* a NaN's bits are the machine's to say */
            break;
        }
        if (op == N_FDIV && isD(b)) { /* by a power of two: a product by its inverse, exactly */
            u64 u = (u64)N[b].k;
            int e = (int)(u >> 52 & 2047);
            if (!(u << 12) && e > 1 && e < 2046) {
                int m = same(N_DCONST, 0, (i64)((u & 1ull << 63) | (u64)(2046 - e) << 52));
                N[n].op = N_FMUL;
                N[n].b = m;
            }
        }
        break;
    case N_FNEG:
        if (isD(a) && !i->cc) return same(N_DCONST, 0, N[a].k ^ INT64_MIN);
        if (isD(a) && i->cc == 2) return same(N_DCONST, 0, N[a].k & INT64_MAX);
        break;
    case N_FSET:
        if (isD(a) && isD(b)) return cst(fcompare(i->cc, dbl(a), dbl(b)));
        if (i->cc == F_UNO && N[a].op == N_I2D && isD(b) && dbl(b) == dbl(b)) return cst(0);
        break;
    case N_OADD:
    case N_OSUB:
    case N_OMUL: {
        i64 r;
        if (ca && cb) {
            bool over = op == N_OADD   ? __builtin_add_overflow(ka, kb, &r)
                        : op == N_OSUB ? __builtin_sub_overflow(ka, kb, &r)
                                       : __builtin_mul_overflow(ka, kb, &r);
            if (!over) return cst(r);
            break;
        }
        if (cb && op == N_OSUB && kb != INT64_MIN) {
            int m = b = cst(-kb);
            N[n].op = N_OADD;
            N[n].b = m;
            op = N_OADD;
            kb = -kb;
        }
        if (cb && !kb) return op == N_OMUL ? b : a;
        if (cb && kb == 1 && op == N_OMUL) return a;
        if (cb && kb == 2 && op == N_OMUL) {
            N[n].op = N_OADD;
            N[n].b = a;
            return simpler(n);
        }
        i64 al, ah, bl, bh, lo, hi;
        bool x = signedRange(a, here, &al, &ah, 2), y = signedRange(b, here, &bl, &bh, 2);
        if (!x && !y) break;
        bool safe;
        if (op == N_OADD) safe = !__builtin_add_overflow(al, bl, &lo) && !__builtin_add_overflow(ah, bh, &hi);
        else if (op == N_OSUB) safe = !__builtin_sub_overflow(al, bh, &lo) && !__builtin_sub_overflow(ah, bl, &hi);
        else {
            i64 p, q, s;
            safe = x && y && !__builtin_mul_overflow(al, bl, &p) && !__builtin_mul_overflow(al, bh, &q) &&
                   !__builtin_mul_overflow(ah, bl, &r) && !__builtin_mul_overflow(ah, bh, &s);
            if (safe) {
                lo = hi = p;
                if (q < lo) lo = q;
                if (r < lo) lo = r;
                if (s < lo) lo = s;
                if (q > hi) hi = q;
                if (r > hi) hi = r;
                if (s > hi) hi = s;
            }
        }
        if (safe) {
            N[n].op = op == N_OADD ? N_ADD : op == N_OSUB ? N_SUB : N_MUL;
            if (op == N_OADD && cb && !(N[a].op == N_ADD && isC(N[a].b))) N[n].cc = 1;
            else {
                int m = simpler(n);
                know(lo, hi);
                return m;
            }
        }
        break;
    }
    case N_OFLAG:
        if (N[a].op != N_OADD && N[a].op != N_OSUB && N[a].op != N_OMUL) return cst(0);
        break;
    }
    return n;
}
/* Where a new node made of others goes: before the outermost loop that changes none of them, or where the walk is. */
static bool outside(int n, int l) { return n < 0 || N[n].blk < 0 || !inLoop(N[n].blk, l); }
static int home(int n) {
    Node *i = &N[n];
    if (i->t == T_I1 || (i->op >= N_OADD && i->op <= N_OFLAG) || i->op == N_DIV || i->op == N_REM ||
        (i->op == N_ADDR && i->b < 0))
        return here;
    int b = here;
    if (OFF(128)) return b;
    for (int l = B[here].loop; l >= 0; l = L[l].parent) {
        if (!outside(i->a, l) || !outside(i->b, l) || !outside(i->c, l)) break;
        b = L[l].pre;
    }
    return b;
}
/* A node made of others, in no block yet: the one to use for it, put in its block if it is new. */
static int settled(int n) {
    bounds.on = false;
    int r = simpler(n);
    bool on = bounds.on;
    i64 lo = bounds.lo, hi = bounds.hi, l, h;
    bounds.on = false;
    if (r != n) r = find(r);
    else {
        r = recall(n, here);
        if (r < 0) {
            int b = home(n);
            insert(n, b, b == here ? before : termOf(b));
            remember(n, n);
            r = n;
        }
    }
    if (on && N[r].op > N_FRAME && !OFF(8)) {
        signedRange(r, here, &l, &h, 2);
        if (lo > l) fact(r, 13, cst(lo), here);
        if (hi < h) fact(r, 14, cst(hi), here);
    }
    return r;
}
/* The addresses read or written so far, by their base (Node.seen): what is known to be there. */
TLS struct Seen {
    i32 blk, kind, next;
    u32 freed; /* memNow of M_FREED then */
    i64 k;
} *seen;
TLS int nSeen, cSeen;
static void see(int base, int blk, int kind, i64 k) {
    GROW(seen, nSeen, cSeen);
    seen[nSeen].blk = blk;
    seen[nSeen].kind = kind;
    seen[nSeen].k = k;
    seen[nSeen].freed = memNow[blk * NM + M_FREED];
    seen[nSeen].next = N[base].seen;
    N[base].seen = nSeen++;
}
/* Whether base + k can be read once blk has run: that place was, or another that only a cell with this one has, and no
 * memory was given back since. */
static bool readable(int base, int kind, i64 k, int blk) {
    int many = 0;
    for (int s = N[base].seen; s >= 0 && many < 32; s = seen[s].next, many++) {
        struct Seen *e = &seen[s];
        bool there = e->k == k || (k < 16 && e->kind >= M_COUNT && e->kind <= M_SHAPE) || (kind == M_SHAPE && e->kind == kind);
        if (there && dominates(e->blk, blk) && e->freed == memNow[blk * NM + M_FREED]) return true;
    }
    return false;
}
/* Whether the load n gives the same whenever it is done: of a cell's own memory, not of a place in the frame, where the
 * next object is made over the former one. */
static bool unchanging(Node *i) { return NEVER >> i->x & 1 && N[i->a].op != N_FRAME; }
TLS bool doubles; /* the function has doubles */
/* The load n, by what was known before the last writes, when they were elsewhere in the same cell. */
static int earlier(int n) {
    i32 v = N[n].c;
    int r = -1;
    for (int k = 0; k < 8 && r < 0; k++) {
        if (N[n].c >= cBack || !back[N[n].c].store) break;
        struct Back *w = &back[N[n].c];
        Node *s = &N[w->store];
        bool frames = N[s->a].op == N_FRAME && N[N[n].a].op == N_FRAME;
        i64 at = s->k + (frames ? N[s->a].k : 0), from = N[n].k + (frames ? N[N[n].a].k : 0);
        bool apart = frames && N[s->a].x != N[N[n].a].x;
        if (s->a == N[n].a || frames) apart |= at + sizeOf(s->t) <= from || from + sizeOf(N[n].t) <= at;
        if (!apart) break;
        N[n].c = w->was;
        r = recall(n, here);
    }
    N[n].c = v;
    return r;
}
static int loaded(int n) {
    Node *i = &N[n];
    if (OFF(2)) {
        i->c = -1;
        insert(n, here, before);
        return n;
    }
    i->x = kindAt(i->a, i->x);
    int kind = i->x, t = i->t, a = i->a;
    bool still = unchanging(i);
    i->c = still ? 0 : (i32)memNow[here * NM + kind];
    int r = recall(n, here);
    if (r < 0 && !still) r = earlier(n);
    if (r >= 0) return r;
    if (doubles && (t == T_I64 || t == T_DBL)) { /* there as the other sort of register? */
        i->t = t == T_I64 ? T_DBL : T_I64;
        r = recall(n, here);
        i->t = (u8)t;
        if (r >= 0) return build(t == T_I64 ? N_BITSI : N_BITSD, t, r, -1);
    }
    int b = here;
    for (int l = B[here].loop; l >= 0; l = L[l].parent) {
        if ((!still && L[l].writes >> kind & 1) || !outside(a, l)) break;
        /* Before the loop it must be readable: the loop's first block runs whatever happens, or the same cell was read
         * on the way there. */
        if (b != L[l].head && N[a].op != N_SYM && N[a].op != N_FRAME && !readable(a, kind, N[n].k, L[l].pre)) break;
        if (!still && memNow[L[l].pre * NM + kind] != (u32)N[n].c) break;
        b = L[l].pre;
    }
    insert(n, b, b == here ? before : termOf(b));
    see(a, b, kind, N[n].k);
    remember(n, n);
    return n;
}
static void walkBlock(int b) {
    here = b;
    Blk *k = &B[b];
    u32 *m = &memNow[b * NM];
    int from = -1, live = 0;
    if (!k->np) {
        for (int c = 0; c < NM; c++) m[c] = ++memN;
        if (statusAt >= 0) { /* a function is only called while nothing has failed */
            int l = newN(N_LD, T_I64);
            N[l].a = statusAt;
            N[l].x = M_STATUS;
            N[l].c = (i32)m[M_STATUS];
            N[l].blk = b;
            remember(l, cst(0));
        }
    } else {
        for (int i = 0; i < k->np; i++) {
            int p = Pr[k->p0 + i];
            if (!goes(p, b)) continue;
            live++;
            u32 *q = &memNow[p * NM];
            if (from < 0) memcpy(m, q, NM * 4);
            else
                for (int c = 0; c < NM; c++)
                    if (m[c] != q[c]) m[c] = ++memN;
            from = p;
        }
        if (!live) {
            /* An entry of a loop that has several may be left to a block the walk has not come to yet: it is walked
             * knowing nothing, and unreached() says at the end whether that block leads there. */
            bool later = false;
            if (k->head == 2)
                for (int i = 0; i < k->np; i++) later |= !done[Pr[k->p0 + i]];
            if (!later) {
                done[b] = 2;
                return;
            }
            for (int c = 0; c < NM; c++) m[c] = ++memN;
            kept = true;
        }
        if (k->head) wrote(b, k->head == 1 ? L[k->loop].writes : ALL_MEM);
        else if (live == 1) {
            Node *t = &N[termOf(from)];
            if (t->op == N_BR && t->x != t->y) learn(t->a, t->x == b, b);
        }
    }
    done[b] = 1;
    for (int n = B[b].first, next; n >= 0; n = next) {
        Node *i = &N[n];
        next = i->next;
        before = next;
        i->a = find(i->a);
        i->c = find(i->c);
        if (i->op == N_CALL)
            for (int j = 0; j < i->k; j++) A[i->b + j] = find(A[i->b + j]);
        else if (i->op != N_ASSUME) i->b = find(i->b);
        switch (i->op) {
        case N_LDV: {
            unlinkN(n);
            int r = find(readVar(b, i->x));
            N[n].to = r;
            break;
        }
        case N_STV:
            unlinkN(n);
            define(b, i->x, i->a);
            break;
        case N_ASSUME:
            unlinkN(n);
            learn(i->a, i->b != 0, b);
            break;
        case N_LD: {
            unlinkN(n);
            if (N[i->a].op == N_ADDR && N[i->a].b < 0) {
                i->k += N[i->a].k;
                i->a = N[i->a].a;
            }
            int r = loaded(n);
            if (r != n) N[n].to = r;
            break;
        }
        case N_ST: {
            if (N[i->a].op == N_ADDR && N[i->a].b < 0) {
                i->k += N[i->a].k;
                i->a = N[i->a].a;
            }
            if (N[i->c].op == N_BITSI && i->t == T_I64) {
                i->c = N[i->c].a;
                i->t = T_DBL;
            } else if (N[i->c].op == N_BITSD && i->t == T_DBL) {
                i->c = N[i->c].a;
                i->t = T_I64;
            }
            int x = i->x, t = i->t, c = i->c, a = i->a;
            i64 at = i->k;
            wroteBy(b, writesOf(i), n);
            if (!unchanging(&N[n]) && (t == T_DBL || t == T_I64 || clean(c, t))) { /* read there, it is c */
                int l = newN(N_LD, t);
                N[l].a = a;
                N[l].k = at;
                N[l].x = x = kindAt(a, x);
                N[l].c = (i32)memNow[b * NM + x];
                N[l].blk = b;
                remember(l, c);
            }
            see(a, b, x, at);
            break;
        }
        case N_CALL:
        case N_ZERO: wrote(b, writesOf(i)); break;
        case N_BR: {
            while (N[i->a].op == N_NOT) {
                i->a = N[i->a].a;
                int x = i->x;
                i->x = i->y;
                i->y = x;
                if (i->fl & (LIKELY | UNLIKELY)) i->fl ^= LIKELY | UNLIKELY;
            }
            int s = truth(i->a, b);
            if (s >= 0 || i->x == i->y) {
                i->op = N_JMP;
                i->a = -1;
                if (!s) i->x = i->y;
            }
            break;
        }
        default:
            if (simpleValue(i->op)) {
                unlinkN(n);
                int r = settled(n);
                if (r != n) N[n].to = r;
            }
        }
    }
}
/* After blocks were kept for an entry still to come: those that nothing reaches after all are not of the function, nor is
 * what a phi was to take from them. */
static void unreached(void) {
    int sp = 0;
    ROOM(room3, nB + 1, cRoom3);
    room3[sp++] = 0;
    done[0] = 3;
    while (sp) {
        i32 s[2];
        for (int n = ways(room3[--sp], s); n-- > 0;)
            if (done[s[n]] == 1) {
                done[s[n]] = 3;
                room3[sp++] = s[n];
            }
    }
    for (int o = 0; o < nO; o++) done[order[o]] = done[order[o]] == 3 ? 1 : 2;
    for (int o = 0; o < nO; o++)
        for (int n = B[order[o]].phis; n >= 0; n = N[n].next) {
            int many = 0;
            for (int k = 0; k < N[n].y; k++)
                if (done[PA[N[n].x + k].blk] == 1) PA[N[n].x + many++] = PA[N[n].x + k];
            if (N[n].y > 0) N[n].y = many;
        }
}
/* The address n, if it is one in the frame, goes where the walk does not follow it. */
static void away(int n) {
    if (n >= 0 && N[n].op == N_FRAME) loose = F[N[n].x].loose = true;
}
static void walk(void) {
    walkNow++;
    ROOM(done, nB, cDone);
    memset(done, 0, (size_t)nB);
    kept = false;
    ROOM(memNow, (i64)nB * NM, cMemNow);
    nDefs = nMade = nFa = nPA = nLate = nSeen = 0;
    if (cBack) memset(back, 0, (size_t)(memNmax < (u32)cBack ? memNmax + 1 : (u32)cBack) * sizeof *back);
    memN = 1;
    int words = (nVar + 63) / 64;
    if (nL) {
        ROOM(setBits, (i64)nL * words, cSetBits);
        memset(setBits, 0, (size_t)nL * (size_t)words * 8);
        for (int l = 0; l < nL; l++) L[l].sets = l * words;
    }
    doubles = loose = false;
    for (int f = 0; f < nF; f++) {
        F[f].loose = false;
        F[f].kinds = 0;
    }
    if (nF)
        for (int o = 0; o < nO; o++)
            for (int n = B[order[o]].first; n >= 0; n = N[n].next) {
                Node *i = &N[n];
                if (i->op == N_SET || i->op == N_RET) continue;
                if (i->op == N_CALL) {
                    /* The runtime's functions write the slots they are given as known() says; one of the program's, whatever
                     * sort of memory it says. */
                    Sym *y = i->x >= 0 ? &S[i->x] : NULL;
                    if (y && y->len > 7 && !memcmp(y->s, "flcall_", 7))
                        for (int j = 0; j < i->k; j++) away(A[i->b + j]);
                    continue;
                }
                bool of = i->op == N_LD || i->op == N_ST || i->op == N_ZERO;
                if (!of) away(i->a);
                else if (N[i->a].op == N_FRAME && i->op != N_ZERO) F[N[i->a].x].kinds |= BIT(i->x);
                away(i->b);
                away(i->c);
            }
    for (int v = 0; v < nVar; v++) V[v].sets = -1;
    for (int o = 0; o < nO; o++) {
        int l = B[order[o]].loop;
        for (int n = B[order[o]].first; n >= 0; n = N[n].next) {
            if (N[n].t == T_DBL) doubles = true;
            if (N[n].op == N_STV) {
                N[n].k = V[N[n].x].sets;
                V[N[n].x].sets = n;
                if (l >= 0) setBits[L[l].sets + (N[n].x >> 6)] |= 1ull << (N[n].x & 63);
            } else if (l >= 0) L[l].writes |= writesOf(&N[n]);
        }
    }
    for (int l = 0; l < nL; l++) { /* the inner loops come first */
        L[l].writes = withUnsaid(L[l].writes);
        int p = L[l].parent;
        if (p < 0) continue;
        L[p].writes |= L[l].writes;
        for (int w = 0; w < words; w++) setBits[L[p].sets + w] |= setBits[L[l].sets + w];
    }
    /* What a call of this function changes, for the functions after it: what it stores, its frame aside, and what those it
     * calls do (what a runtime function known to write a slot writes is this frame's); itself, no more than that. Only of the functions that get no address but the module's, the status's and a
     * closure's (flcall_). */
    if (S[self].len > 7 && !memcmp(S[self].s, "flcall_", 7)) {
        u32 w = 0;
        for (int o = 0; o < nO; o++)
            for (int n = B[order[o]].first; n >= 0; n = N[n].next)
                if (N[n].op == N_CALL ? N[n].x != self : (N[n].op == N_ST || N[n].op == N_ZERO) && N[N[n].a].op != N_FRAME) {
                    u32 k = writesOf(&N[n]) & ~BIT(M_CELL);
                    w |= k == ALL_MEM ? k : k & ~BIT(M_FRAME);
                }
        S[self].writes = w;
    }
    for (int o = 0; o < nO; o++) walkBlock(order[o]);
    memNmax = memN;
    if (kept) unreached();
    /* The ends of the loops are known: what their phis take from there. */
    for (int k = 0; k < nLate; k++) {
        int n = late[k], b = N[n].blk, v = N[n].a, at = nPA;
        for (int i = 0; i < B[b].np; i++) {
            int p = Pr[B[b].p0 + i];
            if (goes(p, b)) phiArg(p, -1);
        }
        int many = nPA - at;
        N[n].x = at;
        N[n].y = many;
        for (int i = at; i < at + many; i++) {
            int r = find(readVar(PA[i].blk, v));
            PA[i].val = r;
        }
    }
}

/* ── After the walk: what is left, in the order it is written ───────────────────────────────────────────── */
TLS i32 *todo;
TLS int nTodo, cTodo;
static void live(int n) {
    if (n < 0 || (N[n].fl & LIVE)) return;
    N[n].fl |= LIVE;
    GROW(todo, nTodo, cTodo);
    todo[nTodo++] = n;
}
static bool singlePhis(void) { /* a phi of one value, itself aside, is that value; whether one was a number */
    bool number = false;
    for (bool again = true; again;) {
        again = false;
        for (int o = 0; o < nO; o++) {
            int b = order[o], last = -1;
            for (int n = B[b].phis, next; n >= 0; n = next) {
                next = N[n].next;
                int one = -1;
                bool many = false;
                for (int k = 0; k < N[n].y && !many; k++) {
                    int x = find(PA[N[n].x + k].val);
                    if (x == n) continue;
                    if (one < 0) one = x;
                    else many = x != one;
                }
                if (many) {
                    last = n;
                    continue;
                }
                if (one < 0) one = nothing(N[n].a);
                N[n].to = one;
                number |= isC(one) || isD(one);
                if (last < 0) B[b].phis = next;
                else N[last].next = next;
                again = true;
            }
        }
    }
    return number;
}
/* What those numbers make of the values that use them: the walk saw a phi there. */
static bool numbers(void) {
    bool any = false;
    for (int o = 0; o < nO; o++) {
        int b = order[o];
        for (int n = B[b].first, next; n >= 0; n = next) {
            next = N[n].next;
            Node *i = &N[n];
            switch (i->op) {
            case N_ADD:
            case N_SUB:
            case N_MUL:
            case N_AND:
            case N_OR:
            case N_XOR:
            case N_SHL:
            case N_SHR:
            case N_SAR:
            case N_SET:
                if (!isC(find(i->b))) continue;
                break;
            case N_SEL:
            case N_NOT:
            case N_ZX:
            case N_SX:
            case N_I2D:
            case N_BITSD: break;
            default: continue;
            }
            if (!isC(find(i->a))) continue;
            i->a = find(i->a);
            i->b = find(i->b);
            i->c = find(i->c);
            here = b;
            before = n;
            int r = simpler(n);
            if (r == n) continue;
            unlinkN(n);
            N[n].to = r;
            any = true;
        }
    }
    return any;
}
static void tidy(void) {
    while (singlePhis() && numbers()) {}
    nTodo = 0;
    for (int o = 0; o < nO; o++) {
        if (done[order[o]] != 1) continue;
        for (int n = B[order[o]].first; n >= 0; n = N[n].next)
            if (N[n].op >= N_ST && N[n].op != N_RES2) live(n);
    }
    while (nTodo) {
        int n = todo[--nTodo];
        Node *i = &N[n];
        if (i->op == N_PHI) {
            for (int k = 0; k < i->y; k++) live(PA[i->x + k].val = find(PA[i->x + k].val));
            continue;
        }
        live(i->a = find(i->a));
        if (i->op == N_CALL)
            for (int k = 0; k < i->k; k++) live(A[i->b + k] = find(A[i->b + k]));
        else live(i->b = find(i->b));
        if (i->op != N_LD) live(i->c = find(i->c));
        else i->c = -1;
    }
    for (int o = 0; o < nO; o++) {
        int b = order[o], last = -1;
        for (int n = B[b].first, next; n >= 0; n = next) {
            next = N[n].next;
            if (!(N[n].fl & LIVE)) unlinkN(n);
        }
        for (int n = B[b].phis; n >= 0; n = N[n].next) {
            if (N[n].fl & LIVE) {
                if (last < 0) B[b].phis = n;
                else N[last].next = n;
                last = n;
            }
        }
        if (last < 0) B[b].phis = -1;
        else N[last].next = -1;
    }
    /* The blocks again: branches have become jumps. */
    cfg();
    if (joinBlocks()) cfg();
    for (int o = 0; o < nO; o++)
        for (int n = B[order[o]].phis; n >= 0; n = N[n].next)
            for (int k = 0; k < N[n].y; k++) {
                int b = PA[N[n].x + k].blk;
                while (B[b].into != b) b = B[b].into;
                PA[N[n].x + k].blk = b;
            }
    dominators();
    loops();
    for (int l = 0; l < nL; l++) {
        int h = L[l].head, n = 0;
        for (int k = 0; k < B[h].np; k++) {
            int p = Pr[B[h].p0 + k];
            if (inLoop(p, l)) continue;
            n++;
            L[l].pre = N[termOf(p)].op == N_JMP ? p : -1;
        }
        if (n != 1) L[l].pre = -1;
    }
    coldBlocks();
}
/* A place of the frame that only its own loads and stores use, now that the walk knows their addresses: a field of an object that
 * lives in the frame, once its constructor and its methods were written in place. */
TLS struct Cell {
    i32 f, k, var, next;
    u8 t;
} *cells;
TLS int nCells, cCells;
TLS i32 *cellOf; /* the first cell of each frame; -2: its address goes elsewhere */
TLS int cCellOf;
static void goesOut(int n) {
    if (n >= 0 && N[n].op == N_FRAME) cellOf[N[n].x] = -2;
}
/* The cell that the load or the store i is of: -1 when the frame has none there that is the same. */
static int cellAt(Node *i, bool make) {
    int f = N[i->a].x, size = sizeOf(i->t);
    i64 k = N[i->a].k + i->k;
    for (int c = cellOf[f]; c >= 0; c = cells[c].next) {
        if (cells[c].k == k && sizeOf(cells[c].t) == size && (cells[c].t == T_DBL) == (i->t == T_DBL)) return c;
        if (k < cells[c].k + sizeOf(cells[c].t) && cells[c].k < k + size) return -1;
    }
    if (!make || k < 0 || k + size > F[f].size || nCells >= 4096) return -1;
    GROW(cells, nCells, cCells);
    cells[nCells] = (struct Cell){f, (i32)k, -1, cellOf[f], i->t};
    cellOf[f] = nCells;
    return nCells++;
}
/* Makes variables of such places, and of the phis with them, for another walk. False when there is none. */
static bool promote(void) {
    if (OFF(2048) || !nF) return false;
    ROOM(cellOf, nF, cCellOf);
    for (int f = 0; f < nF; f++) cellOf[f] = -1;
    nCells = 0;
    for (int o = 0; o < nO; o++) {
        int b = order[o];
        for (int n = B[b].phis; n >= 0; n = N[n].next)
            for (int k = 0; k < N[n].y; k++) goesOut(PA[N[n].x + k].val);
        for (int n = B[b].first; n >= 0; n = N[n].next) {
            Node *i = &N[n];
            bool of = (i->op == N_LD || i->op == N_ST) && i->b < 0 && N[i->a].op == N_FRAME;
            if (!of) goesOut(i->a);
            else if (cellOf[N[i->a].x] != -2 && cellAt(i, true) < 0) goesOut(i->a);
            if (i->op == N_CALL)
                for (int k = 0; k < i->k; k++) goesOut(A[i->b + k]);
            else if (i->op != N_ASSUME) goesOut(i->b);
            goesOut(i->c);
        }
    }
    bool any = false;
    for (int c = 0; c < nCells; c++) any |= cellOf[cells[c].f] != -2;
    if (!any) return false;
    for (int c = 0; c < nCells; c++) cells[c].var = newVar(cells[c].t == T_DBL ? T_DBL : T_I64);
    for (int o = 0; o < nO; o++) {
        int b = order[o];
        for (int n = B[b].first, next; n >= 0; n = next) {
            next = N[n].next;
            Node *i = &N[n];
            if ((i->op != N_LD && i->op != N_ST) || N[i->a].op != N_FRAME || cellOf[N[i->a].x] == -2) continue;
            int c = cellAt(i, false), type = i->t, v = i->c;
            if (i->op == N_ST && type < T_I64 && !clean(v, type)) { /* a load gives the rest as 0 */
                int z = newN(N_ZX, T_I64);
                N[z].a = v;
                N[z].y = type;
                insert(z, b, n);
                v = z;
            }
            i = &N[n];
            bool stores = i->op == N_ST;
            i->op = stores ? N_STV : N_LDV;
            i->t = V[cells[c].var].t;
            i->a = stores ? v : -1;
            i->b = i->c = i->y = -1;
            i->x = cells[c].var;
            i->k = 0;
            i->cc = 0;
        }
    }
    for (int o = 0; o < nO; o++) {
        int b = order[o];
        for (int n = B[b].phis, next; n >= 0; n = next) {
            next = N[n].next;
            int v = newVar(N[n].t), at = N[n].x, many = N[n].y;
            for (int k = 0; k < many; k++) {
                int s = newN(N_STV, N[n].t), p = PA[at + k].blk;
                N[s].a = PA[at + k].val;
                N[s].x = v;
                N[s].y = -1;
                insert(s, p, termOf(p));
            }
            Node *i = &N[n];
            i->op = N_LDV;
            i->x = v;
            i->y = i->a = i->b = i->c = -1;
            i->k = 0;
            i->cc = 0;
            insert(n, b, B[b].first);
        }
        B[b].phis = -1;
    }
    for (int n = 0; n < nN; n++) {
        N[n].fact = N[n].seen = -1;
        N[n].to = n;
        N[n].fl &= LIKELY | UNLIKELY;
    }
    return true;
}
/* The order of the blocks in the code: a loop's blocks together, the cold ones last. */
TLS i32 *lay, *itemNext, *listFirst, *listLast;
TLS int nLay, cLay, cItem, cListF, cListL, coldFrom;
TLS float *freq; /* how often a block runs, the entry once */
TLS int cFreq;
static void append(int list, int item) {
    itemNext[item] = -1;
    if (listFirst[list] < 0) listFirst[list] = item;
    else itemNext[listLast[list]] = item;
    listLast[list] = item;
}
static void flatten(int list) {
    for (int i = listFirst[list]; i >= 0; i = itemNext[i])
        if (i < nB) lay[nLay++] = i;
        else flatten(i - nB);
}
/* ── The calling conventions ────────────────────────────────────────────────────────────────────────── */
enum { RAX, RCX, RDX, RBX, RSP, RBP, RSI, RDI, R8, R9, R10, R11, R12, R13, R14, R15, X0 = 16 };
/* A register's number: 0 to 15, or from X0 on for a double's; ARM64 has more of them, numbered from 32 and from 48. In
 * the masks of a class (base: 0 or X0) these are bits 16 to 31. */
#define REAL(r) ((r)&X0)
static int bitOf(int reg) { return (reg & 15) | reg >> 5 << 4; }
static int regOf(int base, int bit) { return base | (bit & 15) | bit >> 4 << 5; }
#define R(r) (1u << (r))
static const u8 argWin[] = {RCX, RDX, R8, R9}, argSys[] = {RDI, RSI, RDX, RCX, R8, R9},
                argArm[] = {RAX, RDX, RCX, RSI, RDI, R8, R9, R10}, /* x0 to x7: armOf */
                orderWin[] = {RAX, RCX, RDX, R8, R9, R10, RBX, RSI, RDI, RBP, R14, R15, R12, R13},
                orderSys[] = {RAX, RCX, RDX, RSI, RDI, R8, R9, R10, RBX, RBP, R14, R15, R12, R13},
                orderXW[] = {0, 1, 2, 3, 4, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15},
                orderXS[] = {0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14},
                orderArm[] = {RAX, RCX, RDX, RSI, RDI, R8, R9, R10, 20, RBX, RBP, R12, R13, R14, R15, 16, 17, 18, 19},
                orderXA[] = {0, 1, 2, 3, 4, 5, 6, 7, 17, 18, 19, 20, 21, 22, 23, 8, 9, 10, 11, 12, 13, 14, 16};
/* What a call may change and what it gives back, a bit a register; X5: the code writer's own, with R11. */
static struct Abi {
    bool sysv, elf; /* System V's convention (Linux), else Windows' x64 one; objects in ELF, else in COFF */
    bool arm; /* ARM64's instructions and its convention, close to System V's */
    bool mac; /* with arm and elf: Apple's convention, and objects in Mach-O */
    const u8 *argG;
    int nArgG;
    u32 callerG, calleeG, callerX, calleeX;
    int x5;
    const u8 *orderG, *orderX;
    int nOrderG, nOrderX;
    int regs; /* how many numbers they take, of both classes */
} abi = {false, false, false, false, argWin, 4, R(RAX) | R(RCX) | R(RDX) | R(R8) | R(R9) | R(R10),
         R(RBX) | R(RSI) | R(RDI) | R(RBP) | R(R12) | R(R13) | R(R14) | R(R15), 0x1F, 0xFFC0, X0 + 5, orderWin, orderXW, sizeof orderWin, sizeof orderXW, 32};
static void systemV(bool elf) {
    abi = (struct Abi){true, elf, false, false, argSys, 6, R(RAX) | R(RCX) | R(RDX) | R(RSI) | R(RDI) | R(R8) | R(R9) | R(R10),
                       R(RBX) | R(RBP) | R(R12) | R(R13) | R(R14) | R(R15), 0x7FFF, 0, X0 + 15, orderSys, orderXS, sizeof orderSys, sizeof orderXS, 32};
}
static void arm64(void) { /* the same registers by number, but for the doubles' and those of the arguments */
    systemV(true);
    abi.arm = true;
    abi.argG = argArm;
    abi.nArgG = 8;
    abi.callerG |= R(20);
    abi.calleeG |= 0xF0000;
    abi.callerX = 0xFE00FF;
    abi.calleeX = 0x17F00;
    abi.orderG = orderArm;
    abi.orderX = orderXA;
    abi.nOrderG = sizeof orderArm;
    abi.nOrderX = sizeof orderXA;
    abi.regs = 64;
}
static void appleArm64(void) { /* x18, which Apple keeps for itself, is none of armOf's */
    arm64();
    abi.mac = true;
}
#undef R
#define CALLER_G abi.callerG
#define CALLEE_G abi.calleeG
#define CALLER_X abi.callerX
#define CALLEE_X abi.calleeX
#define X5 abi.x5
/* Where the arguments go, one after the other: a register, or HOME + the word of the caller's frame, counted from the
 * lowest one it leaves for them. */
enum { HOME = 64 };
struct Args {
    int g, x, words;
};
static int nextArg(struct Args *a, bool real) {
    if (!abi.sysv) { /* a word each, the first four in registers */
        int k = a->words++;
        return k >= 4 ? HOME + k : real ? X0 + k : argWin[k];
    }
    if (real && a->x < 8) return X0 + a->x++;
    if (!real && a->g < abi.nArgG) return abi.argG[a->g++];
    return HOME + a->words++;
}
/* Where the next argument of type t goes. Apple's ARM64 packs those of the stack, each in its own size, where a word is
 * taken here for each; and has the caller extend a byte or a half, which only an i1, 0 or 1 in its whole register, is. */
static int nextTyped(struct Args *a, int t) {
    int to = nextArg(a, t == T_DBL);
    if (abi.mac && (t == T_I8 || t == T_I16 || (t < T_I64 && to >= HOME))) die("a narrow argument", 0);
    return to;
}
static void checkArguments(const Val *args, int n) {
    struct Args at = {0};
    for (int k = 0; k < n; k++) nextTyped(&at, args[k].t);
}
TLS int nFront; /* the blocks written before the prologue, 0 when it comes first */
/* Whether a block can be written before the prologue: it calls nothing and has nothing in the frame. */
static bool frameless(int b) {
    if (B[b].cold || B[b].loop >= 0) return false;
    for (int n = B[b].first; n >= 0; n = N[n].next) {
        Node *i = &N[n];
        if (i->op == N_CALL || i->op == N_ZERO) return false;
        if ((i->a >= 0 && N[i->a].op == N_FRAME) || (i->b >= 0 && N[i->b].op == N_FRAME) || (i->c >= 0 && N[i->c].op == N_FRAME))
            return false;
    }
    return true;
}
/* A function that first looks whether it has anything to do: its tests and the ends they lead to go first, without
 * saving a register nor taking a frame, and the prologue starts what is left. */
static void front(void) {
    nFront = 0;
    if (OFF(1024) || !frameless(lay[0]) || B[lay[0]].np) return;
    int first[16], n = 0, b = lay[0], rest = -1;
    while (n < 14) {
        Node *t = &N[termOf(b)];
        if (t->op != N_BR || t->x == t->y) break;
        int end = -1;
        for (int way = 0; way < 2 && end < 0; way++) {
            int r = way ? t->y : t->x;
            if (B[r].np == 1 && N[termOf(r)].op == N_RET && frameless(r)) end = r;
        }
        if (end < 0) break;
        int s = end == t->x ? t->y : t->x;
        if (B[s].np != 1 || B[s].cold || B[s].loop >= 0) break;
        first[n++] = b;
        first[n++] = end;
        rest = b = s;
        if (!frameless(b)) break;
    }
    if (rest < 0) return;
    first[n] = rest;
    int at = n + 1;
    ROOM(itemNext, nLay, cItem);
    for (int o = 0; o < nLay; o++) itemNext[o] = lay[o];
    for (int k = 0; k <= n; k++) lay[k] = first[k];
    for (int o = 0; o < nLay; o++) {
        bool in_ = false;
        for (int k = 0; k <= n; k++) in_ |= itemNext[o] == first[k];
        if (!in_) lay[at++] = itemNext[o];
    }
    if (at != nLay) die("the order of the blocks", 0);
    nFront = n;
}
static void layout(void) {
    ROOM(lay, nO, cLay);
    ROOM(itemNext, nB + nL, cItem);
    ROOM(listFirst, nL + 1, cListF);
    ROOM(listLast, nL + 1, cListL);
    ROOM(freq, nB, cFreq);
    for (int l = 0; l <= nL; l++) listFirst[l] = -1;
    for (int o = 0; o < nO; o++) {
        int b = order[o], l = B[b].loop;
        float f = 1;
        for (int d = l < 0 ? 0 : L[l].depth; d > 0 && f < 1e6f; d--) f *= 8;
        freq[b] = B[b].cold ? f / 256 : f;
        if (B[b].cold) continue;
        if (l >= 0 && L[l].head == b) append(L[l].parent < 0 ? nL : L[l].parent, nB + l);
        append(l < 0 ? nL : l, b);
    }
    nLay = 0;
    flatten(nL);
    coldFrom = nLay;
    for (int o = 0; o < nO; o++)
        if (B[order[o]].cold) lay[nLay++] = order[o];
    if (nLay != nO) die("the order of the blocks", 0);
    front();
    for (int o = 0; o < nO; o++) B[lay[o]].rpo = o;
}

/* ── Choosing: what one instruction does ────────────────────────────────────────────────────────────────── */
TLS i32 *cnt; /* how many times a node is used */
TLS int cCnt;
static bool constant(int n) { return n >= 0 && N[n].op <= N_FRAME; }
static void inc(int n) {
    if (n >= 0) cnt[n]++;
}
static void dec(int n) {
    if (n < 0 || constant(n) || --cnt[n]) return;
    Node *i = &N[n];
    if (i->op == N_PHI || i->op == N_PARAM || i->op >= N_ST) return;
    unlinkN(n);
    dec(i->a);
    dec(i->b);
    dec(i->c);
}
static void roomFor(int n) { /* cnt of a node made after it */
    ROOM(cnt, n + 1, cCnt);
    cnt[n] = 0;
}
static int cstHere(i64 k) {
    int had = nN, c = cst(k);
    if (c >= had) roomFor(c);
    return c;
}
TLS struct Imm {
    i32 c, node, blk;
} *imms;
TLS int nImm, cImm;
/* The constant c in a register, for node `at` of block b: made before the loops around it. */
static int inRegister(int c, int b, int at) {
    int to = b;
    if (!B[b].cold)
        for (int l = B[b].loop; l >= 0 && L[l].pre >= 0; l = L[l].parent) to = L[l].pre;
    for (int k = nImm - 1; k >= 0 && k > nImm - 64; k--)
        if (imms[k].c == c && imms[k].blk == to) return imms[k].node;
    int n = newN(N_IMM, N[c].op == N_DCONST ? T_DBL : T_I64);
    N[n].a = c;
    N[n].fl |= LIVE;
    insert(n, to, to == b ? at : termOf(to));
    roomFor(n);
    inc(c);
    GROW(imms, nImm, cImm);
    imms[nImm].c = c;
    imms[nImm].node = n;
    imms[nImm++].blk = to;
    return n;
}
static bool wideC(int n) { return isC(n) && N[n].k != (i32)N[n].k; }
static void use(i32 *slot, int n) { /* the operand *slot of a node becomes n */
    int old = *slot;
    *slot = n;
    inc(n);
    dec(old);
}
/* ARM64: the operand *slot of node n in block b, a constant that no instruction holds, is made before the loops around it which
 * call nothing, where it can stay in a register: a divisor's four pieces, a bound. No more than nine a loop. */
static void beforeLoops(int n, int b, bool second) {
    int c = second ? N[n].b : N[n].a;
    if (!abi.arm || OFF(4096) || !isC(c) || B[b].cold) return;
    int l = B[b].loop, out = -1;
    for (; l >= 0 && L[l].pre >= 0 && L[l].held >= 0 && L[l].held < 9; l = L[l].parent) out = l;
    if (out < 0) return;
    int to = L[out].pre, r = -1;
    for (int k = nImm - 1; k >= 0 && k > nImm - 64 && r < 0; k--)
        if (imms[k].c == c && dominates(imms[k].blk, to)) r = imms[k].node;
    if (r < 0) {
        r = newN(N_IMM, T_I64);
        N[r].a = c;
        N[r].fl |= LIVE;
        insert(r, to, termOf(to));
        roomFor(r);
        inc(c);
        GROW(imms, nImm, cImm);
        imms[nImm].c = c;
        imms[nImm].node = r;
        imms[nImm++].blk = to;
        L[out].held++;
    }
    use(second ? &N[n].b : &N[n].a, r);
}
static void address1(int n) { /* the address of a load or a store: base + index * scale + k */
    for (;;) {
        Node *i = &N[n];
        int a = i->a;
        if (N[a].op != N_ADDR || (N[a].b >= 0 && (i->b >= 0 || i->op == N_ZERO))) break;
        i->k += N[a].k;
        if (N[a].b >= 0) {
            i->y = N[a].y;
            i->b = N[a].b;
            inc(i->b);
        }
        use(&i->a, N[a].a);
    }
}
static void choose1(int b, int n) {
    Node *i = &N[n];
    switch (i->op) {
    case N_LD:
    case N_ST:
    case N_ZERO:
    case N_ADDR: {
        if (i->op != N_ADDR) address1(n);
        if (N[n].k != (i32)N[n].k) { /* further than an instruction can say: in a register, added first */
            int r = inRegister(cstHere(N[n].k), b, n), sum = newN(N_ADDR, T_PTR);
            N[sum].a = N[n].a;
            N[sum].b = r;
            N[sum].y = 1;
            N[sum].fl |= LIVE;
            insert(sum, b, n);
            roomFor(sum);
            inc(N[sum].a);
            inc(r);
            N[n].k = 0;
            use(&N[n].a, sum);
            choose1(b, sum);
        }
        i = &N[n];
        if (i->op != N_ZERO && i->b >= 0 && N[i->b].op == N_SHL && N[i->b].t == T_I64 && isC(N[i->b].b) &&
            (i64)i->y << N[N[i->b].b].k <= 8) {
            int s = i->b;
            i->y <<= N[N[s].b].k;
            use(&i->b, N[s].a);
        }
        if (i->b >= 0 && i->y == 1 && N[i->a].op != N_FRAME && N[i->a].op != N_SYM && N[i->b].op == N_FRAME) {
            int x = i->a;
            i->a = i->b;
            i->b = x;
        }
        int a = i->a, x = i->b;
        if (N[a].op == N_CONST || (N[a].op == N_SYM && x >= 0)) {
            int r = inRegister(a, b, n);
            use(&N[n].a, r);
        }
        if (x >= 0 && constant(x)) {
            int r = inRegister(x, b, n);
            use(&N[n].b, r);
        }
        break;
    }
    case N_ADD:
    case N_SUB:
    case N_MUL:
    case N_AND:
    case N_OR:
    case N_XOR:
    case N_OADD:
    case N_OSUB:
    case N_OMUL:
        if (i->t == T_I64 && wideC(i->b)) {
            int r = inRegister(i->b, b, n);
            use(&N[n].b, r);
            if (wideC(N[n].a)) { /* both, of a sum that overflows: neither is said by the instruction */
                r = inRegister(N[n].a, b, n);
                use(&N[n].a, r);
            }
        } else if (i->op == N_MUL && i->t == T_I64 && isC(i->b)) {
            u64 k = (u64)N[i->b].k;
            if (k > 2 && k & (k - 1) && (k - 1) & (k - 2) && (k + 1) & k) beforeLoops(n, b, true);
        } else if ((i->op == N_ADD || i->op == N_OADD) && i->t == T_I64 && isC(i->b) && (N[i->b].k > 4095 || N[i->b].k < -4095) &&
                   N[i->b].k & 4095)
            beforeLoops(n, b, true);
        break;
    case N_MULH:
        if (i->t == T_I64) beforeLoops(n, b, true);
        break;
    case N_SET: {
        if ((i->cc == 12 || i->cc == 13) && isK(i->b, 1)) { /* below 1, from 1: of 0 */
            i->cc = i->cc == 12 ? 14 : 15;
            use(&i->b, cstHere(0));
            i = &N[n];
        } else if ((i->cc == 14 || i->cc == 15) && isK(i->b, -1)) {
            i->cc = i->cc == 14 ? 12 : 13;
            use(&i->b, cstHere(0));
            i = &N[n];
        }
        if (i->y == T_I64 && wideC(i->b)) {
            int r = inRegister(i->b, b, n);
            use(&N[n].b, r);
            break;
        }
        if (i->y == T_I64 && isC(i->b) && (N[i->b].k > 4095 || N[i->b].k < -4095) && N[i->b].k & 4095) {
            beforeLoops(n, b, true);
            i = &N[n];
        }
        /* A number known to be short is compared as one. */
        int a = i->a;
        if (isC(i->b) && N[a].op == N_LD && (N[a].t == T_I8 || N[a].t == T_I32) && sizeOf(N[a].t) < sizeOf(i->y)) {
            i64 k = N[i->b].k;
            if (k >= 0 && k >> 8 * sizeOf(N[a].t) == 0) {
                static const u8 below[16] = {0, 0, 2, 3, 4, 5, 6, 7, 0, 0, 0, 0, 2, 3, 6, 7};
                i->cc = below[i->cc];
                i->y = N[a].t;
            }
        }
        break;
    }
    case N_FSET:
        if (i->cc == F_OLT || i->cc == F_OLE) { /* the flags say it of greater, whatever a NaN does */
            int x = i->a;
            i->a = i->b;
            i->b = x;
            i->cc = i->cc == F_OLT ? F_OGT : F_OGE;
        }
        break;
    case N_SEL: {
        if (N[i->a].op == N_NOT) {
            int x = i->b;
            i->b = i->c;
            i->c = x;
            use(&i->a, N[i->a].a);
        }
        if (constant(i->b)) {
            int r = inRegister(i->b, b, n);
            use(&N[n].b, r);
        }
        break;
    }
    }
}
/* Whether what node m writes can be what the load l reads. */
static bool clobbers(int m, int l) {
    Node *i = &N[m], *j = &N[l];
    if (i->op != N_ST && i->op != N_CALL && i->op != N_ZERO) return false;
    if (j->x == M_FIXED && (i->op != N_CALL || N[j->a].op == N_SYM)) return false;
    if (i->op == N_CALL && j->x != M_FRAME && writesOf(i) >> M_FREED & 1) return true;
    if (i->op == N_ST && i->a == j->a && i->b == j->b && i->y == j->y) {
        i64 d = i->k - j->k;
        if (d >= sizeOf(j->t) || -d >= sizeOf(i->t)) return false;
        return true;
    }
    return withUnsaid(writesOf(i)) >> j->x & 1;
}
/* Whether the load o can be done by the instruction `at`, later in its block, that uses it. */
static bool sinks(int o, int at) {
    if (abi.arm || o < 0 || N[o].op != N_LD || cnt[o] != 1 || N[o].blk != N[at].blk) return false;
    int steps = 0;
    for (int m = N[o].next; m != at; m = N[m].next) {
        if (m < 0 || ++steps > 60 || clobbers(m, o)) return false;
    }
    return true;
}
/* ARM64: whether o, a shift by a constant or, when `product`, a product, is done by the sum or the like of type t that uses
 * it at `at`. */
static bool joins(int o, int at, int t, bool product) {
    if (constant(o) || cnt[o] != 1 || N[o].blk != N[at].blk || N[o].t != t || (N[o].fl & FOLD)) return false;
    int op = N[o].op;
    if (op == N_MUL && product) {
        u64 k = isC(N[o].b) ? (u64)N[N[o].b].k : 0;
        return k < 3 || (k - 1) & (k - 2); /* the others are a sum themselves */
    }
    return (op == N_SHL || op == N_SHR || op == N_SAR) && isC(N[o].b) && !constant(N[o].a);
}
static bool samePlace(Node *i, Node *j) {
    return i->t == j->t && i->a == j->a && i->b == j->b && i->y == j->y && i->k == j->k;
}
static void swapAB(Node *i) {
    int x = i->a;
    i->a = i->b;
    i->b = x;
}
/* Whether the flags of the instruction that makes c answer how it compares with 0 by cc. */
static bool flagsSay(int c, int cc) {
    Node *i = &N[c];
    if (cc == 4 || cc == 5) return true;
    if (cc < 12) return false;
    return i->op == N_AND || i->op == N_OR || i->op == N_XOR || i->cc == 1; /* the sum's sign is the true one */
}
/* The first of the tests a branch makes: its a, or the first part of an `or` or `and` of them (JOINED). */
static int firstTest(int c) {
    while (c >= 0 && (N[c].fl & FOLD) && N[c].t == T_I1 && (N[c].op == N_OR || N[c].op == N_AND)) c = N[c].a;
    return c;
}
/* Whether c is a test the branch at the end of b can make in several jumps: each part a comparison. */
static bool joined(int c, int b) {
    if (N[c].t != T_I1 || (N[c].op != N_OR && N[c].op != N_AND) || cnt[c] != 1 || N[c].blk != b) return false;
    int op = N[c].op;
    if (!(N[N[c].a].op == N_SET) && N[N[c].b].op == N_SET) swapAB(&N[c]);
    for (int k = 0; k < 8; k++) {
        int x = N[c].a, y = N[c].b;
        if (N[x].op == op && N[x].t == T_I1 && cnt[x] == 1 && N[x].blk == b && N[y].op == N_SET) {
            /* (p or q) or r is p or (q or r) */
            int p = N[x].a, q = N[x].b;
            N[c].a = p;
            N[c].b = x;
            N[x].a = q;
            N[x].b = y;
            unlinkN(x);
            insert(x, b, c); /* after what it now uses */
            continue;
        }
        break;
    }
    return N[N[c].a].op == N_SET;
}
/* Folds the operands of n that can be done with it; `at`: where n itself is done. */
static void fold1(int n, int at) {
    if (OFF(16)) return;
    Node *i = &N[n];
    switch (i->op) {
    case N_ADD:
    case N_SUB:
    case N_MUL:
    case N_AND:
    case N_OR:
    case N_XOR:
    case N_OADD:
    case N_OSUB:
    case N_OMUL:
        if (i->t != T_I64 && i->t != T_I32) break;
        if (abi.arm) {
            bool sum = i->op == N_ADD || i->op == N_SUB;
            if (i->op == N_MUL || i->op == N_OMUL) break;
            if (symmetric(i->op) && !constant(i->b) && joins(i->a, at, i->t, sum) && !joins(i->b, at, i->t, sum)) swapAB(i);
            if (i->a != i->b && joins(i->b, at, i->t, sum)) N[i->b].fl |= FOLD;
            break;
        }
        if (symmetric(i->op) && !constant(i->b) && N[i->a].op == N_LD && !(N[i->b].op == N_LD && cnt[i->b] == 1) &&
            i->a != i->b)
            swapAB(i);
        if (!constant(i->b) && N[i->b].t == i->t && sinks(i->b, at)) N[i->b].fl |= FOLD;
        break;
    case N_SET: {
        int a = i->a, w = i->y;
        if (isC(i->b)) {
            if (N[a].op == N_AND && isK(i->b, 0) && cnt[a] == 1 && N[a].blk == N[at].blk && N[a].t != T_I1 &&
                (i->cc == 4 || i->cc == 5) && !wideC(N[a].b)) {
                /* test: of the bits a constant leaves, as few as hold them */
                N[a].fl |= FOLD;
                int x = N[a].a;
                if (N[x].op == N_LD && (N[x].t == T_I8 || N[x].t == T_I32 || N[x].t == T_I64) && isC(N[a].b)) {
                    i64 k = N[N[a].b].k;
                    int s = sizeOf(N[x].t);
                    if ((k >= 0 && (s == 8 || k >> 8 * s == 0) && k <= INT32_MAX) && sinks(x, at)) N[x].fl |= FOLD;
                }
                break;
            }
            if (N[a].op == N_LD && N[a].t == w && sinks(a, at)) N[a].fl |= FOLD;
            else if (N[a].op == N_LD && w == T_I64 && N[a].t == T_I64 && sinks(a, at)) N[a].fl |= FOLD;
            break;
        }
        if (N[a].op == N_LD && !constant(i->b) && N[a].t == w && sinks(a, at)) N[a].fl |= FOLD;
        else if (N[i->b].op == N_LD && !constant(a) && N[i->b].t == w && sinks(i->b, at)) N[i->b].fl |= FOLD;
        break;
    }
    case N_FADD:
    case N_FMUL:
        if (N[i->a].op == N_LD && N[i->b].op != N_LD && !constant(i->b)) swapAB(i);
        /* fall through */
    case N_FSUB:
    case N_FDIV:
        if (sinks(i->b, at)) N[i->b].fl |= FOLD;
        break;
    case N_FSET:
        if (sinks(i->b, at)) N[i->b].fl |= FOLD;
        break;
    case N_I2D:
    case N_BITSD:
    case N_BITSI:
    case N_SX:
        if (sinks(i->a, at)) N[i->a].fl |= FOLD;
        break;
    case N_SEL:
        if (N[i->b].op == N_LD && (N[i->b].t == T_I64 || N[i->b].t == T_I32) && sizeOf(i->t) == sizeOf(N[i->b].t) &&
            sinks(i->b, at))
            N[i->b].fl |= FOLD;
        break;
    case N_ST: { /* read, changed and written in one instruction */
        int c = i->c;
        if (c < 0 || (N[c].op != N_ADD && N[c].op != N_SUB && N[c].op != N_AND && N[c].op != N_OR && N[c].op != N_XOR))
            break;
        if (N[c].t != i->t || N[c].blk != i->blk || (i->t != T_I64 && i->t != T_I32)) break;
        int l = N[c].a;
        if (symmetric(N[c].op) && N[N[c].b].op == N_LD && samePlace(&N[N[c].b], i)) {
            swapAB(&N[c]);
            l = N[c].a;
        }
        if (N[l].op != N_LD || !samePlace(&N[l], i) || !sinks(l, n)) break;
        if (cnt[c] == 2) { /* the other use: whether it is 0, asked by the branch that comes next */
            int t = B[i->blk].last, s = N[t].op == N_BR ? firstTest(N[t].a) : -1;
            if (s < 0 || N[s].op != N_SET || !(N[s].fl & FOLD) || cnt[s] != 1 || N[s].a != c || !isK(N[s].b, 0) ||
                !flagsSay(c, N[s].cc) || sizeOf(N[s].y) != sizeOf(i->t))
                break;
            int m = i->next;
            while (m >= 0 && m != t && (N[m].fl & FOLD)) m = N[m].next;
            if (m != t) break;
            N[s].fl |= FLAGS;
        } else if (cnt[c] != 1) break;
        N[c].fl |= FOLD;
        N[l].fl |= FOLD;
        break;
    }
    }
}
static void overflowBranch(int b) { /* the branch on a sum's overflow comes right after the sum */
    int t = termOf(b), o = N[t].a;
    if (cnt[o] != 1 || N[o].blk != b) return;
    int s = N[o].a;
    if (N[s].blk != b) return;
    int steps = 0;
    for (int m = N[s].next; m != t; m = N[m].next) {
        Node *i = &N[m];
        if (m == o) continue;
        if (++steps > 60 || i->a == s || i->b == s || i->c == s) return;
        if (i->op == N_CALL)
            for (int k = 0; k < i->k; k++)
                if (A[i->b + k] == s) return;
    }
    N[o].fl |= FOLD;
    if (steps) {
        unlinkN(s);
        insert(s, b, t);
    }
}
static void choose(void) {
    ROOM(cnt, nN, cCnt);
    memset(cnt, 0, (size_t)nN * 4);
    nImm = 0;
    for (int l = 0; l < nL; l++) L[l].held = 0;
    for (int o = 0; o < nO; o++) {
        int b = order[o];
        bool calls = false;
        for (int n = B[b].first; n >= 0 && !calls; n = N[n].next) calls = N[n].op == N_CALL;
        for (int l = calls && !B[b].cold ? B[b].loop : -1; l >= 0; l = L[l].parent) L[l].held = -1;
        for (int n = B[b].phis; n >= 0; n = N[n].next)
            for (int k = 0; k < N[n].y; k++) inc(PA[N[n].x + k].val);
        for (int n = B[b].first; n >= 0; n = N[n].next) {
            Node *i = &N[n];
            i->fl &= (u8)~SEEN;
            inc(i->a);
            if (i->op == N_CALL)
                for (int k = 0; k < i->k; k++) inc(A[i->b + k]);
            else inc(i->b);
            inc(i->c);
        }
    }
    for (int o = 0; o < nO; o++)
        for (int n = B[order[o]].first, next; n >= 0; n = next) {
            next = N[n].next;
            choose1(order[o], n);
        }
    for (int o = 0; o < nO; o++) {
        int t = B[order[o]].last;
        for (int c = N[t].op == N_BR ? N[t].a : -1; c >= 0 && joined(c, order[o]); c = N[c].b) N[c].fl |= FOLD;
    }
    /* SEEN: a test some node wants as a value. */
    for (int o = 0; o < nO; o++) {
        int b = order[o];
        for (int n = B[b].phis; n >= 0; n = N[n].next)
            for (int k = 0; k < N[n].y; k++) N[PA[N[n].x + k].val].fl |= SEEN;
        for (int n = B[b].first; n >= 0; n = N[n].next) {
            Node *i = &N[n];
            if (i->fl & FOLD) continue; /* parts of a branch's test */
            if (i->a >= 0 && i->op != N_BR &&
                (i->op != N_SEL || (N[i->a].op == N_FSET && (N[i->a].cc == F_OEQ || N[i->a].cc == F_UNE))))
                N[i->a].fl |= SEEN;
            if (i->op == N_CALL)
                for (int k = 0; k < i->k; k++) N[A[i->b + k]].fl |= SEEN;
            else if (i->b >= 0) N[i->b].fl |= SEEN;
            if (i->c >= 0) N[i->c].fl |= SEEN;
        }
    }
    for (int o = 0; o < nO; o++) {
        int b = order[o];
        for (int n = B[b].last, prev; n >= 0; n = prev) {
            prev = N[n].prev;
            Node *i = &N[n];
            if (i->op == N_BR || i->op == N_SEL) {
                int c = i->a;
                for (; i->op == N_BR && (N[c].fl & FOLD) && (N[c].op == N_OR || N[c].op == N_AND); c = N[c].b) {
                    int x = N[c].a;
                    if (N[x].fl & SEEN) continue;
                    N[x].fl |= FOLD;
                    if (cnt[x] == 1 && N[x].blk == b) fold1(x, n);
                }
                if ((N[c].op == N_SET || N[c].op == N_FSET) && !(N[c].fl & SEEN)) {
                    N[c].fl |= FOLD;
                    if (cnt[c] == 1 && N[c].blk == b) fold1(c, n);
                } else if (i->op == N_BR && N[c].op == N_OFLAG) {
                    overflowBranch(b);
                    prev = N[n].prev;
                }
            }
            if (N[n].op == N_OFLAG && !(N[n].fl & FOLD) && N[n].prev != N[n].a) { /* right after its sum */
                int s = N[n].a;
                unlinkN(n);
                insert(n, N[s].blk, N[s].next);
                continue;
            }
            if (!(N[n].fl & FOLD)) fold1(n, n);
        }
    }
}

/* ── Registers ──────────────────────────────────────────────────────────────────────────────────────────── */
/* R11 and X5 are the code writer's own: no value lives there. */

/* The instructions, numbered in the order of the code. Instruction i reads at 2i and writes at 2i + 1; a block runs from
 * twice its first number to twice the next block's. Number 0 is the function's entry, where the parameters arrive. */
TLS i32 *inst, *idxOf, *bFrom, *bTo;
TLS int nInst, cInst, cIdx, cBF, cBT;
enum { STRONG = 1, LATE = 2, DEF = 4 }; /* a use: in a register only; still needed while the result is written */
TLS struct Use {
    i32 val, pos, blk;
    i32 fl;
} *U, *raw;
TLS int nU, cU, nRaw, cRaw;
TLS struct Range {
    i32 from, to;
} *R;
TLS int nR, cR;
TLS struct Hint {
    i32 next, pos, reg, val, there; /* at pos, register reg, or the one of value val at there */
    float f;
} *H;
TLS int nH, cH;
/* A web: a value, or phis and values that go to them, in one place as long as no split says otherwise. */
TLS struct Web {
    i32 node, r0, nr, u0, nu, hints, pieces, slot; /* slot: its place in the frame, once known */
    i32 p0, np; /* its pieces in order, in sorted */
    float defs, moves; /* how often a register of it would be stored where it is made; where it leaves the register */
    bool fp, stack, atDef; /* some piece is in the frame; it is stored where it is made */
} *W;
TLS int nW, cW;
TLS struct Piece {
    i32 web, from, to, r0, r1, u0, u1, next;
    float weight, uses, top;
    i16 reg;
    u8 stage, dead;
} *P;
TLS int nP, cP;

static int webOf(int n) { return N[find(n)].seen; }
static bool lateDef(int op) {
    return op == N_CALL || op == N_RES2 || (!abi.arm && (op == N_DIV || op == N_REM || op == N_MULH));
}
static int defPos(int n) {
    Node *i = &N[n];
    if (i->op == N_PARAM) return 1;
    if (i->op == N_PHI) return bFrom[i->blk];
    return 2 * idxOf[i->op == N_RES2 ? i->a : n] + (lateDef(i->op) ? 2 : 1);
}
TLS int atInst, atBlk;
static void uses1(int o, int fl) {
    if (o < 0 || constant(o)) return;
    Node *i = &N[o];
    if (i->fl & FOLD) {
        switch (i->op) {
        case N_LD:
            uses1(i->a, STRONG | fl);
            uses1(i->b, STRONG | fl);
            return;
        case N_OFLAG: return;
        case N_SET:
        case N_AND:
        case N_OR:
        case N_FSET:
        case N_MUL: /* this and the shifts: on ARM64 */
        case N_SHL:
        case N_SHR:
        case N_SAR:
            if (i->fl & FLAGS) return;
            uses1(i->a, fl);
            uses1(i->b, fl);
            return;
        default: die("a node done with another", 0);
        }
    }
    if (abi.arm) fl &= ~LATE; /* the result has its own register in every instruction */
    GROW(raw, nRaw, cRaw);
    raw[nRaw].val = o;
    raw[nRaw].pos = 2 * atInst;
    raw[nRaw].blk = atBlk;
    raw[nRaw++].fl = fl;
}
static void hint(int n, int pos, int reg, int other, int there) {
    if (constant(n) || (other >= 0 && constant(other)) || (N[n].fl & FOLD) || (other >= 0 && (N[other].fl & FOLD))) return;
    GROW(H, nH, cH);
    H[nH].pos = pos;
    H[nH].reg = reg;
    H[nH].val = other;
    H[nH].there = there;
    H[nH].f = freq[atBlk];
    H[nH].next = n; /* chained by web once these are known */
    nH++;
}
static void both(int n, int a) { /* the result n would do well where the operand a was */
    if (a < 0) return;
    int p = defPos(n);
    hint(n, p, -1, a, 2 * atInst);
    hint(a, 2 * atInst, -1, n, p);
}
static void usesOf(int n) {
    Node *i = &N[n];
    switch (i->op) {
    case N_ADD:
    case N_AND:
    case N_OR:
    case N_XOR:
    case N_MUL:
    case N_OADD:
    case N_OMUL:
    case N_FADD:
    case N_FMUL:
        uses1(i->a, 0);
        uses1(i->b, i->b >= 0 && !constant(i->b) && (N[i->b].fl & FOLD) ? LATE : 0);
        both(n, i->a);
        both(n, i->b);
        break;
    case N_SUB:
    case N_OSUB:
    case N_FSUB:
    case N_FDIV:
    case N_SHL:
    case N_SHR:
    case N_SAR:
        uses1(i->a, 0);
        uses1(i->b, i->b == i->a ? 0 : LATE);
        both(n, i->a);
        break;
    case N_ADDR:
        uses1(i->a, STRONG);
        uses1(i->b, STRONG);
        both(n, i->a);
        break;
    case N_LD:
        uses1(i->a, STRONG);
        uses1(i->b, STRONG);
        break;
    case N_ST:
        uses1(i->a, STRONG);
        uses1(i->b, STRONG);
        if (!constant(i->c) && (N[i->c].fl & FOLD)) uses1(N[i->c].b, 0);
        else uses1(i->c, 0);
        break;
    case N_ZERO: uses1(i->a, STRONG); break;
    case N_SEL:
        uses1(i->a, 0);
        uses1(i->c, 0);
        uses1(i->b, LATE);
        both(n, i->c);
        break;
    case N_CALL:
        uses1(i->a, 0);
        struct Args args = {0};
        for (int k = 0; k < i->k; k++) {
            int o = A[i->b + k], to = nextArg(&args, N[o].t == T_DBL);
            uses1(o, 0);
            if (to < HOME) hint(o, 2 * atInst, to, -1, 0);
        }
        if (i->t != T_VOID) hint(n, 2 * atInst + 2, i->t == T_DBL ? X0 : RAX, -1, 0);
        break;
    case N_DIV:
    case N_REM:
    case N_MULH:
        uses1(i->a, 0);
        uses1(i->b, 0);
        if (abi.arm) break;
        if (i->op != N_MULH || !isC(i->b)) hint(i->a, 2 * atInst, RAX, -1, 0);
        hint(n, 2 * atInst + 2, i->op == N_DIV ? RAX : RDX, -1, 0);
        break;
    case N_RET:
        uses1(i->a, 0);
        uses1(i->b, 0);
        if (i->a >= 0) hint(i->a, 2 * atInst, N[i->a].t == T_DBL ? X0 : RAX, -1, 0);
        if (i->b >= 0) hint(i->b, 2 * atInst, RDX, -1, 0);
        break;
    case N_NOT:
    case N_ZX:
    case N_SX:
    case N_FNEG:
        uses1(i->a, 0);
        both(n, i->a);
        break;
    case N_IMM:
    case N_JMP:
    case N_OFLAG: break;
    default: /* N_SET, N_FSET, N_I2D, N_BITSD, N_BITSI, N_BR */
        uses1(i->a, 0);
        if (i->op != N_BR) uses1(i->b, 0);
    }
}
static bool isValue(int n) {
    Node *i = &N[n];
    return cnt[n] > 0 && !(i->fl & FOLD) && i->t != T_VOID && (i->op < N_ST || i->op == N_CALL || i->op == N_RES2);
}
static int newWeb(int n) {
    GROW(W, nW, cW);
    memset(&W[nW], 0, sizeof *W);
    W[nW].node = n;
    W[nW].hints = W[nW].pieces = -1;
    W[nW].slot = -1;
    W[nW].fp = N[n].t == T_DBL;
    N[n].seen = nW;
    N[n].to = n;
    return nW++;
}
TLS i32 *inS, *outS, *markS, *endS;
TLS int cInS, cOutS, cMarkS, cEndS;
TLS i32 *where; /* the blocks a value lives in */
TLS int nWhere, cWhere;
TLS u64 *placesOf; /* zeros between two uses */
TLS int cPlacesOf;
static void liveOut(int b, int w, int db) {
    if (outS[b] == w) return;
    outS[b] = w;
    if (markS[b] != w) {
        markS[b] = w;
        GROW(where, nWhere, cWhere);
        where[nWhere++] = b;
    }
    if (b != db && inS[b] != w) {
        inS[b] = w;
        GROW(todo, nTodo, cTodo);
        todo[nTodo++] = b;
    }
}
/* The numbers, the uses, and where each value lives. */
TLS i32 *phiUse, *phiAt; /* the ends of blocks where a phi takes a value: by value, to phiAt[web] */
TLS int cPhiUse, cPhiAt;
static void lives(void) {
    ROOM(inst, nN + 1, cInst);
    ROOM(idxOf, nN, cIdx);
    ROOM(bFrom, nB, cBF);
    ROOM(bTo, nB, cBT);
    ROOM(placesOf, nLay / 64 + 1, cPlacesOf);
    memset(placesOf, 0, (size_t)(nLay / 64 + 1) * 8);
    nRaw = nH = nW = nR = nU = nP = 0;
    int k = 1, phis = 0;
    for (int o = 0; o < nLay; o++) {
        int b = lay[o];
        bFrom[b] = o ? 2 * k : 0;
        for (int n = B[b].phis; n >= 0; n = N[n].next)
            if (cnt[n] > 0) {
                newWeb(n);
                phis += N[n].y;
            }
        for (int n = B[b].first; n >= 0; n = N[n].next) {
            if (isValue(n)) newWeb(n);
            else N[n].seen = -1;
            if ((N[n].fl & FOLD) || N[n].op == N_PARAM) continue;
            if (N[n].op == N_RES2) continue;
            idxOf[n] = k;
            inst[k++] = n;
        }
        bTo[b] = 2 * k;
    }
    nInst = k;
    ROOM(phiAt, nW + 1, cPhiAt);
    ROOM(phiUse, phis + 1, cPhiUse);
    memset(phiAt, 0, (size_t)(nW + 1) * 4);
    for (int o = 0; o < nLay; o++) {
        int b = atBlk = lay[o];
        for (int n = B[b].phis; n >= 0; n = N[n].next)
            if (cnt[n] > 0)
                for (int j = 0; j < N[n].y; j++) {
                    int x = PA[N[n].x + j].val;
                    if (!constant(x)) phiAt[N[x].seen + 1]++;
                }
        for (int n = B[b].first; n >= 0; n = N[n].next) {
            if ((N[n].fl & FOLD) || N[n].op == N_RES2) {
                if (N[n].op == N_RES2 && N[n].seen >= 0) hint(n, defPos(n), RDX, -1, 0);
                continue;
            }
            if (N[n].op == N_PARAM) {
                if (N[n].seen >= 0 && N[n].x < HOME) hint(n, 1, N[n].x, -1, 0);
                continue;
            }
            atInst = idxOf[n];
            usesOf(n);
        }
    }
    for (int w = 0; w < nW; w++) phiAt[w + 1] += phiAt[w]; /* where each one's begin; once filled, where they end */
    for (int o = 0; o < nLay; o++)
        for (int n = B[lay[o]].phis; n >= 0; n = N[n].next)
            if (cnt[n] > 0)
                for (int j = 0; j < N[n].y; j++) {
                    int x = PA[N[n].x + j].val;
                    if (!constant(x)) phiUse[phiAt[N[x].seen]++] = PA[N[n].x + j].blk;
                }
    ROOM(U, nRaw + nW, cU);
    for (int w = 0; w < nW; w++) W[w].nu = 1;
    for (int j = 0; j < nRaw; j++) W[N[raw[j].val].seen].nu++;
    for (int w = 0; w < nW; w++) {
        W[w].u0 = nU;
        nU += W[w].nu;
        int n = W[w].node;
        struct Use *u = &U[W[w].u0];
        u->val = n;
        u->pos = defPos(n);
        u->blk = N[n].blk;
        u->fl = DEF;
        W[w].nu = 1;
    }
    for (int j = 0; j < nRaw; j++) {
        struct Web *w = &W[N[raw[j].val].seen];
        U[w->u0 + w->nu++] = raw[j];
    }
    ROOM(inS, nB, cInS);
    ROOM(outS, nB, cOutS);
    ROOM(markS, nB, cMarkS);
    ROOM(endS, nB, cEndS);
    for (int b = 0; b < nB; b++) inS[b] = outS[b] = markS[b] = -1;
    for (int w = 0; w < nW; w++) {
        int n = W[w].node, db = N[n].blk, d = U[W[w].u0].pos;
        nWhere = nTodo = 0;
        for (int j = 1; j < W[w].nu; j++) {
            struct Use *u = &U[W[w].u0 + j];
            int b = u->blk, end = u->pos + (u->fl & LATE ? 2 : 1);
            if (markS[b] != w) {
                markS[b] = w;
                endS[b] = 0;
                GROW(where, nWhere, cWhere);
                where[nWhere++] = b;
            }
            if (end > endS[b]) endS[b] = end;
            if (b != db && inS[b] != w) {
                inS[b] = w;
                GROW(todo, nTodo, cTodo);
                todo[nTodo++] = b;
            }
        }
        for (int j = w ? phiAt[w - 1] : 0; j < phiAt[w]; j++) liveOut(phiUse[j], w, db);
        while (nTodo) {
            int b = todo[--nTodo];
            for (int q = 0; q < B[b].np; q++) liveOut(Pr[B[b].p0 + q], w, db);
        }
        W[w].r0 = nR;
        if (nWhere > 1) {
            if (nWhere < 12) {
                for (int x = 1; x < nWhere; x++)
                    for (int y = x; y > 0 && B[where[y]].rpo < B[where[y - 1]].rpo; y--) {
                        int t = where[y];
                        where[y] = where[y - 1];
                        where[y - 1] = t;
                    }
            } else { /* as bits, by their places */
                int lowest = nLay >> 6, highest = 0, at = 0;
                for (int x = 0; x < nWhere; x++) {
                    int o = B[where[x]].rpo;
                    placesOf[o >> 6] |= 1ull << (o & 63);
                    if (o >> 6 < lowest) lowest = o >> 6;
                    if (o >> 6 > highest) highest = o >> 6;
                }
                for (int x = lowest; x <= highest; x++) {
                    for (u64 m = placesOf[x]; m; m &= m - 1) where[at++] = lay[x << 6 | __builtin_ctzll(m)];
                    placesOf[x] = 0;
                }
            }
        }
        for (int j = 0; j < nWhere; j++) {
            int b = where[j], from = b == db ? d : bFrom[b], to = outS[b] == w ? bTo[b] : endS[b];
            if (to <= from) to = from + 1;
            if (nR > W[w].r0 && R[nR - 1].to == from) R[nR - 1].to = to;
            else {
                GROW(R, nR, cR);
                R[nR].from = from;
                R[nR++].to = to;
            }
        }
        W[w].nr = nR - W[w].r0;
    }
}
static bool overlap(struct Range *a, int na, struct Range *b, int nb) {
    for (int i = 0, j = 0; i < na && j < nb;) {
        if (a[i].to <= b[j].from) i++;
        else if (b[j].to <= a[i].from) j++;
        else return true;
    }
    return false;
}
/* Makes one web of two that never live at the same time. */
static void merge(int x, int y) {
    struct Web *a = &W[x], *b = &W[y];
    ROOM(R, nR + a->nr + b->nr, cR);
    ROOM(U, nU + a->nu + b->nu, cU);
    int r0 = nR, u0 = nU;
    for (int i = 0, j = 0; i < a->nr || j < b->nr;) {
        struct Range r = j == b->nr || (i < a->nr && R[a->r0 + i].from < R[b->r0 + j].from) ? R[a->r0 + i++] : R[b->r0 + j++];
        if (nR > r0 && R[nR - 1].to == r.from) R[nR - 1].to = r.to;
        else R[nR++] = r;
    }
    for (int i = 0, j = 0; i < a->nu || j < b->nu;)
        U[nU++] = j == b->nu || (i < a->nu && U[a->u0 + i].pos <= U[b->u0 + j].pos) ? U[a->u0 + i++] : U[b->u0 + j++];
    a->r0 = r0;
    a->nr = nR - r0;
    a->u0 = u0;
    a->nu = nU - u0;
    b->nr = b->nu = 0;
    N[b->node].to = a->node;
}
static void joinPhis(void) {
    int deepest = OFF(32) ? -9 : 0;
    for (int l = 0; l < nL; l++)
        if (L[l].depth > deepest) deepest = L[l].depth;
    if (deepest > 6) deepest = 6;
    for (int d = deepest; d >= -1; d--)
        for (int o = 0; o < nLay; o++) {
            int b = lay[o], depth = B[b].cold ? -1 : B[b].loop < 0 ? 0 : L[B[b].loop].depth;
            if (depth > 6) depth = 6;
            if (depth != d) continue;
            for (int n = B[b].phis; n >= 0; n = N[n].next) {
                if (cnt[n] <= 0) continue;
                for (int j = 0; j < N[n].y; j++) {
                    int v = PA[N[n].x + j].val;
                    if (constant(v)) continue;
                    int x = webOf(n), y = webOf(v);
                    if (x == y || W[x].fp != W[y].fp || !W[y].nr || !W[x].nr) continue;
                    if (overlap(&R[W[x].r0], W[x].nr, &R[W[y].r0], W[y].nr)) {
                        atBlk = PA[N[n].x + j].blk;
                        hint(n, bFrom[b], -1, v, bTo[atBlk] - 1);
                        hint(v, bTo[atBlk] - 1, -1, n, bFrom[b]);
                        continue;
                    }
                    if (N[W[y].node].op == N_PARAM && N[W[y].node].x >= HOME) merge(y, x); /* its place is the caller's */
                    else merge(x, y);
                }
            }
        }
    for (int h = 0; h < nH; h++) {
        int w = N[H[h].next].seen < 0 ? -1 : webOf(H[h].next);
        if (w < 0) continue;
        H[h].next = W[w].hints;
        W[w].hints = h;
    }
}

/* The registers' use over the positions: a bit each; and by stretches of positions, the pieces there. */
#define STRETCH 9
TLS u64 *occ, (*fixd)[3]; /* occ: abi.regs a word */
TLS int cOcc, cFixd;
TLS i32 *own;
TLS int cOwn;
TLS struct Link {
    i32 piece, next;
} *links;
TLS int nLink, cLink, freeLink;
TLS u64 savedUsed; /* the registers the function must give back as they were, once used */
static u32 savedIn(int base) { return (u32)(savedUsed >> base & 0xffff) | (u32)(savedUsed >> (32 + base) & 0xffff) << 16; }
TLS i32 *heap;
TLS int nHeap, cHeap;
static bool before_(int x, int y) { /* which piece is placed first */
    if (P[x].top != P[y].top) return P[x].top > P[y].top;
    int sx = P[x].to - P[x].from, sy = P[y].to - P[y].from;
    return sx != sy ? sx > sy : x < y;
}
static void queue(int p) {
    GROW(heap, nHeap, cHeap);
    int i = nHeap++;
    while (i && before_(p, heap[(i - 1) / 2])) {
        heap[i] = heap[(i - 1) / 2];
        i = (i - 1) / 2;
    }
    heap[i] = p;
}
static int unqueue(void) {
    int r = heap[0], p = heap[--nHeap], i = 0;
    for (;;) {
        int c = 2 * i + 1;
        if (c >= nHeap) break;
        if (c + 1 < nHeap && before_(heap[c + 1], heap[c])) c++;
        if (!before_(heap[c], p)) break;
        heap[i] = heap[c];
        i = c;
    }
    heap[i] = p;
    return r;
}
/* The piece of web w between two positions; -1 when it does not live there. */
static int piece(int w, int from, int to, int stage) {
    struct Web *b = &W[w];
    int lo = 0, hi = b->nr;
    struct Range *r = &R[b->r0];
    while (lo < hi) { /* the first range that ends after from */
        int m = (lo + hi) / 2;
        if (r[m].to > from) hi = m;
        else lo = m + 1;
    }
    int r0 = lo;
    hi = b->nr;
    while (lo < hi) { /* the first one that starts at or after to */
        int m = (lo + hi) / 2;
        if (r[m].from >= to) hi = m;
        else lo = m + 1;
    }
    if (r0 >= lo) return -1;
    GROW(P, nP, cP);
    struct Piece *p = &P[nP];
    memset(p, 0, sizeof *p);
    p->web = w;
    p->r0 = b->r0 + r0;
    p->r1 = b->r0 + lo;
    p->from = r[r0].from > from ? r[r0].from : from;
    p->to = r[lo - 1].to < to ? r[lo - 1].to : to;
    p->reg = -1;
    p->stage = (u8)stage;
    struct Use *u = &U[b->u0];
    lo = 0;
    hi = b->nu;
    while (lo < hi) {
        int m = (lo + hi) / 2;
        if (u[m].pos >= from) hi = m;
        else lo = m + 1;
    }
    p->u0 = b->u0 + lo;
    while (lo < b->nu && u[lo].pos < to) {
        if (!(u[lo].fl & DEF) || N[u[lo].val].op != N_PHI) {
            float f = freq[u[lo].blk];
            p->uses += f;
            if (f > p->top) p->top = f;
        }
        lo++;
    }
    p->u1 = b->u0 + lo;
    int size = 0;
    for (int k = p->r0; k < p->r1; k++) size += R[k].to - R[k].from;
    if (R[p->r0].from < p->from) size -= p->from - R[p->r0].from;
    if (R[p->r1 - 1].to > p->to) size -= R[p->r1 - 1].to - p->to;
    p->weight = stage == 4 ? 1e30f : p->uses / ((float)size + 16);
    p->next = b->pieces;
    b->pieces = nP;
    return nP++;
}
static int blkOf(int pos) { return pos < 2 ? lay[0] : N[inst[pos >> 1]].blk; }
/* The registers of a class (from `base`) that something holds while piece p lives. */
static u32 conflicts16(struct Piece *p, int base) {
    u64 acc[16] = {0};
    const int stride = abi.regs;
    for (int k = p->r0; k < p->r1; k++) {
        int from = R[k].from > p->from ? R[k].from : p->from, to = (R[k].to < p->to ? R[k].to : p->to) - 1;
        int w0 = from >> 6, w1 = to >> 6;
        u64 m0 = ~0ull << (from & 63), m1 = ~0ull >> (63 - (to & 63));
        if (w0 == w1) {
            u64 *o = &occ[w0 * stride + base], m = m0 & m1;
            for (int r = 0; r < 16; r++) acc[r] |= o[r] & m;
        } else {
            u64 *o = &occ[w0 * stride + base];
            for (int r = 0; r < 16; r++) acc[r] |= o[r] & m0;
            for (int w = w0 + 1; w < w1; w++) {
                o = &occ[w * stride + base];
                for (int r = 0; r < 16; r++) acc[r] |= o[r];
            }
            o = &occ[w1 * stride + base];
            for (int r = 0; r < 16; r++) acc[r] |= o[r] & m1;
        }
    }
    u32 c = 0;
    for (int r = 0; r < 16; r++) c |= (u32)(acc[r] != 0) << r;
    return c;
}
static u32 conflicts(struct Piece *p, int base) { return conflicts16(p, base) | (abi.arm ? conflicts16(p, base + 32) << 16 : 0); }
/* The registers of the class an instruction takes for itself while p lives. */
static u32 taken(struct Piece *p, int base) {
    u64 acc[3] = {0};
    for (int k = p->r0; k < p->r1; k++) {
        int from = R[k].from > p->from ? R[k].from : p->from, to = (R[k].to < p->to ? R[k].to : p->to) - 1;
        for (int w = from >> 6; w <= to >> 6; w++) {
            u64 m = ~0ull;
            if (w == from >> 6) m &= ~0ull << (from & 63);
            if (w == to >> 6) m &= ~0ull >> (63 - (to & 63));
            for (int c = 0; c < 3; c++) acc[c] |= fixd[w][c] & m;
        }
    }
    u32 c = 0;
    if (acc[0]) c |= base ? CALLER_X : CALLER_G;
    if (acc[1] && !base) c |= 1u << RAX | 1u << RDX;
    if (acc[2] && !base) c |= 1u << RCX;
    return c;
}
static void mark(struct Piece *p, int reg, bool on) {
    for (int k = p->r0; k < p->r1; k++) {
        int from = R[k].from > p->from ? R[k].from : p->from, to = (R[k].to < p->to ? R[k].to : p->to) - 1;
        for (int w = from >> 6; w <= to >> 6; w++) {
            u64 m = ~0ull;
            if (w == from >> 6) m &= ~0ull << (from & 63);
            if (w == to >> 6) m &= ~0ull >> (63 - (to & 63));
            if (on) occ[w * abi.regs + reg] |= m;
            else occ[w * abi.regs + reg] &= ~m;
        }
    }
}
static bool meet(struct Piece *p, struct Piece *q) {
    int from = p->from > q->from ? p->from : q->from, to = p->to < q->to ? p->to : q->to;
    if (from >= to) return false;
    int i = p->r0, j = q->r0;
    while (i < p->r1 && j < q->r1) {
        int f = R[i].from > R[j].from ? R[i].from : R[j].from, t = R[i].to < R[j].to ? R[i].to : R[j].to;
        if (f < from) f = from;
        if (t > to) t = to;
        if (f < t) return true;
        if (R[i].from >= to || R[j].from >= to) return false;
        if (R[i].to < R[j].to) i++;
        else j++;
    }
    return false;
}
static void hold(int k, int reg) {
    struct Piece *p = &P[k];
    p->reg = (i16)reg;
    mark(p, reg, true);
    if ((REAL(reg) ? CALLEE_X : CALLEE_G) >> bitOf(reg) & 1) savedUsed |= 1ull << reg;
    int last = -1;
    for (int r = p->r0; r < p->r1; r++) {
        int from = R[r].from > p->from ? R[r].from : p->from, to = (R[r].to < p->to ? R[r].to : p->to) - 1;
        for (int s = from >> STRETCH; s <= to >> STRETCH; s++) {
            if (s <= last) continue;
            last = s;
            int l = freeLink;
            if (l >= 0) freeLink = links[l].next;
            else {
                GROW(links, nLink, cLink);
                l = nLink++;
            }
            links[l].piece = k;
            links[l].next = own[s * abi.regs + reg];
            own[s * abi.regs + reg] = l;
        }
    }
}
static void letGo(int k) {
    struct Piece *p = &P[k];
    int reg = p->reg;
    mark(p, reg, false);
    for (int s = p->from >> STRETCH; s <= (p->to - 1) >> STRETCH; s++)
        for (i32 *l = &own[s * abi.regs + reg]; *l >= 0; l = &links[*l].next)
            if (links[*l].piece == k) {
                int x = *l;
                *l = links[x].next;
                links[x].next = freeLink;
                freeLink = x;
                break;
            }
    p->reg = -1;
}
/* Where web w is at a position, as far as it is known: a register or -1. */
static int regAt(int w, int pos) {
    for (int k = W[w].pieces; k >= 0; k = P[k].next)
        if (P[k].from <= pos && pos < P[k].to) return P[k].reg;
    return -1;
}
TLS int frontEnd; /* where the code after the prologue starts, 0 when there is none before it */
static bool assign(int k) {
    struct Piece *p = &P[k];
    if (OFF(256) && p->stage < 4) return false;
    struct Web *w = &W[p->web];
    int base = w->fp ? 16 : 0;
    u32 all = w->fp ? CALLER_X | CALLEE_X : CALLER_G | CALLEE_G, free_ = all & ~conflicts(p, base);
    if (p->from < 2 * nInst && coldFrom < nLay && p->from >= bFrom[lay[coldFrom]] && p->stage < 4) {
        /* In the cold blocks: where it is in the others, or in the frame between its uses. */
        u32 same_ = 0;
        bool hot = false;
        for (int q = w->pieces; q >= 0; q = P[q].next)
            if (P[q].from < bFrom[lay[coldFrom]]) {
                hot = true;
                if (P[q].reg >= 0) same_ |= 1u << bitOf(P[q].reg);
            }
        if (hot) free_ &= same_;
    }
    if (p->to <= frontEnd) free_ &= base ? CALLER_X : CALLER_G;
    if (!free_) return false;
    u32 fresh = (w->fp ? CALLEE_X : CALLEE_G) & ~savedIn(base);
    if (p->uses < (w->fp ? 3 : 2)) free_ &= ~fresh; /* not worth saving a register for */
    if (free_ & ~fresh) free_ &= ~fresh;
    else if (free_ && p->from < 2 * nInst && coldFrom < nLay) { /* free but for the cold blocks: better cut there */
        int c = bFrom[lay[coldFrom]];
        if (p->from < c && p->to > c) return false;
    }
    if (!free_) return false;
    float score[32] = {0};
    bool any = false;
    for (int h = w->hints; h >= 0; h = H[h].next) {
        if (H[h].pos < p->from || H[h].pos >= p->to + 1) continue;
        int r = H[h].reg;
        if (H[h].val >= 0) {
            if (N[H[h].val].seen < 0) continue;
            int x = webOf(H[h].val);
            if (x == p->web) continue;
            r = regAt(x, H[h].there);
        }
        if (r < 0 || REAL(r) != base) continue;
        score[bitOf(r)] += H[h].f;
        any = true;
    }
    if (w->pieces != k || P[k].next >= 0) { /* the other pieces of the web: no move from one to the other */
        float f = freq[blkOf(p->from)];
        for (int q = w->pieces; q >= 0; q = P[q].next)
            if (P[q].reg >= 0) {
                score[bitOf(P[q].reg)] += f;
                any = true;
            }
    }
    const u8 *o = w->fp ? abi.orderX : abi.orderG;
    int best = -1, m = w->fp ? abi.nOrderX : abi.nOrderG;
    for (int j = 0; j < m; j++) {
        int r = o[j];
        if (!(free_ >> r & 1)) continue;
        if (best < 0 || score[r] > score[best]) best = r;
        if (!any) break;
    }
    hold(k, regOf(base, best));
    return true;
}
static bool evict(int k) {
    struct Piece *p = &P[k];
    if (OFF(256) && p->stage < 4) return false;
    int base = W[p->web].fp ? 16 : 0;
    u32 can = (base ? CALLER_X | CALLEE_X : CALLER_G | CALLEE_G) & ~taken(p, base);
    if (p->stage < 4 && p->uses < 2) can &= ~(base ? CALLEE_X : CALLEE_G) | savedIn(base);
    if (p->to <= frontEnd) can &= base ? CALLER_X : CALLER_G;
    int best = -1;
    float least = p->weight;
    for (int r = 0; r < abi.regs / 2; r++) {
        if (!(can >> r & 1)) continue;
        float most = 0;
        for (int s = p->from >> STRETCH; s <= (p->to - 1) >> STRETCH && most < least; s++)
            for (int l = own[s * abi.regs + regOf(base, r)]; l >= 0; l = links[l].next) {
                struct Piece *q = &P[links[l].piece];
                if (q->weight > most && meet(p, q)) {
                    most = q->weight;
                    if (most >= least) break;
                }
            }
        if (most < least) {
            least = most;
            best = r;
        }
    }
    if (best < 0) return false;
    best = regOf(base, best);
    for (int s = p->from >> STRETCH; s <= (p->to - 1) >> STRETCH; s++)
        for (int l = own[s * abi.regs + best], next; l >= 0; l = next) {
            next = links[l].next;
            int q = links[l].piece;
            if (!meet(p, &P[q])) continue;
            letGo(q);
            queue(q);
            next = own[s * abi.regs + best]; /* the list has changed */
        }
    hold(k, best);
    return true;
}
static void retire(int k) { /* the piece k has been cut into others */
    P[k].dead = true;
    i32 *l = &W[P[k].web].pieces;
    while (*l != k) l = &P[*l].next;
    *l = P[k].next;
}
static void cut(int w, int from, int to, int stage) {
    if (from >= to) return;
    int p = piece(w, from, to, stage);
    if (p >= 0) queue(p);
}
TLS i32 *spanFrom, *spanTo; /* where the hot blocks of a loop are */
TLS int cSpanF, cSpanT;
static bool usedIn(struct Piece *p, int from, int to) {
    int lo = p->u0, hi = p->u1;
    while (lo < hi) {
        int m = (lo + hi) / 2;
        if (U[m].pos >= from) hi = m;
        else lo = m + 1;
    }
    return lo < p->u1 && U[lo].pos < to;
}
/* The frame holds piece p, except around the uses that want a register; per block first, then per instruction. */
static void split(int k) {
    struct Piece p = P[k];
    int w = p.web;
    if (p.stage < 1) {
        /* Around the loops it only goes through. */
        int at = p.from;
        bool any = false;
        for (;;) {
            int best = -1;
            for (int l = nL - 1; l >= 0; l--)
                if (spanFrom[l] >= at && spanTo[l] <= p.to && spanFrom[l] < spanTo[l] &&
                    (best < 0 || spanFrom[l] < spanFrom[best] ||
                     (spanFrom[l] == spanFrom[best] && spanTo[l] > spanTo[best])) &&
                    (spanFrom[l] > p.from || spanTo[l] < p.to) && !usedIn(&p, spanFrom[l], spanTo[l]))
                    best = l;
            if (best < 0) break;
            if (!any) retire(k);
            any = true;
            cut(w, at, spanFrom[best], 1);
            cut(w, spanFrom[best], spanTo[best], 0);
            at = spanTo[best];
        }
        if (any) {
            cut(w, at, p.to, 1);
            return;
        }
    }
    if (p.stage < 2) {
        /* The loop it is most used in, apart from the rest. */
        int hot = -1;
        for (int u = p.u0; u < p.u1; u++)
            if (hot < 0 || freq[U[u].blk] > freq[hot]) hot = U[u].blk;
        int l = B[hot].loop, best = -1;
        for (; l >= 0; l = L[l].parent)
            if (spanFrom[l] < spanTo[l] && (p.from < spanFrom[l] || p.to > spanTo[l]) && spanFrom[l] < p.to &&
                spanTo[l] > p.from)
                best = l;
        if (best >= 0) {
            retire(k);
            cut(w, p.from, spanFrom[best] < p.to ? spanFrom[best] : p.to, 0);
            cut(w, spanFrom[best] > p.from ? spanFrom[best] : p.from, spanTo[best] < p.to ? spanTo[best] : p.to, 0);
            cut(w, spanTo[best] > p.from ? spanTo[best] : p.from, p.to, 0);
            return;
        }
    }
    retire(k);
    int at = p.from;
    bool perBlock = p.stage < 3 && p.from < (coldFrom < nLay ? bFrom[lay[coldFrom]] : 2 * nInst + 2);
    for (int u = p.u0; u < p.u1;) {
        int first = u, need_ = 0, many = 0;
        if (perBlock) {
            int b = U[u].blk;
            while (u < p.u1 && U[u].blk == b) {
                if (!(U[u].fl & DEF) || N[U[u].val].op != N_PHI) many++;
                need_ |= U[u++].fl & STRONG;
            }
        } else {
            int i = U[u].pos >> 1;
            while (u < p.u1 && U[u].pos >> 1 == i) need_ |= U[u++].fl & STRONG;
        }
        if (!need_ && many < 2) continue;
        int from = U[first].pos, to = (U[u - 1].pos & ~1) + 2;
        if (!(U[first].fl & DEF)) from &= ~1;
        if (from < at) from = at;
        if (to > p.to) to = p.to;
        if (from > at) piece(w, at, from, 5);
        cut(w, from, to, perBlock ? 3 : 4);
        at = to;
    }
    if (at < p.to) piece(w, at, p.to, 5);
}
static void registers(void) {
    int words = (2 * nInst + 2) / 64 + 1, stretches = ((2 * nInst + 2) >> STRETCH) + 1;
    ROOM(occ, words * abi.regs, cOcc);
    ROOM(fixd, words, cFixd);
    ROOM(own, stretches * abi.regs, cOwn);
    memset(occ, 0, (size_t)(words * abi.regs) * sizeof *occ);
    memset(fixd, 0, (size_t)words * sizeof *fixd);
    memset(own, 255, (size_t)(stretches * abi.regs) * 4);
    nLink = nHeap = 0;
    freeLink = -1;
    savedUsed = 0;
    for (int i = 1; i < nInst; i++) {
        Node *n = &N[inst[i]];
        int c = n->op == N_CALL ? 0 : n->op == N_DIV || n->op == N_REM || n->op == N_MULH ? 1
                : (n->op == N_SHL || n->op == N_SHR || n->op == N_SAR) && !isC(n->b)      ? 2
                                                                                          : -1;
        if (c == 0 || (c > 0 && !abi.arm)) fixd[i >> 5][c] |= 2ull << (2 * i & 63);
    }
    for (int w = 0; w < words; w++) {
        u64 c = fixd[w][0], d = c | fixd[w][1];
        if (!d && !fixd[w][2]) continue;
        u64 *o = &occ[w * abi.regs];
        for (int r = 0; r < abi.regs / 2; r++) {
            if (CALLER_G >> r & 1) o[regOf(0, r)] = c;
            if (CALLER_X >> r & 1) o[regOf(X0, r)] = c;
        }
        o[RAX] = o[RDX] = d;
        o[RCX] = c | fixd[w][2];
    }
    ROOM(spanFrom, nL, cSpanF);
    ROOM(spanTo, nL, cSpanT);
    for (int l = 0; l < nL; l++) {
        spanFrom[l] = INT32_MAX;
        spanTo[l] = 0;
    }
    for (int o = 0; o < coldFrom; o++)
        for (int l = B[lay[o]].loop; l >= 0; l = L[l].parent) {
            if (bFrom[lay[o]] < spanFrom[l]) spanFrom[l] = bFrom[lay[o]];
            spanTo[l] = bTo[lay[o]];
        }
    int cold = coldFrom < nLay ? bFrom[lay[coldFrom]] : INT32_MAX;
    frontEnd = nFront ? bFrom[lay[nFront]] : 0;
    for (int w = 0; w < nW; w++)
        if (W[w].nr) {
            cut(w, 0, frontEnd, 0);
            cut(w, frontEnd, INT32_MAX, 0);
        }
    i64 steps = 0;
    while (nHeap) {
        int k = unqueue();
        if (++steps > 400ll * nW + 10000) die("registers", 0);
        if (assign(k)) continue;
        struct Piece *p = &P[k];
        if (p->stage < 4 && p->from < cold && p->to > cold) {
            int w = p->web, from = p->from, to = p->to, stage = p->stage;
            retire(k);
            cut(w, from, cold, stage);
            cut(w, cold, to, stage);
            continue;
        }
        if (p->u0 == p->u1) continue; /* to the frame */
        if (p->from >= cold && p->stage < 4) {
            split(k);
            continue;
        }
        if (evict(k)) continue;
        if (p->stage >= 4) die("too few registers", 0);
        split(k);
    }
}

/* ── Places and moves ───────────────────────────────────────────────────────────────────────────────────── */
/* A place: a register (0 to 63), the frame's word of a web (FRAMED + the web), or a constant (-2 - its node). */
#define FRAMED 64
#define NOWHERE (-1)
TLS i32 *sorted;
TLS int cSorted;
TLS struct Move {
    i32 to, from, next, pos;
} *Mo;
TLS int nMo, cMo;
TLS i32 *atEnd, *atStart, *onWay; /* the moves of an edge: at the end of its first block, at the start of its second, */
TLS int cAtEnd, cAtStart, cOnWay; /* or on the way (2 * block + 1 for its second way) */
TLS i32 *within; /* the moves between two instructions of a block, by position */
TLS int nWithin, cWithin;

static struct Piece *pieceAt(int w, int pos) {
    if (!W[w].np) return 0;
    int lo = W[w].p0, hi = lo + W[w].np;
    while (hi - lo > 1) {
        int m = (lo + hi) / 2;
        if (P[sorted[m]].from <= pos) lo = m;
        else hi = m;
    }
    struct Piece *p = &P[sorted[lo]];
    return p->from <= pos && pos < p->to ? p : 0;
}
static int placeOf(struct Piece *p) { return p->reg >= 0 ? p->reg : FRAMED + p->web; }
static int place1(int n, int pos) {
    if (constant(n)) return -2 - n;
    if (N[n].seen < 0) return NOWHERE;
    struct Piece *p = pieceAt(webOf(n), pos);
    return p ? placeOf(p) : NOWHERE;
}
static int placeUsed(int n, int pos) {
    int p = place1(n, pos);
    if (p == NOWHERE) die("a value lost", 0);
    return p;
}
static bool isHome(int w) { return N[W[w].node].op == N_PARAM && N[W[w].node].x >= HOME; }
static struct Use *defAt1(int w, int pos) { /* what is written into web w at a position */
    int lo = W[w].u0, hi = lo + W[w].nu, end = hi;
    while (lo < hi) {
        int m = (lo + hi) / 2;
        if (U[m].pos >= pos) hi = m;
        else lo = m + 1;
    }
    for (; lo < end && U[lo].pos == pos; lo++)
        if (U[lo].fl & DEF) return &U[lo];
    return 0;
}
/* A piece that only holds what the frame holds: loaded where it starts, not written. */
static bool copyOnly(int k) {
    struct Piece *p = &P[sorted[k]];
    int w = p->web;
    if (k == W[w].p0) return false;
    struct Piece *q = &P[sorted[k - 1]];
    if (q->reg >= 0 || q->to != p->from) return false;
    int b = blkOf(p->from);
    if (bFrom[b] == p->from || p->to > bTo[b]) return false;
    for (int u = p->u0; u < p->u1; u++)
        if (U[u].fl & DEF) return false;
    return true;
}
static void addMove(i32 *list, int to, int from) {
    if (to == from) return;
    GROW(Mo, nMo, cMo);
    Mo[nMo].to = to;
    Mo[nMo].from = from;
    Mo[nMo].next = *list;
    *list = nMo++;
}
static i32 *edgeList(int p, int b) {
    Node *t = &N[termOf(p)];
    if (t->op == N_JMP) return &atEnd[p];
    if (B[b].np == 1) return &atStart[b];
    return &onWay[2 * p + (t->x != b)];
}
/* What the web w does from place `from` to place `to`, some piece of it being in the frame; `clean`: the register is a
 * copy of the frame's word. First counted, then done. */
static void passes(int w, i32 *list, struct Piece *p, struct Piece *q, bool clean, float f, bool count) {
    int from = placeOf(p), to = placeOf(q);
    if (from == to) return;
    if (to >= FRAMED) {
        if (clean) return;
        if (count) W[w].moves += f;
        else if (!W[w].atDef) addMove(list, to, from);
    } else if (!count) addMove(list, to, from);
}
static void moveAll(bool count) {
    for (int w = 0; w < nW; w++) {
        if (W[w].np < 2) continue;
        for (int k = W[w].p0 + 1; k < W[w].p0 + W[w].np; k++) {
            struct Piece *p = &P[sorted[k - 1]], *q = &P[sorted[k]];
            int x = q->from;
            if (p->to != x || (x & 1)) continue;
            int b = blkOf(x);
            if (bFrom[b] == x || defAt1(w, x)) continue;
            i32 list = -1;
            passes(w, &list, p, q, p->reg >= 0 && copyOnly(k - 1), freq[b], count);
            if (list >= 0) {
                Mo[list].pos = x;
                GROW(within, nWithin, cWithin);
                within[nWithin++] = list;
            }
        }
        for (int r = W[w].r0; r < W[w].r0 + W[w].nr; r++) {
            int b = blkOf(R[r].from);
            struct Piece *q = 0;
            for (int o = bFrom[b] == R[r].from ? B[b].rpo : B[b].rpo + 1; o < nLay && bFrom[lay[o]] < R[r].to; o++) {
                b = lay[o];
                if (!o) continue;
                if (!q || bFrom[b] >= q->to) q = pieceAt(w, bFrom[b]);
                bool written = false, looked = false;
                for (int j = 0; j < B[b].np; j++) {
                    int a = Pr[B[b].p0 + j], x = bTo[a] - 1;
                    if (q && q->from <= x && x < q->to) continue; /* the same piece on both sides */
                    if (!looked) written = defAt1(w, bFrom[b]), looked = true;
                    if (written) break;
                    struct Piece *p = pieceAt(w, x);
                    if (!p || !q) die("a value lost between two blocks", 0);
                    if (p == q) continue;
                    int k = W[w].p0;
                    bool clean = false;
                    if (p->reg >= 0 && q->reg < 0) {
                        while (&P[sorted[k]] != p) k++;
                        clean = copyOnly(k);
                    }
                    passes(w, edgeList(a, b), p, q, clean, freq[a] < freq[b] ? freq[a] : freq[b], count);
                }
            }
        }
    }
    for (int o = 0; o < nLay; o++) {
        int b = lay[o];
        for (int n = B[b].phis; n >= 0; n = N[n].next) {
            if (cnt[n] <= 0 || N[n].seen < 0) continue;
            int w = webOf(n);
            struct Piece *q = pieceAt(w, bFrom[b]);
            if (!q) continue; /* it goes nowhere */
            for (int j = 0; j < N[n].y; j++) {
                int v = PA[N[n].x + j].val, a = PA[N[n].x + j].blk;
                float f = freq[a] < freq[b] ? freq[a] : freq[b];
                if (!constant(v) && webOf(v) == w) {
                    struct Piece *p = pieceAt(w, bTo[a] - 1);
                    if (!p) die("a phi's value lost", 0);
                    passes(w, edgeList(a, b), p, q, false, f, count);
                    continue;
                }
                if (count) {
                    if (q->reg >= 0) W[w].defs += f;
                    continue;
                }
                int from = placeUsed(v, bTo[a] - 1);
                addMove(edgeList(a, b), placeOf(q), from);
                if (q->reg >= 0 && W[w].atDef && W[w].stack) addMove(edgeList(a, b), FRAMED + w, from);
            }
        }
    }
}
static int byWithin(const void *a, const void *b) {
    int x = Mo[*(const i32 *)a].pos, y = Mo[*(const i32 *)b].pos;
    return x < y ? -1 : x > y;
}
TLS u64 **slotOcc;
TLS int nSlotG, cSlotG, nSlot;
static void places(void) {
    ROOM(sorted, nP + 1, cSorted);
    int at = 0;
    for (int w = 0; w < nW; w++) {
        int n = 0;
        W[w].p0 = at;
        for (int k = W[w].pieces; k >= 0; k = P[k].next) {
            int j = at + n++;
            for (; j > at && P[sorted[j - 1]].from > P[k].from; j--) sorted[j] = sorted[j - 1];
            sorted[j] = k;
            if (P[k].reg < 0) W[w].stack = true;
        }
        W[w].np = n;
        at += n;
    }
    ROOM(atEnd, nB, cAtEnd);
    ROOM(atStart, nB, cAtStart);
    ROOM(onWay, 2 * nB, cOnWay);
    memset(atEnd, 255, (size_t)nB * 4);
    memset(atStart, 255, (size_t)nB * 4);
    memset(onWay, 255, (size_t)nB * 8);
    nMo = nWithin = 0;
    for (int w = 0; w < nW; w++) {
        if (!W[w].stack) continue;
        for (int u = W[w].u0; u < W[w].u0 + W[w].nu; u++) {
            if (!(U[u].fl & DEF) || N[U[u].val].op == N_PHI) continue;
            if (N[U[u].val].op == N_PARAM && isHome(w)) continue;
            struct Piece *p = pieceAt(w, U[u].pos);
            if (p && p->reg >= 0) W[w].defs += freq[U[u].blk];
        }
    }
    moveAll(true);
    for (int w = 0; w < nW; w++) /* what is made before the prologue has no place in the frame yet */
        W[w].atDef = W[w].defs <= W[w].moves && !(W[w].nu && U[W[w].u0].pos < frontEnd && !isHome(w));
    moveAll(false);
    qsort(within, (size_t)nWithin, 4, byWithin);
    /* The frame's words: two webs that never live together can share one. */
    int words = (2 * nInst + 2) / 64 + 1;
    nSlotG = nSlot = 0;
    u64 *keep = occ;
    for (int w = 0; w < nW; w++) {
        if (!W[w].stack || isHome(w) || !W[w].nr) continue;
        struct Piece all = {0};
        all.r0 = W[w].r0;
        all.r1 = all.r0 + W[w].nr;
        all.from = R[all.r0].from;
        all.to = R[all.r1 - 1].to;
        for (int g = 0; W[w].slot < 0; g++) {
            if (g == 16 || OFF(64)) {
                W[w].slot = nSlot++;
                break;
            }
            if (g == nSlotG) {
                int old = cSlotG;
                GROW(slotOcc, nSlotG, cSlotG);
                for (int k = old; k < cSlotG; k++) slotOcc[k] = 0;
                slotOcc[g] = mem(slotOcc[g], (size_t)(words * abi.regs) * 8);
                memset(slotOcc[g], 0, (size_t)(words * abi.regs) * 8);
                nSlotG++;
            }
            occ = slotOcc[g];
            for (int half = 0; half < abi.regs && W[w].slot < 0; half += 16) {
                u32 c = conflicts16(&all, half);
                if (c == 0xffff) continue;
                int s = 0;
                while (c >> s & 1) s++;
                mark(&all, half + s, true);
                W[w].slot = g * abi.regs + half + s;
            }
        }
        if (W[w].slot >= nSlot) nSlot = W[w].slot + 1;
    }
    occ = keep;
}

/* ── x86-64 ─────────────────────────────────────────────────────────────────────────────────────────────── */
/* A function's code is written here without its jumps, which are put in once their sizes are known. */
TLS Sec code;
typedef struct {
    int base, idx, scale, sym;
    i64 disp;
} Mem; /* sym: NOSYM, a symbol, or -a section */
#define NOSYM INT32_MIN
static void b1(int v) {
    room(&code, 16);
    code.b[code.n++] = (u8)v;
}
static void b4(i64 v) {
    i32 x = (i32)v;
    put(&code, &x, 4);
}
static void rex(int w, int r, int x, int b, bool force) {
    int v = 0x40 | w << 3 | (r >> 3) << 2 | (x >> 3) << 1 | b >> 3;
    if (v != 0x40 || force) b1(v);
}
static void opc(int op) {
    if (op > 0xffff) b1(op >> 16);
    if (op > 0xff) b1(op >> 8 & 255);
    b1(op & 255);
}
/* Registers of either sort by their numbers; w: the width in bytes; prefix: 0x66, 0xF2, 0xF3 or 0. */
static void rrp(int prefix, int op, int w, int r, int m) {
    r &= 15;
    m &= 15;
    if (prefix) b1(prefix);
    rex(w == 8, r, 0, m, w == 1 && (r >= 4 || m >= 4));
    opc(op);
    b1(0xC0 | (r & 7) << 3 | (m & 7));
}
static void rr(int op, int w, int r, int m) { rrp(0, op, w, r, m); }
/* `tail`: the bytes of immediate that follow, which a RIP displacement counts from. */
static void rm(int prefix, int op, int w, int r, Mem m, int tail_) {
    r &= 15;
    if (prefix) b1(prefix);
    rex(w == 8, r, m.idx >= 0 ? m.idx : 0, m.base >= 0 ? m.base : 0, w == 1 && r >= 4);
    opc(op);
    r = (r & 7) << 3;
    if (m.sym != NOSYM) {
        b1(r | 5);
        rel(&code, code.n, m.sym, 4);
        b4(m.disp - tail_);
        return;
    }
    if (m.disp != (i32)m.disp) die("displacement", 0);
    if (m.base < 0) { /* the index alone */
        int sc = m.scale == 8 ? 3 : m.scale == 4 ? 2 : m.scale == 2 ? 1 : 0;
        b1(r | 4);
        b1(sc << 6 | (m.idx & 7) << 3 | 5);
        b4(m.disp);
        return;
    }
    int mod = m.disp == 0 && (m.base & 7) != RBP ? 0 : m.disp == (int8_t)m.disp ? 0x40 : 0x80;
    if (m.idx >= 0 || (m.base & 7) == RSP) {
        int sc = m.scale == 8 ? 3 : m.scale == 4 ? 2 : m.scale == 2 ? 1 : 0;
        b1(mod | r | 4);
        b1(sc << 6 | (m.idx >= 0 ? m.idx & 7 : 4) << 3 | (m.base & 7));
    } else b1(mod | r | (m.base & 7));
    if (mod == 0x40) b1((int)m.disp);
    else if (mod == 0x80) b4(m.disp);
}
static Mem at(int base, i64 d) {
    Mem m = {base, -1, 1, NOSYM, d};
    return m;
}
TLS bool flagsUsed; /* the instruction being written reads the flags an earlier one left */
TLS int flagsOf; /* the node whose value the flags compare with 0, or -1 */
static void begins(void);
static void forget(void);
static void notAlike(void);
TLS int tailFrom; /* the first start of this block that its end can share: see endsLike */
TLS struct { /* ARM64: the last sum or `and`, when no flags were set since: it can set them itself */
    int n;
    u32 at;
} lastSum;
/* ARM64: the last access to memory, when it is the last instruction: the next one can join it. */
TLS struct {
    u32 end; /* where the code ended after it; 0: none */
    bool load, fp;
    int size, t, n;
    i64 k;
} lastAccess;
static void armConst(int d, int n);
static void armCopy(int d, int s);
static void armConstTo(Mem m, int n);
static int armTest(int n, bool jump);
static bool armWrite(int n);
static void armEpilogue(void);
static int armCall(int o);
static void armCalls(int symbol, int target);
static const u8 armOf[64];
static void memory(bool load, int size, bool fp, int t, Mem m);
static void movRI(int r, i64 v) {
    begins();
    if (!v && !flagsUsed) {
        rr(0x31, 4, r, r);
        flagsOf = -1;
    } else if ((u64)v >> 32 == 0) {
        rex(0, 0, 0, r, false);
        b1(0xB8 | (r & 7));
        b4((i64)(i32)v);
    } else if (v == (i32)v) {
        rr(0xC7, 8, 0, r);
        b4(v);
    } else {
        rex(1, 0, 0, r, false);
        b1(0xB8 | (r & 7));
        put(&code, &v, 8);
    }
}
static void movRR(int d, int s) {
    if (d == s) return;
    if (abi.arm) {
        armCopy(d, s);
        return;
    }
    begins();
    if (REAL(d)) rr(0x0F28, 4, d, s);
    else rr(0x89, 8, s, d);
}
static void loadR(int d, Mem m) {
    if (abi.arm) {
        memory(true, 8, REAL(d), armOf[d], m);
        return;
    }
    begins();
    if (REAL(d)) rm(0xF2, 0x0F10, 4, d, m, 0);
    else rm(0, 0x8B, 8, d, m, 0);
}
static void storeR(Mem m, int s) {
    if (abi.arm) {
        memory(false, 8, REAL(s), armOf[s], m);
        return;
    }
    begins();
    if (REAL(s)) rm(0xF2, 0x0F11, 4, s, m, 0);
    else rm(0, 0x89, 8, s, m, 0);
}
/* The doubles written so far in .rdata, by their bits. */
TLS struct Dbl {
    i64 bits;
    u32 off;
} *Db;
TLS int nDb, cDb;
TLS i64 signAt; /* the 16 bytes that change a double's sign; -1: not there yet */
static Mem inData(u32 off) {
    Mem m = {-1, -1, 1, -RDATA, off};
    return m;
}
static Mem dblAt(i64 bits) {
    for (int k = nDb - 1; k >= 0 && k > nDb - 200; k--)
        if (Db[k].bits == bits) return inData(Db[k].off);
    alignSec(&sec[RDATA], 8, 0);
    GROW(Db, nDb, cDb);
    Db[nDb].bits = bits;
    Db[nDb++].off = sec[RDATA].n;
    put(&sec[RDATA], &bits, 8);
    return inData(Db[nDb - 1].off);
}
TLS int frame, slotsAt, homesAt; /* the frame's size, its words, the caller's words for the parameters: from RSP */
static Mem slotOf(int w) { return isHome(w) ? at(RSP, homesAt + 8 * (N[W[w].node].x - HOME)) : at(RSP, slotsAt + 8 * W[w].slot); }
/* The constant n in register d. */
static void constIn(int d, int n) {
    if (abi.arm) {
        armConst(d, n);
        return;
    }
    Node *i = &N[n];
    if (i->op == N_CONST) movRI(d, i->k);
    else if (i->op == N_DCONST) {
        if (!REAL(d)) movRI(d, i->k);
        else if (!i->k) rr(0x0F57, 4, d, d);
        else loadR(d, dblAt(i->k));
    } else if (i->op == N_SYM) {
        Mem m = {-1, -1, 1, i->x, i->k};
        rm(0, 0x8D, 8, d, m, 0);
    } else if (!(F[i->x].off + i->k)) rr(0x89, 8, RSP, d);
    else rm(0, 0x8D, 8, d, at(RSP, F[i->x].off + i->k), 0);
}
static void constTo(Mem m, int n) {
    if (abi.arm) {
        armConstTo(m, n);
        return;
    }
    begins();
    Node *i = &N[n];
    if (i->op == N_SYM || i->op == N_FRAME) {
        constIn(R11, n);
        storeR(m, R11);
    } else if (i->k == (i32)i->k) {
        rm(0, 0xC7, 8, 0, m, 4);
        b4(i->k);
    } else {
        rm(0, 0xC7, 4, 0, m, 4);
        b4((i64)(i32)i->k);
        m.disp += 4;
        rm(0, 0xC7, 4, 0, m, 4);
        b4(i->k >> 32);
    }
}
static void into(int d, int place) {
    if (place <= -2) constIn(d, -2 - place);
    else if (place >= FRAMED) loadR(d, slotOf(place - FRAMED));
    else movRR(d, place);
}
/* Moves that happen together. */
TLS struct Mv {
    i32 to, from;
} *mv;
TLS int nMv, cMv;
static void addMv(int to, int from) {
    if (to == from || to == NOWHERE) return;
    GROW(mv, nMv, cMv);
    mv[nMv].to = to;
    mv[nMv++].from = from;
}
static void moveOne(int to, int from, bool busyG) {
    if (to < FRAMED) into(to, from);
    else if (from <= -2) constTo(slotOf(to - FRAMED), -2 - from);
    else if (from < FRAMED) storeR(slotOf(to - FRAMED), from);
    else { /* from word to word, by the register that no cycle uses */
        int t = busyG ? X5 : R11;
        loadR(t, slotOf(from - FRAMED));
        storeR(slotOf(to - FRAMED), t);
    }
}
static bool samePlace1(int x, int y) {
    if (x == y) return true;
    if (x < FRAMED || y < FRAMED) return false;
    x -= FRAMED;
    y -= FRAMED;
    return isHome(x) == isHome(y) && (isHome(x) ? N[W[x].node].x == N[W[y].node].x : W[x].slot == W[y].slot);
}
static void moves(void) {
    bool busy = false;
    int left = 0;
    for (int k = 0; k < nMv; k++) /* the constants, which wait for no one, at the end */
        if (mv[k].from > -2 && !samePlace1(mv[k].from, mv[k].to)) left++;
    while (left) {
        bool any = false;
        for (int k = 0; k < nMv; k++) {
            if (mv[k].to == NOWHERE || mv[k].from <= -2) continue;
            if (samePlace1(mv[k].to, mv[k].from)) {
                mv[k].to = NOWHERE;
                continue;
            }
            bool wait = false;
            for (int j = 0; j < nMv && !wait; j++)
                wait = j != k && mv[j].to != NOWHERE && samePlace1(mv[j].from, mv[k].to);
            if (wait) continue;
            moveOne(mv[k].to, mv[k].from, busy);
            if (mv[k].from == R11) {
                busy = false;
                for (int j = 0; j < nMv; j++) busy |= j != k && mv[j].to != NOWHERE && mv[j].from == R11;
            }
            mv[k].to = NOWHERE;
            left--;
            any = true;
        }
        if (any || !left) continue;
        /* Only cycles are left: what one of them writes over is kept aside. */
        int k = 0;
        while (mv[k].to == NOWHERE || mv[k].from <= -2) k++;
        int d = mv[k].to, t = d < FRAMED && REAL(d) ? X5 : R11;
        into(t, d);
        busy = t == R11;
        for (int j = 0; j < nMv; j++)
            if (mv[j].to != NOWHERE && samePlace1(mv[j].from, d)) mv[j].from = t;
    }
    for (int k = 0; k < nMv; k++)
        if (mv[k].to != NOWHERE && mv[k].from <= -2) moveOne(mv[k].to, mv[k].from, false);
    nMv = 0;
}
static void moveList(int list) {
    for (int k = list; k >= 0; k = Mo[k].next) addMv(Mo[k].to, Mo[k].from);
    moves();
}

/* The jumps, and where the code is to be aligned. */
TLS struct Item {
    u32 at;
    i32 cc, to; /* cc: -1 always, -2 an alignment */
    bool big;
    u8 dead; /* left out: 1, to what follows it; 2, never reached */
} *It;
TLS int nIt, cIt;
TLS struct Label {
    i32 at, items;
} *La;
TLS int cLa;
static void setLabel(int l) {
    La[l].at = (i32)code.n;
    La[l].items = nIt;
    flagsOf = -1;
    forget();
}
static void jumpTo(int cc, int l) {
    lastAccess.end = 0;
    GROW(It, nIt, cIt);
    It[nIt].at = code.n;
    It[nIt].cc = cc;
    It[nIt].big = false;
    It[nIt++].to = l;
}

/* Where the machine's instructions of the block being written start; and how the blocks end that go to one place: of
 * two ends alike, the second, when it is cold, is a jump to the first. */
TLS u32 *starts;
TLS int nStart, cStart;
TLS struct Tail {
    u32 end;
    i32 first, last; /* its starts */
    i32 items, nr, nr0, next;
} *Ta;
TLS int nTa, cTa;
TLS i32 *tailsTo;
TLS int cTailsTo, nTailLabel;
static void begins(void) {
    if (nStart > tailFrom && starts[nStart - 1] >= code.n) return;
    GROW(starts, nStart, cStart);
    starts[nStart++] = code.n;
}
static bool endsLike(int to, bool merge) { /* false: a jump elsewhere took its place */
    notAlike();
    int nr0 = code.nr;
    while (nr0 && code.r[nr0 - 1].at >= (nStart > tailFrom ? starts[tailFrom] : code.n)) nr0--;
    int best = -1, bestStart = -1;
    u32 bestAt = 0;
    int tries = 0;
    for (int k = tailsTo[to]; merge && k >= 0 && tries < 12; k = Ta[k].next, tries++) {
        struct Tail *t = &Ta[k];
        if (t->first == t->last || tailFrom == nStart) continue;
        u32 most = code.n - starts[tailFrom], len = 0;
        if (most > t->end - starts[t->first]) most = t->end - starts[t->first];
        while (len < most && code.b[code.n - 1 - len] == code.b[t->end - 1 - len]) len++;
        for (int r = 0; r < code.nr - nr0 || r < t->nr - t->nr0; r++) { /* what they refer to */
            struct Rel *x = r < code.nr - nr0 ? &code.r[code.nr - 1 - r] : 0, *y = r < t->nr - t->nr0 ? &code.r[t->nr - 1 - r] : 0;
            u32 dx = x ? code.n - x->at : 0, dy = y ? t->end - y->at : 0;
            if (x && y && dx == dy && x->sym == y->sym && x->type == y->type && x->add == y->add) continue;
            u32 at_ = !x ? dy : !y ? dx : dx < dy ? dx : dy;
            if (at_ - 4 < len) len = at_ - 4;
            break;
        }
        int j = t->last - 1;
        for (int s = nStart - 1; s >= tailFrom && code.n - starts[s] <= len; s--) {
            u32 d = code.n - starts[s];
            while (j >= t->first && t->end - starts[j] < d) j--;
            if (j < t->first) break;
            if (t->end - starts[j] == d && d >= 7 && (best < 0 || d > code.n - starts[bestStart])) {
                best = k;
                bestStart = s;
                bestAt = starts[j];
            }
        }
    }
    if (best >= 0) {
        int l = 4 * nB + nTailLabel++;
        La[l].at = (i32)bestAt;
        La[l].items = Ta[best].items;
        code.n = starts[bestStart];
        while (code.nr && code.r[code.nr - 1].at >= code.n) code.nr--;
        nStart = bestStart;
        jumpTo(-1, l);
        return false;
    }
    GROW(Ta, nTa, cTa);
    struct Tail t = {code.n, tailFrom, nStart, nIt, code.nr, nr0, tailsTo[to]};
    Ta[nTa] = t;
    tailsTo[to] = nTa++;
    return true;
}

/* ── One instruction ────────────────────────────────────────────────────────────────────────────────────── */
TLS int here2; /* twice the number of the instruction being written */
typedef struct {
    int k, r; /* k: 0 register r, 1 memory m, 2 the number v */
    Mem m;
    i64 v;
} Src;
static Mem memOf(Node *i) {
    Mem m = {RSP, -1, 1, NOSYM, i->k};
    Node *a = &N[i->a];
    if (a->op == N_FRAME) m.disp += F[a->x].off + a->k;
    else if (a->op == N_SYM) {
        m.base = -1;
        m.sym = a->x;
        m.disp += a->k;
    } else {
        m.base = placeUsed(i->a, here2);
        if (REAL(m.base)) die("an address out of a register", 0);
    }
    if (i->op != N_ZERO && i->b >= 0) {
        m.idx = placeUsed(i->b, here2);
        m.scale = i->y;
        if (REAL(m.idx) || m.sym != NOSYM) die("an index out of a register", 0);
    }
    return m;
}
static Src src(int o) {
    Src s = {0};
    Node *i = &N[o];
    if (i->op == N_CONST) {
        s.k = 2;
        s.v = i->k;
    } else if (i->op == N_DCONST) {
        s.k = 1;
        s.m = dblAt(i->k);
    } else if (constant(o)) {
        constIn(R11, o);
        s.r = R11;
    } else if (i->fl & FOLD) {
        s.k = 1;
        s.m = memOf(i);
    } else {
        int p = placeUsed(o, here2);
        if (p < FRAMED) s.r = p;
        else {
            s.k = 1;
            s.m = slotOf(p - FRAMED);
        }
    }
    return s;
}
/* Where the result of n goes: its register, or the code writer's own when the frame has it. */
static int dest(int n) {
    int p = place1(n, defPos(n));
    return p >= 0 && p < FRAMED ? p : N[n].t == T_DBL ? X5 : R11;
}
static void result(int n, int d) {
    int p = place1(n, defPos(n));
    if (p == NOWHERE) return;
    if (p >= FRAMED) storeR(slotOf(p - FRAMED), d);
    else {
        movRR(p, d);
        int w = webOf(n);
        if (W[w].stack && W[w].atDef) storeR(slotOf(w), p);
    }
}
static void put1(int d, Src s, int w) { /* the value into register d */
    if (s.k == 2) movRI(d, s.v);
    else if (s.k == 1) {
        if (REAL(d)) loadR(d, s.m);
        else rm(0, 0x8B, w, d, s.m, 0);
    } else movRR(d, s.r);
}
/* op d, s: the arithmetic group's operation `op` (0 add, 1 or, 4 and, 5 sub, 6 xor, 7 cmp). */
static void alu(int op, int w, int d, Src s) {
    if (s.k == 0) rr(op << 3 | 1, w, s.r, d);
    else if (s.k == 1) rm(0, op << 3 | 3, w, d, s.m, 0);
    else if (s.v == (int8_t)s.v) {
        rr(0x83, w, op, d);
        b1((int)s.v);
    } else {
        rr(0x81, w, op, d);
        b4(s.v);
    }
}
static void aluM(int op, int w, Mem m, Src s) { /* op m, s */
    if (s.k == 0) {
        if (w == 1) rm(0, op << 3, 1, s.r, m, 0);
        else rm(0, op << 3 | 1, w, s.r, m, 0);
    } else if (w == 1) {
        rm(0, 0x80, 1, op, m, 1);
        b1((int)s.v);
    } else if (s.v == (int8_t)s.v) {
        rm(0, 0x83, w, op, m, 1);
        b1((int)s.v);
    } else {
        rm(0, 0x81, w, op, m, 4);
        b4(s.v);
    }
}
static int groupOf(int op) { return op == N_ADD ? 0 : op == N_OR ? 1 : op == N_AND ? 4 : op == N_SUB ? 5 : 6; }
static Src inReg(Src s, int w) {
    if (s.k == 0) return s;
    put1(R11, s, w);
    Src r = {0, R11, s.m, 0};
    return r;
}
static Src srcR(int o) { /* src, a number in a register */
    Src s = src(o);
    return s.k == 2 ? inReg(s, 8) : s;
}
enum { CC_OEQ = 16, CC_UNE };
/* Leaves the test n (a node of an i1) in the flags: the condition that says it holds. */
static int test(int n) {
    Node *i = &N[n];
    if (abi.arm) return armTest(n, true);
    if (!(i->fl & FOLD)) {
        Src a = src(n);
        if (a.k == 2) a = inReg(a, 4);
        if (a.k == 0) {
            if (flagsOf != n) rr(0x85, 4, a.r, a.r);
        } else {
            Src z = {2, 0, a.m, 0};
            aluM(7, 4, a.m, z);
        }
        flagsOf = -1;
        return 5;
    }
    if (i->op == N_OFLAG) return 0;
    if (i->fl & FLAGS) return i->cc;
    if (i->op == N_FSET) {
        Src a = src(i->a), b = src(i->b);
        int r = a.r;
        if (a.k) loadR(r = X5, a.m);
        if (b.k == 1) rm(0x66, 0x0F2E, 4, r, b.m, 0);
        else rrp(0x66, 0x0F2E, 4, r, b.r);
        flagsOf = -1;
        switch (i->cc) {
        case F_UNO: return 10;
        case F_OEQ: return CC_OEQ;
        case F_ONE: return 5;
        case F_UNE: return CC_UNE;
        case F_OGT: return 7;
        case F_OGE: return 3;
        }
        die("a comparison", 0);
    }
    int w = sizeOf(i->y), a = i->a, b = i->b;
    if (N[a].fl & FOLD && N[a].op == N_AND) {
        Node *g = &N[a];
        int x = g->a;
        w = sizeOf(g->t);
        Src y = src(g->b), s;
        if (N[x].fl & FOLD) w = sizeOf(N[x].t);
        s = src(x);
        if (y.k == 1) {
            if (s.k == 1) die("a test of two words", 0);
            Src t = s;
            s = y;
            y = t;
        }
        if (y.k == 2) {
            for (int k = 8; s.k == 1 && s.m.sym == NOSYM && k < 8 * w; k += 8) /* a byte of it */
                if (y.v > 255 && !(y.v & ~(255ll << k))) {
                    s.m.disp += k / 8;
                    y.v >>= k;
                }
            if (y.v >= 0 && y.v < 256 && (s.k == 1 || y.v < 128 || s.r < 4)) w = 1;
            else if (y.v >= 0 && w == 8) w = 4;
            if (s.k == 1) rm(0, w == 1 ? 0xF6 : 0xF7, w, 0, s.m, w == 1 ? 1 : 4);
            else rr(w == 1 ? 0xF6 : 0xF7, w, 0, s.r);
            if (w == 1) b1((int)y.v);
            else b4(y.v);
        } else if (s.k == 1) rm(0, w == 1 ? 0x84 : 0x85, w, y.r, s.m, 0);
        else rr(w == 1 ? 0x84 : 0x85, w, y.r, s.r);
        flagsOf = -1;
        return i->cc;
    }
    if (isK(b, 0) && flagsOf == a && a >= 0 && flagsSay(a, i->cc) && w == sizeOf(N[a].t)) {
        flagsOf = -1;
        return i->cc;
    }
    if (constant(b) && !isC(b)) { /* an address */
        Src x = src(a);
        if (x.k == 2) die("a comparison of constants", 0);
        Src y = src(b);
        if (x.k == 1) aluM(7, w, x.m, y);
        else alu(7, w, x.r, y);
        flagsOf = -1;
        return i->cc;
    }
    Src x = src(a), y;
    if (constant(a)) {
        if (x.k) x = inReg(x, 8);
        y = src(b);
    } else {
        y = src(b);
        if (x.k == 1 && y.k == 1) x = inReg(x, w == 1 ? 4 : w);
    }
    if (y.k == 2 && x.k == 0) {
        if (w == 1) y.v = (int8_t)y.v;
        if (!y.v) rr(w == 1 ? 0x84 : 0x85, w, x.r, x.r);
        else if (w == 1) {
            rr(0x80, 1, 7, x.r);
            b1((int)y.v);
        } else {
            if (w == 4) y.v = (i32)y.v;
            alu(7, w, x.r, y);
        }
    } else if (x.k == 1) {
        if (w == 4 && y.k == 2) y.v = (i32)y.v;
        aluM(7, w, x.m, y);
    } else if (w == 1) {
        if (y.k == 1) rm(0, 0x3A, 1, x.r, y.m, 0);
        else rr(0x38, 1, y.r, x.r);
    } else alu(7, w, x.r, y);
    flagsOf = -1;
    return i->cc;
}
static void zeroBytes(Mem m, i64 k) {
    if (k > 8) rr(0x0F57, 4, X5, X5);
    for (; k >= 16; k -= 16, m.disp += 16) rm(0, 0x0F11, 4, X5, m, 0);
    if (k) {
        rm(0, 0xC7, 8, 0, m, 4);
        b4(0);
    }
}
TLS int nextWithin; /* the moves between instructions written so far */
/* The moves that take place right after instruction n, together with its results: those are written last, and may be
 * where a value that leaves was. */
static void after(void) {
    for (; nextWithin < nWithin && Mo[within[nextWithin]].pos == here2 + 2; nextWithin++)
        addMv(Mo[within[nextWithin]].to, Mo[within[nextWithin]].from);
    moves();
}
static void lateResult(int n, int r) {
    int p = place1(n, here2 + 2), w = webOf(n);
    if (p != NOWHERE) {
        addMv(p, r);
        if (p < FRAMED && W[w].stack && W[w].atDef) addMv(FRAMED + w, r);
    }
    after();
}
static void callOut(int n) {
    Node *i = &N[n];
    struct Args args = {0};
    for (int k = 0; k < i->k; k++) {
        int o = A[i->b + k], to = nextArg(&args, N[o].t == T_DBL), p = placeUsed(o, here2);
        if (to < HOME) continue;
        Mem m = at(RSP, 8 * (to - HOME));
        if (p <= -2) constTo(m, -2 - p);
        else if (p < FRAMED) storeR(m, p);
        else {
            loadR(R11, slotOf(p - FRAMED));
            storeR(m, R11);
        }
    }
    args = (struct Args){0};
    for (int k = 0; k < i->k; k++) {
        int o = A[i->b + k], to = nextArg(&args, N[o].t == T_DBL);
        if (to < HOME) addMv(to, placeUsed(o, here2));
    }
    int far_ = -1;
    if (i->x < 0) {
        far_ = placeUsed(i->a, here2);
        if (abi.arm) far_ = armCall(i->a);
        else if (far_ < 0 || far_ >= FRAMED || CALLER_G >> far_ & 1) {
            addMv(RAX, far_);
            far_ = RAX;
        }
    }
    moves();
    begins();
    if (abi.arm) armCalls(i->x, far_);
    else if (i->x >= 0) {
        b1(0xE8);
        rel(&code, code.n, i->x, 4);
        b4(0);
    } else rr(0xFF, 4, 2, far_);
    int hi = i->next;
    while (hi >= 0 && (N[hi].op != N_RES2 || N[hi].a != n)) hi = N[hi].op == N_RES2 || (N[hi].fl & FOLD) ? N[hi].next : -1;
    for (int half = 0; half < 2; half++) {
        int v = half ? hi : n;
        if (v < 0 || N[v].t == T_VOID) continue;
        int p = place1(v, here2 + 2), r = half ? RDX : N[v].t == T_DBL ? X0 : RAX;
        if (p == NOWHERE) continue;
        addMv(p, r);
        int w = webOf(v);
        if (p < FRAMED && W[w].stack && W[w].atDef) addMv(FRAMED + w, r);
    }
    after();
    flagsOf = -1;
}
TLS u8 saved[24];
TLS int nSaved, savedG, savedAt; /* saved: those pushed, then, from savedG, those kept in the frame at savedAt */
TLS bool inFront; /* the code being written comes before the prologue */
static void epilogue(void) {
    if (abi.arm) {
        armEpilogue();
        return;
    }
    if (inFront) {
        b1(0xC3);
        return;
    }
    for (int k = savedG; k < nSaved; k++) rm(0, 0x0F28, 4, saved[k], at(RSP, savedAt + 16 * (k - savedG)), 0);
    if (frame) {
        Src s = {2, 0, at(0, 0), frame};
        alu(0, 8, RSP, s);
    }
    for (int k = savedG - 1; k >= 0; k--) {
        rex(0, 0, 0, saved[k], false);
        b1(0x58 | (saved[k] & 7));
    }
    b1(0xC3);
}
TLS i32 *alias; /* where a jump to a block goes: past the blocks that only jump */
TLS int cAlias;
static void branch(int b, int next) {
    Node *t = &N[termOf(b)];
    int x = alias[t->x], y = alias[t->y], mx = onWay[2 * b], my = onWay[2 * b + 1], c = t->a;
    /* The parts of an `or`, of an `and`: a jump each, the last one as if it were alone. */
    bool parts = N[c].fl & FOLD && (N[c].op == N_OR || N[c].op == N_AND);
    for (; N[c].fl & FOLD && (N[c].op == N_OR || N[c].op == N_AND); c = N[c].b) {
        int cc = test(N[c].a);
        if (N[c].op == N_OR) jumpTo(cc, mx >= 0 ? nB + 2 * b : x);
        else jumpTo(cc ^ 1, my >= 0 ? nB + 2 * b + 1 : y);
    }
    int cc = test(c);
    if (mx >= 0 || my >= 0) {
        bool first = mx >= 0 && (my < 0 || freq[t->x] >= freq[t->y]);
        if ((mx < 0) != (my < 0) && B[first ? t->x : t->y].cold && !B[first ? t->y : t->x].cold) first = !first;
        /* `first`: the first way goes on here, with its moves; the other one jumps, to its moves if it has any. */
        int other = first ? (my >= 0 ? nB + 2 * b + 1 : y) : (mx >= 0 ? nB + 2 * b : x);
        if (cc == CC_OEQ || cc == CC_UNE) {
            if ((cc == CC_UNE) != first) {
                jumpTo(5, other);
                jumpTo(10, other);
            } else { /* the other way when equal: a jump over the jump */
                int over = nB + 2 * nB + b;
                jumpTo(5, over);
                jumpTo(11, other);
                setLabel(over);
            }
        } else jumpTo(first ? cc ^ 1 : cc, other);
        int m = first ? mx : my, to = first ? x : y;
        if (m >= 0) {
            if (parts) setLabel(nB + 2 * b + !first);
            moveList(m);
        }
        onWay[2 * b + !first] = -1;
        if (to != next) jumpTo(-1, to);
        return;
    }
    if (cc == CC_OEQ || cc == CC_UNE) {
        if (cc == CC_OEQ) {
            int z = x;
            x = y;
            y = z;
        }
        jumpTo(5, x);
        if (x == next) jumpTo(11, y);
        else {
            jumpTo(10, x);
            if (y != next) jumpTo(-1, y);
        }
        return;
    }
    if (x == next) jumpTo(cc ^ 1, y);
    else {
        jumpTo(cc, x);
        if (y != next) jumpTo(-1, y);
    }
}
static void write1(int n, int next) {
    Node *i = &N[n];
    if (abi.arm && armWrite(n)) return;
    begins();
    int op = i->op, d, w = i->t == T_I32 || i->t == T_I1 || i->t == T_I8 || i->t == T_I16 ? 4 : 8;
    switch (op) {
    case N_ADD:
    case N_SUB:
    case N_AND:
    case N_OR:
    case N_XOR: {
        d = dest(n);
        Src a = src(i->a), b = src(i->b);
        if (w == 4 && b.k == 2) b.v = (i32)b.v;
        if (op == N_SUB && a.k == 2 && !a.v && b.k != 2) { /* 0 - b */
            put1(d, b, w);
            rr(0xF7, w, 3, d);
            result(n, d);
            flagsOf = n;
            return;
        }
        if (op != N_SUB && b.k == 0 && b.r == d) {
            Src s = a;
            a = b;
            b = s;
        }
        if (op == N_ADD && a.k == 0 && a.r != d && b.k != 1) {
            Mem m = at(a.r, b.k ? b.v : 0);
            if (!b.k) m.idx = b.r, m.scale = 1;
            rm(0, 0x8D, w, d, m, 0);
            result(n, d);
            return;
        }
        put1(d, a, w);
        if (op == N_ADD && b.k == 2 && (b.v == 1 || b.v == -1)) rr(0xFF, w, b.v < 0, d);
        else alu(groupOf(op), w, d, b);
        flagsOf = -1;
        result(n, d);
        if (d != R11) flagsOf = n;
        return;
    }
    case N_OADD:
    case N_OSUB: {
        d = dest(n);
        Src a = src(i->a), b = src(i->b);
        if (op == N_OADD && b.k == 0 && b.r == d) {
            Src s = a;
            a = b;
            b = s;
        }
        put1(d, a, 8);
        if (b.k == 2 && (b.v == 1 || b.v == -1)) rr(0xFF, 8, (b.v < 0) != (op == N_OSUB), d);
        else alu(op == N_OADD ? 0 : 5, 8, d, b);
        flagsUsed = true;
        result(n, d);
        flagsOf = -1;
        return;
    }
    case N_MUL:
    case N_OMUL: {
        d = dest(n);
        Src a = src(i->a), b = src(i->b);
        if (a.k == 2 && b.k != 2) {
            Src s = a;
            a = b;
            b = s;
        }
        if (b.k == 2) {
            i64 v = w == 4 ? (i32)b.v : b.v;
            if (op == N_MUL && a.k == 0 && (v == 3 || v == 5 || v == 9)) {
                Mem m = at(a.r, 0);
                m.idx = a.r;
                m.scale = (int)v - 1;
                rm(0, 0x8D, w, d, m, 0);
                result(n, d);
                return;
            }
            if (a.k == 2) a = inReg(a, 8);
            bool short_ = v == (int8_t)v;
            if (a.k == 1) rm(0, short_ ? 0x6B : 0x69, w, d, a.m, short_ ? 1 : 4);
            else rr(short_ ? 0x6B : 0x69, w, d, a.r);
            if (short_) b1((int)v);
            else b4(v);
        } else {
            if (b.k == 0 && b.r == d) {
                Src s = a;
                a = b;
                b = s;
            }
            put1(d, a, w);
            if (b.k == 1) rm(0, 0x0FAF, w, d, b.m, 0);
            else if (b.k == 0) rr(0x0FAF, w, d, b.r);
            else die("a product of constants", 0);
        }
        flagsUsed = op == N_OMUL;
        result(n, d);
        flagsOf = -1;
        return;
    }
    case N_OFLAG: /* right after its sum */
        d = dest(n);
        rr(0x0F90, 1, 0, d);
        rr(0x0FB6, 1, d, d);
        result(n, d);
        return;
    case N_SHL:
    case N_SHR:
    case N_SAR: {
        d = dest(n);
        Src a = src(i->a), b = src(i->b);
        if (b.k == 2) {
            int s = (int)b.v & (w == 8 ? 63 : 31);
            if (op == N_SHL && s >= 1 && s <= 3 && a.k == 0 && a.r != d) {
                Mem m = at(s == 1 ? a.r : -1, 0);
                m.idx = a.r;
                m.scale = s == 1 ? 1 : 1 << s;
                rm(0, 0x8D, w, d, m, 0);
                result(n, d);
                return;
            }
            put1(d, a, w);
            if (op == N_SHL && s == 1) rr(0x01, w, d, d);
            else if (s) {
                rr(0xC1, w, op == N_SHL ? 4 : op == N_SHR ? 5 : 7, d);
                b1(s);
            }
        } else {
            put1(d, a, w);
            put1(RCX, b, 8);
            rr(0xD3, w, op == N_SHL ? 4 : op == N_SHR ? 5 : 7, d);
        }
        flagsOf = -1;
        result(n, d);
        return;
    }
    case N_MULH: {
        Src a = src(i->a), b = src(i->b);
        if (b.k == 0 && b.r == RAX) {
            Src s = a;
            a = b;
            b = s;
        }
        if (b.k == 2) { /* the constant in RAX, unless the other one is there */
            if (a.k == 0 && a.r == RAX) {
                movRI(R11, b.v);
                b.k = 0;
                b.r = R11;
            } else {
                movRI(RAX, b.v);
                b = a;
                a.k = 0;
                a.r = RAX;
                if (b.k == 2) { /* both are constants */
                    movRI(R11, b.v);
                    b.k = 0;
                    b.r = R11;
                }
            }
        }
        put1(RAX, a, 8);
        if (b.k == 1) rm(0, 0xF7, 8, 5, b.m, 0);
        else rr(0xF7, 8, 5, b.r);
        flagsOf = -1;
        lateResult(n, RDX);
        return;
    }
    case N_DIV:
    case N_REM: {
        if (w != 8) die("a division of 32 bits", 0);
        Src a = src(i->a), b = src(i->b);
        if (b.k == 2 || (b.k == 0 && (b.r == RAX || b.r == RDX))) {
            put1(R11, b, 8);
            b.k = 0;
            b.r = R11;
        }
        put1(RAX, a, 8);
        b1(0x48);
        b1(0x99);
        if (b.k == 1) rm(0, 0xF7, 8, 7, b.m, 0);
        else rr(0xF7, 8, 7, b.r);
        flagsOf = -1;
        lateResult(n, op == N_DIV ? RAX : RDX);
        return;
    }
    case N_IMM:
        d = dest(n);
        constIn(d, i->a);
        result(n, d);
        return;
    case N_ADDR:
        d = dest(n);
        rm(0, 0x8D, 8, d, memOf(i), 0);
        result(n, d);
        return;
    case N_ZX: {
        d = dest(n);
        Src a = srcR(i->a);
        int o = i->y <= T_I8 ? 0x0FB6 : 0x0FB7;
        if (i->y == T_I32) {
            if (a.k == 1) rm(0, 0x8B, 4, d, a.m, 0);
            else rr(0x89, 4, a.r, d);
        } else if (a.k == 1) rm(0, o, 4, d, a.m, 0);
        else rr(o, i->y <= T_I8 ? 1 : 4, d, a.r);
        result(n, d);
        return;
    }
    case N_SX: {
        d = dest(n);
        Src a = srcR(i->a);
        if (a.k == 1) rm(0, 0x63, 8, d, a.m, 0);
        else rr(0x63, 8, d, a.r);
        result(n, d);
        return;
    }
    case N_SET:
    case N_FSET: {
        d = dest(n);
        if (op == N_FSET && (i->cc == F_OEQ || i->cc == F_UNE)) {
            Src a = src(i->a), b = src(i->b);
            put1(X5, a, 8);
            if (b.k == 1) rm(0xF2, 0x0FC2, 4, X5, b.m, 1);
            else rrp(0xF2, 0x0FC2, 4, X5, b.r);
            b1(i->cc == F_OEQ ? 0 : 4);
            rrp(0x66, 0x0F7E, 4, X5, d);
            Src one = {2, 0, b.m, 1};
            alu(4, 4, d, one);
            flagsOf = -1;
            result(n, d);
            return;
        }
        i->fl |= FOLD;
        int cc = test(n);
        N[n].fl &= (u8)~FOLD;
        rr(0x0F90 | cc, 1, 0, d);
        rr(0x0FB6, 1, d, d);
        result(n, d);
        return;
    }
    case N_NOT: {
        d = dest(n);
        put1(d, src(i->a), 4);
        Src one = {2, 0, at(0, 0), 1};
        alu(6, 4, d, one);
        flagsOf = -1;
        result(n, d);
        return;
    }
    case N_SEL: {
        d = dest(n);
        int cc = test(i->a);
        flagsUsed = true;
        put1(d, src(i->c), 8);
        Src b = src(i->b);
        if (b.k == 1) rm(0, 0x0F40 | cc, w, d, b.m, 0);
        else rr(0x0F40 | cc, w, d, b.r);
        result(n, d);
        return;
    }
    case N_I2D: {
        d = dest(n);
        Src a = srcR(i->a);
        rr(0x0F57, 4, d, d);
        if (a.k == 1) rm(0xF2, 0x0F2A, 8, d, a.m, 0);
        else rrp(0xF2, 0x0F2A, 8, d, a.r);
        result(n, d);
        return;
    }
    case N_BITSD: {
        d = dest(n);
        Src a = srcR(i->a);
        if (a.k == 1) loadR(d, a.m);
        else rrp(0x66, 0x0F6E, 8, d, a.r);
        result(n, d);
        return;
    }
    case N_BITSI: {
        d = dest(n);
        Src a = src(i->a);
        if (a.k == 1) loadR(d, a.m);
        else rrp(0x66, 0x0F7E, 8, a.r, d);
        result(n, d);
        return;
    }
    case N_FADD:
    case N_FSUB:
    case N_FMUL:
    case N_FDIV: {
        d = dest(n);
        Src a = src(i->a), b = src(i->b);
        if ((op == N_FADD || op == N_FMUL) && b.k == 0 && b.r == d) {
            Src s = a;
            a = b;
            b = s;
        }
        put1(d, a, 8);
        int o = op == N_FADD ? 0x0F58 : op == N_FMUL ? 0x0F59 : op == N_FSUB ? 0x0F5C : 0x0F5E;
        if (b.k == 1) rm(0xF2, o, 4, d, b.m, 0);
        else rrp(0xF2, o, 4, d, b.r);
        result(n, d);
        return;
    }
    case N_FNEG:
        d = dest(n);
        put1(d, src(i->a), 8);
        if (i->cc == 1) {
            rrp(0xF2, 0x0F51, 4, d, d);
            result(n, d);
            return;
        }
        if (signAt < 0) {
            static const u64 bits[4] = {1ull << 63, 0, ~0ull >> 1, 0};
            alignSec(&sec[RDATA], 16, 0);
            signAt = sec[RDATA].n;
            put(&sec[RDATA], bits, 32);
        }
        if (i->cc) rm(0, 0x0F54, 4, d, inData((u32)signAt + 16), 0);
        else rm(0, 0x0F57, 4, d, inData((u32)signAt), 0);
        result(n, d);
        return;
    case N_LD: {
        d = dest(n);
        Mem m = memOf(i);
        if (REAL(d)) loadR(d, m);
        else if (i->t == T_I8) rm(0, 0x0FB6, 4, d, m, 0);
        else if (i->t == T_I16) rm(0, 0x0FB7, 4, d, m, 0);
        else rm(0, 0x8B, i->t == T_I32 ? 4 : 8, d, m, 0);
        result(n, d);
        return;
    }
    case N_ST: {
        Mem m = memOf(i);
        int c = i->c, s = sizeOf(i->t);
        if (!constant(c) && (N[c].fl & FOLD)) {
            Src b = src(N[c].b);
            if (b.k == 1) b = inReg(b, s);
            if (s == 4 && b.k == 2) b.v = (i32)b.v;
            aluM(groupOf(N[c].op), s, m, b);
            flagsOf = -1;
            return;
        }
        if (N[c].op == N_CONST || N[c].op == N_DCONST) {
            i64 v = N[c].k;
            if (s == 8 && v != (i32)v) {
                movRI(R11, v);
                storeR(m, R11);
            } else {
                if (s == 2) b1(0x66);
                rm(0, s == 1 ? 0xC6 : 0xC7, s == 2 ? 4 : s, 0, m, s == 8 ? 4 : s);
                if (s == 1) b1((int)v);
                else if (s == 2) {
                    b1((int)v & 255);
                    b1((int)(v >> 8) & 255);
                } else b4(v);
            }
            return;
        }
        Src b = src(c);
        if (b.k == 1) {
            int r = i->t == T_DBL ? X5 : R11;
            loadR(r, b.m);
            b.r = r;
        }
        if (REAL(b.r)) storeR(m, b.r);
        else if (s == 1) rm(0, 0x88, 1, b.r, m, 0);
        else {
            if (s == 2) b1(0x66);
            rm(0, 0x89, s == 2 ? 4 : s, b.r, m, 0);
        }
        return;
    }
    case N_ZERO: zeroBytes(memOf(i), i->x); return;
    case N_CALL: callOut(n); return;
    case N_JMP: {
        int b = i->blk, to = alias[i->x];
        if (atEnd[b] >= 0) moveList(atEnd[b]);
        if (endsLike(to, to != next && B[b].cold) && to != next) jumpTo(-1, to);
        return;
    }
    case N_BR: branch(i->blk, next); return;
    case N_RET:
        if (i->a >= 0) addMv(N[i->a].t == T_DBL ? X0 : RAX, placeUsed(i->a, here2));
        if (i->b >= 0) addMv(RDX, placeUsed(i->b, here2));
        moves();
        epilogue();
        if (!inFront) endsLike(nB, B[i->blk].cold);
        return;
    }
    die("an instruction it cannot write", 0);
}

/* ── ARM64 ──────────────────────────────────────────────────────────────────────────────────────────────── */
/* The registers keep, until here, the numbers they have for x86-64, with the same roles: 4 the stack's, 11 (R11) and 31
 * (X5) the code writer's own, 0 and 2 what a call gives back; from 32 and from 48, those x86-64 has not. armOf: the
 * machine's register of each. x10 to x12 and x17 hold what one instruction of the program needs for itself, x15 where a
 * call goes, x8, x13, x14 and d18 to d23 are below; x18 is the system's, x29 left alone. */
static const u8 armOf[64] = {0,  2,  1,  19, 31, 20, 3, 4, 5, 6, 7, 16, 21, 22, 23, 24, 0,  1,  2,  3,  4,  5,  6,  7, 8, 9, 10, 11, 12, 13, 14, 31,
                             25, 26, 27, 28, 9,  0,  0, 0, 0, 0, 0, 0,  0,  0,  0,  0,  15, 24, 25, 26, 27, 28, 29, 30};
enum { IN1 = 10, IN2, IN3, TARGET = 15, ADDRESS = 17, LINK = 30, ZR = 31, STACK_AT = 31 };
enum { R_ABS64 = 257, R_PAGE = 275, R_LOW = 277, R_CALL = 283, R_LOW8 = 286 }; /* ELF's numbers for the relocations */
/* The numbers and the symbols' addresses that registers x8, x13 and x14 hold since the last label or call, the doubles
 * that d18 to d23 hold. */
static const u8 poolOf[3] = {8, 13, 14};
enum { DOUBLES = 6 };
TLS struct {
    i64 k[3], d[DOUBLES];
    int sym[3], nD;
    u32 when[3], now; /* when: 0, nothing held */
    bool again;       /* a number held was read since the last instruction of the program: see notAlike */
} held;
static void a64(u32 v) {
    begins();
    put(&code, &v, 4);
}
static void forget(void) {
    held.when[0] = held.when[1] = held.when[2] = 0;
    held.nD = 0;
    lastAccess.end = 0;
    lastSum.n = -1;
}
/* What reads a number held is not alike elsewhere, though its bytes are: what is written until here is no block's end. */
static void notAlike(void) {
    if (held.again) tailFrom = nStart;
    held.again = false;
}
static void a64To(int type, int sym, i64 add, u32 v) { /* an instruction that names a symbol */
    begins();
    rel(&code, code.n, sym, type);
    code.r[code.nr - 1].add = add;
    put(&code, &v, 4);
}
#define SF(w) ((w) == 8 ? 1u << 31 : 0)
static void a3(u32 op, int w, int d, int n, int m) { a64(op | SF(w) | (u32)m << 16 | (u32)n << 5 | (u32)d); }
static void copyG(int d, int s) {
    if (d != s) a3(0x2A000000, 8, d, ZR, s);
}
/* The fields of a logical instruction for the number v: ones in a row, turned, in a word repeated; false when it is not. */
static bool logical(u64 v, int w, u32 *fields) {
    if (w != 8) v = (u32)v | v << 32;
    if (!v || !~v) return false;
    int size = 64;
    while (size > 2) {
        int half = size / 2;
        u64 m = (1ull << half) - 1;
        if ((v & m) != (v >> half & m)) break;
        size = half;
    }
    u64 all = ~0ull >> (64 - size), x = v & all, y = ~v & all;
#define ROW(x) !(((x) | ((x)-1)) + 1 & (x))
    int from, ones;
    if (ROW(x)) {
        from = __builtin_ctzll(x);
        ones = __builtin_popcountll(x);
    } else if (ROW(y)) {
        from = __builtin_ctzll(y) + __builtin_popcountll(y);
        ones = size - __builtin_popcountll(y);
    } else return false;
    *fields = (u32)(size == 64) << 22 | (u32)((size - from) & (size - 1)) << 16 |
              (((u32) ~(size - 1) << 1 & 0x3f) | (u32)(ones - 1)) << 10;
    return true;
}
static void numberTo(int d, i64 v) {
    if (!v || v == -1) {
        a3(v ? 0x2A200000 : 0x2A000000, 8, d, ZR, ZR); /* orn, orr */
        return;
    }
    int zeros = 0, ones = 0;
    u32 f;
    for (int k = 0; k < 64; k += 16) {
        zeros += (v >> k & 0xffff) == 0;
        ones += (v >> k & 0xffff) == 0xffff;
    }
    if (zeros < 3 && ones < 3 && logical((u64)v, 8, &f)) {
        a64(0xB2000000 | f | ZR << 5 | (u32)d);
        return;
    }
    bool not = ones > zeros, first = true;
    for (int k = 0; k < 4; k++) {
        u32 x = (u32)(v >> 16 * k & 0xffff);
        if (x == (not ? 0xffffu : 0)) continue;
        if (first) a64((not ? 0x92800000 : 0xD2800000) | (u32)k << 21 | (not ? x ^ 0xffff : x) << 5 | (u32)d);
        else a64(0xF2800000 | (u32)k << 21 | x << 5 | (u32)d);
        first = false;
    }
}
/* A register that holds the number v: ZR, or one of poolOf. */
static int heldPlace(int sym, i64 v) { /* no instruction reads more than three: the oldest one can go */
    int old = 0;
    for (int k = 0; k < 3; k++) {
        if (held.when[k] && held.k[k] == v && held.sym[k] == sym) {
            held.when[k] = ++held.now;
            held.again = true;
            return poolOf[k];
        }
        if (held.when[k] < held.when[old]) old = k;
    }
    held.when[old] = ++held.now;
    held.k[old] = v;
    held.sym[old] = sym;
    if (sym == NOSYM) numberTo(poolOf[old], v);
    else {
        a64To(R_PAGE, sym, v, 0x90000000 | poolOf[old]);
        a64To(R_LOW, sym, v, 0x91000000 | (u32)poolOf[old] << 5 | poolOf[old]);
    }
    return poolOf[old];
}
static int heldNumber(i64 v) { return v ? heldPlace(NOSYM, v) : ZR; }
/* d = n + m << lg; n can be the stack's register. */
static void addShift(int d, int n, int m, int lg) {
    a64((n == STACK_AT || d == STACK_AT ? 0x8B206000 : 0x8B000000) | (u32)m << 16 | (u32)lg << 10 | (u32)n << 5 | (u32)d);
}
/* Whether v is the number of an add or a subtract, or its opposite is: its fields, with the subtraction's bit. */
static bool addend(i64 v, u32 *f) {
    u64 u = v < 0 ? 0 - (u64)v : (u64)v;
    if (u < 4096) *f = (u32)u << 10;
    else if (!(u & 4095) && u >> 12 < 4096) *f = 1u << 22 | (u32)(u >> 12) << 10;
    else return false;
    if (v < 0) *f |= 1u << 30;
    return true;
}
static void addNumber(int d, int n, i64 v) { /* register 31: the stack's */
    u32 f, g;
    if (!v && d == n) return;
    if (addend(v, &f)) a64(0x91000000 | f | (u32)n << 5 | (u32)d);
    else if (v > -(1 << 24) && v < 1 << 24) {
        i64 low = v < 0 ? -(-v & 4095) : v & 4095;
        addend(v - low, &f);
        addend(low, &g);
        a64(0x91000000 | f | (u32)n << 5 | (u32)d);
        a64(0x91000000 | g | (u32)d << 5 | (u32)d);
    } else {
        addShift(d, n, heldNumber(v), 0);
    }
}
static int lgOf(int scale) { return scale == 8 ? 3 : scale == 4 ? 2 : scale == 2 ? 1 : 0; }
/* The address m in register d. */
static void addressTo(int d, Mem m) {
    if (m.sym != NOSYM) {
        a64To(R_PAGE, m.sym, m.disp, 0x90000000 | (u32)d);
        a64To(R_LOW, m.sym, m.disp, 0x91000000 | (u32)d << 5 | (u32)d);
        return;
    }
    int n = m.base < 0 ? ZR : armOf[m.base];
    if (m.idx >= 0) {
        if (m.base < 0) a3(0x0B000000 | (u32)lgOf(m.scale) << 10, 8, d, ZR, armOf[m.idx]);
        else addShift(d, n, armOf[m.idx], lgOf(m.scale));
        n = d;
    } else if (m.base < 0) die("an address without a register", 0);
    if (!m.disp && n != d) {
        if (n == STACK_AT) a64(0x91000000 | STACK_AT << 5 | (u32)d);
        else copyG(d, n);
    } else addNumber(d, n, m.disp);
}
/* A load or a store of `size` bytes, register t (a double's when fp). */
static void memory(bool load, int size, bool fp, int t, Mem m) {
    int lg = lgOf(size), n;
    u32 op = (u32)lg << 30 | (u32)fp << 26 | (u32)load << 22 | (u32)t;
    if (m.sym != NOSYM && m.sym == -RDATA && size == 8) { /* a double of dblAt */
        a64To(R_PAGE, m.sym, m.disp, 0x90000000 | ADDRESS);
        a64To(R_LOW8, m.sym, m.disp, 0x39000000 | op | ADDRESS << 5);
        return;
    }
    if (m.sym != NOSYM || m.base < 0 || (m.idx >= 0 && (m.disp || (m.scale != 1 && m.scale != size)))) {
        Mem part = m;
        n = ADDRESS;
        if (m.sym == NOSYM) {
            part.disp = 0;
            addressTo(ADDRESS, part);
        } else {
            n = heldPlace(m.sym, m.disp);
            m.disp = 0;
        }
        m.idx = -1;
    } else n = armOf[m.base];
    i64 k = m.disp;
    if (m.idx < 0 && size >= 4 && lastAccess.end == code.n && code.n && lastAccess.load == load && lastAccess.fp == fp && lastAccess.size == size &&
        lastAccess.n == n && (lastAccess.k == k + size || lastAccess.k == k - size) && (!load || (lastAccess.t != t && lastAccess.t != n))) {
        bool after_ = lastAccess.k < k; /* the one of before is the first of the two */
        i64 first = after_ ? lastAccess.k : k;
        if (!(first & (size - 1)) && first >= -64 * size && first < 64 * size) {
            u32 v = (size == 8 && !fp ? 0xA9000000 : fp ? 0x6D000000 : 0x29000000) | (u32)load << 22 | ((u32)(first / size) & 127) << 15 |
                    (u32)(after_ ? t : lastAccess.t) << 10 | (u32)n << 5 | (u32)(after_ ? lastAccess.t : t);
            memcpy(code.b + code.n - 4, &v, 4);
            lastAccess.end = 0;
            return;
        }
    }
    if (m.idx >= 0) a64(0x38206800 | op | (u32)armOf[m.idx] << 16 | (u32)(m.scale > 1) << 12 | (u32)n << 5);
    else if (k >= 0 && !(k & (size - 1)) && k >> lg < 4096) a64(0x39000000 | op | (u32)(k >> lg) << 10 | (u32)n << 5);
    else if (k >= -256 && k < 256) a64(0x38000000 | op | ((u32)k & 511) << 12 | (u32)n << 5);
    else {
        int far_ = heldNumber(k);
        a64(0x38206800 | op | (u32)far_ << 16 | (u32)n << 5);
        return;
    }
    if (m.idx >= 0 || m.sym != NOSYM) return;
    lastAccess.end = code.n;
    lastAccess.load = load;
    lastAccess.fp = fp;
    lastAccess.size = size;
    lastAccess.t = t;
    lastAccess.n = n;
    lastAccess.k = k;
}
/* The number v written to memory: made before the access that comes last, when the two can be one. */
static void writeNumber(int size, i64 v, Mem m) {
    if (!v) {
        memory(false, size, false, ZR, m);
        return;
    }
    u32 last;
    for (int k = 0; k < 3; k++) /* the last access may read a number held */
        if (held.when[k] && poolOf[k] == lastAccess.t) held.when[k] = ++held.now;
    bool joins = lastAccess.end == code.n && code.n && !lastAccess.load && !lastAccess.fp && lastAccess.size == size && m.sym == NOSYM && m.idx < 0 && m.base >= 0 &&
                 armOf[m.base] == lastAccess.n && (m.disp == lastAccess.k + size || m.disp == lastAccess.k - size) &&
                 nStart > tailFrom && starts[nStart - 1] == code.n - 4;
    if (joins) {
        memcpy(&last, code.b + code.n - 4, 4);
        code.n -= 4;
        nStart--;
    }
    int r = heldNumber(v);
    if (joins) {
        a64(last);
        lastAccess.end = code.n;
    }
    memory(false, size, false, r, m);
}
static bool easyDouble(int d, u64 v) { /* 0, or n / 16 * 2^e, n from 16 to 31 and e from -3 to 4 */
    u32 e = (u32)(v >> 54 & 511);
    if (!v) a64(0x2F00E400 | (u32)d);
    else if (!(v << 16) && (e == 255 || e == 256)) a64(0x1E601000 | ((u32)(v >> 63) << 7 | (e == 255) << 6 | (u32)(v >> 48 & 63)) << 13 | (u32)d);
    else return false;
    return true;
}
static int heldDouble(i64 v) {
    for (int k = 0; k < held.nD; k++)
        if (held.d[k] == v) {
            held.again = true;
            return 18 + k;
        }
    if (held.nD == DOUBLES) held.nD = 0;
    int k = held.nD++;
    held.d[k] = v;
    if (!easyDouble(18 + k, (u64)v)) memory(true, 8, true, 18 + k, dblAt(v));
    return 18 + k;
}
static void armConst(int r, int n) { /* the constant n in the register of number r */
    Node *i = &N[n];
    int d = armOf[r];
    if (!REAL(r)) {
        if (i->op == N_CONST || i->op == N_DCONST) numberTo(d, i->k);
        else if (i->op == N_FRAME) addressTo(d, at(RSP, F[i->x].off + i->k));
        else {
            Mem m = {-1, -1, 1, i->x, i->k};
            addressTo(d, m);
        }
        return;
    }
    if (i->op != N_DCONST) die("a constant of another kind", 0);
    u64 v = (u64)i->k;
    if (!easyDouble(d, v)) memory(true, 8, true, d, dblAt(i->k));
}
static void armCopy(int d, int s) { /* by their numbers */
    u32 to = armOf[d], from = armOf[s];
    if (!REAL(d) && !REAL(s)) copyG((int)to, (int)from);
    else a64((REAL(d) && REAL(s) ? 0x1E604000 : REAL(d) ? 0x9E670000 : 0x9E660000) | from << 5 | to);
}
static void armConstTo(Mem m, int n) {
    Node *i = &N[n];
    int r = ZR;
    if (i->op == N_FRAME) addressTo(r = IN3, at(RSP, F[i->x].off + i->k));
    else if (i->op == N_SYM) {
        Mem a = {-1, -1, 1, i->x, i->k};
        addressTo(r = IN3, a);
    } else {
        writeNumber(8, i->k, m);
        return;
    }
    memory(false, 8, false, r, m);
}
/* The register that holds the operand o, the machine's: t when it must be brought there; a 0 is ZR. */
static int inG(int o, int t) {
    if (constant(o)) {
        Node *i = &N[o];
        if (i->op == N_CONST || i->op == N_DCONST) return heldNumber(i->k);
        if (i->op == N_FRAME) addressTo(t, at(RSP, F[i->x].off + i->k));
        else return heldPlace(i->x, i->k);
        return t;
    }
    int p = placeUsed(o, here2);
    if (p >= FRAMED) {
        memory(true, 8, false, t, slotOf(p - FRAMED));
        return t;
    }
    if (REAL(p)) die("a double among integers", 0);
    return armOf[p];
}
static int inX(int o, int number) { /* the same for a double; `number`: of a register for it, the writer's own number */
    int p = constant(o) ? NOWHERE : placeUsed(o, here2);
    if (p >= 0 && p < FRAMED) {
        if (!REAL(p)) die("an integer among doubles", 0);
        return armOf[p];
    }
    if (p >= FRAMED) memory(true, 8, true, number, slotOf(p - FRAMED));
    else {
        Node *i = &N[o];
        if (i->op != N_DCONST) die("a constant of another kind", 0);
        return heldDouble(i->k);
    }
    return number;
}
/* The machine's condition for each of x86-64's, by which the tests are named until here (8: below, of doubles). */
static const u8 armCc[16] = {6, 7, 3, 2, 0, 1, 9, 8, 4, 5, 6, 7, 11, 10, 13, 12};
/* The jumps that test a register themselves. ZERO_IS + 4 * the register + 2 for its 8 bytes + 1 when not 0; BIT_IS + 64 *
 * the bit + 2 * the register + 1 when set. */
enum { ZERO_IS = 64, BIT_IS = 256 };
static int narrow(int o, int w, bool sign, int t) { /* the operand of a comparison of w bytes, in 4 or 8 */
    int r = inG(o, t);
    if (w >= 4 || r == ZR || N[o].t == T_I1 || (!sign && N[o].op == N_LD)) return r;
    a64((sign ? 0x13001C00 : 0x53001C00) | (u32)r << 5 | (u32)t);
    return t;
}
static void compareNumber(int w, int n, i64 v) {
    u32 f;
    lastSum.n = -1;
    if (n == ZR) numberTo(n = IN1, 0);
    if (addend(v, &f)) a64((0x71000000 ^ (f & 1u << 30)) | (f & ~(1u << 30)) | SF(w) | (u32)n << 5 | ZR);
    else {
        a3(0x6B000000, w, ZR, n, heldNumber(v));
    }
}
static int armTest(int n, bool jump) {
    Node *i = &N[n];
    int sum = lastSum.n;
    u32 sumAt = lastSum.at;
    lastSum.n = -1; /* the flags are written, but on the ways out below */
    if (!(i->fl & FOLD)) {
        int r = inG(n, IN1);
        if (jump) {
            lastSum.n = sum;
            return ZERO_IS + 4 * r + 1;
        }
        a3(0x6A000000, 4, ZR, r, r);
        return 5;
    }
    if (i->op == N_OFLAG) return N[i->a].op == N_OMUL ? 5 : 0;
    if (i->op == N_FSET) {
        int a = inX(i->a, 16);
        if (N[i->b].op == N_DCONST && !N[i->b].k) a64(0x1E602008 | (u32)a << 5);
        else {
            int b = inX(i->b, 17);
            a64(0x1E602000 | (u32)b << 16 | (u32)a << 5);
        }
        switch (i->cc) {
        case F_UNO: return 10;
        case F_OEQ: return 4;
        case F_UNE: return 5;
        case F_OGT: return 15;
        case F_OGE: return 13;
        case F_ONE: /* below, or above */
            a64(0x1A9F57E0 | IN3);
            a3(0x1A80D400, 4, IN3, IN3, ZR);
            if (jump) return ZERO_IS + 4 * IN3 + 1;
            a3(0x6A000000, 4, ZR, IN3, IN3);
            return 5;
        case F_OLT: return 8;
        case F_OLE: return 6;
        }
        die("a comparison", 0);
    }
    int w = sizeOf(i->y), a = i->a, b = i->b;
    if (N[a].fl & FOLD && N[a].op == N_AND) {
        Node *g = &N[a];
        w = sizeOf(g->t);
        int x = inG(g->a, IN1);
        u32 f;
        if (isC(g->b)) {
            u64 k = (u64)N[g->b].k;
            if (w < 8) k &= (1ull << 8 * w) - 1;
            if (jump && k && !(k & (k - 1)) && (i->cc == 4 || i->cc == 5)) {
                lastSum.n = sum;
                return BIT_IS + 64 * __builtin_ctzll(k) + 2 * x + (i->cc == 5);
            }
            if (k && logical(k, w, &f)) {
                a64(0x72000000 | SF(w) | f | (u32)x << 5 | ZR);
                return i->cc;
            }
            a3(0x6A000000, w, ZR, x, heldNumber((i64)k));
            return i->cc;
        }
        int y = inG(g->b, IN2);
        if (w < 4) {
            a3(0x0A000000, 4, IN2, x, y);
            a64(0x72001C00 | IN2 << 5 | ZR);
        } else a3(0x6A000000, w, ZR, x, y);
        return i->cc;
    }
    bool sign = i->cc >= 12;
    if (isK(b, 0) && sum == a && a >= 0 && flagsSay(a, i->cc) && w == sizeOf(N[a].t) && !(jump && (i->cc == 4 || i->cc == 5))) {
        u32 v;
        memcpy(&v, code.b + sumAt, 4);
        v |= N[a].op == N_AND ? 0x60000000 : 0x20000000;
        memcpy(code.b + sumAt, &v, 4);
        return i->cc;
    }
    int x = narrow(a, w, sign, IN1);
    if (isC(b)) {
        i64 v = N[b].k;
        v = w == 8 ? v : w == 4 ? (i32)v : sign ? (int8_t)v : (u8)v;
        if (jump && !v && (i->cc == 4 || i->cc == 5)) {
            lastSum.n = sum;
            return ZERO_IS + 4 * x + 2 * (w == 8) + (i->cc == 5);
        }
        compareNumber(w, x, v);
    } else a3(0x6B000000, w, ZR, x, narrow(b, w, sign, IN2));
    return i->cc;
}
static int armCall(int o) { /* where a call goes, out of the way of its arguments */
    copyG(TARGET, inG(o, TARGET));
    return TARGET;
}
static void armCalls(int symbol, int target) {
    forget();
    notAlike();
    if (symbol >= 0) a64To(R_CALL, symbol, 0, 0x94000000);
    else a64(0xD63F0000 | (u32)target << 5);
}
/* The operand b of a sum or the like that is a shift: in the fields of the instruction, its register brought to t. */
static u32 shifted(int b, int t) {
    Node *s = &N[b];
    return (s->op == N_SHL ? 0 : s->op == N_SHR ? 1u << 22 : 2u << 22) | (u32)(N[s->b].k & (s->t == T_I64 ? 63 : 31)) << 10 |
           (u32)inG(s->a, t) << 16;
}
static void shiftBy(int op, int w, int d, int n, int s) {
    u32 bits = w == 8 ? 64 : 32, k = (u32)s;
    u32 o = (op == N_SAR ? 0x13000000 : 0x53000000) | SF(w) | (u32)(w == 8) << 22;
    if (!s) copyG(d, n);
    else if (op == N_SHL) a64(o | (bits - k) << 16 | (bits - 1 - k) << 10 | (u32)n << 5 | (u32)d);
    else a64(o | k << 16 | (bits - 1) << 10 | (u32)n << 5 | (u32)d);
}
/* Writes instruction n; false when it is one of those that write1 writes for every machine. */
static bool armWrite(int n) {
    Node *i = &N[n];
    int op = i->op, w = i->t == T_I32 || i->t == T_I1 || i->t == T_I8 || i->t == T_I16 ? 4 : 8;
    u32 f;
    notAlike();
    if (op == N_CALL || op == N_JMP || op == N_BR || op == N_RET) return false;
    if (op == N_ST) {
        Mem m = memOf(i);
        int c = i->c, s = sizeOf(i->t);
        if (N[c].op == N_CONST || N[c].op == N_DCONST) {
            i64 v = N[c].k;
            if (s < 8) v &= (1ll << 8 * s) - 1;
            writeNumber(s, v, m);
        } else {
            int p = constant(c) ? NOWHERE : placeUsed(c, here2);
            if (p >= 0 && p < FRAMED && REAL(p)) memory(false, 8, true, armOf[p], m);
            else memory(false, s, false, inG(c, IN1), m);
        }
        return true;
    }
    if (op == N_ZERO) {
        Mem m = memOf(i);
        i64 k = i->x;
        if (m.sym != NOSYM || m.disp < -512 || m.disp + k > 504 || m.disp & 7) {
            addressTo(IN1, m);
            for (i64 j = 0; j < k; j += j + 16 <= k ? 16 : 8) {
                if (j > 480) die("a large place to clear", 0);
                a64((j + 16 <= k ? 0xA9000000 | ZR << 10 | (u32)(j / 8) << 15 : 0xF9000000 | (u32)(j / 8) << 10) | IN1 << 5 | ZR);
            }
            return true;
        }
        for (; k >= 16; k -= 16, m.disp += 16)
            a64(0xA9000000 | ((u32)(m.disp / 8) & 127) << 15 | ZR << 10 | (u32)armOf[m.base] << 5 | ZR);
        if (k) memory(false, 8, false, ZR, m);
        return true;
    }
    int d = dest(n), D = armOf[d];
    switch (op) {
    case N_ADD:
    case N_SUB:
    case N_AND:
    case N_OR:
    case N_XOR: {
        int a = i->a, b = i->b;
        if (op != N_SUB && isC(a) && !isC(b)) {
            a = i->b;
            b = i->a;
        }
        u32 kind = op == N_ADD ? 0x0B000000 : op == N_SUB ? 0x4B000000 : op == N_AND ? 0x0A000000 : op == N_OR ? 0x2A000000 : 0x4A000000;
        bool sets = op == N_ADD || op == N_SUB || op == N_AND;
        if (!constant(b) && (N[b].fl & FOLD)) {
            int x = inG(a, IN1);
            if (N[b].op == N_MUL) {
                int y = inG(N[b].a, IN2), z = inG(N[b].b, IN3);
                a3(0x1B000000 | (op == N_SUB ? 1u << 15 : 0) | (u32)x << 10, w, D, y, z);
                break;
            }
            u32 s = shifted(b, IN2);
            a3(kind | s, w, D, x, 0);
            if (sets) lastSum.n = n, lastSum.at = code.n - 4;
            break;
        }
        int x = inG(a, IN1);
        if (isC(b) && x != ZR) {
            i64 v = w == 4 ? (i32)N[b].k : N[b].k;
            if (op == N_ADD || (op == N_SUB && v != INT64_MIN)) {
                u32 from = code.n;
                if (op == N_SUB) v = -v;
                if (addend(v, &f)) {
                    a64((0x91000000 ^ (w == 4 ? 1u << 31 : 0)) | f | (u32)x << 5 | (u32)D);
                    lastSum.n = n;
                    lastSum.at = from;
                } else addNumber(D, x, v);
                break;
            }
            if (op != N_SUB && logical((u64)v, w, &f)) {
                a64((op == N_AND ? 0x12000000 : op == N_OR ? 0x32000000 : 0x52000000) | SF(w) | f | (u32)x << 5 | (u32)D);
                if (op == N_AND) lastSum.n = n, lastSum.at = code.n - 4;
                break;
            }
        }
        a3(kind, w, D, x, inG(b, IN2));
        if (sets) lastSum.n = n, lastSum.at = code.n - 4;
        break;
    }
    case N_OADD:
    case N_OSUB: {
        int a = i->a, b = i->b;
        if (op == N_OADD && isC(a) && !isC(b)) {
            a = i->b;
            b = i->a;
        }
        int x = inG(a, IN1);
        lastSum.n = -1;
        if (!constant(b) && (N[b].fl & FOLD)) {
            u32 s = shifted(b, IN2);
            a3((op == N_OADD ? 0x2B000000 : 0x6B000000) | s, 8, D, x, 0);
        } else if (isC(b) && N[b].k && x != ZR && addend(N[b].k, &f)) {
            bool minus = (f >> 30 & 1) != (op == N_OSUB);
            a64((minus ? 0xF1000000 : 0xB1000000) | (f & ~(1u << 30)) | (u32)x << 5 | (u32)D);
        } else a3(op == N_OADD ? 0x2B000000 : 0x6B000000, 8, D, x, inG(b, IN2));
        break;
    }
    case N_MUL: {
        int x = inG(i->a, IN1);
        u64 v = isC(i->b) ? (u64)N[i->b].k : 0;
        if (v > 2 && !((v - 1) & (v - 2)) && x != ZR) a3(0x0B000000 | (u32)__builtin_ctzll(v - 1) << 10, w, D, x, x);
        else a3(0x1B000000 | ZR << 10, w, D, x, inG(i->b, IN2));
        break;
    }
    case N_OMUL: {
        int x = inG(i->a, IN1), y = inG(i->b, IN2);
        a3(0x9B407C00, 8, IN3, x, y);
        a3(0x1B000000 | ZR << 10, 8, D, x, y);
        lastSum.n = -1;
        a64(0xEB000000 | 2u << 22 | (u32)D << 16 | 63 << 10 | IN3 << 5 | ZR); /* the high half is the low one's sign */
        break;
    }
    case N_OFLAG: a64(0x1A9F07E0 | (u32)(armCc[N[i->a].op == N_OMUL ? 5 : 0] ^ 1) << 12 | (u32)D); break;
    case N_SHL:
    case N_SHR:
    case N_SAR: {
        int x = inG(i->a, IN1);
        if (isC(i->b)) {
            shiftBy(op, w, D, x, (int)N[i->b].k & (w == 8 ? 63 : 31));
            break;
        }
        a3(op == N_SHL ? 0x1AC02000 : op == N_SHR ? 0x1AC02400 : 0x1AC02800, w, D, x, inG(i->b, IN2));
        break;
    }
    case N_MULH: {
        int x = inG(i->a, IN1);
        a3(0x9B407C00, 8, D, x, inG(i->b, IN2));
        break;
    }
    case N_DIV:
    case N_REM: {
        if (w != 8) die("a division of 32 bits", 0);
        int x = inG(i->a, IN1), y = inG(i->b, IN2);
        a3(0x1AC00C00, 8, op == N_DIV ? D : IN3, x, y);
        if (op == N_REM) a3(0x1B008000 | (u32)x << 10, 8, D, IN3, y);
        break;
    }
    case N_IMM: armConst(d, i->a); break;
    case N_ADDR: addressTo(D, memOf(i)); break;
    case N_ZX: {
        int x = inG(i->a, IN1);
        if (i->y == T_I32) a3(0x2A000000, 4, D, ZR, x);
        else a64((i->y <= T_I8 ? 0x53001C00 : 0x53003C00) | (u32)x << 5 | (u32)D);
        break;
    }
    case N_SX: a64(0x93407C00 | (u32)inG(i->a, IN1) << 5 | (u32)D); break;
    case N_SET:
    case N_FSET: {
        i->fl |= FOLD;
        int cc = armTest(n, false);
        N[n].fl &= (u8)~FOLD;
        a64(0x1A9F07E0 | (u32)(armCc[cc] ^ 1) << 12 | (u32)D);
        break;
    }
    case N_NOT: a64(0x52000000 | (u32)inG(i->a, IN1) << 5 | (u32)D); break;
    case N_SEL: {
        /* What comes before the test must not be in its registers, nor change the flags: numbers and loads do not. */
        int cc = armTest(i->a, false);
        if (i->t == T_DBL) {
            int x = inX(i->b, 16), y = inX(i->c, 17);
            a64(0x1E600C00 | (u32)y << 16 | (u32)armCc[cc] << 12 | (u32)x << 5 | (u32)D);
        } else {
            int x = inG(i->b, IN1), y = inG(i->c, IN2);
            a3(0x1A800000 | (u32)armCc[cc] << 12, w, D, x, y);
        }
        break;
    }
    case N_I2D: a64(0x9E620000 | (u32)inG(i->a, IN1) << 5 | (u32)D); break;
    case N_BITSD: a64(0x9E670000 | (u32)inG(i->a, IN1) << 5 | (u32)D); break;
    case N_BITSI: a64(0x9E660000 | (u32)inX(i->a, 16) << 5 | (u32)D); break;
    case N_FADD:
    case N_FSUB:
    case N_FMUL:
    case N_FDIV: {
        int x = inX(i->a, 16), y = inX(i->b, 17);
        a64((op == N_FADD ? 0x1E602800 : op == N_FSUB ? 0x1E603800 : op == N_FMUL ? 0x1E600800 : 0x1E601800) | (u32)y << 16 |
            (u32)x << 5 | (u32)D);
        break;
    }
    case N_FNEG: a64((i->cc == 1 ? 0x1E61C000 : i->cc ? 0x1E60C000 : 0x1E614000) | (u32)inX(i->a, 16) << 5 | (u32)D); break;
    case N_LD: memory(true, sizeOf(i->t), REAL(d), D, memOf(i)); break;
    default: die("an instruction it cannot write", 0);
    }
    result(n, d);
    return true;
}
/* Keeps the registers the function must give back, or gives them back; and the frame. */
TLS bool keepsLink;
static void armSaved(bool load) {
    int r[24], n = 0, k = 0;
    i64 to = savedAt;
    for (int j = 0; j < savedG; j++) r[n++] = armOf[saved[j]];
    i64 record = to + 8 * n;
    if (keepsLink && FRAMES) r[n++] = 29;
    if (keepsLink) r[n++] = LINK;
    int doubles = n;
    for (int j = savedG; j < nSaved; j++) r[n++] = armOf[saved[j]];
    /* The first ones are at the lowest word: one instruction moves the stack's register too. */
    int first = to || !doubles || frame > 248 ? 0 : doubles > 1 ? 2 : 1;
    u32 one = 0, by = (u32)(load ? frame : -frame);
    if (first == 2) one = (load ? 0xA8C00000 : 0xA9800000) | (by >> 3 & 127) << 15 | (u32)r[1] << 10 | STACK_AT << 5 | (u32)r[0];
    if (first == 1) one = (load ? 0xF8400400 : 0xF8000C00) | (by & 511) << 12 | STACK_AT << 5 | (u32)r[0];
    if (!load) {
        if (first) a64(one);
        else addNumber(STACK_AT, STACK_AT, -(i64)frame);
    }
    k = first;
    to += 8 * first;
    while (k < n) {
        bool fp = k >= doubles, two = k + 1 < (fp ? n : doubles) && to <= 504;
        if (two) a64((fp ? 0x6D000000 : 0xA9000000) | (u32)load << 22 | (u32)(to / 8) << 15 | (u32)r[k + 1] << 10 | STACK_AT << 5 | (u32)r[k]);
        else memory(load, 8, fp, r[k], at(RSP, to));
        k += two ? 2 : 1;
        to += two ? 16 : 8;
    }
    if (!load && keepsLink && FRAMES) addNumber(29, STACK_AT, record);
    if (load) {
        if (first) a64(one);
        else addNumber(STACK_AT, STACK_AT, frame);
    }
}
static void armPrologue(void) { armSaved(false); }
static void armEpilogue(void) {
    if (!inFront) armSaved(true);
    a64(0xD65F03C0);
}
static bool armFar(i32 cc, i64 d) { /* whether a jump by itself does not reach d bytes from it */
    i64 most = cc < 0 ? 1 << 27 : cc >= BIT_IS ? 1 << 15 : 1 << 20;
    return d < -most || d >= most;
}
static void armJump(i32 cc, i64 d) { /* to d bytes from here, in .text */
    if (cc >= BIT_IS) {
        int bit = (cc - BIT_IS) >> 6;
        put4(&sec[TEXT], 0x36000000 | (u32)(bit >> 5) << 31 | (u32)(cc & 1) << 24 | (u32)(bit & 31) << 19 | ((u32)(d >> 2) & 0x3fff) << 5 | (u32)(cc >> 1 & 31));
        return;
    }
    u32 v = cc < 0 ? 0x14000000 | ((u32)(d >> 2) & 0x3ffffff)
            : cc >= ZERO_IS ? 0x34000000 | (u32)(cc >> 1 & 1) << 31 | (u32)(cc & 1) << 24 | (u32)(cc - ZERO_IS) >> 2
                            : 0x54000000 | armCc[cc];
    if (cc >= 0) v |= ((u32)(d >> 2) & 0x7ffff) << 5;
    put(&sec[TEXT], &v, 4);
}

/* ── One function ───────────────────────────────────────────────────────────────────────────────────────── */
#define T (&sec[TEXT])
TLS bool *skipped; /* blocks that only jump, not written */
TLS int cSkipped;
static void aliases(void) {
    ROOM(alias, nB, cAlias);
    ROOM(skipped, nB, cSkipped);
    for (int b = 0; b < nB; b++) {
        int f = B[b].first;
        alias[b] = b;
        skipped[b] = B[b].reach && b != lay[0] && b != lay[nFront] && f >= 0 && N[f].op == N_JMP && N[f].x != b && atEnd[b] < 0 && atStart[b] < 0;
    }
    for (int k = 0; k < nWithin; k++) skipped[blkOf(Mo[within[k]].pos)] = false;
    for (int b = 0; b < nB; b++) {
        if (!skipped[b]) continue;
        int x = b, steps = 0;
        while (skipped[x] && ++steps < 64) x = N[B[x].first].x;
        if (skipped[x]) skipped[b] = false; /* a circle */
        else alias[b] = x;
    }
}
static void pad(Sec *s, int n) {
    for (; abi.arm && n > 0; n -= 4) put4(s, 0xD503201F);
    static const u8 nop[9][9] = {{0x90},
                                 {0x66, 0x90},
                                 {0x0F, 0x1F, 0x00},
                                 {0x0F, 0x1F, 0x40, 0x00},
                                 {0x0F, 0x1F, 0x44, 0x00, 0x00},
                                 {0x66, 0x0F, 0x1F, 0x44, 0x00, 0x00},
                                 {0x0F, 0x1F, 0x80, 0x00, 0x00, 0x00, 0x00},
                                 {0x0F, 0x1F, 0x84, 0x00, 0x00, 0x00, 0x00, 0x00},
                                 {0x66, 0x0F, 0x1F, 0x84, 0x00, 0x00, 0x00, 0x00, 0x00}};
    while (n > 0) {
        int k = n > 9 ? 9 : n;
        put(s, nop[k - 1], (u32)k);
        n -= k;
    }
}
TLS i32 *before2; /* the bytes the items before each one add */
TLS int cBefore2;
/* Puts the code in .text with its jumps, the short ones wherever they reach. */
static void assemble(void) {
    ROOM(before2, nIt + 1, cBefore2);
    /* A jump to a jump goes where that one goes; one that nothing reaches any more, or to what follows it, is left out. */
#define THERE(k, l) (La[l].items == (k) && (u32)La[l].at == It[k].at)
    for (int k = 0; k < nIt; k++) {
        struct Item *i = &It[k];
        before2[k] = 0;
        if (i->cc == -2) continue;
        for (int steps = 0; steps < 16; steps++) {
            int j = La[i->to].items;
            if (j >= nIt || j == k || !THERE(j, i->to) || It[j].cc != -1) break;
            i->to = It[j].to;
        }
    }
    for (int k = 0; k < nIt; k++)
        if (It[k].cc != -2) {
            int j = La[It[k].to].items;
            if (j < nIt && THERE(j, It[k].to)) before2[j]++;
        }
    for (int k = 0; k < nIt; k++) {
        struct Item *i = &It[k];
        if (i->cc == -2) continue;
        bool next = La[i->to].items == k + 1 && (u32)La[i->to].at == i->at;
        struct Item *b = k ? i - 1 : i;
        if (i->cc != -1) i->dead = 0;
        else if (k && b->cc == -1 && b->at == i->at && b->dead != 1 && !before2[k]) i->dead = 2;
        else i->dead = next;
    }
    for (bool again = true; again;) { /* on ARM64 a jump has 4 bytes, or 8: over a longer one */
        again = false;
        int add = 0;
        for (int k = 0; k < nIt; k++) {
            before2[k] = add;
            struct Item *i = &It[k];
            if (i->cc == -2) add += (int)(-(i64)(i->at + (u32)add) & 15);
            else if (!i->dead) add += abi.arm ? 4 << i->big : !i->big ? 2 : i->cc < 0 ? 5 : 6;
        }
        before2[nIt] = add;
        for (int k = 0; k < nIt; k++) {
            struct Item *i = &It[k];
            if (i->big || i->dead || i->cc == -2) continue;
            i64 d = (i64)La[i->to].at + before2[La[i->to].items] - ((i64)i->at + before2[k] + (abi.arm ? 0 : 2));
            if (abi.arm ? armFar(i->cc, d) : d != (int8_t)d) i->big = again = true;
        }
    }
    u32 begin = T->n, from = 0;
    int r = 0;
    room(T, code.n + (u32)before2[nIt]);
    for (int k = 0; k <= nIt; k++) {
        u32 to = k < nIt ? It[k].at : code.n;
        for (; r < code.nr && code.r[r].at < to; r++) {
            rel(T, begin + code.r[r].at + (u32)before2[k], code.r[r].sym, code.r[r].type);
            T->r[T->nr - 1].add = code.r[r].add;
        }
        put(T, code.b + from, to - from);
        from = to;
        if (k == nIt) break;
        struct Item *i = &It[k];
        if (i->cc == -2) {
            pad(T, before2[k + 1] - before2[k]);
            continue;
        }
        if (i->dead) continue;
        i32 size = before2[k + 1] - before2[k],
            d = La[i->to].at + before2[La[i->to].items] - ((i32)i->at + before2[k] + size);
        if (abi.arm) {
            if (i->big) armJump(i->cc ^ 1, 8);
            armJump(i->big ? -1 : i->cc, (i64)d + 4);
            continue;
        }
        u8 c[6];
        int n = 0;
        if (!i->big) {
            c[n++] = (u8)(i->cc < 0 ? 0xEB : 0x70 | i->cc);
            c[n++] = (u8)d;
        } else {
            if (i->cc < 0) c[n++] = 0xE9;
            else {
                c[n++] = 0x0F;
                c[n++] = (u8)(0x80 | i->cc);
            }
            memcpy(c + n, &d, 4);
            n += 4;
        }
        put(T, c, (u32)n);
    }
}
static void useFrame(int o) {
    if (o >= 0 && N[o].op == N_FRAME) F[N[o].x].used = true;
}
TLS u8 codes[128]; /* what the prologue does, for the function's entry in .xdata */
TLS int nc, prolog;
static void prologue(void) {
    if (abi.arm) {
        armPrologue();
        return;
    }
    u8 ends[24];
    u32 from = code.n;
    nc = 0;
    for (int k = 0; k < savedG; k++) {
        rex(0, 0, 0, saved[k], false);
        b1(0x50 | (saved[k] & 7));
        ends[k] = (u8)(code.n - from);
    }
    if (frame >= 4096 && !abi.sysv) {
        b1(0xB8);
        b4(frame);
        b1(0xE8);
        rel(&code, code.n, symOf("__chkstk", 8), 4);
        b4(0);
        rr(0x29, 8, RAX, RSP);
    } else if (frame) {
        Src s = {2, 0, at(0, 0), frame};
        alu(5, 8, RSP, s);
    }
    u8 reserved = (u8)(code.n - from);
    for (int k = savedG; k < nSaved; k++) {
        rm(0, 0x0F29, 4, saved[k], at(RSP, savedAt + 16 * (k - savedG)), 0);
        ends[k] = (u8)(code.n - from);
    }
    prolog = (int)(code.n - from);
    if (prolog > 255) die("a long prologue", 0);
    for (int k = nSaved - 1; k >= savedG; k--) {
        int u = (savedAt + 16 * (k - savedG)) / 16;
        if (u > 0xffff) die("a large frame", 0);
        codes[nc++] = ends[k];
        codes[nc++] = (u8)(8 | (saved[k] & 15) << 4);
        codes[nc++] = (u8)u;
        codes[nc++] = (u8)(u >> 8);
    }
    if (frame) {
        codes[nc++] = reserved;
        if (frame <= 128) codes[nc++] = (u8)(2 | (frame / 8 - 1) << 4);
        else if (frame < 512 * 1024 - 8) {
            codes[nc++] = 1;
            codes[nc++] = (u8)(frame / 8);
            codes[nc++] = (u8)(frame / 8 >> 8);
        } else {
            codes[nc++] = 0x11;
            for (int k = 0; k < 4; k++) codes[nc++] = (u8)((u32)frame >> 8 * k);
        }
    }
    for (int k = savedG - 1; k >= 0; k--) {
        codes[nc++] = ends[k];
        codes[nc++] = (u8)(saved[k] << 4);
    }
    flagsOf = -1;
}
/* Whether what the first blocks hold is in registers that the function need not give back. */
static bool frontHolds(void) {
    if (!nFront || frame >= 4096 || (!frame && !nSaved)) return false;
    for (int k = 0; k < nP; k++) {
        struct Piece *p = &P[k];
        if (p->dead || p->from >= frontEnd) continue;
        if (p->reg < 0 ? !isHome(p->web) : !((REAL(p->reg) ? CALLER_X : CALLER_G) >> bitOf(p->reg) & 1)) return false;
    }
    return true;
}
static void writeFunction(int symbol) {
    code.n = 0;
    code.nr = 0;
    nIt = 0;
    flagsOf = -1;
    flagsUsed = false;
    ROOM(La, 5 * nB, cLa);
    ROOM(tailsTo, nB + 1, cTailsTo);
    memset(tailsTo, 255, (size_t)(nB + 1) * 4);
    nTa = nStart = tailFrom = nTailLabel = 0;
    /* The frame, from its lowest word: the arguments of the calls, the words of the webs, the locals, the registers. */
    int off = 0;
    bool calls = false;
    for (int o = 0; o < nLay; o++) {
        for (int n = B[lay[o]].phis; n >= 0; n = N[n].next)
            for (int k = 0; k < N[n].y; k++) useFrame(PA[N[n].x + k].val);
        for (int n = B[lay[o]].first; n >= 0; n = N[n].next) {
            Node *i = &N[n];
            useFrame(i->a);
            useFrame(i->c);
            if (i->op != N_CALL) {
                useFrame(i->b);
                continue;
            }
            struct Args args = {0};
            for (int k = 0; k < i->k; k++) {
                useFrame(A[i->b + k]);
                nextArg(&args, N[A[i->b + k]].t == T_DBL);
            }
            calls = true;
            if (!abi.sysv && off < 32) off = 32;
            if (8 * args.words > off) off = 8 * args.words;
        }
    }
    slotsAt = off;
    if (nSlot > (MAX_FRAME - off) / 8) die("stack frame size", S[symbol].s);
    off += 8 * nSlot;
    for (int k = 0; k < nF; k++)
        if (F[k].used) {
            off = (off + 15) & ~15;
            if (F[k].size > MAX_FRAME - off) die("stack frame size", S[symbol].s);
            F[k].off = off;
            off += F[k].size;
        }
    nSaved = 0;
    for (int r = 0; r < abi.regs / 2; r++)
        if (savedIn(0) >> r & 1) saved[nSaved++] = (u8)regOf(0, r);
    savedG = nSaved;
    for (int r = 0; r < abi.regs / 2; r++)
        if (savedIn(X0) >> r & 1) saved[nSaved++] = (u8)regOf(X0, r);
    if (abi.arm) {
        keepsLink = calls;
        savedAt = off = (off + 7) & ~7;
        off += 8 * (nSaved + calls + (calls && FRAMES));
    } else if (nSaved > savedG) {
        off = (off + 15) & ~15;
        savedAt = off;
        off += 16 * (nSaved - savedG);
    }
    frame = off;
    if ((frame || calls) && (8 + 8 * savedG + frame) % 16) frame += 16 - (8 + 8 * savedG + frame) % 16;
    homesAt = frame + 8 * savedG + 8;
    if (abi.arm) homesAt = frame = (off + 15) & ~15;

    alignSec(T, 16, 0xCC);
    u32 begin = T->n;
    S[symbol].sec = TEXT;
    S[symbol].off = begin;
    int homes = homesAt;
    inFront = frontHolds();
    if (!inFront) nFront = 0;
    if (inFront) homesAt = abi.arm ? 0 : 8;
    else prologue();
    for (int n = B[lay[0]].first; n >= 0; n = N[n].next) {
        if (N[n].op != N_PARAM || N[n].seen < 0) continue;
        int w = webOf(n), p = place1(n, 1), x = N[n].x;
        if (p == NOWHERE) continue;
        int from = x >= HOME ? FRAMED + w : x;
        addMv(p, from);
        if (x < HOME && p < FRAMED && W[w].stack && W[w].atDef) addMv(FRAMED + w, from);
    }
    moves();
    aliases();
    nextWithin = 0;
    for (int o = 0; o < nLay; o++) {
        int b = lay[o], next = -1;
        if (skipped[b]) continue;
        for (int q = o + 1; q < nLay && next < 0; q++)
            if (!skipped[lay[q]]) next = lay[q];
        if (B[b].head && !B[b].cold && o) jumpTo(-2, -1);
        setLabel(b);
        if (inFront && o == nFront) {
            inFront = false;
            homesAt = homes;
            prologue();
        }
        tailFrom = nStart;
        if (atStart[b] >= 0) moveList(atStart[b]);
        for (int n = B[b].first; n >= 0; n = N[n].next) {
            Node *i = &N[n];
            if ((i->fl & FOLD) || i->op == N_RES2 || i->op == N_PARAM) continue;
            here2 = 2 * idxOf[n];
            flagsUsed = i->op == N_OFLAG ||
                        (i->op == N_BR && (N[i->a].fl & FOLD) && (N[i->a].op == N_OFLAG || (N[i->a].fl & FLAGS)));
            if (nextWithin < nWithin && Mo[within[nextWithin]].pos <= here2) {
                for (; nextWithin < nWithin && Mo[within[nextWithin]].pos <= here2; nextWithin++) {
                    struct Move *m = &Mo[within[nextWithin]];
                    if (m->pos != here2) die("a move out of its place", 0);
                    addMv(m->to, m->from);
                }
                moves();
            }
            write1(n, next);
        }
    }
    flagsUsed = false;
    for (int o = 0; o < nLay; o++)
        for (int way = 0; way < 2; way++) {
            int b = lay[o];
            if (onWay[2 * b + way] < 0) continue;
            Node *t = &N[termOf(b)];
            int to = alias[way ? t->y : t->x];
            setLabel(nB + 2 * b + way);
            tailFrom = nStart;
            moveList(onWay[2 * b + way]);
            if (endsLike(to, true)) jumpTo(-1, to);
        }
    assemble();
    if (abi.sysv) return;

    Sec *x = &sec[XDATA], *pd = &sec[PDATA];
    alignSec(x, 4, 0);
    u32 info = x->n;
    u8 head[4] = {1, (u8)prolog, (u8)(nc / 2), 0};
    put(x, head, 4);
    put(x, codes, (u32)nc);
    alignSec(x, 4, 0);
    rel(pd, pd->n, -TEXT, 3);
    put4(pd, nFront ? begin + (u32)La[lay[nFront]].at + (u32)before2[La[lay[nFront]].items] : begin);
    rel(pd, pd->n, -TEXT, 3);
    put4(pd, T->n);
    rel(pd, pd->n, -XDATA, 3);
    put4(pd, info);
}
static void fresh(void) {
#ifdef DUMP
    if (poison >= 0)
        for (int i = 0; i < nTracked; i++) {
            const char *s = tracked[i].s;
            if (!strcmp(s, "S") || !strncmp(s, "s->", 3) || !strcmp(s, "inl") || !strcmp(s, "sections") || !strcmp(s, "Db") || strstr(s, "sym") || !strcmp(s, "FUNC") || !strcmp(s, "bodies")) continue;
            memset(*tracked[i].at, poison, tracked[i].n);
        }
#endif
    gen++;
    genNow++;
    usedN = nPool = 0;
    nN = nA = nB = nF = nVar = nE = scopes = placedN = nO = 0;
}
#ifdef DUMP
#include "dump.c"
#endif
/* What a parameter's type is followed by, which only an optimizer uses. */
static void attributes(const char **q) {
    while (eat(q, " noalias") || eat(q, " nonnull")) continue;
}
static void function(const char *p, int symbol, const char *params) {
    fresh();
    int entry = newB();
    struct Args args = {0};
    self = symbol;
    statusAt = -1;
    nameOf("entry", 5, 0, true)->blk = entry;
    place(entry);
    for (const char *q = params; *q != ')';) {
        if (args.g + args.x + args.words >= MAX_ARGS) die("too many parameters", q);
        eat(&q, ", ");
        int t = type(&q);
        attributes(&q);
        need(&q, " %");
        int n;
        const char *s = ident(&q, &n);
        if (t < T_I1 || t > T_DBL) die("a parameter", params);
        int v = mk(N_PARAM, t, -1, -1);
        N[v].x = nextTyped(&args, t);
        if (t == T_I1) { /* the caller answers for the low bit only */
            N[v].t = T_I32;
            v = mk(N_AND, T_I32, v, cst(1));
        }
        Val x = {(u8)t, v, -1};
        nameOf(s, n, 0, false)->val = x;
        if (t == T_PTR && n == 6 && !memcmp(s, "status", 6)) statusAt = v;
    }
    asked.end = 0;
    nIn = nTook = nSpare = 0;
    body(p, 0, 0);
    settle();
    dump("read");
    shape(true);
    dump("shape");
    walk();
    bool everKept = kept;
    tidy();
    for (int k = 0; k < 3 && promote(); k++) {
        dump("promoted");
        shape(false);
        walk();
        everKept |= kept;
        tidy();
    }
    if (everKept && abi.arm) die("a loop entered from its own end only", 0); /* not tried on ARM64: clang compiles the unit */
    dump("walk");
    layout();
    choose();
    dump("choose");
    lives();
    joinPhis();
    registers();
    places();
    dump("places");
    writeFunction(symbol);
}

/* ── One unit ───────────────────────────────────────────────────────────────────────────────────────────── */
#ifndef SMALL
#define SMALL 80
#endif
static int hex(char c) { return c <= '9' ? c - '0' : (c | 32) - 'a' + 10; }
static void global(const char *p) {
    p++;
    int n;
    const char *s = ident(&p, &n);
    int y = symOf(s, n);
    need(&p, " = ");
    bool local = false, ext = false, ro = false, hidden = false;
    for (;;) {
        if (eat(&p, "private ") || eat(&p, "internal ")) local = true;
        else if (eat(&p, "external ")) ext = true;
        else if (eat(&p, "hidden ")) hidden = true;
        else if (eat(&p, "unnamed_addr "))
            ;
        else if (eat(&p, "constant ")) {
            ro = true;
            break;
        } else if (eat(&p, "global ")) break;
        else die("a global", p);
    }
    if (ext) return;
    int t = type(&p);
    need(&p, " ");
    bool addresses = t == T_ARR && !strncmp(p, "[ptr ", 5);
    if (abi.elf && (*p == '@' || addresses)) ro = false; /* addresses, written when the program starts */
    Sec *d = &sec[ro ? RDATA : DATA];
    if (t != T_ARR || *p != 'c') alignSec(d, t == T_ARR && !addresses ? 4 : 8, 0);
    S[y].sec = ro ? RDATA : DATA;
    S[y].ext = !local;
    S[y].hidden = hidden;
    S[y].off = d->n;
    if (*p == 'c') {
        p += 2;
        while (*p != '"') {
            u8 c = (u8)*p++;
            if (c == '\\') {
                c = (u8)(hex(p[0]) << 4 | hex(p[1]));
                p += 2;
            }
            put(d, &c, 1);
        }
    } else if (t == T_ARR && eat(&p, "zeroinitializer")) {
        for (i64 k = 0; k < arrSize; k++) {
            u8 z = 0;
            put(d, &z, 1);
        }
    } else if (t == T_ARR) {
        need(&p, "[");
        while (*p != ']') {
            eat(&p, ", ");
            if (addresses) {
                need(&p, "ptr ");
                if (!eat(&p, "null")) {
                    need(&p, "@");
                    const char *o = ident(&p, &n);
                    rel(d, d->n, symOf(o, n), 1);
                }
                put4(d, 0);
                put4(d, 0);
                continue;
            }
            need(&p, "i32 ");
            put4(d, (u32)number(&p));
        }
    } else if (t == T_I32) {
        put4(d, (u32)number(&p));
    } else {
        if (t != T_PTR && t != T_I64) die("a global's type", p);
        i64 v = 0;
        if (*p == '@') {
            p++;
            const char *o = ident(&p, &n);
            rel(d, d->n, symOf(o, n), 1);
        } else if (!eat(&p, "null")) v = number(&p);
        put(d, &v, 8);
    }
    if (*p == '"' || *p == ']') p++;
    tail(p);
}
/* A function's text as what a call of it can be replaced by; q: its parameters. */
static int inlineOf(const char *q, const char *b, const char *close) {
    GROW(inl, nInl, cInl);
    Inline *g = &inl[nInl];
    memset(g, 0, sizeof *g);
    g->body = b;
    g->status = -1;
    while (*q != ')') {
        eat(&q, ", ");
        int t = type(&q);
        attributes(&q);
        need(&q, " %");
        if (g->np == 16) die("inline parameters", q);
        g->param[g->np].s = ident(&q, &g->param[g->np].n);
        if (t == T_PTR && g->param[g->np].n == 6 && !memcmp(g->param[g->np].s, "status", 6)) g->status = g->np;
        g->np++;
    }
    const char *prev = b, *end;
    for (const char *r = b; r < close; prev = r, r = end + 1) {
        end = strchr(r, '\n');
        if (strncmp(r, "  ret ", 6)) continue;
        g->rets++;
        const char *e = end;
        while (e > r && e[-1] >= '0' && e[-1] <= '9') e--;
        if (e < end && e - r >= 10 && !memcmp(e - 10, ", !fails !", 10)) g->fails += g->fails >= 0;
        else if (e < end && e - r >= 11 && !memcmp(e - 11, ", !either !", 11)) g->fails = -1;
        else {
            /* Older emitters returned a delegated call directly, without
             * !either. Its status is the callee's, including on failure.
             * Keep the caller's check even when the wrapper is inlined. */
            for (const char *p = prev; r - p > 11; p++)
                if (!memcmp(p, "ptr %status", 11) && !nameCh(p[11])) { g->fails = -1; break; }
        }
    }
    return nInl++;
}
static bool onLine(const char *p, const char *end, const char *word) {
    int n = (int)strlen(word);
    for (; end - p >= n; p++)
        if (!memcmp(p, word, (size_t)n)) return true;
    return false;
}
/* Whether calls of the function of this text had better be replaced by what it does: its first lines are what it mostly
 * does, up to the blocks the emitter puts at the end. */
static bool small(const char *q, const char *b, const char *close) {
    int cost = 0, np = 0;
    if (close - b > 9000) return false;
    if (onLine(q, b - 1, " noinline ")) return false;
    for (; q < b && *q != ')'; q++) np += *q == '%';
    if (q == b) die("a parameter list", q);
    if (np > 16) return false;
    for (const char *p = b; p < close; p = strchr(p, '\n') + 1) {
        if (*p != ' ') {
            if (!strncmp(p, "slow", 4) || !strncmp(p, "fail", 4) || !strncmp(p, "exit", 4) || !strncmp(p, "methodmiss", 10)) break;
            continue;
        }
        const char *e = strchr(p, '\n'), *eq = memchr(p, '=', (size_t)(e - p));
        const char *op = eq ? eq + 2 : p + 2;
        if (!strncmp(op, "alloca", 6)) {
            if (!strncmp(p, "  %locals", 9)) return false;
            continue;
        }
        if (!strncmp(op, "getelementptr", 13) || !strncmp(op, "br label", 8) || !strncmp(op, "ret", 3) || !strncmp(op, "extractvalue", 12) ||
            !strncmp(op, "insertvalue", 11) || !strncmp(op, "inttoptr", 8) || !strncmp(op, "bitcast", 7) || !strncmp(op, "zext", 4))
            continue;
        if (onLine(p, e, "ptr %l") || onLine(p, e, "ptr %m") || onLine(p, e, "ptr %z")) continue;
        cost += !strncmp(op, "call", 4) ? 5 : 1;
        if (cost > SMALL) return false;
    }
    return true;
}
TLS Sec obj; /* the object file */
static void w1(int v) {
    u8 c = (u8)v;
    put(&obj, &c, 1);
}
static void w2(int v) {
    u8 c[2] = {(u8)v, (u8)(v >> 8)};
    put(&obj, c, 2);
}
static void w4(u32 v) { put4(&obj, v); }
/* Numbers the names the object has, from `first` on: those it gives and those it asks for; an undefined name that nothing
 * uses is left out. */
static int numbered(int first) {
    static _Thread_local bool *used;
    used = mem(used, (size_t)nS + 1);
    memset(used, 0, (size_t)nS + 1);
    for (int k = 1; k < NSEC; k++)
        for (int r = 0; r < sec[k].nr; r++)
            if (sec[k].r[r].sym >= 0) used[sec[k].r[r].sym] = true;
    for (int k = 0; k < nS; k++) {
        Sym *y = &S[k];
        y->coff = -1;
        if (y->inl >= 0 || (y->sec && !y->ext) || (!y->sec && !used[k])) continue;
        y->coff = first++;
    }
    return first;
}
/* The object for Windows: header, sections, relocations, symbols (one a section, then the names), strings. */
static void writeCoff(void) {
    static const char secName[NSEC][8] = {"", ".text", ".rdata", ".data", ".xdata", ".pdata"};
    static const u32 flags[NSEC] = {0, 0x60500020, 0x40500040, 0xC0500040, 0x40300040, 0x40300040};

    u32 at[NSEC], rat[NSEC], pos = 20 + 40 * (NSEC - 1);
    for (int k = 1; k < NSEC; k++) {
        at[k] = pos;
        pos += sec[k].n;
        rat[k] = pos;
        pos += 10u * (u32)(sec[k].nr + (sec[k].nr >= 0xffff));
    }
    int ns = numbered(NSEC - 1);
    w2(0x8664);
    w2(NSEC - 1);
    w4(0);
    w4(pos);
    w4((u32)ns);
    w2(0);
    w2(0);
    for (int k = 1; k < NSEC; k++) {
        bool many = sec[k].nr >= 0xffff;
        put(&obj, secName[k], 8);
        w4(0);
        w4(0);
        w4(sec[k].n);
        w4(sec[k].n ? at[k] : 0);
        w4(sec[k].nr ? rat[k] : 0);
        w4(0);
        w2(many ? 0xffff : sec[k].nr);
        w2(0);
        w4(flags[k] | (many ? 0x01000000u : 0));
    }
    for (int k = 1; k < NSEC; k++) {
        for (int r = 0; r < sec[k].nr; r++) {
            struct Rel *e = &sec[k].r[r];
            if (e->sym >= 0 && S[e->sym].coff < 0) {
                u32 v;
                memcpy(&v, sec[k].b + e->at, 4);
                v += S[e->sym].off;
                memcpy(sec[k].b + e->at, &v, 4);
                e->sym = S[e->sym].sec - 1;
            } else e->sym = e->sym < 0 ? -e->sym - 1 : S[e->sym].coff;
        }
        if (sec[k].n) put(&obj, sec[k].b, sec[k].n);
        if (sec[k].nr >= 0xffff) {
            w4((u32)sec[k].nr + 1);
            w4(0);
            w2(0);
        }
        for (int r = 0; r < sec[k].nr; r++) {
            w4(sec[k].r[r].at);
            w4((u32)sec[k].r[r].sym);
            w2(sec[k].r[r].type);
        }
    }
    for (int k = 1; k < NSEC; k++) {
        put(&obj, secName[k], 8);
        w4(0);
        w2(k);
        w2(0);
        w1(3);
        w1(0);
    }
    u32 str = 4;
    for (int k = 0; k < nS; k++) {
        Sym *y = &S[k];
        if (y->coff < 0) continue;
        if (y->len <= 8) {
            char b[8] = {0};
            memcpy(b, y->s, (size_t)y->len);
            put(&obj, b, 8);
        } else {
            w4(0);
            w4(str);
            str += (u32)y->len + 1;
        }
        w4(y->sec ? y->off : 0);
        w2(y->sec);
        w2(y->sec == TEXT || !y->sec ? 0x20 : 0);
        w1(2);
        w1(0);
    }
    w4(str);
    for (int k = 0; k < nS; k++)
        if (S[k].coff >= 0 && S[k].len > 8) {
            put(&obj, S[k].s, (u32)S[k].len);
            w1(0);
        }
}

static void w8(u64 v) {
    w4((u32)v);
    w4((u32)(v >> 32));
}
static void padTo(u32 at) {
    while (obj.n < at) w1(0);
}
/* The object for Linux: header, .text, .rodata, .data, their relocations (with what to add), symbols, strings, and the
 * table of these. No code needs an executable stack (.note.GNU-stack). */
static void writeElf(void) {
    enum { E_REL = 4, E_SYM = 7, E_STR, E_NAMES, E_STACK, E_ALL };
    static const char names[] = "\0.rela.text\0.rela.rodata\0.rela.data\0.symtab\0.strtab\0.shstrtab\0.note.GNU-stack";
    static const u8 nameAt[E_ALL] = {0, 6, 17, 30, 1, 12, 25, 36, 44, 52, 62};
    static const u8 flags[4] = {0, 6, 2, 3}; /* what is allocated, written, run */
    int ns = numbered(4);
    u32 at[E_ALL], size[E_ALL] = {0}, pos = 64;
    for (int k = 1; k < 4; k++) {
        at[k] = pos;
        size[k] = sec[k].n;
        pos = (pos + sec[k].n + 15) & ~15u;
    }
    for (int k = 1; k < 4; k++) {
        at[E_REL - 1 + k] = pos;
        size[E_REL - 1 + k] = 24 * (u32)sec[k].nr;
        pos += 24 * (u32)sec[k].nr;
    }
    at[E_SYM] = pos;
    size[E_SYM] = 24 * (u32)ns;
    pos += size[E_SYM];
    at[E_STR] = pos;
    size[E_STR] = 1;
    for (int k = 0; k < nS; k++)
        if (S[k].coff >= 0) size[E_STR] += (u32)S[k].len + 1;
    pos += size[E_STR];
    at[E_NAMES] = at[E_STACK] = pos;
    size[E_NAMES] = sizeof names;
    pos = (pos + (u32)sizeof names + 7) & ~7u;
    /* the header */
    put(&obj, "\177ELF\2\1\1\0\0\0\0\0\0\0\0", 16);
    w2(1);
    w2(abi.arm ? 183 : 62);
    w4(1);
    w8(0);
    w8(0);
    w8(pos);
    w4(0);
    w2(64);
    w2(0);
    w2(0);
    w2(64);
    w2(E_ALL);
    w2(E_NAMES);
    for (int k = 1; k < 4; k++) {
        put(&obj, sec[k].b, sec[k].n);
        padTo(at[k + 1]);
    }
    for (int k = 1; k < 4; k++)
        for (int r = 0; r < sec[k].nr; r++) {
            struct Rel *e = &sec[k].r[r];
            i64 add = 0;
            int type, sym = e->sym < 0 ? -e->sym : S[e->sym].coff; /* below 0: from the start of a section */
            if (e->type == 1) { /* the address, in 8 bytes */
                type = abi.arm ? R_ABS64 : 1;
                memcpy(&add, sec[k].b + e->at, 8);
            } else if (abi.arm) {
                type = e->type;
                add = e->add;
            } else { /* from what follows the instruction: type - 4 bytes after these 4 */
                i32 v;
                memcpy(&v, sec[k].b + e->at, 4);
                add = (i64)v - 4 - (e->type - 4);
                u8 op = sec[k].b[e->at - 1];
                type = op == 0xE8 || op == 0xE9 ? 4 : 2; /* a call, by the linker's table if need be; or data */
            }
            if (e->sym >= 0 && sym < 0) {
                add += S[e->sym].off;
                sym = S[e->sym].sec;
            }
            w8(e->at);
            w4((u32)type);
            w4((u32)sym);
            w8((u64)add);
        }
    w8(0);
    w8(0);
    w8(0);
    for (int k = 1; k < 4; k++) {
        w4(0);
        w1(3);
        w1(0);
        w2(k);
        w8(0);
        w8(0);
    }
    u32 str = 1;
    for (int k = 0; k < nS; k++) {
        Sym *y = &S[k];
        if (y->coff < 0) continue;
        w4(str);
        w1(1 << 4 | (y->sec == TEXT ? 2 : y->sec ? 1 : 0));
        w1(y->hidden ? 2 : 0);
        w2(y->sec);
        w8(y->sec ? y->off : 0);
        w8(0);
        str += (u32)y->len + 1;
    }
    w1(0);
    for (int k = 0; k < nS; k++)
        if (S[k].coff >= 0) {
            put(&obj, S[k].s, (u32)S[k].len);
            w1(0);
        }
    put(&obj, names, sizeof names);
    padTo(pos);
    for (int k = 0; k < E_ALL; k++) {
        bool rela = k >= E_REL && k < E_SYM;
        w4(nameAt[k]);
        w4(!k ? 0 : k < 4 ? 1 : rela ? 4 : k == E_SYM ? 2 : k == E_STACK ? 1 : 3);
        w8(k < 4 ? flags[k] : rela ? 0x40 : 0);
        w8(0);
        w8(k ? at[k] : 0);
        w8(size[k]);
        w4(rela ? E_SYM : k == E_SYM ? E_STR : 0);
        w4(rela ? (u32)(k - E_REL + 1) : k == E_SYM ? 4 : 0);
        w8(!k ? 0 : k < 4 ? 16 : rela || k == E_SYM ? 8 : 1);
        w8(rela || k == E_SYM ? 24 : 0);
    }
}
/* The object for macOS on ARM64: header, one segment of three sections, their relocations, symbols and strings. A call of
 * a function that the unit keeps to itself is written here, for good: without MH_SUBSECTIONS_VIA_SYMBOLS the linker takes
 * each section as one piece. Everything else names a symbol, as Apple's linker wants it: one at the start of each section
 * (ltmp1 to ltmp3) stands for what has no name outside. Relocations go from the end to the start, each addend before its own. */
static void machRelocations(int k, Sec *to, int *count) {
    *count = 0;
    for (int r = sec[k].nr; r-- > 0;) {
        struct Rel *e = &sec[k].r[r];
        int section = e->sym < 0 ? -e->sym : S[e->sym].coff < 0 ? S[e->sym].sec : 0;
        i64 add = section && e->sym >= 0 ? S[e->sym].off : 0;
        u32 sym = (u32)(section ? section - 1 : S[e->sym].coff), how;
        u32 *word = (u32 *)(void *)(sec[k].b + e->at);
        if (e->type == 1) { /* the address, in 8 bytes, with what is to be added there */
            i64 v;
            memcpy(&v, word, 8);
            v += add;
            memcpy(word, &v, 8);
            put4(to, e->at);
            put4(to, 0x0E000000 | sym);
            ++*count;
            continue;
        }
        add += e->add;
        if (e->type == R_CALL) {
            if (section) {
                *word = 0x94000000 | ((u32)((add - (i64)e->at) / 4) & 0x3FFFFFF);
                continue;
            }
            if (add) die("a call into a function", 0);
            how = 0x2D000000;
        } else how = e->type == R_PAGE ? 0x3D000000 : 0x4C000000;
        if (add < -(1 << 23) || add >= 1 << 23) die("an address too far from its symbol", 0);
        if (add) {
            put4(to, e->at);
            put4(to, 0xA4000000 | ((u32)add & 0xFFFFFF));
            ++*count;
        }
        put4(to, e->at);
        put4(to, how | sym);
        ++*count;
    }
}
static void writeMach(void) {
    static const char names[4][2][16] = {{"", ""}, {"__text", "__TEXT"}, {"__const", "__TEXT"}, {"__data", "__DATA"}};
    static _Thread_local Sec rels;
    enum { HEAD = 32 + 72 + 3 * 80 + 24 + 24 + 80 };
    int nr[4] = {0}, ns = 3, defined = 0;
    numbered(3);
    /* The defined ones first, then those asked for. */
    for (int want = 1; want >= 0; want--)
        for (int k = 0; k < nS; k++)
            if (S[k].coff >= 0 && (S[k].sec != 0) == want) {
                S[k].coff = ns++;
                defined += want;
            }
    u32 at[5] = {0}, pos = 0, from[4] = {0}, str = 1;
    for (int k = 1; k < 4; k++) {
        at[k] = pos;
        pos = (pos + sec[k].n + 15) & ~15u;
    }
    rels.n = 0;
    for (int k = 1; k < 4; k++) {
        from[k] = rels.n;
        machRelocations(k, &rels, &nr[k]);
    }
    u32 fixups = HEAD + pos, syms = fixups + rels.n, strings = syms + 16 * (u32)ns;
    w4(0xFEEDFACF);
    w4(0x0100000C);
    w4(0);
    w4(1);
    w4(4);
    w4(HEAD - 32);
    w4(0);
    w4(0);
    w4(25); /* LC_SEGMENT_64 */
    w4(72 + 3 * 80);
    put(&obj, names[0][0], 16);
    w8(0);
    w8(pos);
    w8(HEAD);
    w8(pos);
    w4(7);
    w4(7);
    w4(3);
    w4(0);
    for (int k = 1; k < 4; k++) {
        put(&obj, names[k][0], 16);
        put(&obj, names[k][1], 16);
        w8(at[k]);
        w8(sec[k].n);
        w4(HEAD + at[k]);
        w4(4);
        w4(nr[k] ? fixups + from[k] : 0);
        w4((u32)nr[k]);
        w4(k == TEXT ? 0x80000400 : 0);
        w4(0);
        w4(0);
        w4(0);
    }
    w4(50); /* LC_BUILD_VERSION: macOS 11, the first one on ARM64 */
    w4(24);
    w4(1);
    w4(11 << 16);
    w4(0);
    w4(0);
    w4(2); /* LC_SYMTAB */
    w4(24);
    w4(syms);
    w4((u32)ns);
    w4(strings);
    u32 sizeAt = obj.n;
    w4(0);
    w4(11); /* LC_DYSYMTAB */
    w4(80);
    w4(0);
    w4(3);
    w4(3);
    w4((u32)defined);
    w4(3 + (u32)defined);
    w4((u32)(ns - 3 - defined));
    for (int k = 0; k < 12; k++) w4(0);
    for (int k = 1; k < 4; k++) {
        if (sec[k].n) put(&obj, sec[k].b, sec[k].n);
        padTo(HEAD + (k < 3 ? at[k + 1] : pos));
    }
    if (rels.n) put(&obj, rels.b, rels.n);
    for (int k = 1; k < 4; k++) {
        w4(str);
        w1(0x0E);
        w1(k);
        w2(0);
        w8(at[k]);
        str += 6;
    }
    for (int want = 1; want >= 0; want--)
        for (int k = 0; k < nS; k++) {
            Sym *y = &S[k];
            if (y->coff < 0 || (y->sec != 0) != want) continue;
            w4(str);
            w1(want ? y->hidden ? 0x1F : 0x0F : 0x01);
            w1(y->sec);
            w2(0);
            w8(want ? at[y->sec] + y->off : 0);
            str += (u32)y->len + 2;
        }
    u32 start = obj.n;
    w1(0);
    put(&obj, "ltmp1\0ltmp2\0ltmp3", 18);
    for (int want = 1; want >= 0; want--)
        for (int k = 0; k < nS; k++)
            if (S[k].coff >= 0 && (S[k].sec != 0) == want) {
                w1('_');
                put(&obj, S[k].s, (u32)S[k].len);
                w1(0);
            }
    padTo((obj.n + 7) & ~7u);
    u32 size = obj.n - start;
    memcpy(obj.b + sizeAt, &size, 4);
}
/* Reads the unit `text` (ending with a line end and a 0) and leaves its object in obj; false, with `why`, when refused.
 */
static bool translate(char *text) {
    fnName = 0;
    fnLen = 0;
    nS = nInl = nDb = 0;
    signAt = -1;
    capS = 0;
    obj.n = 0;
    for (int k = 1; k < NSEC; k++) sec[k].n = 0, sec[k].nr = 0;
    if (setjmp(refused)) return false;
    const char *second = strchr(text, '\n');
    others = second && !strncmp(second, "\n; It calls other languages.\n", 29);
    for (const char *p = text; p; p = strstr(p, "\ndefine ")) {
        if (*p == '\n') p++;
        const char *q = p;
        if (!eat(&q, "define ")) {
            p++;
            continue;
        }
        if (!eat(&q, "internal ")) eat(&q, "hidden ");
        type(&q);
        need(&q, " @");
        int n;
        const char *s = ident(&q, &n);
        need(&q, "(");
        const char *b = strchr(q, '\n') + 1, *close = strstr(b, "\n}");
        if (!close) die("a function without an end", p);
        if (n > 7 && !memcmp(s, "flcall_", 7) && small(q, b, close)) {
            int y = symOf(s, n), k = inlineOf(q, b, close);
            S[y].small = k;
        }
        p = close;
    }
    for (const char *p = text; *p;) {
        const char *end = strchr(p, '\n');
        if (*p == '@') global(p);
        else if (*p == 'd' && eat(&p, "define ")) {
            const char *q = p;
            bool in_ = eat(&q, "internal "), hidden = !in_ && eat(&q, "hidden ");
            type(&q);
            need(&q, " @");
            int n;
            const char *s = ident(&q, &n);
            int y = symOf(s, n);
            need(&q, "(");
            fnName = s;
            fnLen = n;
            if (!strchr(q, '{') || end[-1] != '{') die("a function's first line", p);
            const char *b = end + 1;
            const char *close = strstr(b, "\n}");
            if (!close) die("a function without an end", p);
            if (in_ && onLine(q, end, " alwaysinline ")) {
                int k = inlineOf(q, b, close);
                S[y].inl = k;
            } else {
                S[y].ext = !in_;
                S[y].hidden = hidden;
                function(b, y, q);
            }
            p = close + 2;
            end = strchr(p, '\n');
            fnLen = 0;
        } else if (!(*p == '\n' || *p == ';' || *p == '%' || *p == '!' || !strncmp(p, "declare ", 8) ||
                     !strncmp(p, "attributes", 10) || !strncmp(p, "target ", 7) || !strncmp(p, "source_filename", 15)))
            die("a line outside functions", p);
        p = end + 1;
    }
    if (abi.mac) writeMach();
    else if (abi.elf) writeElf();
    else writeCoff();
    return true;
}

/* ── Files ──────────────────────────────────────────────────────────────────────────────────────────────── */
static const u32 shaK[64] = {
    0x428a2f98, 0x71374491, 0xb5c0fbcf, 0xe9b5dba5, 0x3956c25b, 0x59f111f1, 0x923f82a4, 0xab1c5ed5,
    0xd807aa98, 0x12835b01, 0x243185be, 0x550c7dc3, 0x72be5d74, 0x80deb1fe, 0x9bdc06a7, 0xc19bf174,
    0xe49b69c1, 0xefbe4786, 0x0fc19dc6, 0x240ca1cc, 0x2de92c6f, 0x4a7484aa, 0x5cb0a9dc, 0x76f988da,
    0x983e5152, 0xa831c66d, 0xb00327c8, 0xbf597fc7, 0xc6e00bf3, 0xd5a79147, 0x06ca6351, 0x14292967,
    0x27b70a85, 0x2e1b2138, 0x4d2c6dfc, 0x53380d13, 0x650a7354, 0x766a0abb, 0x81c2c92e, 0x92722c85,
    0xa2bfe8a1, 0xa81a664b, 0xc24b8b70, 0xc76c51a3, 0xd192e819, 0xd6990624, 0xf40e3585, 0x106aa070,
    0x19a4c116, 0x1e376c08, 0x2748774c, 0x34b0bcb5, 0x391c0cb3, 0x4ed8aa4a, 0x5b9cca4f, 0x682e6ff3,
    0x748f82ee, 0x78a5636f, 0x84c87814, 0x8cc70208, 0x90befffa, 0xa4506ceb, 0xbef9a3f7, 0xc67178f2};
#if !defined(__ARM_FEATURE_SHA2)
static u32 ror(u32 x, int n) { return x >> n | x << (32 - n); }
static void shaBlock(u32 *h, const u8 *p) {
    u32 w[64];
    for (int i = 0; i < 16; i++)
        w[i] = (u32)p[4 * i] << 24 | (u32)p[4 * i + 1] << 16 | (u32)p[4 * i + 2] << 8 | p[4 * i + 3];
    for (int i = 16; i < 64; i++)
        w[i] = w[i - 16] + (ror(w[i - 15], 7) ^ ror(w[i - 15], 18) ^ w[i - 15] >> 3) + w[i - 7] +
               (ror(w[i - 2], 17) ^ ror(w[i - 2], 19) ^ w[i - 2] >> 10);
    u32 a = h[0], b = h[1], c = h[2], d = h[3], e = h[4], f = h[5], g = h[6], q = h[7];
    for (int i = 0; i < 64; i++) {
        u32 x = q + (ror(e, 6) ^ ror(e, 11) ^ ror(e, 25)) + ((e & f) ^ (~e & g)) + shaK[i] + w[i],
            y = (ror(a, 2) ^ ror(a, 13) ^ ror(a, 22)) + ((a & b) ^ (a & c) ^ (b & c));
        q = g;
        g = f;
        f = e;
        e = d + x;
        d = c;
        c = b;
        b = a;
        a = x + y;
    }
    h[0] += a;
    h[1] += b;
    h[2] += c;
    h[3] += d;
    h[4] += e;
    h[5] += f;
    h[6] += g;
    h[7] += q;
}
#endif
/* So many blocks, by the processor's own instructions where every one has them: a Mac's. */
static void shaBlocks(u32 *h, const u8 *p, size_t many) {
#if defined(__ARM_FEATURE_SHA2)
    uint32x4_t a = vld1q_u32(h), e = vld1q_u32(h + 4);
    for (; many; many--, p += 64) {
        uint32x4_t w[4], a0 = a, e0 = e;
        for (int i = 0; i < 4; i++) w[i] = vreinterpretq_u32_u8(vrev32q_u8(vld1q_u8(p + 16 * i)));
        for (int i = 0; i < 16; i++) {
            uint32x4_t t = vaddq_u32(w[i & 3], vld1q_u32(shaK + 4 * i)), was = a;
            if (i < 12) w[i & 3] = vsha256su1q_u32(vsha256su0q_u32(w[i & 3], w[(i + 1) & 3]), w[(i + 2) & 3], w[(i + 3) & 3]);
            a = vsha256hq_u32(a, e, t);
            e = vsha256h2q_u32(e, was, t);
        }
        a = vaddq_u32(a, a0);
        e = vaddq_u32(e, e0);
    }
    vst1q_u32(h, a);
    vst1q_u32(h + 4, e);
#else
    for (; many; many--, p += 64) shaBlock(h, p);
#endif
}
static void sha256Raw(const u8 *p, size_t n, u8 out[32]) {
    u32 h[8] = {0x6a09e667, 0xbb67ae85, 0x3c6ef372, 0xa54ff53a, 0x510e527f, 0x9b05688c, 0x1f83d9ab, 0x5be0cd19};
    u8 last[128] = {0};
    size_t whole = n & ~(size_t)63, r = n - whole, z = r < 56 ? 64 : 128;
    shaBlocks(h, p, whole / 64);
    memcpy(last, p + whole, r);
    last[r] = 0x80;
    for (int i = 0; i < 8; i++) last[z - 1 - (size_t)i] = (u8)((u64)n * 8 >> 8 * i);
    shaBlocks(h, last, z / 64);
    for (int i = 0; i < 32; i++) out[i] = (u8)(h[i / 4] >> (24 - 8 * (i % 4)));
}
static void sha256(const u8 *p, size_t n, char *hexOut) {
    u8 out[32];
    sha256Raw(p, n, out);
    for (int i = 0; i < 32; i++) {
        hexOut[2 * i] = "0123456789abcdef"[out[i] >> 4];
        hexOut[2 * i + 1] = "0123456789abcdef"[out[i] & 15];
    }
    hexOut[64] = 0;
}
#if defined(_WIN32)
static wchar_t *wide(const char *s) {
    int n = MultiByteToWideChar(CP_UTF8, 0, s, -1, 0, 0);
    wchar_t *w = malloc((size_t)(n + 1) * sizeof *w);
    if (w) {
        w[0] = 0;
        MultiByteToWideChar(CP_UTF8, 0, s, -1, w, n);
    }
    return w;
}
#endif
static FILE *opened(const char *path, bool write) {
#if defined(_WIN32)
    wchar_t *w = wide(path);
    FILE *f = w ? _wfopen(w, write ? L"wb" : L"rb") : 0;
    free(w);
    return f;
#else
    return fopen(path, write ? "wb" : "rb");
#endif
}
enum { BEYOND = 64 }; /* zeros after a file's bytes */
/* The bytes of a file, with room for two more and for eat; null when it cannot be read. */
static char *bytesOf(const char *path, size_t *n) {
    FILE *f = opened(path, false);
    if (!f) return 0;
    char *b = 0;
    long size = -1;
    if (!fseek(f, 0, SEEK_END) && (size = ftell(f)) >= 0 && !fseek(f, 0, SEEK_SET) && (b = malloc((size_t)size + BEYOND)) &&
        fread(b, 1, (size_t)size, f) != (size_t)size) {
        free(b);
        b = 0;
    }
    if (b) memset(b + size, 0, BEYOND);
    fclose(f);
    *n = (size_t)size;
    return b;
}
/* A whole text, a line end and a 0 after it, its CRLF as LF; null when it cannot be read. */
static char *readFile(const char *path) {
    size_t size, w = 0;
    char *text = bytesOf(path, &size);
    if (!text) return 0;
    if (memchr(text, '\r', size)) {
        for (size_t k = 0; k < size; k++)
            if (text[k] != '\r') text[w++] = text[k];
        size = w;
    }
    text[size] = '\n';
    text[size + 1] = 0;
    return text;
}
static bool writeFile(const char *path, const void *p, size_t n) {
    FILE *f = opened(path, true);
    if (!f) return false;
    bool ok = fwrite(p, 1, n, f) == n;
    return !fclose(f) && ok;
}

#if defined(_WIN32)
/* ── The program ────────────────────────────────────────────────────────────────────────────────────────── */
/* What lld does for frog, for a program of x86-64 Windows: the objects of a list into one .exe. They are those of this
 * file, or clang's of C written for ucrtbase.dll (-D_DLL): no library is read, what the objects do not define is taken
 * from kernel32.dll or ucrtbase.dll. What it does not know refuses the link, as a unit is refused. The same objects give
 * the same bytes, whatever the threads. */
typedef struct LSec {
    const u8 *data, *rel; /* its bytes (null: zeros) and its relocations, 10 bytes each */
    u32 size, nrel, flags, align, rva, raw;
    const char *suffix; /* after the `$` of its name */
    struct LObj *obj;
    struct LSec *parent, *child, *sister; /* kept or left with another one; those kept with it */
    i32 out;
    bool live, dropped;
} LSec;
typedef struct {
    LSec *sec;
    u32 value;
    i32 global; /* a name of all the objects, or -1 */
} LRef;
typedef struct LObj {
    const char *path;
    const u8 *b;
    size_t n;
    int nsec, nsym;
    LSec *sec;
    LRef *ref;
    u32 *hash;
    const char *wrong;
} LObj;
typedef struct {
    const char *s;
    u32 len, hash, value, rva;
    LSec *sec;
    i32 import, next;
    bool call; /* called by its name: through a jump to where the import is */
} LName;
typedef struct {
    LName *of;
    int dll;
    u32 iat, thunk;
} LImport;
enum { O_TEXT, O_RDATA, O_DATA, O_PDATA, O_TLS, O_RELOC, NOUT };
static const char outName[NOUT][8] = {".text", ".rdata", ".data", ".pdata", ".tls", ".reloc"};
static const u32 outFlags[NOUT] = {0x60000020, 0x40000040, 0xC0000040, 0x40000040, 0xC0000040, 0x42000040};
static const wchar_t *const dllPath[] = {L"kernel32.dll", L"ucrtbase.dll"};
static const char *const dllName[] = {"KERNEL32.dll", "ucrtbase.dll"};
#define NDLL 2
static LObj *LO;
static int nLO, linkThreads;
static LName *G;
static int nG, cG;
static i32 *gBucket;
static u32 gMask;
static LSec **reached;
static int nReach, cReach;
static LImport *Im;
static int nIm, cIm;
static LSec **inOut[NOUT + 1]; /* the sections of each section of the program; the last list: zeros, the end of .data */
static int nInOut[NOUT + 1], cInOut[NOUT + 1];
static u32 outRva[NOUT], outSize[NOUT], outRaw[NOUT], outFile[NOUT];
static u8 *image;
static struct { /* an address the loader changes when it puts the program elsewhere */
    LSec *in;
    u32 at;
} *Ad;
static int nAd, cAd;
static char linkWhy[400];
static jmp_buf unlinked;
static void noLink(const char *what, const char *name, u32 len) {
    snprintf(linkWhy, sizeof linkWhy, "%s %.*s", what, (int)(len > 200 ? 200 : len), name ? name : "");
    longjmp(unlinked, 1);
}
static u32 get4(const u8 *p) {
    u32 v;
    memcpy(&v, p, 4);
    return v;
}
static u16 get2(const u8 *p) {
    u16 v;
    memcpy(&v, p, 2);
    return v;
}
static void set4(u8 *p, u32 v) { memcpy(p, &v, 4); }
static void set2(u8 *p, u32 v) {
    u16 w = (u16)v;
    memcpy(p, &w, 2);
}
static void set8(u8 *p, u64 v) { memcpy(p, &v, 8); }
static u32 hashOf(const char *s, u32 n) {
    u64 h = n * 0x9E3779B97F4A7C15ull;
    while (n >= 8) {
        u64 v;
        memcpy(&v, s, 8);
        h = (h ^ v) * 0xFF51AFD7ED558CCDull;
        h ^= h >> 32;
        s += 8;
        n -= 8;
    }
    u64 v = 0;
    memcpy(&v, s, n);
    h = (h ^ v) * 0xC4CEB9FE1A85EC53ull;
    return (u32)(h ^ h >> 32);
}
/* Runs f(0) to f(n - 1) on the link's threads. */
typedef struct {
    void (*f)(int);
    volatile LONG next;
    int n;
} Each;
static DWORD WINAPI eachOf(LPVOID x) {
    Each *e = x;
    for (LONG k; (k = InterlockedIncrement(&e->next) - 1) < e->n;) e->f(k);
    return 0;
}
static void each(int n, void (*f)(int)) {
    Each e = {f, 0, n};
    HANDLE h[64];
    int k = 0, want = (n < linkThreads ? n : linkThreads) - 1;
    for (; k < want && k < 63; k++)
        if (!(h[k] = CreateThread(0, 0, eachOf, &e, 0, 0))) break;
    eachOf(&e);
    if (k) WaitForMultipleObjects((DWORD)k, h, TRUE, INFINITE);
    while (k) CloseHandle(h[--k]);
}
static bool nameIs(const LName *g, const char *s) { return g->len == strlen(s) && !memcmp(g->s, s, g->len); }
static const char *symName(const LObj *o, const u8 *sym, u32 *len) {
    const char *s = (const char *)sym;
    if (get4(sym)) {
        *len = s[7] ? 8 : (u32)strlen(s);
        return s;
    }
    u32 strings = get4(o->b + 8) + 18u * (u32)o->nsym, at = get4(sym + 4);
    if (at >= o->n - strings) return 0;
    s = (const char *)o->b + strings + at;
    *len = (u32)strlen(s); /* the last of the file is a 0: readObject */
    return s;
}
/* The sections and the names of object k, as far as it says them alone. */
static void readObject(int k) {
    LObj *o = &LO[k];
    if (!o->b) {
        wchar_t *w = wide(o->path);
        HANDLE f = w ? CreateFileW(w, GENERIC_READ, FILE_SHARE_READ, 0, OPEN_EXISTING, 0, 0) : INVALID_HANDLE_VALUE;
        LARGE_INTEGER size;
        free(w);
        o->wrong = "cannot read";
        if (f == INVALID_HANDLE_VALUE) return;
        u8 *b = 0;
        DWORD got = 0;
        if (GetFileSizeEx(f, &size) && size.QuadPart < 1 << 30 && (b = malloc((size_t)size.QuadPart + 1)) &&
            ReadFile(f, b, (DWORD)size.QuadPart, &got, 0) && got == size.QuadPart) {
            o->b = b;
            o->n = got;
        }
        CloseHandle(f);
        if (!o->b) return;
    }
    const u8 *b = o->b;
    o->wrong = "not an object of x86-64 Windows:";
    if (o->n < 24 || get2(b) != 0x8664 || b[o->n - 1]) return;
    o->nsec = get2(b + 2);
    o->nsym = (int)get4(b + 12);
    u64 syms = get4(b + 8), head = 20u + get2(b + 16);
    if (head + 40ull * (u64)o->nsec > o->n || syms + 18ull * (u64)(u32)o->nsym + 4 > o->n) return;
    o->sec = calloc((size_t)o->nsec + 1, sizeof *o->sec);
    o->ref = calloc((size_t)o->nsym + 1, sizeof *o->ref);
    o->hash = calloc((size_t)o->nsym + 1, sizeof *o->hash);
    if (!o->sec || !o->ref || !o->hash) return;
    for (int i = 0; i < o->nsec; i++) {
        const u8 *h = b + head + 40 * i;
        LSec *s = &o->sec[i];
        s->obj = o;
        s->flags = get4(h + 36);
        s->size = get4(h + 16);
        s->align = s->flags >> 20 & 15 ? 1u << ((s->flags >> 20 & 15) - 1) : 16;
        u32 at = get4(h + 20), rel = get4(h + 24), many = get2(h + 32);
        if (!(s->flags & 0x80) && s->size) {
            if ((u64)at + s->size > o->n) return;
            s->data = b + at;
        }
        if (s->flags & 0x01000000 && many == 0xffff) {
            if ((u64)rel + 10 > o->n) return;
            many = get4(b + rel) - 1;
            rel += 10;
        }
        if ((u64)rel + 10ull * many > o->n || (many && !s->data)) return;
        s->nrel = many;
        s->rel = b + rel;
        const char *name = (const char *)h;
        u32 len = name[7] ? 8 : (u32)strlen(name);
        char whole[9] = {0};
        memcpy(whole, name, len);
        if (whole[0] == '/') { /* a long name, of the strings */
            u32 strings = (u32)syms + 18u * (u32)o->nsym, to = (u32)atoi(whole + 1);
            if (to >= o->n - strings) return;
            name = (const char *)b + strings + to;
            len = (u32)strlen(name);
        } else {
            char *copy = malloc(len + 1u);
            if (!copy) return;
            memcpy(copy, whole, len + 1u);
            name = copy;
        }
        const char *dollar = memchr(name, '$', len);
        s->suffix = dollar ? dollar : "";
        if (s->flags & 0x800 || !strncmp(name, ".debug", 6) || !strncmp(name, ".llvm", 5)) {
            s->dropped = true;
            if (!strcmp(name, ".drectve") && s->data) /* only libraries are asked for, and they are not read */
                for (u32 p = 0; p + 1 < s->size; p++)
                    if ((s->data[p] == '/' || s->data[p] == '-') && (!p || s->data[p - 1] == ' ') &&
                        _strnicmp((const char *)s->data + p + 1, "defaultlib:", s->size - p - 1 < 11 ? s->size - p - 1 : 11)) {
                        o->wrong = "an option for the linker in";
                        return;
                    }
        } else if (!strncmp(name, ".tls", 4)) s->out = O_TLS;
        else if (!strncmp(name, ".pdata", 6)) s->out = O_PDATA;
        else if (s->flags & 0x20) s->out = O_TEXT;
        else if (s->flags & 0x80) s->out = NOUT;
        else if (s->flags & 0x80000000u) s->out = O_DATA;
        else if (s->flags & 0x40) s->out = O_RDATA;
        else s->dropped = true;
        if (!strncmp(name, ".CRT", 4)) {
            o->wrong = "a function to call before main in";
            return;
        }
    }
    for (int i = 0; i < o->nsym; i++) {
        const u8 *y = b + syms + 18 * i;
        o->ref[i].global = -1;
        if (y[16] == 2) {
            u32 len;
            const char *s = symName(o, y, &len);
            if (!s) return;
            o->hash[i] = hashOf(s, len);
        } else if (y[16] == 105) {
            o->wrong = "a weak name in";
            return;
        }
        i += y[17];
    }
    o->wrong = 0;
}
static int linkName(const char *s, u32 len, u32 h) {
    for (int k = gBucket[h & gMask]; k >= 0; k = G[k].next)
        if (G[k].hash == h && G[k].len == len && !memcmp(G[k].s, s, len)) return k;
    GROW(G, nG, cG);
    LName *g = &G[nG];
    memset(g, 0, sizeof *g);
    g->s = s;
    g->len = len;
    g->hash = h;
    g->import = -1;
    g->next = gBucket[h & gMask];
    gBucket[h & gMask] = nG;
    return nG++;
}
/* What the names of o are among those of the others: a section every object has a copy of is kept once. */
static void joinObject(LObj *o) {
    const u8 *syms = o->b + get4(o->b + 8);
    u8 *selection = calloc((size_t)o->nsec + 1, 1);
    if (!selection) noLink("no memory for", o->path, (u32)strlen(o->path));
    for (int i = 0; i < o->nsym; i += 1 + syms[18 * i + 17]) {
        const u8 *y = syms + 18 * i;
        int sec = (i16)get2(y + 12);
        u32 value = get4(y + 8);
        LRef *r = &o->ref[i];
        if (sec > o->nsec) noLink("a name out of the sections of", o->path, (u32)strlen(o->path));
        LSec *s = sec > 0 ? &o->sec[sec - 1] : 0;
        r->sec = s;
        r->value = value;
        if (y[16] == 3 && s && !value && y[17] && s->flags & 0x1000 && i + 1 < o->nsym) { /* the section's own name */
            const u8 *aux = y + 18;
            selection[sec] = aux[14];
            if (aux[14] == 5) {
                int p = get2(aux + 12);
                if (!p || p > o->nsec) noLink("a section without its own in", o->path, (u32)strlen(o->path));
                s->parent = &o->sec[p - 1];
                s->sister = s->parent->child;
                s->parent->child = s;
            } else if (aux[14] < 1 || aux[14] > 2) noLink("a choice of sections in", o->path, (u32)strlen(o->path));
            continue;
        }
        if (y[16] != 2) continue;
        u32 len;
        const char *name = symName(o, y, &len);
        int k = linkName(name, len, o->hash[i]);
        LName *g = &G[k];
        r->global = k;
        if (!s) {
            if (sec || value) noLink("a name without a place:", name, len);
            continue;
        }
        if (!g->sec) {
            g->sec = s;
            g->value = value;
        } else if (selection[sec] == 2 && g->sec != s) s->dropped = true;
        else noLink("defined twice:", name, len);
    }
    free(selection);
}
static void keep(LSec *s) {
    if (s->live || s->dropped) return;
    s->live = true;
    GROW(reached, nReach, cReach);
    reached[nReach++] = s;
}
static void imported(LName *g, bool call) {
    const char *s = g->s;
    u32 len = g->len;
    if (len > 6 && !memcmp(s, "__imp_", 6)) {
        int k = linkName(s + 6, len - 6, hashOf(s + 6, len - 6));
        if (G[k].sec) noLink("imported and defined:", s, len);
        imported(&G[k], false);
        return;
    }
    if (call) g->call = true;
    if (g->import >= 0) return;
    static HMODULE dll[NDLL];
    char name[256];
    if (len >= sizeof name) noLink("undefined:", s, len);
    memcpy(name, s, len);
    name[len] = 0;
    for (int d = 0; d < NDLL; d++) {
        if (!dll[d] && !(dll[d] = LoadLibraryExW(dllPath[d], 0, LOAD_LIBRARY_SEARCH_SYSTEM32))) continue;
        if (!GetProcAddress(dll[d], name)) continue;
        GROW(Im, nIm, cIm);
        Im[nIm].of = 0;
        Im[nIm].dll = d;
        Im[nIm].iat = (u32)(g - G); /* until the names no longer move */
        g->import = nIm++;
        return;
    }
    noLink("undefined:", s, len);
}
static bool isImp(const LName *g) { return g->len > 6 && !memcmp(g->s, "__imp_", 6); }
/* What the program needs: what its first function reaches, and what is read of a program without being named. */
static void reach(void) {
    int first = linkName("mainCRTStartup", 14, hashOf("mainCRTStartup", 14)),
        tls = linkName("_tls_used", 9, hashOf("_tls_used", 9));
    if (!G[first].sec) noLink("undefined: mainCRTStartup", 0, 0);
    keep(G[first].sec);
    if (G[tls].sec) keep(G[tls].sec);
    for (int k = 0; k < nLO; k++) /* the bounds of the threads' data are the first and last of it */
        for (int s = 0; s < LO[k].nsec; s++)
            if (LO[k].sec[s].out == O_TLS && (!*LO[k].sec[s].suffix || !strcmp(LO[k].sec[s].suffix, "$ZZZ"))) keep(&LO[k].sec[s]);
    while (nReach) {
        LSec *s = reached[--nReach];
        for (LSec *c = s->child; c; c = c->sister) keep(c);
        if (s->out == O_TEXT) /* the unwinding of the functions of a section that is not chosen among several */
            for (int p = 0; p < s->obj->nsec; p++)
                if (s->obj->sec[p].out == O_PDATA && !s->obj->sec[p].parent) keep(&s->obj->sec[p]);
        for (u32 r = 0; r < s->nrel; r++) {
            u32 y = get4(s->rel + 10 * r + 4);
            int type = get2(s->rel + 10 * r + 8);
            if (y >= (u32)s->obj->nsym) noLink("a relocation of no name in", s->obj->path, (u32)strlen(s->obj->path));
            if (type == 1) {
                GROW(Ad, nAd, cAd);
                Ad[nAd].in = s;
                Ad[nAd++].at = get4(s->rel + 10 * r);
            }
            LRef *f = &s->obj->ref[y];
            LSec *to = f->global >= 0 ? G[f->global].sec : f->sec;
            if (to) {
                if (to->dropped) noLink("a section left out is used in", s->obj->path, (u32)strlen(s->obj->path));
                keep(to);
            } else if (f->global < 0) noLink("a relocation of no section in", s->obj->path, (u32)strlen(s->obj->path));
            else {
                if (type == 1 && isImp(&G[f->global])) noLink("the place of an import is kept:", G[f->global].s, G[f->global].len);
                imported(&G[f->global], true);
            }
        }
    }
}
static int bySuffix(const void *a, const void *b) {
    const LSec *x = *(LSec *const *)a, *y = *(LSec *const *)b;
    int c = strcmp(x->suffix, y->suffix);
    return c ? c : x->raw < y->raw ? -1 : x->raw > y->raw;
}
static u32 upTo(u32 n, u32 a) { return (n + a - 1) & ~(a - 1); }
static int importBefore(const void *a, const void *b) {
    const LImport *x = a, *y = b;
    if (x->dll != y->dll) return x->dll - y->dll;
    const LName *p = &G[x->iat], *q = &G[y->iat];
    int c = memcmp(p->s, q->s, p->len < q->len ? p->len : q->len);
    return c ? c : (int)p->len - (int)q->len;
}
static u32 thunkAt, importAt, iatAt, iatSize; /* in .text; in .rdata */
static u32 importBytes(u8 *to, u32 rva) { /* the import tables at rva: their size, written when `to` is */
    u32 at = 20 * (NDLL + 1), names;
    int used = 0;
    for (int d = 0; d < NDLL; d++) {
        int n = 0;
        for (int k = 0; k < nIm; k++) n += Im[k].dll == d;
        if (n) used++;
    }
    names = at + 8u * (u32)(nIm + used); /* the names' addresses; the same again is iatAt */
    u32 look = at, cell = iatAt, text = names;
    int row = 0, k = 0;
    for (int d = 0; d < NDLL; d++) {
        if (k >= nIm || Im[k].dll != d) continue;
        if (to) {
            set4(to + 20 * row, rva + look);
            set4(to + 20 * row + 16, cell);
        }
        for (; k < nIm && Im[k].dll == d; k++, look += 8, cell += 8) {
            const LName *g = Im[k].of;
            Im[k].iat = cell;
            if (to) {
                set8(to + look, rva + text);
                set8(image + outRaw[O_RDATA] + (cell - outRva[O_RDATA]), rva + text);
                memcpy(to + text + 2, g->s, g->len);
            }
            text = upTo(text + 2 + g->len + 1, 2);
        }
        look += 8;
        cell += 8;
        if (to) {
            set4(to + 20 * row + 12, rva + text);
            memcpy(to + text, dllName[d], strlen(dllName[d]));
        }
        text = upTo(text + (u32)strlen(dllName[d]) + 1, 2);
        row++;
    }
    iatSize = 8u * (u32)(nIm + used);
    return text;
}
/* A run of sections written by one thread. */
typedef struct {
    int out, from, to;
    const char *wrong;
    LSec *in;
} Run;
static Run *runs;
static int nRuns, cRuns;
static void writeRun(int k) {
    Run *w = &runs[k];
    for (int i = w->from; i < w->to; i++) {
        LSec *s = inOut[w->out][i];
        u8 *to = image + s->raw;
        memcpy(to, s->data, s->size);
        if (w->out == O_TEXT && i + 1 < nInOut[O_TEXT]) /* what is between two functions */
            memset(to + s->size, 0xcc, inOut[O_TEXT][i + 1]->raw - s->raw - s->size);
        for (u32 r = 0; r < s->nrel; r++) {
            const u8 *q = s->rel + 10 * r;
            u32 at = get4(q);
            int type = get2(q + 8);
            LRef *f = &s->obj->ref[get4(q + 4)];
            u32 rva;
            LSec *in = f->sec;
            if (f->global >= 0) {
                rva = G[f->global].rva;
                in = G[f->global].sec;
            } else rva = f->sec->rva + f->value;
            w->in = s;
            if ((u64)at + (type == 1 ? 8 : 4) > s->size) {
                w->wrong = "a relocation out of its section in";
                return;
            }
            u8 *p = to + at;
            switch (type) {
            case 0: break;
            case 1: {
                u64 v;
                memcpy(&v, p, 8);
                set8(p, v + 0x140000000ull + rva);
                break;
            }
            case 3: set4(p, get4(p) + rva); break;
            case 4:
            case 5:
            case 6:
            case 7:
            case 8:
            case 9: set4(p, get4(p) + rva - (s->rva + at + (u32)type)); break;
            case 11:
                if (!in) {
                    w->wrong = "a thread's address of no section in";
                    return;
                }
                set4(p, get4(p) + rva - outRva[in->out == NOUT ? O_DATA : in->out]);
                break;
            default: w->wrong = "a relocation it does not know in"; return;
            }
        }
    }
}
static int byBegin(const void *a, const void *b) {
    u32 x = get4(a), y = get4(b);
    return x < y ? -1 : x > y;
}
static int byNumber(const void *a, const void *b) {
    u32 x = *(const u32 *)a, y = *(const u32 *)b;
    return x < y ? -1 : x > y;
}
/* The sum of a part of the program: a million bytes. */
static u64 *sums;
static u32 total;
static void sumPart(int k) {
    u64 sum = 1;
    for (u64 at = (u64)k << 20, end = at + (1 << 20); at < end && at + 8 <= total; at += 8) {
        u64 v;
        memcpy(&v, image + at, 8);
        sum = (sum ^ v) * 0x9E3779B97F4A7C15ull;
        sum ^= sum >> 29;
    }
    sums[k] = sum;
}
/* The program of the objects LO, at `path`; false, with linkWhy, when it is not written. */
static bool link(const char *path, int threads) {
    linkThreads = threads;
    linkWhy[0] = 0;
    wchar_t *place = wide(path);
    HANDLE file = INVALID_HANDLE_VALUE;
    static HANDLE made; /* kept by what a jump finds */
    if (setjmp(unlinked)) {
        if (made) { /* half written */
            UnmapViewOfFile(image);
            CloseHandle(made);
            DeleteFileW(place);
        }
        return false;
    }
    each(nLO, readObject);
    u32 names = 1;
    for (int k = 0; k < nLO; k++) {
        if (LO[k].wrong) noLink(LO[k].wrong, LO[k].path, (u32)strlen(LO[k].path));
        names += (u32)LO[k].nsym;
    }
    for (gMask = 1023; gMask < names / 2; gMask = 2 * gMask + 1) {}
    if (!(gBucket = malloc((gMask + 1ull) * sizeof *gBucket))) noLink("no memory", 0, 0);
    memset(gBucket, 0xff, (gMask + 1ull) * sizeof *gBucket);
    for (int k = 0; k < nLO; k++) joinObject(&LO[k]);
    reach();
    u32 seq = 0;
    bool suffixes[NOUT + 1] = {0};
    for (int k = 0; k < nLO; k++)
        for (int i = 0; i < LO[k].nsec; i++) {
            LSec *s = &LO[k].sec[i];
            if (!s->live || !s->size) continue;
            if (!s->data && s->out != NOUT && s->out != O_TLS) noLink("a section without its bytes in", LO[k].path, (u32)strlen(LO[k].path));
            s->raw = seq++;
            suffixes[s->out] |= *s->suffix != 0;
            GROW(inOut[s->out], nInOut[s->out], cInOut[s->out]);
            inOut[s->out][nInOut[s->out]++] = s;
        }
    for (int o = 0; o <= NOUT; o++)
        if (suffixes[o]) qsort(inOut[o], (size_t)nInOut[o], sizeof *inOut[o], bySuffix);
    if (nIm) qsort(Im, (size_t)nIm, sizeof *Im, importBefore);
    int calls = 0;
    for (int k = 0; k < nIm; k++) {
        Im[k].of = &G[Im[k].iat];
        Im[k].of->import = k;
        if (Im[k].of->call) Im[k].thunk = (u32)calls++;
    }
    /* The places: a page a section at least, one after the other. */
    u32 rva = 0x1000, raw = 0x400;
    for (int o = 0; o < O_RELOC; o++) {
        u32 at = 0;
        outRva[o] = rva;
        outRaw[o] = raw;
        for (int i = 0; i < nInOut[o]; i++) {
            LSec *s = inOut[o][i];
            at = upTo(at, s->align);
            s->rva = rva + at;
            s->raw = raw + at;
            at += s->size;
            if (at > 1u << 30) noLink("more than a gigabyte of program", 0, 0);
        }
        if (o == O_TEXT) {
            at = upTo(at, 16);
            thunkAt = at;
            at += 8u * (u32)calls;
        } else if (o == O_RDATA) {
            at = upTo(at, 8);
            iatAt = rva + at;
            importBytes(0, 0);
            at += iatSize;
            importAt = at;
            at += importBytes(0, 0);
        }
        outFile[o] = upTo(at, 512);
        if (o == O_DATA)
            for (int i = 0; i < nInOut[NOUT]; i++) {
                LSec *s = inOut[NOUT][i];
                at = upTo(at, s->align);
                s->rva = rva + at;
                at += s->size;
                if (at > 1u << 30) noLink("more than a gigabyte of data", 0, 0);
            }
        outSize[o] = at;
        rva += upTo(at, 0x1000);
        raw += outFile[o];
    }
    outRva[O_RELOC] = rva;
    outRaw[O_RELOC] = raw;
    for (int k = 0; k < nG; k++) {
        LName *g = &G[k];
        if (g->sec) g->rva = g->sec->rva + g->value;
        else if (isImp(g)) {
            int of = linkName(g->s + 6, g->len - 6, hashOf(g->s + 6, g->len - 6));
            g = &G[k];
            if (G[of].import >= 0) g->rva = Im[G[of].import].iat;
        } else if (g->import >= 0) g->rva = outRva[O_TEXT] + thunkAt + 8 * Im[g->import].thunk;
    }
    u32 *at = malloc((nAd + 1ull) * 4), nReloc = 0;
    u8 *reloc = calloc(1, (u64)nAd * 14 + 32);
    if (!at || !reloc) noLink("no memory", 0, 0);
    bool inOrder = true;
    for (int k = 0; k < nAd; k++) {
        at[k] = Ad[k].in->rva + Ad[k].at;
        inOrder &= !k || at[k - 1] < at[k];
    }
    if (!inOrder) qsort(at, (size_t)nAd, 4, byNumber);
    for (int k = 0; k < nAd;) { /* a block a page */
        u32 page = at[k] & ~0xfffu, head = nReloc;
        nReloc += 8;
        for (; k < nAd && (at[k] & ~0xfffu) == page; k++, nReloc += 2) set2(reloc + nReloc, 0xa000 | (at[k] & 0xfff));
        nReloc = upTo(nReloc, 4);
        set4(reloc + head, page);
        set4(reloc + head + 4, nReloc - head);
    }
    outSize[O_RELOC] = nReloc;
    outFile[O_RELOC] = upTo(nReloc, 512);
    total = raw + outFile[O_RELOC];
    /* The program is written in its file's own pages: four times as fast as from memory. */
    file = place ? CreateFileW(place, GENERIC_READ | GENERIC_WRITE, 0, 0, CREATE_ALWAYS, FILE_ATTRIBUTE_NORMAL, 0) : file;
    if (file == INVALID_HANDLE_VALUE) noLink("cannot write", path, (u32)strlen(path));
    HANDLE pages = CreateFileMappingW(file, 0, PAGE_READWRITE, 0, total, 0);
    image = pages ? MapViewOfFile(pages, FILE_MAP_WRITE, 0, 0, total) : 0;
    if (pages) CloseHandle(pages);
    if (!image) {
        CloseHandle(file);
        DeleteFileW(place);
        noLink("cannot write", path, (u32)strlen(path));
    }
    made = file;
    memcpy(image + raw, reloc, nReloc);
    for (int o = 0; o < O_RELOC; o++) {
        u32 many = 0;
        for (int i = 0, from = 0; i <= nInOut[o]; i++) {
            bool bytes = i < nInOut[o] && inOut[o][i]->data; /* or zeros of a thread's data, which are there */
            if (bytes) {
                many += inOut[o][i]->size + 4 * inOut[o][i]->nrel;
                if (many < 200000) continue;
            }
            if (i + bytes > from) {
                GROW(runs, nRuns, cRuns);
                memset(&runs[nRuns], 0, sizeof *runs);
                runs[nRuns].out = o;
                runs[nRuns].from = from;
                runs[nRuns++].to = i + bytes;
            }
            from = i + 1;
            many = 0;
        }
    }
    each(nRuns, writeRun);
    for (int k = 0; k < nRuns; k++)
        if (runs[k].wrong) noLink(runs[k].wrong, runs[k].in->obj->path, (u32)strlen(runs[k].in->obj->path));
    for (int k = 0; k < nIm; k++) {
        if (!Im[k].of->call) continue;
        u8 *p = image + outRaw[O_TEXT] + thunkAt + 8 * Im[k].thunk;
        p[0] = 0xff;
        p[1] = 0x25;
        set4(p + 2, Im[k].iat - (outRva[O_TEXT] + thunkAt + 8 * Im[k].thunk + 6));
    }
    u32 imports = nIm ? importBytes(image + outRaw[O_RDATA] + importAt, outRva[O_RDATA] + importAt) : 0;
    { /* the functions' unwinding, by their address */
        u8 *p = image + outRaw[O_PDATA];
        size_t n = outSize[O_PDATA] / 12;
        bool sorted_ = true;
        for (size_t k = 1; k < n && sorted_; k++) sorted_ = get4(p + 12 * k - 12) <= get4(p + 12 * k);
        if (!sorted_) qsort(p, n, 12, byBegin);
    }
    /* The header. */
    static const u8 dos[64] = {'M', 'Z', 0x78, 0, 1, 0, 0, 0, 4, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0x40};
    memcpy(image, dos, 64);
    set4(image + 60, 0x78);
    memcpy(image + 64, "\x0e\x1f\xba\x0e\x00\xb4\x09\xcd\x21\xb8\x01\x4c\xcd\x21" "For Windows, 64 bits.$", 36);
    u8 *h = image + 0x78;
    int sections = 0;
    for (int o = 0; o < NOUT; o++) sections += outSize[o] != 0;
    memcpy(h, "PE\0", 4);
    set2(h + 4, 0x8664);
    set2(h + 6, (u32)sections);
    set2(h + 20, 240);
    set2(h + 22, 0x22);
    u8 *p = h + 24;
    set2(p, 0x20b);
    p[2] = 14;
    set4(p + 4, outFile[O_TEXT]);
    set4(p + 8, outFile[O_RDATA] + outFile[O_DATA] + outFile[O_PDATA] + outFile[O_TLS] + outFile[O_RELOC]);
    set4(p + 16, G[linkName("mainCRTStartup", 14, hashOf("mainCRTStartup", 14))].rva);
    set4(p + 20, outRva[O_TEXT]);
    set8(p + 24, 0x140000000ull);
    set4(p + 32, 0x1000);
    set4(p + 36, 512);
    set2(p + 40, 6);
    set2(p + 48, 6);
    set4(p + 56, upTo(outRva[O_RELOC] + (nReloc ? nReloc : 1), 0x1000));
    set4(p + 60, 0x400);
    set2(p + 68, 3);
    set2(p + 70, 0x8160);
    set8(p + 72, 8 << 20);
    set8(p + 80, 4096);
    set8(p + 88, 1 << 20);
    set8(p + 96, 4096);
    set4(p + 108, 16);
    u8 *dir = p + 112;
    if (nIm) {
        set4(dir + 8, outRva[O_RDATA] + importAt);
        set4(dir + 12, imports);
        set4(dir + 96, iatAt);
        set4(dir + 100, iatSize);
    }
    if (outSize[O_PDATA]) {
        set4(dir + 24, outRva[O_PDATA]);
        set4(dir + 28, outSize[O_PDATA]);
    }
    if (nReloc) {
        set4(dir + 40, outRva[O_RELOC]);
        set4(dir + 44, nReloc);
    }
    int tls = linkName("_tls_used", 9, hashOf("_tls_used", 9));
    if (G[tls].sec) {
        set4(dir + 72, G[tls].rva);
        set4(dir + 76, 40);
    } else if (outSize[O_TLS]) noLink("data of threads without _tls_used", 0, 0);
    u8 *t = dir + 128;
    for (int o = 0; o < NOUT; o++) {
        if (!outSize[o]) continue;
        memcpy(t, outName[o], 8);
        set4(t + 8, outSize[o]);
        set4(t + 12, outRva[o]);
        set4(t + 16, outFile[o]);
        set4(t + 20, outFile[o] ? outRaw[o] : 0);
        set4(t + 36, outFlags[o]);
        t += 40;
    }
    { /* no time in the header: a number of the bytes, by which Windows tells two programs of the same name apart */
        int parts = (int)((total + (1u << 20) - 1) >> 20);
        u64 sum = total;
        if (!(sums = calloc((size_t)parts, sizeof *sums))) noLink("no memory", 0, 0);
        each(parts, sumPart);
        for (int k = 0; k < parts; k++) sum = (sum ^ sums[k]) * 0x9E3779B97F4A7C15ull;
        set4(h + 8, (u32)(sum >> 32) | 1);
    }
    UnmapViewOfFile(image);
    CloseHandle(file);
    made = 0;
    return true;
}

#endif

/* ── The command ────────────────────────────────────────────────────────────────────────────────────────── */
#if defined(__APPLE__)
#include <dlfcn.h>
#include <sys/stat.h>
#include <unistd.h>
/* ── The program, on a Mac ──────────────────────────────────────────────────────────────────────────────── */
/* What Apple's linker does for a --dev build of frog, for ARM64: the objects of a list into a program or a shared library,
 * signed for this machine as Apple's linker signs (ad hoc). They are those of this file and clang's of C and C++ without static
 * constructors. No library is read: what the objects do not define comes from libSystem, which this process has too, so that it can
 * say whether a name is there. What nothing reaches is left out, by pieces: from a symbol to the next one in clang's objects, a whole
 * section in the others. Anything it does not know refuses the link, and Apple's linker does it. The same objects give the same bytes. */
enum { MP_TEXT, MP_STUBS, MP_CONST, MP_GOT, MP_RELRO, MP_DATA, MP_TVARS, MP_TDATA, MP_TBSS, MP_BSS, MP_ALL, MP_DROP };
static const struct {
    const char *name, *segment;
    u32 flags;
} mpOut[MP_ALL] = {{"__text", "__TEXT", 0x80000400}, {"__stubs", "__TEXT", 0x80000400}, {"__const", "__TEXT", 0}, {"__got", "__DATA", 0},
                   {"__const", "__DATA", 0}, {"__data", "__DATA", 0}, {"__thread_vars", "__DATA", 0x13}, {"__thread_data", "__DATA", 0x11},
                   {"__thread_bss", "__DATA", 0x12}, {"__bss", "__DATA", 1}};
typedef struct {
    u32 obj, sec, at, size; /* in its section */
    u32 rel, nrel; /* in relOf: its relocations */
    u64 to; /* its address */
    bool live;
} MPiece;
typedef struct {
    const u8 *data, *rel; /* null: zeros */
    u64 addr, size;
    u32 nrel, align, first, count; /* its pieces */
    int out;
} MSec;
typedef struct {
    const char *path;
    const u8 *b, *sym;
    size_t n;
    const char *str;
    u32 nsec, nsym, strSize;
    bool split; /* may be cut at its symbols */
    MSec *sec; /* from 1 */
    i32 *to; /* of each symbol: its piece, or -2 - its name, or -1 */
    u32 *off;
} MObj;
typedef struct {
    const char *s;
    u32 len, hash, off;
    i32 next, piece; /* piece -1: not defined by the objects */
    i32 import, got, stub;
    u32 shared, align; /* the size of a variable that several objects may declare and none defines */
} MName;
typedef struct {
    u64 at; /* an address in the data, and what it holds */
    i32 import; /* -1: an address of this file */
    i64 add;
} MFix;
static MObj *MO;
static int nMO;
static MPiece *MPc;
static int nPc, cPc;
static MName *MN;
static int nMN, cMN, nImp, nGot, nStub;
static i32 *mBucket;
static u32 mMask;
static u32 *relOf;
static MFix *MF;
static int nMF, cMF;
static char linkWhy[400];
static jmp_buf unlinked;
static u8 *mImage;
static size_t mSize, mCap;
static _Noreturn void noLink(const char *what, const char *name, u32 len) {
    snprintf(linkWhy, sizeof linkWhy, "%s %.*s", what, (int)(len > 200 ? 200 : len), name ? name : "");
    longjmp(unlinked, 1);
}
static _Noreturn void noObject(const MObj *o, const char *what) {
    const char *slash = strrchr(o->path, '/');
    slash = slash ? slash + 1 : o->path;
    noLink(what, slash, (u32)strlen(slash));
}
static u32 get4(const u8 *p) {
    u32 v;
    memcpy(&v, p, 4);
    return v;
}
static u64 get8(const u8 *p) {
    u64 v;
    memcpy(&v, p, 8);
    return v;
}
static void set4(u8 *p, u32 v) { memcpy(p, &v, 4); }
static void set8(u8 *p, u64 v) { memcpy(p, &v, 8); }
static u32 hashOf(const char *s, u32 n) {
    u64 h = n * 0x9E3779B97F4A7C15ull;
    for (; n >= 8; s += 8, n -= 8) {
        h = (h ^ get8((const u8 *)s)) * 0xFF51AFD7ED558CCDull;
        h ^= h >> 32;
    }
    u64 v = 0;
    memcpy(&v, s, n);
    h = (h ^ v) * 0xC4CEB9FE1A85EC53ull;
    return (u32)(h ^ h >> 32);
}
static int nameOfMac(const char *s, u32 len) {
    u32 h = hashOf(s, len);
    for (int k = mBucket[h & mMask]; k >= 0; k = MN[k].next)
        if (MN[k].hash == h && MN[k].len == len && !memcmp(MN[k].s, s, len)) return k;
    GROW(MN, nMN, cMN);
    MN[nMN] = (MName){s, len, h, 0, mBucket[h & mMask], -1, -1, -1, -1, 0, 0};
    mBucket[h & mMask] = nMN;
    return nMN++;
}
static int byAddress(const void *a, const void *b) {
    u32 x = *(const u32 *)a, y = *(const u32 *)b;
    return x < y ? -1 : x > y;
}
/* The piece of section `s` that holds its byte `at`. */
static int cutAt(const MSec *s, u64 at) {
    u32 low = s->first, high = s->first + s->count;
    while (high - low > 1) {
        u32 mid = (low + high) / 2;
        if (MPc[mid].at <= at) low = mid;
        else high = mid;
    }
    return (int)low;
}
static int sectionKind(const MObj *o, const u8 *h) {
    u32 flags = get4(h + 64), type = flags & 0xff;
    bool text = !strncmp((const char *)h + 16, "__TEXT", 16), data = !strncmp((const char *)h + 16, "__DATA", 16);
    const char *name = (const char *)h;
    if (flags & 0x02000000 || !strncmp((const char *)h + 16, "__DWARF", 16) || !strncmp((const char *)h + 16, "__LD", 16) ||
        !strncmp(name, "__eh_frame", 16))
        return MP_DROP;
    if (text && !strncmp(name, "__text", 16)) return MP_TEXT;
    if (text && (!strncmp(name, "__const", 16) || type == 2 || type == 3 || type == 4 || type == 14)) return MP_CONST;
    if (data && type == 0 && !strncmp(name, "__const", 16)) return MP_RELRO;
    if (data && type == 0 && !strncmp(name, "__data", 16)) return MP_DATA;
    if (data && type == 1) return MP_BSS;
    if (data && type == 0x11) return MP_TDATA;
    if (data && type == 0x12) return MP_TBSS;
    if (data && type == 0x13) return MP_TVARS;
    if (!get8(h + 40)) return MP_DROP;
    noObject(o, "a section it does not know in");
}
static void readMac(int k) {
    MObj *o = &MO[k];
    if (!o->b) {
        o->b = (const u8 *)bytesOf(o->path, &o->n);
        if (!o->b) noObject(o, "cannot read");
    }
    const u8 *b = o->b, *c = b + 32;
    if (o->n < 32 || get4(b) != 0xFEEDFACF || get4(b + 4) != 0x0100000C || get4(b + 12) != 1) noObject(o, "not an object for ARM64:");
    o->split = get4(b + 24) & 0x2000;
    u64 end = 32ull + get4(b + 20);
    if (end > o->n) noObject(o, "cut short:");
    const u8 *segment = 0, *table = 0;
    for (u32 i = 0; i < get4(b + 16); i++) {
        if ((u64)(c - b) + 8 > end || get4(c + 4) < 8 || (u64)(c - b) + get4(c + 4) > end) noObject(o, "cut short:");
        if (get4(c) == 25) segment = c;
        if (get4(c) == 2) table = c;
        c += get4(c + 4);
    }
    if (!segment || !table || get4(segment + 4) < 72 + 80ull * get4(segment + 64)) noObject(o, "no sections or no symbols in");
    o->nsec = get4(segment + 64);
    o->nsym = get4(table + 12);
    o->strSize = get4(table + 20);
    u64 syms = get4(table + 8), strs = get4(table + 16);
    if (syms + 16ull * o->nsym > o->n || strs + o->strSize > o->n || (o->strSize && b[strs + o->strSize - 1])) noObject(o, "cut short:");
    o->sym = b + syms;
    o->str = (const char *)b + strs;
    o->sec = calloc(o->nsec + 1, sizeof *o->sec);
    o->to = malloc((o->nsym + 1) * sizeof *o->to);
    o->off = calloc(o->nsym + 1, sizeof *o->off);
    u32 *cut = malloc((o->nsym + 1) * sizeof *cut);
    if (!o->sec || !o->to || !o->off || !cut) noObject(o, "no memory for");
    for (u32 i = 1; i <= o->nsec; i++) {
        const u8 *h = segment + 72 + 80 * (i - 1);
        MSec *s = &o->sec[i];
        s->out = sectionKind(o, h);
        s->addr = get8(h + 32);
        s->size = get8(h + 40);
        u32 at = get4(h + 48), rel = get4(h + 56);
        s->align = get4(h + 52);
        s->nrel = get4(h + 60);
        bool zeros = s->out == MP_BSS || s->out == MP_TBSS;
        if (s->align > 14 || s->size > 1u << 30 || (!zeros && (u64)at + s->size > o->n) || (u64)rel + 8ull * s->nrel > o->n || (zeros && s->nrel))
            noObject(o, "a section out of bounds in");
        s->data = zeros ? 0 : b + at;
        s->rel = b + rel;
    }
    /* The pieces: cut at each symbol of the section. */
    for (u32 i = 1; i <= o->nsec; i++) {
        MSec *s = &o->sec[i];
        s->first = (u32)nPc;
        if (s->out == MP_DROP || !s->size) continue;
        int n = 0;
        cut[n++] = 0;
        for (u32 y = 0; o->split && y < o->nsym; y++) {
            const u8 *e = o->sym + 16 * y;
            if ((e[4] & 0xe0) || (e[4] & 0x0e) != 0x0e || e[5] != i || (get4(e + 4) >> 16 & 0x200)) continue;
            u64 v = get8(e + 8) - s->addr;
            if (v < s->size) cut[n++] = (u32)v;
        }
        qsort(cut, (size_t)n, sizeof *cut, byAddress);
        for (int j = 0; j < n; j++) {
            if (j && cut[j] == cut[j - 1]) continue;
            GROW(MPc, nPc, cPc);
            MPc[nPc++] = (MPiece){(u32)k, i, cut[j], 0, 0, 0, 0, false};
            s->count++;
        }
        for (u32 j = 0; j < s->count; j++)
            MPc[s->first + j].size = (j + 1 < s->count ? MPc[s->first + j + 1].at : (u32)s->size) - MPc[s->first + j].at;
    }
    free(cut);
    for (u32 y = 0; y < o->nsym; y++) {
        const u8 *e = o->sym + 16 * y;
        u32 at = get4(e), desc = get4(e + 4) >> 16;
        o->to[y] = -1;
        if (e[4] & 0xe0) continue; /* of a debugger */
        if (at >= o->strSize) noObject(o, "a name out of bounds in");
        u32 len = (u32)strlen(o->str + at);
        int type = e[4] & 0x0e, piece = -1;
        if (type == 0x0e) {
            if (!e[5] || e[5] > o->nsec) noObject(o, "a name without a section in");
            const MSec *s = &o->sec[e[5]];
            if (!s->count) continue;
            u64 v = get8(e + 8) - s->addr;
            if (v > s->size) noObject(o, "a name out of its section in");
            piece = cutAt(s, v);
            o->off[y] = (u32)v - MPc[piece].at;
        } else if (type || (get8(e + 8) && (!(e[4] & 1) || get8(e + 8) > 1u << 30))) noObject(o, "a name of a kind it does not know in");
        if (!(e[4] & 1)) {
            o->to[y] = piece;
            continue;
        }
        if (desc & 0xC0) noObject(o, "a weak name in"); /* defined or asked for weakly */
        int g = nameOfMac(o->str + at, len);
        if (piece < 0 && get8(e + 8)) {
            if (MN[g].shared < get8(e + 8)) MN[g].shared = (u32)get8(e + 8);
            if (MN[g].align < (desc >> 8 & 15)) MN[g].align = desc >> 8 & 15;
        }
        if (piece >= 0) {
            if (MN[g].piece >= 0) noLink("defined twice:", o->str + at, len);
            MN[g].piece = piece;
            MN[g].off = o->off[y];
        }
        o->to[y] = -2 - g;
    }
}
/* The variables that are only declared: zeros, a section each, of an object that is none of the files. */
static void shareMac(void) {
    u32 n = 0;
    for (int g = 0; g < nMN; g++) n += MN[g].piece < 0 && MN[g].shared;
    if (!n) return;
    MObj *o = &MO[nMO];
    o->path = "shared variables";
    o->sec = calloc(n + 1, sizeof *o->sec);
    if (!o->sec) noObject(o, "no memory for");
    for (int g = 0; g < nMN; g++) {
        if (MN[g].piece >= 0 || !MN[g].shared) continue;
        MSec *s = &o->sec[++o->nsec];
        *s = (MSec){.size = MN[g].shared, .align = MN[g].align, .first = (u32)nPc, .count = 1, .out = MP_BSS};
        GROW(MPc, nPc, cPc);
        MPc[nPc] = (MPiece){(u32)nMO, o->nsec, 0, MN[g].shared, 0, 0, 0, false};
        MN[g].piece = nPc++;
    }
    nMO++;
}
/* Each piece's relocations, in the order its object has them: an addend stays before the one it is for. */
static void sortRelocations(void) {
    u64 all = 0;
    for (int k = 0; k < nMO; k++)
        for (u32 i = 1; i <= MO[k].nsec; i++) all += MO[k].sec[i].count ? MO[k].sec[i].nrel : 0;
    relOf = malloc((size_t)(all + 1) * sizeof *relOf);
    if (!relOf) noLink("no memory", 0, 0);
    u32 at = 0;
    for (int k = 0; k < nMO; k++)
        for (u32 i = 1; i <= MO[k].nsec; i++) {
            MSec *s = &MO[k].sec[i];
            if (!s->count) continue;
            for (u32 r = 0; r < s->nrel; r++) {
                u32 place = get4(s->rel + 8 * r);
                if (place & 0x80000000 || place + 4ull > s->size) noObject(&MO[k], "a relocation out of bounds in");
                MPc[cutAt(s, place)].nrel++;
            }
            for (u32 j = 0; j < s->count; j++) {
                MPc[s->first + j].rel = at;
                at += MPc[s->first + j].nrel;
                MPc[s->first + j].nrel = 0;
            }
            for (u32 r = 0; r < s->nrel; r++) {
                MPiece *p = &MPc[cutAt(s, get4(s->rel + 8 * r))];
                relOf[p->rel + p->nrel++] = r;
            }
        }
}
enum { MR_ABS, MR_LESS, MR_CALL, MR_PAGE, MR_LOW, MR_GOT_PAGE, MR_GOT_LOW, MR_TO_GOT, MR_TLV_PAGE, MR_TLV_LOW, MR_ADDEND };
static i32 *toVisit;
static int nToVisit, cToVisit;
static void reach(int piece) {
    if (MPc[piece].live) return;
    MPc[piece].live = true;
    GROW(toVisit, nToVisit, cToVisit);
    toVisit[nToVisit++] = piece;
}
static int importOf(int g) {
    MName *n = &MN[g];
    if (n->import >= 0) return n->import;
    /* One of ours that no object has is a fault, not a name of the system. */
    static const char *const ours[] = {"_fletllvm_", "_froglet_", "_flet_", "_flcall_", "_fl_"};
    for (u32 k = 0; k < LEN(ours); k++)
        if (n->len >= strlen(ours[k]) && !memcmp(n->s, ours[k], strlen(ours[k]))) noLink("nothing defines", n->s, n->len);
    if (n->len < 2 || n->s[0] != '_' || !dlsym(RTLD_DEFAULT, n->s + 1)) noLink("libSystem has no", n->s, n->len);
    return n->import = nImp++;
}
/* Follows what the roots reach; gives a place in the table of addresses, or a stub, to each name of the system that wants one. */
static void follow(void) {
    while (nToVisit) {
        MPiece p = MPc[toVisit[--nToVisit]];
        const MObj *o = &MO[p.obj];
        const MSec *s = &o->sec[p.sec];
        for (u32 r = 0; r < p.nrel; r++) {
            u32 how = get4(s->rel + 8 * relOf[p.rel + r] + 4);
            int kind = (int)(how >> 28);
            if (kind == MR_ADDEND) continue;
            if (!(how & 0x08000000) || (how & 0xFFFFFF) >= o->nsym) noObject(o, "a relocation without a name in");
            i32 to = o->to[how & 0xFFFFFF];
            if (to == -1) noObject(o, "a relocation to a section left out of");
            if (to <= -2) {
                MName *n = &MN[-2 - to];
                if (n->piece < 0) {
                    importOf(-2 - to);
                    if (kind == MR_CALL && n->stub < 0) n->stub = nStub++;
                    if ((kind == MR_CALL || kind == MR_GOT_PAGE || kind == MR_GOT_LOW) && n->got < 0) n->got = nGot++;
                    if (kind == MR_PAGE || kind == MR_LOW || kind == MR_TLV_PAGE || kind == MR_TLV_LOW) noLink("the address of a name of the system:", n->s, n->len);
                    continue;
                }
                to = n->piece;
            }
            reach(to);
        }
    }
}
static u8 *mBytes(size_t n) { /* n more bytes at the end of the file, zeros */
    if (mSize + n > mCap) {
        size_t cap = (mSize + n) * 2;
        mImage = mem(mImage, cap);
        memset(mImage + mCap, 0, cap - mCap);
        mCap = cap;
    }
    mSize += n;
    return mImage + mSize - n;
}
static void mPut(const void *p, size_t n) { memcpy(mBytes(n), p, n); }
static void mByte(int v) { *mBytes(1) = (u8)v; }
static void m4(u32 v) { mPut(&v, 4); }
static void m8(u64 v) { mPut(&v, 8); }
static void mName16(const char *s) { memcpy(mBytes(16), s, strlen(s)); }
static void mPad(size_t to) {
    if (mSize % to) mBytes(to - mSize % to);
}
static void mUleb(u64 v) {
    do {
        mByte((int)(v & 127) | (v > 127 ? 128 : 0));
        v >>= 7;
    } while (v);
}
static int ulebSize(u64 v) {
    int n = 1;
    while (v >>= 7) n++;
    return n;
}
static int fixOrder(const void *a, const void *b) {
    const MFix *x = a, *y = b;
    return x->at < y->at ? -1 : x->at > y->at;
}
static void fixAt(u64 at, i32 import, i64 add) {
    GROW(MF, nMF, cMF);
    MF[nMF++] = (MFix){at, import, add};
}
/* The names a library gives, as the loader looks them up: a tree of their common beginnings. */
typedef struct {
    u32 from, to, depth, at; /* the names from..to share their first `depth` bytes; where the node is written */
} MNode;
static int *given;
static int nGiven;
static MNode *MT;
static int nMT, cMT;
static int givenOrder(const void *a, const void *b) {
    const MName *x = &MN[*(const int *)a], *y = &MN[*(const int *)b];
    int c = memcmp(x->s, y->s, x->len < y->len ? x->len : y->len);
    return c ? c : x->len < y->len ? -1 : x->len > y->len;
}
static u32 nextOf(const MNode *t, u32 k, u32 *depth) { /* the names from k that go the same way after t, and how far */
    const MName *first = &MN[given[k]];
    u32 end = k + 1;
    while (end < t->to && MN[given[end]].s[t->depth] == first->s[t->depth]) end++;
    const MName *last = &MN[given[end - 1]];
    *depth = t->depth;
    while (*depth < first->len && *depth < last->len && first->s[*depth] == last->s[*depth]) ++*depth;
    return end;
}
static u64 mBase; /* where the file is loaded */
static u32 exportTree(bool write, u32 start) { /* its size; the nodes' places come from the pass before */
    u32 pos = 0;
    int next = 1;
    for (int k = 0; k < nMT; k++) {
        MNode t = MT[k];
        u32 from = t.from, kids = 0, depth;
        bool ends = MN[given[from]].len == t.depth;
        u64 address = ends ? MPc[MN[given[from]].piece].to + MN[given[from]].off - mBase : 0;
        MT[k].at = pos;
        if (write && mSize != start + pos) noLink("the tree of exported names", 0, 0);
        u32 info = ends ? 1 + (u32)ulebSize(address) : 0;
        if (write) {
            mUleb(info);
            if (ends) mUleb(0), mUleb(address);
        }
        pos += (u32)ulebSize(info) + info;
        if (ends) from++;
        for (u32 j = from; j < t.to; j = nextOf(&t, j, &depth)) kids++;
        if (write) mByte((int)kids);
        pos++;
        for (u32 j = from; j < t.to;) {
            u32 end = nextOf(&t, j, &depth);
            if (next == nMT) {
                GROW(MT, nMT, cMT);
                MT[nMT++] = (MNode){j, end, depth, 0};
            }
            if (write) {
                mPut(MN[given[j]].s + t.depth, depth - t.depth);
                mByte(0);
                mUleb(MT[next].at);
            }
            pos += depth - t.depth + 1 + (u32)ulebSize(MT[next].at);
            next++;
            j = end;
        }
    }
    return pos;
}
static u32 mLow(u32 *word, const MObj *o) { /* how far an access shifts its place in the page */
    u32 v = *word;
    if ((v & 0x7FC00000) == 0x11000000) return 0; /* add */
    if ((v & 0x3B000000) != 0x39000000) noObject(o, "an instruction it does not know in");
    return v >> 30 ? v >> 30 : (v & 0x04800000) == 0x04800000 ? 4 : 0;
}
static u64 outAt[MP_ALL + 1], outBytes[MP_ALL], outFile[MP_ALL];
static void mSection(int k) {
    mName16(mpOut[k].name);
    mName16(mpOut[k].segment);
    m8(outAt[k]);
    m8(outBytes[k]);
    m4(k >= MP_TBSS ? 0 : (u32)outFile[k]);
    m4(k == MP_BSS ? 14 : 4);
    m4(0);
    m4(0);
    m4(mpOut[k].flags);
    m4(0);
    m4(0);
    m4(0);
}
static void mSegment(const char *name, u64 at, u64 size, u64 file, u64 inFile, int prot, int first, int past) {
    int n = 0;
    for (int k = first; k < past; k++) n += outBytes[k] != 0;
    m4(25);
    m4(72 + 80 * (u32)n);
    mName16(name);
    m8(at);
    m8(size);
    m8(file);
    m8(inFile);
    m4((u32)prot);
    m4((u32)prot);
    m4((u32)n);
    m4(0);
    for (int k = first; k < past; k++)
        if (outBytes[k]) mSection(k);
}
static u32 version(const char *s) { /* 27.0.1 */
    u32 v[3] = {0};
    for (int k = 0; k < 3 && *s; k++) {
        while (*s >= '0' && *s <= '9') v[k] = v[k] * 10 + (u32)(*s++ - '0');
        if (*s == '.') s++;
    }
    return v[0] << 16 | (v[1] & 255) << 8 | (v[2] & 255);
}
static const char *installName, *platformVersion = "11.0";
enum { PAGE = 16384 };
#define UP(v, a) (((v) + (a)-1) & ~(u64)((a)-1))
static bool linkMac(const char *program) {
    if (setjmp(unlinked)) return false;
    bool library = installName != 0;
    mMask = (1u << 17) - 1;
    mBucket = malloc(((size_t)mMask + 1) * sizeof *mBucket);
    if (!mBucket) noLink("no memory", 0, 0);
    memset(mBucket, 255, ((size_t)mMask + 1) * sizeof *mBucket);
    for (int k = 0; k < nMO; k++) readMac(k);
    shareMac();
    sortRelocations();
    int entry = -1;
    if (!library) {
        entry = nameOfMac("_main", 5);
        if (MN[entry].piece < 0) noLink("no main", 0, 0);
        reach(MN[entry].piece);
    } else {
        given = malloc(((size_t)nMN + 1) * sizeof *given);
        for (int k = 0; k < nMO; k++)
            for (u32 y = 0; y < MO[k].nsym; y++) {
                const u8 *e = MO[k].sym + 16 * y;
                if ((e[4] & 0xff) != 0x0f || MO[k].to[y] > -2) continue; /* defined, seen from outside */
                int g = -2 - MO[k].to[y];
                given[nGiven++] = g;
                reach(MN[g].piece);
            }
        if (!nGiven) noLink("no name to give", 0, 0);
    }
    follow();
    /* Where each piece goes: in the order of the objects, as far into its alignment as it was. */
    mBase = library ? 0 : 0x100000000ull;
    u64 size[MP_ALL] = {0};
    for (int k = 0; k < nPc; k++) {
        MPiece *p = &MPc[k];
        const MSec *s = &MO[p->obj].sec[p->sec];
        if (!p->live) continue;
        u64 a = 1ull << s->align, want = (s->addr + p->at) & (a - 1), at = size[s->out];
        at += (want - at) & (a - 1);
        if (s->align > 4 && s->out < MP_BSS) noObject(&MO[p->obj], "an alignment of more than 16 in");
        p->to = at;
        size[s->out] = at + p->size;
    }
    size[MP_STUBS] = 12u * (u32)nStub;
    size[MP_GOT] = 8u * (u32)nGot;
    size[MP_TDATA] = UP(size[MP_TDATA], 16); /* what is zero in a thread's copy follows at once */
    u32 sections = 0, commands = 0, dylibName = library ? (u32)UP(24 + strlen(installName) + 1, 8) : 0;
    for (int k = 0; k < MP_ALL; k++) sections += size[k] != 0;
    u32 head = 3 * 72 + 80 * sections + 48 + 24 + 80 + 24 + 24 + 56 + 16;
    commands = 3 + 7;
    if (library) head += dylibName, commands++;
    else head += 72 + 32 + 24, commands += 3;
    u64 at = mBase + 32 + head + (library ? 1024 : 32); /* room for a longer name */
    for (int k = 0; k < MP_ALL; k++) {
        if (k == MP_GOT) at = UP(at, PAGE);
        at = UP(at, 16);
        if (k == MP_BSS) at = UP(at, PAGE);
        outAt[k] = at;
        outBytes[k] = size[k];
        at += size[k];
    }
    u64 dataAt = outAt[MP_GOT], textEnd = dataAt - mBase, held = outAt[MP_TDATA] + size[MP_TDATA] - dataAt, dataFile = UP(held, PAGE), end = UP(at, PAGE);
    if (size[MP_BSS] == 0) end = UP(outAt[MP_TBSS] + size[MP_TBSS], PAGE);
    bool hasData = end > dataAt;
    for (int k = 0; k < MP_ALL; k++) outFile[k] = k < MP_GOT ? outAt[k] - mBase : textEnd + outAt[k] - dataAt;
    for (int k = 0; k < nPc; k++)
        if (MPc[k].live) MPc[k].to += outAt[MO[MPc[k].obj].sec[MPc[k].sec].out];
    /* The header comes last, once the sizes at the end are known. */
    mBytes((size_t)(textEnd + dataFile));
    for (int k = 0; k < nPc; k++) {
        const MPiece *p = &MPc[k];
        if (!p->live) continue;
        const MObj *o = &MO[p->obj];
        const MSec *s = &o->sec[p->sec];
        if (!s->data) continue;
        u8 *to = mImage + outFile[s->out] + (p->to - outAt[s->out]);
        memcpy(to, s->data + p->at, p->size);
        i64 add = 0;
        for (u32 r = 0; r < p->nrel; r++) {
            const u8 *e = s->rel + 8 * relOf[p->rel + r];
            u32 how = get4(e + 4), y = how & 0xFFFFFF, place = get4(e) - p->at;
            int kind = (int)(how >> 28), lg = (int)(how >> 25 & 3);
            if (kind == MR_ADDEND) {
                add = (i32)(y << 8) >> 8;
                continue;
            }
            u8 *word = to + place;
            u64 from = p->to + place, target = 0;
            i32 piece = o->to[y];
            const MName *n = 0;
            if (piece <= -2) {
                n = &MN[-2 - piece];
                piece = n->piece;
                if (piece >= 0) target = MPc[piece].to + n->off;
            } else target = MPc[piece].to + o->off[y];
            if (kind == MR_ABS) {
                if (lg != 3 || place + 8ull > p->size || s->out < MP_GOT) noObject(o, "an address of a size it does not write in");
                i64 more = (i64)get8(word) + add;
                if (piece < 0) {
                    fixAt(from, n->import, more);
                    set8(word, 0);
                } else {
                    int out = MO[MPc[piece].obj].sec[MPc[piece].sec].out;
                    if (s->out == MP_TVARS && (out == MP_TDATA || out == MP_TBSS)) set8(word, target + (u64)more - outAt[MP_TDATA]);
                    else {
                        set8(word, target + (u64)more);
                        fixAt(from, -1, 0);
                    }
                }
                add = 0;
                continue;
            }
            u32 v = get4(word);
            if (kind == MR_CALL) {
                if (piece < 0) target = outAt[MP_STUBS] + 12u * (u32)n->stub;
                i64 d = (i64)(target + (u64)add - from);
                if ((v & 0x7C000000) != 0x14000000 || d % 4 || d < -(1 << 27) || d >= 1 << 27) noObject(o, "a call out of reach in");
                v = (v & 0xFC000000) | ((u32)(d >> 2) & 0x3FFFFFF);
            } else if (kind == MR_PAGE || kind == MR_GOT_PAGE || kind == MR_TLV_PAGE) {
                if (piece < 0) target = outAt[MP_GOT] + 8u * (u32)n->got;
                i64 d = (i64)((target + (u64)add) >> 12) - (i64)(from >> 12);
                if ((v & 0x9F000000) != 0x90000000 || d < -(1 << 20) || d >= 1 << 20) noObject(o, "a page out of reach in");
                v = (v & 0x9F00001F) | ((u32)d & 3) << 29 | ((u32)(d >> 2) & 0x7FFFF) << 5;
            } else if (kind == MR_LOW || kind == MR_GOT_LOW || kind == MR_TLV_LOW) {
                if (piece < 0) target = outAt[MP_GOT] + 8u * (u32)n->got;
                else if (kind != MR_LOW) { /* its address is known: added, and no longer loaded from a table */
                    if ((v & 0xFFC00000) != 0xF9400000) noObject(o, "a load it does not know in");
                    v = 0x91000000 | (v & 0x3FF);
                }
                u32 low = (u32)(target + (u64)add) & 4095, lgOf_ = mLow(&v, o);
                if (low & ((1u << lgOf_) - 1)) noObject(o, "an access out of alignment in");
                v = (v & ~(4095u << 10)) | (low >> lgOf_) << 10;
            } else noObject(o, "a relocation it does not know in");
            set4(word, v);
            add = 0;
        }
    }
    for (int g = 0; g < nMN; g++) {
        if (MN[g].got < 0) continue;
        u64 slot = outAt[MP_GOT] + 8u * (u32)MN[g].got;
        fixAt(slot, MN[g].import, 0);
        if (MN[g].stub < 0) continue;
        u64 stub = outAt[MP_STUBS] + 12u * (u32)MN[g].stub;
        i64 d = (i64)(slot >> 12) - (i64)(stub >> 12);
        u8 *w = mImage + (stub - mBase);
        set4(w, 0x90000010 | ((u32)d & 3) << 29 | ((u32)(d >> 2) & 0x7FFFF) << 5); /* x16 */
        set4(w + 4, 0xF9400210 | (u32)(slot & 4095) >> 3 << 10);
        set4(w + 8, 0xD61F0200);
    }
    qsort(MF, (size_t)nMF, sizeof *MF, fixOrder);
    int dataSegment = library ? 1 : 2;
    u32 link = (u32)mSize, rebase = link;
    mByte(0x11);
    for (int k = 0; k < nMF;) {
        int n = 1;
        if (MF[k].import >= 0) {
            k++;
            continue;
        }
        while (k + n < nMF && MF[k + n].import < 0 && MF[k + n].at == MF[k].at + 8u * (u32)n) n++;
        mByte(0x20 | dataSegment);
        mUleb(MF[k].at - dataAt);
        mByte(0x60);
        mUleb((u64)n);
        k += n;
    }
    mByte(0);
    mPad(8);
    u32 binds = (u32)mSize;
    const MName **imported = calloc((size_t)nImp + 1, sizeof *imported);
    for (int g = 0; g < nMN; g++)
        if (MN[g].import >= 0) imported[MN[g].import] = &MN[g];
    mByte(0x11); /* the first library: libSystem */
    mByte(0x51);
    for (int i = 0; i < nImp; i++) {
        bool named = false;
        for (int k = 0; k < nMF; k++) {
            if (MF[k].import != i) continue;
            if (!named) {
                mByte(0x40);
                mPut(imported[i]->s, imported[i]->len);
                mByte(0);
                named = true;
            }
            if (MF[k].add) noLink("an address after a name of the system:", imported[i]->s, imported[i]->len);
            mByte(0x70 | dataSegment);
            mUleb(MF[k].at - dataAt);
            mByte(0x90);
        }
    }
    mByte(0);
    mPad(8);
    u32 exports = (u32)mSize, exportSize = 0;
    if (library) {
        qsort(given, (size_t)nGiven, sizeof *given, givenOrder);
        GROW(MT, nMT, cMT);
        MT[nMT++] = (MNode){0, (u32)nGiven, 0, 0};
        for (u32 was = ~0u; was != exportSize;) {
            was = exportSize;
            exportSize = exportTree(false, 0);
        }
        exportTree(false, 0);
        exportTree(true, exports);
        mPad(8);
        exportSize = (u32)mSize - exports;
    }
    /* The names, for a debugger and a profiler, and for who reads what the file asks for: its own, those it gives, the system's. */
    u32 symbols = (u32)mSize, own = 0, out_ = 0, strings = 1;
    for (int pass = 0; pass < 2; pass++)
        for (int k = 0; k < nMO; k++) {
            const MObj *o = &MO[k];
            for (u32 y = 0; y < o->nsym; y++) {
                const u8 *e = o->sym + 16 * y;
                const char *s = o->str + get4(e);
                i32 piece = o->to[y];
                u32 off = o->off[y], len;
                bool shown = library && (e[4] & 0xff) == 0x0f;
                if ((e[4] & 0xe0) || (e[4] & 0x0e) != 0x0e || shown != (pass == 1) || *s != '_') continue; /* l… and ltmp… are the compiler's */
                if (piece <= -2) piece = MN[-2 - piece].piece;
                if (piece < 0 || !MPc[piece].live) continue;
                len = (u32)strlen(s);
                int kind = MO[MPc[piece].obj].sec[MPc[piece].sec].out, section = 0;
                for (int j = 0; j <= kind; j++) section += outBytes[j] != 0;
                m4(strings);
                mByte(shown ? 0x0f : 0x0e);
                mByte(section);
                mBytes(2);
                m8(MPc[piece].to + off);
                strings += len + 1;
                *(pass ? &out_ : &own) += 1;
            }
        }
    for (int i = 0; i < nImp; i++) {
        m4(strings);
        mByte(1);
        mByte(0);
        mByte(0);
        mByte(1);
        m8(0);
        strings += imported[i]->len + 1;
    }
    u32 texts = (u32)mSize;
    mByte(0);
    for (int pass = 0; pass < 2; pass++)
        for (int k = 0; k < nMO; k++) {
            const MObj *o = &MO[k];
            for (u32 y = 0; y < o->nsym; y++) {
                const u8 *e = o->sym + 16 * y;
                const char *s = o->str + get4(e);
                i32 piece = o->to[y];
                bool shown = library && (e[4] & 0xff) == 0x0f;
                if ((e[4] & 0xe0) || (e[4] & 0x0e) != 0x0e || shown != (pass == 1) || *s != '_') continue;
                if (piece <= -2) piece = MN[-2 - piece].piece;
                if (piece < 0 || !MPc[piece].live) continue;
                mPut(s, strlen(s) + 1);
            }
        }
    for (int i = 0; i < nImp; i++) {
        mPut(imported[i]->s, imported[i]->len);
        mByte(0);
    }
    u32 textSize = (u32)mSize - texts;
    mPad(16);
    u32 sign = (u32)mSize;
    const char *base = strrchr(program, '/');
    base = base ? base + 1 : program;
    u32 idLen = (u32)strlen(base) + 1, pages = (sign + 4095) / 4096, hashes = 88 + idLen, directory = hashes + 32 * pages,
        signSize = (u32)UP(20 + directory, 16);
    /* The header. */
    size_t all = mSize;
    mSize = 0;
    m4(0xFEEDFACF);
    m4(0x0100000C);
    m4(0);
    m4(library ? 6 : 2);
    m4(commands + (hasData ? 0 : -1));
    m4(head - (hasData ? 0 : 72));
    m4(0x85 | (library ? 0x100000 : 0x200000) | (size[MP_TVARS] ? 0x800000 : 0));
    m4(0);
    if (!library) mSegment("__PAGEZERO", 0, mBase, 0, 0, 0, 0, 0);
    mSegment("__TEXT", mBase, textEnd, 0, textEnd, 5, MP_TEXT, MP_GOT);
    if (hasData) mSegment("__DATA", dataAt, end - dataAt, textEnd, dataFile, 3, MP_GOT, MP_ALL);
    mSegment("__LINKEDIT", end, UP(sign + signSize - link, PAGE), link, sign + signSize - link, 1, 0, 0);
    u32 dyld[12] = {0x80000022, 48, rebase, binds - rebase, binds, exports - binds, 0, 0, 0, 0, exportSize ? exports : 0, exportSize};
    mPut(dyld, sizeof dyld);
    u32 table[6] = {2, 24, symbols, own + out_ + (u32)nImp, texts, textSize};
    mPut(table, sizeof table);
    u32 dynamic[20] = {11, 80, 0, own, own, out_, own + out_, (u32)nImp};
    mPut(dynamic, sizeof dynamic);
    if (library) {
        m4(13);
        m4(dylibName);
        m4(24);
        m4(1);
        m4(0);
        m4(0);
        memcpy(mBytes(dylibName - 24), installName, strlen(installName));
    } else {
        m4(14);
        m4(32);
        m4(12);
        memcpy(mBytes(20), "/usr/lib/dyld", 13);
    }
    m4(27);
    m4(24);
    size_t uuid = mSize;
    mBytes(16);
    m4(50);
    m4(24);
    m4(1);
    m4(version(platformVersion));
    m4(version(platformVersion) & 0xFFFFFF00);
    m4(0);
    if (!library) {
        m4(0x80000028);
        m4(24);
        m8(MPc[MN[entry].piece].to + MN[entry].off - mBase);
        m8(0);
    }
    m4(12);
    m4(56);
    m4(24);
    m4(2);
    m4(1359 << 16);
    m4(1 << 16);
    memcpy(mBytes(32), "/usr/lib/libSystem.B.dylib", 26);
    m4(29);
    m4(16);
    m4(sign);
    m4(signSize);
    if (mSize > outAt[MP_TEXT] - mBase) noLink("a header longer than its place", 0, 0);
    mSize = all;
    u8 id[32];
    sha256Raw(mImage, sign, id);
    id[6] = (id[6] & 15) | 0x30;
    id[8] = (id[8] & 63) | 0x80;
    memcpy(mImage + uuid, id, 16);
    /* The signature: a list of one part, the directory, which has the hash of each 4,096 bytes before it. Its numbers start with their high byte. */
    u8 *d = mBytes(signSize) + 20;
    u32 numbers[] = {0xFADE0CC0, 20 + directory, 1, 0, 20, 0xFADE0C02, directory, 0x20400, 0x20002, hashes, 88, 0, pages, sign, 0x20020000 | 12};
    for (u32 k = 0; k < LEN(numbers); k++) set4(d - 20 + 4 * k, __builtin_bswap32(numbers[k]));
    set4(d + 68, 0);
    set8(d + 64, 0);
    set8(d + 72, __builtin_bswap64(textEnd));
    set8(d + 80, __builtin_bswap64(library ? 0 : 1));
    memcpy(d + 88, base, idLen);
    for (u32 k = 0; k < pages; k++) sha256Raw(mImage + 4096u * k, k + 1 < pages ? 4096 : sign - 4096u * k, d + hashes + 32 * k);
    /* Under another name, then in its place: the system keeps what it knows of a file that ran, by the file and not by its name. */
    char *made = malloc(strlen(program) + 32);
    if (!made) noLink("no memory", 0, 0);
    sprintf(made, "%s.%d.new", program, (int)getpid());
    bool written = writeFile(made, mImage, mSize) && !chmod(made, 0755) && !rename(made, program);
    if (!written) {
        unlink(made);
        snprintf(linkWhy, sizeof linkWhy, "cannot write %s", program);
    }
    return written;
}
#endif

typedef struct {
    const char *in, *to;
    u8 *made; /* the object, for the link */
    size_t size;
    char said[600];
} Job;
static Job *jobs; /* in memory that the processes share */
static int nJob;
static atomic_int *nextJob;
static bool linking, digesting;
static bool child; /* a process of its own, whose memory goes with it */
static void unit(Job *j) {
    char digest[65];
    if (digesting) {
        size_t n;
        char *b = bytesOf(j->in, &n);
        snprintf(j->said, sizeof j->said, "failed");
        if (b) {
            sha256((const u8 *)b, n, digest);
            snprintf(j->said, sizeof j->said, "ok %s", digest);
        }
        free(b);
        return;
    }
    char *text = readFile(j->in);
    if (!text) snprintf(j->said, sizeof j->said, "failed cannot read %s", j->in);
    else if (!translate(text)) snprintf(j->said, sizeof j->said, "refused %s", why);
    else if (!writeFile(j->to, obj.b, obj.n)) snprintf(j->said, sizeof j->said, "failed cannot write %s", j->to);
    else {
        sha256(obj.b, obj.n, digest);
        snprintf(j->said, sizeof j->said, "ok %s", digest);
        if (linking && !child && (j->made = malloc(obj.n))) {
            memcpy(j->made, obj.b, obj.n);
            j->size = obj.n;
        }
    }
    free(text);
}
static void work(void) {
    for (int k; (k = atomic_fetch_add(nextJob, 1)) < nJob;) unit(&jobs[k]);
}
/* The jobs, by so many threads or processes; one that cannot be started leaves its units to the others. */
enum { STACK = 16 << 20 }; /* of a thread, in bytes: what follows a value from use to use calls itself */
#if defined(_WIN32)
static DWORD WINAPI worker(LPVOID x) {
    (void)x;
    work();
    return 0;
}
static void *sharedRoom(size_t n) { return calloc(1, n); }
static void workers(int threads) {
    HANDLE h[64];
    int started = 0;
    for (int k = 0; k < threads; k++) {
        HANDLE t = CreateThread(0, STACK, worker, 0, 0, 0);
        if (t) h[started++] = t;
    }
    if (!started) work();
    for (int k = 0; k < started; k++) {
        WaitForSingleObject(h[k], INFINITE);
        CloseHandle(h[k]);
    }
}
#else
static void *worker(void *x) {
    work();
    return x;
}
static void *sharedRoom(size_t n) {
    void *room_ = mmap(0, n, PROT_READ | PROT_WRITE, MAP_SHARED | MAP_ANON, -1, 0);
    return room_ == MAP_FAILED ? 0 : room_;
}
/* The units that are left, in a thread for its deep stack. */
static void deep(void) {
    pthread_t h;
    pthread_attr_t a;
    pthread_attr_init(&a);
    pthread_attr_setstacksize(&a, STACK);
    bool started = !pthread_create(&h, &a, worker, 0);
    pthread_attr_destroy(&a);
    if (started) pthread_join(h, 0);
    else work();
}
static void workers(int threads) {
    /* A process for each quarter of a megabyte of text, or four megabytes of objects: starting one takes a millisecond. */
    i64 bytes = 0;
    for (int k = 0; k < nJob; k++) {
        struct stat s;
        if (!stat(jobs[k].in, &s)) bytes += s.st_size;
    }
    i64 enough = bytes / (digesting ? 4 << 20 : 256 << 10) + 1;
    if (threads > enough) threads = (int)enough;
    pid_t started[64];
    int many = 0;
    for (int k = 1; k < threads; k++) {
        pid_t one = fork();
        if (!one) {
            child = true;
            deep();
            _exit(0);
        }
        if (one > 0) started[many++] = one;
    }
    deep();
    for (int k = 0; k < many; k++)
        while (waitpid(started[k], 0, 0) < 0 && errno == EINTR) {}
    for (int k = 0; k < nJob; k++)
        if (!jobs[k].said[0]) snprintf(jobs[k].said, sizeof jobs[k].said, digesting ? "failed" : "refused by a process that stopped on it");
}
#endif

/* The link of a file's lines, the program and then its objects: "linked", or why not. */
#if defined(__APPLE__)
/* On a Mac, lines that start with a tab say more: "library <its name for who loads it>", "platform <system's version>". */
static const char *linkFile(const char *path, int threads) {
    (void)threads;
    if (!abi.mac) return "unlinked fletobj links for this machine only";
    char *text = readFile(path), *program = 0;
    if (!text) return "unlinked cannot read the link's list";
    int lines = 0;
    for (char *p = text; *p; p++) lines += *p == '\n';
    MO = calloc((size_t)lines + 2, sizeof *MO);
    if (!MO) return "unlinked no memory";
    for (char *p = text; *p;) {
        char *end = strchr(p, '\n');
        *end = 0;
        if (!strncmp(p, "\tlibrary ", 9)) installName = p + 9;
        else if (!strncmp(p, "\tplatform ", 10)) platformVersion = p + 10;
        else if (*p && !program) program = p;
        else if (*p) {
            for (int k = 0; k < nJob; k++)
                if (jobs[k].made && !strcmp(jobs[k].to, p)) {
                    MO[nMO].b = jobs[k].made;
                    MO[nMO].n = jobs[k].size;
                }
            MO[nMO++].path = p;
        }
        p = end + 1;
    }
    static char said[sizeof linkWhy + 16];
    if (!nMO) return "unlinked no object";
    if (linkMac(program)) return "linked";
    snprintf(said, sizeof said, "unlinked %s", linkWhy);
    return said;
}
#elif !defined(_WIN32)
static const char *linkFile(const char *path, int threads) {
    (void)path;
    (void)threads;
    return "unlinked fletobj links programs on Windows and on a Mac only";
}
#else
static const char *linkFile(const char *path, int threads) {
    char *text = readFile(path), *program = 0;
    if (!text) return "unlinked cannot read the link's list";
    int lines = 0;
    for (char *p = text; *p; p++) lines += *p == '\n';
    LO = calloc((size_t)lines + 1, sizeof *LO);
    if (!LO) return "unlinked no memory";
    for (char *p = text; *p;) {
        char *end = strchr(p, '\n');
        *end = 0;
        if (*p && !program) program = p;
        else if (*p) {
            for (int k = 0; k < nJob; k++)
                if (jobs[k].made && !strcmp(jobs[k].to, p)) {
                    LO[nLO].b = jobs[k].made;
                    LO[nLO].n = jobs[k].size;
                }
            LO[nLO++].path = p;
        }
        p = end + 1;
    }
    static char said[sizeof linkWhy + 16];
    if (!nLO) return "unlinked no object";
    if (link(program, threads)) return "linked";
    snprintf(said, sizeof said, "unlinked %s", linkWhy);
    return said;
}
#endif

static int command(int argc, char **argv) {
#if defined(__aarch64__) && defined(__APPLE__)
    appleArm64();
#elif defined(__aarch64__)
    arm64();
#elif !defined(_WIN32)
    systemV(true);
#endif
#ifdef DUMP
    if (getenv("FOOFF")) offBits = atoi(getenv("FOOFF"));
    if (getenv("SYSV")) systemV(getenv("SYSV")[0] == 'e');
    if (getenv("POISON")) poison = atoi(getenv("POISON"));
#endif
    const char *list = 0, *report = 0, *toLink = 0;
    int threads = 1;
    if (argc > 3 && !strcmp(argv[1], "-target")) { /* the machine of the objects, else this one */
        if (!strcmp(argv[2], "linux-x64")) systemV(true);
        else if (!strcmp(argv[2], "linux-arm64")) arm64();
        else if (!strcmp(argv[2], "macos-arm64")) appleArm64();
        else if (strcmp(argv[2], "windows-x64") || abi.sysv) {
            fprintf(stderr, "fletobj: no objects for %s here\n", argv[2]);
            return 2;
        }
        argc -= 2;
        argv += 2;
    }
    if (argc == 3 && argv[1][0] != '-') {
        Job one = {.in = argv[1], .to = argv[2]};
        unit(&one);
        if (strncmp(one.said, "ok ", 3)) fprintf(stderr, "fletobj: %s\n", one.said);
        return one.said[0] == 'o' ? 0 : one.said[0] == 'r' ? 3 : 1;
    }
    for (int k = 1; k + 1 < argc; k += 2) {
        if (!strcmp(argv[k], "-j")) threads = atoi(argv[k + 1]);
        else if (!strcmp(argv[k], "-list")) list = argv[k + 1];
        else if (!strcmp(argv[k], "-report")) report = argv[k + 1];
        else if (!strcmp(argv[k], "-link")) toLink = argv[k + 1];
        else if (!strcmp(argv[k], "-digest")) {
            digesting = true;
            list = argv[k + 1];
        }
    }
    if (threads > 64) threads = 64;
    if (threads < 1) threads = 1;
    if (toLink && !list) {
        const char *said = linkFile(toLink, threads);
        if (report) return writeFile(report, said, strlen(said)) ? 0 : 1;
        if (said[0] == 'l') return 0;
        fprintf(stderr, "fletobj: %s\n", said);
        return 3;
    }
    if (!list || !report) {
        fprintf(stderr, "usage: fletobj -j <threads> -list <file> -report <file> [-link <file>]\n"
                        "       fletobj -j <threads> -digest <file> -report <file>\n"
                        "       fletobj -j <threads> -link <file> [-report <file>]\n"
                        "       fletobj unit.ll object.o\n"
                        "first, for the objects of another machine: -target windows-x64, linux-x64, linux-arm64 or macos-arm64\n");
        return 2;
    }
    linking = toLink != 0;
    char *text = readFile(list);
    if (!text) {
        fprintf(stderr, "fletobj: cannot read the list\n");
        return 1;
    }
    int lines = 0;
    for (char *p = text; *p; p++) lines += *p == '\n';
    jobs = sharedRoom(((size_t)lines + 1) * sizeof *jobs);
    nextJob = sharedRoom(sizeof *nextJob);
    if (!jobs || !nextJob) return 1;
    for (char *p = text; *p;) {
        char *end = strchr(p, '\n'), *tab = memchr(p, '\t', (size_t)(end - p));
        *end = 0;
        if (tab || (digesting && *p)) {
            if (tab) *tab = 0;
            jobs[nJob].in = p;
            jobs[nJob++].to = tab ? tab + 1 : p;
        } else if (*p) {
            fprintf(stderr, "fletobj: a line of the list without a tab\n");
            return 1;
        }
        p = end + 1;
    }
    int linkers = threads;
    if (threads > nJob) threads = nJob;
    if (threads < 1) threads = 1;
    workers(threads);
    const char *linked = 0;
    if (toLink) {
        for (int k = 0; k < nJob && !linked; k++)
            if (jobs[k].said[0] != 'o') linked = "unlinked a unit without its object";
        if (!linked) linked = linkFile(toLink, linkers);
    }
    size_t n = linked ? strlen(linked) + 1 : 0;
    for (int k = 0; k < nJob; k++) n += strlen(jobs[k].said) + 1;
    char *all = malloc(n + 1);
    if (!all) return 1;
    size_t at = 0;
    for (int k = 0; k < nJob; k++) {
        size_t m = strlen(jobs[k].said);
        memcpy(all + at, jobs[k].said, m);
        for (size_t i = 0; i < m; i++)
            if (all[at + i] == '\n' || all[at + i] == '\r') all[at + i] = ' ';
        at += m;
        all[at++] = '\n';
    }
    if (linked) {
        memcpy(all + at, linked, strlen(linked));
        at += strlen(linked);
        all[at++] = '\n';
    }
    if (!writeFile(report, all, at)) {
        fprintf(stderr, "fletobj: cannot write the report\n");
        return 1;
    }
    return 0;
}
#if defined(_WIN32)
int wmain(int argc, wchar_t **argv) {
    char **a = calloc((size_t)argc + 1, sizeof *a);
    if (!a) return 1;
    for (int k = 0; k < argc; k++) {
        int n = WideCharToMultiByte(CP_UTF8, 0, argv[k], -1, 0, 0, 0, 0);
        if (n <= 0 || !(a[k] = malloc((size_t)n)) || !WideCharToMultiByte(CP_UTF8, 0, argv[k], -1, a[k], n, 0, 0)) return 1;
    }
    return command(argc, a);
}
#else
int main(int argc, char **argv) { return command(argc, argv); }
#endif
