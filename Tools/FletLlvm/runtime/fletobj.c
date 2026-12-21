/* fletobj: from the LLVM IR that FletLlvm's FullEmitter writes to x86-64 COFF objects for Windows, without LLVM.
 * The code writer of `frog build --dev` (Cli/NativeToolchain.flet), which compiles this file once with clang.
 *
 * It reads only the shapes FullEmitter writes. A unit with any other is refused with a message, never guessed at: frog
 * gives that unit to clang. One pass over the text makes a list of simple instructions on 64-bit words (a FrogletValue
 * is two words: the payload, then kind, aux and padding); an always-inline helper's text is read again at each call; a
 * linear scan gives the registers; the code is written at once. There is no optimiser: what it does is not move words
 * that are already where they should be.
 *
 *   fletobj -j <threads> -list <file> -report <file>
 *       the list: one "<unit.ll><tab><object.o>" a line; the report: one line a unit, in the list's order,
 *       "ok <SHA-256 of the object>", "refused <why>" (a shape it does not read) or "failed <why>" (a file).
 *       Exit code 0 when the report is written, whatever it says.
 *   fletobj unit.ll object.o
 *       one unit, for trying it by hand; exit code 0, 3 when refused, 1 when failed.
 */
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <setjmp.h>
#include <stdbool.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#define TLS static _Thread_local
typedef uint8_t u8;
typedef uint16_t u16;
typedef uint32_t u32;
typedef int32_t i32;
typedef uint64_t u64;
typedef int64_t i64;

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

#define GROW(a, n, cap)                                                                                                \
    do {                                                                                                               \
        if ((n) >= (cap)) {                                                                                            \
            (cap) = (cap) ? (cap) * 2 : 256;                                                                           \
            (a) = mem((a), (size_t)(cap) * sizeof *(a));                                                               \
        }                                                                                                              \
    } while (0)

/* ── Operands, values, instructions ─────────────────────────────────────────────────────────────────────── */
enum { O_NONE, O_REG, O_IMM, O_FRAME, O_SYM, O_DISP };
typedef struct {
    u8 k;
    i32 v;
    i64 d;
} Opd; /* REG v; IMM d; FRAME alloca v + d; SYM v + d; DISP register v + d */
enum { T_VOID, T_I1, T_I8, T_I32, T_I64, T_PTR, T_DBL, T_FV, T_II, T_IO, T_ARR };
typedef struct {
    u8 t;
    Opd lo, hi;
} Val;

enum {
    I_NOP,
    I_MOV,
    I_LD,
    I_ST,
    I_ST0,
    I_ZERO,
    I_ADD,
    I_SUB,
    I_MUL,
    I_AND,
    I_OR,
    I_XOR,
    I_SHL,
    I_SHR,
    I_ZX8,
    I_ZX16,
    I_ZX32,
    I_SX32,
    I_SX8,
    I_IDX,
    I_SET,
    I_FSET,
    I_NOT1,
    I_FADD,
    I_FSUB,
    I_FMUL,
    I_FDIV,
    I_OVF,
    I_DIV,
    I_REM,
    I_SEL,
    I_CALL,
    I_JMP,
    I_BR,
    I_RET,
    I_ENTRY
};
typedef struct {
    u8 op, w, cc, fold;
    i32 d, d2, x, y;
    Opd a, b;
} Ins;

TLS Ins *I;
TLS int nI, cI;
TLS int nV, cV; /* words in registers or slots */
TLS int *defI, *useN, *vStart, *vEnd, *vReg, *vSlot, *vHint;
TLS float *vWeight;
TLS struct Arg {
    Opd o;
    u8 t;
} *A;
TLS int nA, cA;
TLS int *frOff, *frSize, nF, cF; /* allocas */

typedef struct {
    int start, term, phi, exit;
    bool placed;
} Blk;
TLS Blk *B;
TLS int nB, cB;
TLS int *order, nO, cO; /* blocks in the order they are written */
typedef struct {
    int blk, next, e0, en;
    i32 dlo, dhi;
} Phi;
typedef struct {
    int pred;
    Val val;
    const char *name;
    int len, scope;
} PhiE;
TLS Phi *P;
TLS int nP, cP;
TLS PhiE *E;
TLS int nE, cE;

static const Opd NONE = {0};
static Opd imm(i64 d) {
    Opd o = {O_IMM, 0, d};
    return o;
}
static Opd reg(i32 v) {
    Opd o = {O_REG, v, 0};
    return o;
}
static int newV(void) {
    if (nV >= cV) {
        cV = cV ? cV * 2 : 4096;
#define R(a) a = mem(a, (size_t)cV * sizeof *(a))
        R(defI);
        R(useN);
        R(vStart);
        R(vEnd);
        R(vReg);
        R(vSlot);
        R(vHint);
        R(vWeight);
#undef R
    }
    defI[nV] = -1;
    useN[nV] = 0;
    vStart[nV] = INT32_MAX;
    vEnd[nV] = -1;
    vReg[nV] = -1;
    vSlot[nV] = -1;
    vHint[nV] = -1;
    vWeight[nV] = 0;
    return nV++;
}
static Ins *add(int op) {
    GROW(I, nI, cI);
    Ins *i = &I[nI++];
    memset(i, 0, sizeof *i);
    i->op = (u8)op;
    i->d = i->d2 = -1;
    return i;
}
static Opd def(int op, int w, Opd a, Opd b) {
    int v = newV();
    Ins *i = add(op);
    i->w = (u8)w;
    i->a = a;
    i->b = b;
    i->d = v;
    defI[v] = nI - 1;
    return reg(v);
}

/* ── Names ──────────────────────────────────────────────────────────────────────────────────────────────── */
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
static Name *nameOf(const char *s, int len, int scope, bool label) {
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

typedef struct {
    const char *s;
    u32 h;
    int len, sec, coff, inl;
    u32 off;
    bool ext;
} Sym; /* sec: 0 undefined, else 1.. */
TLS Sym *S;
TLS int nS, cS, *symTab, capS;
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
    y->inl = -1;
    y->coff = -1;
    symTab[j] = nS;
    return nS++;
}

/* ── Sections ───────────────────────────────────────────────────────────────────────────────────────────── */
enum { TEXT = 1, RDATA, DATA, XDATA, PDATA, NSEC };
typedef struct {
    u8 *b;
    u32 n, cap;
    struct Rel {
        u32 at;
        i32 sym;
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
    s->r[s->nr++].type = (u16)type;
}

/* ── Reading ────────────────────────────────────────────────────────────────────────────────────────────── */
static bool eat(const char **p, const char *w) {
    size_t n = strlen(w);
    if (strncmp(*p, w, n)) return false;
    *p += n;
    return true;
}
static void need(const char **p, const char *w) {
    if (!eat(p, w)) die(w, *p);
}
/* What may follow an instruction on its line: nothing it does not know is passed over in silence. */
static void tail(const char *p) {
    for (;;) {
        if (*p == '\n') return;
        if (eat(&p, ", !prof !") || eat(&p, ", !invariant.load !") || eat(&p, ", align ")) {
            while (*p >= '0' && *p <= '9') p++;
            continue;
        }
        die("the end of a line", p);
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
        const char *e = strchr(s, '"');
        *len = (int)(e - s);
        *p = e + 1;
        return s;
    }
    while (nameCh(**p)) (*p)++;
    *len = (int)(*p - s);
    return s;
}
static i64 number(const char **p) {
    bool neg = **p == '-';
    if (neg) (*p)++;
    if (**p < '0' || **p > '9') die("a number expected", *p);
    u64 v = 0;
    while (**p >= '0' && **p <= '9') v = v * 10 + (u64)(*(*p)++ - '0');
    return neg ? (i64)(0 - v) : (i64)v;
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
        if (eat(p, "i1")) return T_I1;
        break;
    case '%':
        if (eat(p, "%FrogletValue")) return T_FV;
        break;
    case '{':
        if (eat(p, "{ i64, i64 }")) return T_II;
        if (eat(p, "{ i64, i1 }")) return T_IO;
        break;
    case '[': {
        (*p)++;
        i64 n = number(p);
        need(p, " x ");
        int t = type(p);
        need(p, "]");
        arrSize = n * (t == T_FV ? 16 : t == T_I64 || t == T_PTR || t == T_DBL ? 8 : t == T_I32 ? 4 : 1);
        return T_ARR;
    }
    }
    die("type", q);
    return 0;
}
static Val constant(int t, i64 lo, i64 hi) {
    Val v = {(u8)t, imm(lo), imm(hi)};
    return v;
}
static i64 constWord(const char **p) {
    if (eat(p, "bitcast (double ")) {
        i64 v = doubleBits(p);
        need(p, " to i64)");
        return v;
    }
    return number(p);
}
static Val operand(int t, const char **p, int scope) {
    char c = **p;
    if (c == '%') {
        (*p)++;
        int n;
        const char *s = ident(p, &n);
        Name *m = nameOf(s, n, scope, false);
        if (m->val.t == 255) die("a value used before it is made", s);
        return m->val;
    }
    if (c == '@') {
        (*p)++;
        int n;
        const char *s = ident(p, &n);
        Val v = {(u8)t, {O_SYM, symOf(s, n), 0}, NONE};
        return v;
    }
    if (eat(p, "null") || eat(p, "undef") || eat(p, "false")) return constant(t, 0, 0);
    if (eat(p, "true")) return constant(t, 1, 0);
    if (eat(p, "zeroinitializer")) return constant(t, 0, 0);
    if (t == T_DBL) return constant(t, doubleBits(p), 0);
    if (c == '{') {
        need(p, "{ i64 ");
        i64 lo = constWord(p);
        need(p, ", i8 ");
        i64 k = number(p);
        need(p, ", i8 ");
        i64 a = number(p);
        need(p, ", [6 x i8] zeroinitializer }");
        return constant(t, lo, (k & 255) | (a & 255) << 8);
    }
    return constant(t, constWord(p), 0);
}
static Opd disp(Opd o, i64 d) {
    if (o.k == O_REG) o.k = d ? O_DISP : O_REG;
    else if (o.k == O_IMM) {
        o.d += d;
        return o;
    }
    o.d += d;
    if (o.k == O_DISP && !o.d) o.k = O_REG;
    return o;
}
static bool isReg(Opd o) { return o.k == O_REG; }
static Ins *made(Opd o) { return isReg(o) && defI[o.v] >= 0 ? &I[defI[o.v]] : 0; }
static bool made8(Opd o) {
    Ins *i = made(o);
    return i && (i->op == I_ZX8 || i->op == I_ZX16 || (i->op == I_LD && i->w == 1));
}

typedef struct {
    const char *body;
    int rets, np;
    struct {
        const char *s;
        int n;
    } param[16];
    int ret;
} Inline;
TLS Inline *inl;
TLS int nInl, cInl;
TLS int cur, scopes;
static int newB(void) {
    GROW(B, nB, cB);
    Blk *b = &B[nB];
    memset(b, 0, sizeof *b);
    b->start = b->term = b->phi = -1;
    b->exit = nB;
    return nB++;
}
static int label(const char **p, int scope) {
    int n;
    const char *s = ident(p, &n);
    Name *m = nameOf(s, n, scope, true);
    if (m->blk < 0) m->blk = newB();
    return m->blk;
}
static void place(int b) {
    B[b].start = nI;
    B[b].placed = true;
    GROW(order, nO, cO);
    order[nO++] = b;
    cur = b;
}
static void endBlock(void) {
    B[cur].term = nI - 1;
    cur = -1;
}

static Opd auxOf(Opd hi) { return hi.k == O_IMM ? imm(hi.d >> 8 & 255) : def(I_SHR, 4, hi, imm(8)); }
static Opd zx8(Opd o) {
    return o.k == O_IMM ? imm(o.d & 255) : made8(o) && made(o)->op != I_ZX16 ? o : def(I_ZX8, 4, o, NONE);
}
static Opd or2(Opd a, Opd b) {
    if (a.k == O_IMM && b.k == O_IMM) return imm(a.d | b.d);
    if (a.k == O_IMM && !a.d) return b;
    if (b.k == O_IMM && !b.d) return a;
    /* kind | aux << 8, both taken from one word: its low half. */
    Ins *l = made(a), *r = made(b);
    if (l && r && l->op == I_ZX8 && isReg(l->a) && r->op == I_SHL && r->b.d == 8) {
        Ins *z = made(r->a);
        if (z && z->op == I_ZX8) {
            Ins *s = made(z->a);
            if (s && s->op == I_SHR && s->b.k == O_IMM && s->b.d == 8 && isReg(s->a) && s->a.v == l->a.v)
                return def(I_ZX16, 4, s->a, NONE);
        }
    }
    return def(I_OR, 8, a, b);
}
static Opd bin(int op, int w, Opd a, Opd b) {
    if (a.k == O_IMM && b.k == O_IMM && w == 8) switch (op) {
        case I_ADD: return imm((i64)((u64)a.d + (u64)b.d));
        case I_SUB: return imm((i64)((u64)a.d - (u64)b.d));
        case I_AND: return imm(a.d & b.d);
        case I_SHL: return imm((i64)((u64)a.d << b.d));
        case I_SHR: return imm((i64)((u64)a.d >> b.d));
        }
    return def(op, w, a, b);
}
enum {
    CC_O = 0,
    CC_B = 2,
    CC_AE = 3,
    CC_E = 4,
    CC_NE = 5,
    CC_BE = 6,
    CC_A = 7,
    CC_P = 10,
    CC_L = 12,
    CC_GE = 13,
    CC_LE = 14,
    CC_G = 15
};
enum { F_UNO, F_OEQ, F_ONE, F_UNE, F_OLT, F_OLE, F_OGT, F_OGE };
static int sizeOf(int t) { return t == T_I1 || t == T_I8 ? 1 : t == T_I32 ? 4 : 8; }
static bool compare(int cc, i64 a, i64 b, int w) {
    if (w == 1) {
        a = (int8_t)a;
        b = (int8_t)b;
    } else if (w == 4) {
        a = (i32)a;
        b = (i32)b;
    }
    u64 m = w == 1 ? 255 : w == 4 ? 0xffffffffu : ~0ull, x = (u64)a & m, y = (u64)b & m;
    switch (cc) {
    case CC_E: return a == b;
    case CC_NE: return a != b;
    case CC_B: return x < y;
    case CC_AE: return x >= y;
    case CC_BE: return x <= y;
    case CC_A: return x > y;
    case CC_L: return a < b;
    case CC_GE: return a >= b;
    case CC_LE: return a <= b;
    default: return a > b;
    }
}
static void store(Opd a, Val v) {
    if (v.t == T_FV && v.lo.k == O_IMM && v.hi.k == O_IMM && !v.lo.d && !v.hi.d) {
        Ins *i = add(I_ST0);
        i->a = a;
        return;
    }
    Ins *i = add(I_ST);
    i->w = (u8)sizeOf(v.t);
    i->a = a;
    i->b = v.lo;
    if (v.t == T_FV) {
        i = add(I_ST);
        i->w = 8;
        i->a = disp(a, 8);
        i->b = v.hi;
    }
}

static void body(const char *p, int scope, int cont, Val *result, int phi);
static Val call(const char **p, int scope) {
    int t = type(p);
    need(p, " ");
    Val r = {(u8)t, NONE, NONE};
    Opd target;
    int sym = -1;
    if (**p == '@') {
        (*p)++;
        int n;
        const char *s = ident(p, &n);
        if (n > 5 && !memcmp(s, "llvm.", 5)) {
            need(p, "(");
            if (!memcmp(s, "llvm.memset", 11)) {
                need(p, "ptr ");
                Opd a = operand(T_PTR, p, scope).lo;
                need(p, ", i8 0, i64 ");
                i64 len = number(p);
                need(p, ", i1 false)");
                if (len > 512) {
                    int a0 = nA;
                    Opd as[3] = {a, imm(0), imm(len)};
                    u8 ts[3] = {T_PTR, T_I32, T_I64};
                    for (int k = 0; k < 3; k++) {
                        GROW(A, nA, cA);
                        A[nA].o = as[k];
                        A[nA++].t = ts[k];
                    }
                    Ins *i = add(I_CALL);
                    i->a.k = O_SYM;
                    i->a.v = symOf("memset", 6);
                    i->x = a0;
                    i->y = 3;
                } else {
                    if (len % 8) die("memset", *p);
                    Ins *i = add(I_ZERO);
                    i->a = a;
                    i->x = (i32)len;
                }
                return r;
            }
            int kind = !memcmp(s, "llvm.sadd", 9)   ? I_ADD
                       : !memcmp(s, "llvm.ssub", 9) ? I_SUB
                       : !memcmp(s, "llvm.smul", 9) ? I_MUL
                                                    : 0;
            if (!kind) die("intrinsic", s);
            need(p, "i64 ");
            Opd a = operand(T_I64, p, scope).lo;
            need(p, ", i64 ");
            Opd b = operand(T_I64, p, scope).lo;
            need(p, ")");
            int v = newV(), o = newV();
            Ins *i = add(I_OVF);
            i->cc = (u8)kind;
            i->a = a;
            i->b = b;
            i->d = v;
            i->d2 = o;
            defI[v] = defI[o] = nI - 1;
            r.lo = reg(v);
            r.hi = reg(o);
            return r;
        }
        sym = symOf(s, n);
        target.k = O_SYM;
        target.v = sym;
        target.d = 0;
    } else target = operand(T_PTR, p, scope).lo;
    need(p, "(");
    Val args[64];
    int n = 0;
    while (**p != ')') {
        if (n) need(p, ", ");
        if (n == 64) die("too many arguments", *p);
        int at = type(p);
        need(p, " ");
        args[n++] = operand(at, p, scope);
    }
    (*p)++;
    if (sym >= 0 && S[sym].inl >= 0) {
        Inline *f = &inl[S[sym].inl];
        int s = ++scopes, one = f->rets == 1 ? -1 : newB(), ph = -1;
        for (int i = 0; i < n; i++) nameOf(f->param[i].s, f->param[i].n, s, false)->val = args[i];
        if (one >= 0 && t != T_VOID) {
            GROW(P, nP, cP);
            ph = nP++;
            P[ph].blk = one;
            P[ph].next = B[one].phi;
            B[one].phi = ph;
            P[ph].e0 = -1;
            P[ph].en = 0;
            P[ph].dlo = newV();
            P[ph].dhi = -1;
            r.lo = reg(P[ph].dlo);
        }
        body(f->body, s, one, &r, ph);
        r.t = (u8)t;
        if (one >= 0) { place(one); }
        return r;
    }
    int a0 = nA;
    for (int i = 0; i < n; i++) {
        if (args[i].t == T_FV) die("a value passed whole", *p);
        GROW(A, nA, cA);
        A[nA].o = args[i].lo;
        A[nA++].t = args[i].t;
    }
    int d = t == T_VOID ? -1 : newV(), d2 = t == T_II ? newV() : -1;
    if (t == T_DBL || t == T_FV) die("returned type", *p);
    Ins *i = add(I_CALL);
    i->a = target;
    i->x = a0;
    i->y = n;
    i->d = d;
    i->d2 = d2;
    if (d >= 0) {
        defI[d] = nI - 1;
        r.lo = reg(d);
    }
    if (d2 >= 0) {
        defI[d2] = nI - 1;
        r.hi = reg(d2);
    }
    return r;
}
/* Phi entries of one phi must lie together; an inlined function's returns come one by one, so they are chained apart.
 */
TLS struct Ret {
    int phi, pred;
    Opd o;
} *retE;
TLS int nRetE, cRetE;

static Val value(const char **p, int scope) {
    const char *q = *p;
    int n;
    const char *op = ident(p, &n);
    Val r = {T_VOID, NONE, NONE};
    if (**p == ' ') (*p)++;
#define IS(w) (n == (int)sizeof(w) - 1 && !memcmp(op, w, sizeof(w) - 1))
    if (IS("extractvalue")) {
        int t = type(p);
        need(p, " ");
        Val v = operand(t, p, scope);
        need(p, ", ");
        i64 k = number(p);
        if (t == T_FV) {
            if (k == 0) {
                r.t = T_I64;
                r.lo = v.lo;
            } else if (k == 1) {
                r.t = T_I8;
                r.lo = v.hi.k == O_IMM ? imm(v.hi.d & 255) : v.hi;
            } else {
                r.t = T_I8;
                r.lo = auxOf(v.hi);
            }
        } else {
            r.t = t == T_IO && k ? T_I1 : T_I64;
            r.lo = k ? v.hi : v.lo;
        }
        return r;
    }
    if (IS("load")) {
        bool at = eat(p, "atomic ");
        int t = type(p);
        need(p, ", ptr ");
        Opd a = operand(T_PTR, p, scope).lo;
        if (at && !eat(p, " monotonic")) need(p, " acquire"); /* both a plain load on x86-64 */
        r.t = (u8)t;
        r.lo = def(I_LD, sizeOf(t), a, NONE);
        if (t == T_FV) r.hi = def(I_LD, 8, disp(a, 8), NONE);
        return r;
    }
    if (IS("icmp")) {
        static const struct {
            const char *s;
            u8 cc;
        } cs[] = {{"eq ", CC_E},   {"ne ", CC_NE}, {"ult ", CC_B},  {"ule ", CC_BE}, {"ugt ", CC_A},
                  {"uge ", CC_AE}, {"slt ", CC_L}, {"sle ", CC_LE}, {"sgt ", CC_G},  {"sge ", CC_GE}};
        int cc = -1;
        for (int i = 0; i < 10; i++)
            if (eat(p, cs[i].s)) {
                cc = cs[i].cc;
                break;
            }
        if (cc < 0) die("icmp", q);
        int t = type(p);
        need(p, " ");
        Opd a = operand(t, p, scope).lo;
        need(p, ", ");
        Opd b = operand(t, p, scope).lo;
        r.t = T_I1;
        int w = sizeOf(t);
        if (a.k == O_IMM && b.k == O_IMM) {
            r.lo = imm(compare(cc, a.d, b.d, w));
            return r;
        }
        r.lo = def(I_SET, w, a, b);
        I[nI - 1].cc = (u8)cc;
        return r;
    }
    if (IS("getelementptr")) {
        eat(p, "inbounds ");
        int t = type(p);
        i64 size = t == T_FV ? 16 : t == T_ARR ? arrSize : sizeOf(t);
        need(p, ", ptr ");
        Opd a = operand(T_PTR, p, scope).lo;
        need(p, ", ");
        int it = type(p);
        need(p, " ");
        Opd i = operand(it, p, scope).lo;
        r.t = T_PTR;
        if (i.k == O_IMM) r.lo = disp(a, i.d * size);
        else {
            if (it != T_I64) die("a narrow index", q);
            r.lo = def(I_IDX, 8, a, i);
            I[nI - 1].x = (i32)size;
        }
        if (eat(p, ", i32 ")) {
            i64 f = number(p);
            if (t != T_FV) die("a field", q);
            r.lo = disp(r.lo, f == 0 ? 0 : f == 1 ? 8 : 9);
        }
        return r;
    }
    if (IS("zext")) {
        int t = type(p);
        need(p, " ");
        Opd a = operand(t, p, scope).lo;
        need(p, " to ");
        r.t = (u8)type(p);
        if (a.k == O_IMM) r.lo = imm(t == T_I32 ? (i64)(u32)a.d : a.d & 255);
        else if (t == T_I32) {
            Ins *i = made(a);
            r.lo = i && i->op == I_LD && i->w == 4 ? a : def(I_ZX32, 4, a, NONE);
        } else r.lo = zx8(a);
        return r;
    }
    if (IS("sext")) {
        int t = type(p);
        need(p, " ");
        Opd a = operand(t, p, scope).lo;
        need(p, " to ");
        r.t = (u8)type(p);
        if (t != T_I32) die("sext", q);
        r.lo = a.k == O_IMM ? imm((i32)a.d) : def(I_SX32, 8, a, NONE);
        return r;
    }
    if (IS("trunc") || IS("inttoptr") || IS("ptrtoint") || IS("bitcast")) {
        int t = type(p);
        need(p, " ");
        r = operand(t, p, scope);
        need(p, " to ");
        r.t = (u8)type(p);
        return r;
    }
    if (IS("insertvalue")) {
        int t = type(p);
        need(p, " ");
        r = operand(t, p, scope);
        need(p, ", ");
        int et = type(p);
        need(p, " ");
        Opd e = operand(et, p, scope).lo;
        need(p, ", ");
        i64 k = number(p);
        r.t = (u8)t;
        if (t == T_II) {
            if (k) r.hi = e;
            else r.lo = e;
            return r;
        }
        if (t != T_FV) die("insertvalue", q);
        if (k == 0) {
            r.lo = e;
            return r;
        }
        if (k == 1) {
            Opd z = zx8(e);
            if (r.hi.k == O_IMM) r.hi = or2(z, imm(r.hi.d & ~255ll));
            else r.hi = or2(z, def(I_AND, 8, r.hi, imm(~255ll)));
            return r;
        }
        Ins *h = made(r.hi), *s = made(e);
        if (h && s && h->op == I_ZX8 && isReg(h->a) && s->op == I_SHR && s->b.d == 8 && isReg(s->a) &&
            s->a.v == h->a.v) {
            r.hi = def(I_ZX16, 4, h->a, NONE);
            return r;
        }
        Opd z = zx8(e);
        z = z.k == O_IMM ? imm(z.d << 8) : def(I_SHL, 8, z, imm(8));
        if (r.hi.k == O_IMM) r.hi = or2(imm(r.hi.d & ~0xff00ll), z);
        else if (h && h->op == I_ZX8) r.hi = or2(r.hi, z);
        else r.hi = or2(def(I_AND, 8, r.hi, imm(~0xff00ll)), z);
        return r;
    }
    int bo = IS("or")     ? I_OR
             : IS("and")  ? I_AND
             : IS("shl")  ? I_SHL
             : IS("lshr") ? I_SHR
             : IS("add")  ? I_ADD
             : IS("sub")  ? I_SUB
             : IS("mul")  ? I_MUL
             : IS("xor")  ? I_XOR
             : IS("sdiv") ? I_DIV
             : IS("srem") ? I_REM
                          : 0;
    if (bo) {
        int t = type(p);
        need(p, " ");
        Opd a = operand(t, p, scope).lo;
        need(p, ", ");
        Opd b = operand(t, p, scope).lo;
        r.t = (u8)t;
        if (t == T_I1) {
            if (a.k == O_IMM && b.k != O_IMM) {
                Opd x = a;
                a = b;
                b = x;
            }
            if (bo == I_XOR) {
                if (b.k != O_IMM || !b.d) die("xor i1", q);
                r.lo = a.k == O_IMM ? imm(!a.d) : def(I_NOT1, 1, a, NONE);
            } else if (b.k == O_IMM) r.lo = bo == I_AND ? (b.d ? a : imm(0)) : (b.d ? imm(1) : a);
            else r.lo = def(bo, 1, a, b);
            return r;
        }
        if (t == T_I8) {
            if (bo == I_SHR || bo == I_SHL || bo == I_DIV || bo == I_REM) die("i8", q);
            r.lo = a.k == O_IMM && b.k == O_IMM ? imm(bo == I_SUB ? a.d - b.d : a.d & b.d) : def(bo, 4, a, b);
            return r;
        }
        if (bo == I_OR && t == T_I64) r.lo = or2(a, b);
        else r.lo = bin(bo, sizeOf(t), a, b);
        return r;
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
        Opd a = operand(T_DBL, p, scope).lo;
        need(p, ", ");
        Opd b = operand(T_DBL, p, scope).lo;
        r.t = T_I1;
        r.lo = def(I_FSET, 8, a, b);
        I[nI - 1].cc = (u8)cc;
        return r;
    }
    int fo = IS("fadd") ? I_FADD : IS("fsub") ? I_FSUB : IS("fmul") ? I_FMUL : IS("fdiv") ? I_FDIV : 0;
    if (fo) {
        need(p, "double ");
        Opd a = operand(T_DBL, p, scope).lo;
        need(p, ", ");
        Opd b = operand(T_DBL, p, scope).lo;
        r.t = T_DBL;
        r.lo = def(fo, 8, a, b);
        return r;
    }
    if (IS("alloca")) {
        int t = type(p);
        i64 z = t == T_FV ? 16 : t == T_ARR ? arrSize : sizeOf(t);
        if (nF >= cF) {
            cF = cF ? cF * 2 : 256;
            frOff = mem(frOff, (size_t)cF * 4);
            frSize = mem(frSize, (size_t)cF * 4);
        }
        frSize[nF] = (int)((z + 15) & ~15ll);
        r.t = T_PTR;
        r.lo.k = O_FRAME;
        r.lo.v = nF++;
        r.lo.d = 0;
        return r;
    }
    if (IS("select")) {
        need(p, "i1 ");
        Opd c = operand(T_I1, p, scope).lo;
        need(p, ", ");
        int t = type(p);
        need(p, " ");
        Opd a = operand(t, p, scope).lo;
        need(p, ", ");
        type(p);
        need(p, " ");
        Opd b = operand(t, p, scope).lo;
        if (c.k == O_IMM) {
            r.lo = c.d ? a : b;
        } else {
            r.lo = def(I_SEL, 8, a, b);
            I[nI - 1].x = c.v;
        }
        r.t = (u8)t;
        return r;
    }
    if (IS("call")) return call(p, scope);
    die("instruction", q);
    return r;
}

static void jump(int t) {
    Ins *i = add(I_JMP);
    i->x = t;
    endBlock();
}
/* The lines after a `define ... {`, to its `}`. An inlined body goes on in the block that calls it. */
static void body(const char *p, int scope, int cont, Val *result, int phi) {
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
            if (n == 5 && !memcmp(s, "entry", 5)) {
                Name *m = nameOf(s, n, scope, true);
                if (m->blk < 0) {
                    if (scope) m->blk = newB();
                    else {
                        m->blk = newB();
                        place(m->blk);
                    }
                }
                lab = m->blk;
                done = false;
                if (!scope && cur < 0) place(m->blk);
                continue;
            }
            const char *q = s;
            lab = label(&q, scope);
            if (cur >= 0) die("a block without an end", s);
            place(lab);
            done = false;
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
            if (eat(&p, "phi ")) {
                int t = type(&p);
                GROW(P, nP, cP);
                int ph = nP++;
                Phi *f = &P[ph];
                f->blk = cur;
                f->next = B[cur].phi;
                B[cur].phi = ph;
                f->e0 = nE;
                f->en = 0;
                f->dlo = newV();
                f->dhi = t == T_FV || t == T_II ? newV() : -1;
                if (*p == ' ') p++;
                for (;;) {
                    need(&p, "[ ");
                    GROW(E, nE, cE);
                    PhiE *e = &E[nE++];
                    memset(e, 0, sizeof *e);
                    if (*p == '%') {
                        p++;
                        e->name = ident(&p, &e->len);
                        e->scope = scope;
                    } else e->val = operand(t, &p, scope);
                    need(&p, ", %");
                    int b = label(&p, scope);
                    E[nE - 1].pred = b;
                    P[ph].en++;
                    need(&p, " ]");
                    if (!eat(&p, ", ")) break;
                }
                Val v = {(u8)t, reg(P[ph].dlo), P[ph].dhi >= 0 ? reg(P[ph].dhi) : NONE};
                nameOf(s, n, scope, false)->val = v;
            } else {
                Val v = value(&p, scope);
                nameOf(s, n, scope, false)->val = v;
            }
        } else if (eat(&p, "store ")) {
            bool at = eat(&p, "atomic ");
            int t = type(&p);
            need(&p, " ");
            Val v = operand(t, &p, scope);
            v.t = (u8)t;
            need(&p, ", ptr ");
            store(operand(T_PTR, &p, scope).lo, v);
            if (at && !eat(&p, " monotonic")) need(&p, " release"); /* both a plain store on x86-64 */
        } else if (eat(&p, "call ")) {
            call(&p, scope);
        } else if (eat(&p, "br label %")) {
            int t = label(&p, scope);
            B[lab].exit = cur;
            jump(t);
            done = true;
        } else if (eat(&p, "br i1 ")) {
            Opd c = operand(T_I1, &p, scope).lo;
            need(&p, ", label %");
            int t = label(&p, scope);
            need(&p, ", label %");
            int f = label(&p, scope);
            B[lab].exit = cur;
            if (c.k == O_IMM || t == f) jump(c.k != O_IMM || c.d ? t : f);
            else {
                Ins *i = add(I_BR);
                i->a = c;
                i->x = t;
                i->y = f;
                endBlock();
            }
            done = true;
        } else if (eat(&p, "ret ")) {
            Val v = {T_VOID, NONE, NONE};
            int t = type(&p);
            if (t != T_VOID) {
                need(&p, " ");
                v = operand(t, &p, scope);
            }
            if (scope) {
                if (cont < 0) {
                    if (t != T_VOID) *result = v;
                } else {
                    if (phi >= 0) {
                        GROW(retE, nRetE, cRetE);
                        retE[nRetE].phi = phi;
                        retE[nRetE].pred = cur;
                        retE[nRetE++].o = v.lo;
                    }
                    jump(cont);
                }
            } else {
                Ins *i = add(I_RET);
                i->w = (u8)t;
                i->a = v.lo;
                i->b = v.hi;
                endBlock();
            }
            done = true;
        } else die("line", line);
        tail(p);
        p = strchr(p, '\n') + 1;
    }
}

/* ── After the reading: unused words, joined conditions, lives, registers ───────────────────────────────── */
static bool pure(int op) {
    return (op >= I_ZX8 && op <= I_FDIV) || op == I_MOV || op == I_LD || (op >= I_ADD && op <= I_SHR) || op == I_SEL;
}
static void useO(Opd o, int n) {
    if (o.k == O_REG || o.k == O_DISP) useN[o.v] += n;
}
static void useI(Ins *i, int n) {
    useO(i->a, n);
    useO(i->b, n);
    if (i->op == I_SEL) useN[i->x] += n;
    if (i->op == I_CALL)
        for (int k = 0; k < i->y; k++) useO(A[i->x + k].o, n);
}
static void drop(int v) { /* v lost its last use */
    for (;;) {
        if (useN[v] > 0 || defI[v] < 0) return;
        Ins *i = &I[defI[v]];
        if (!pure(i->op)) return;
        useI(i, -1);
        Opd a = i->a, b = i->b;
        int c = i->op == I_SEL ? i->x : -1;
        i->op = I_NOP;
        if (c >= 0) drop(c);
        if ((b.k == O_REG || b.k == O_DISP)) drop(b.v);
        if (a.k == O_REG || a.k == O_DISP) {
            v = a.v;
            continue;
        }
        return;
    }
}
static bool join(int v, int from) { /* a condition used only by the branch after it is tested there, not made */
    int d = defI[v];
    if (d < from || useN[v] != 1) return false;
    Ins *i = &I[d];
    if (i->op == I_SET || i->op == I_FSET) i->fold = 1;
    else if (i->op == I_NOT1) {
        i->fold = 1;
        if (isReg(i->a)) join(i->a.v, from);
    } else if ((i->op == I_AND || i->op == I_OR) && i->w == 1) {
        i->fold = 1;
        if (isReg(i->a)) join(i->a.v, from);
        if (isReg(i->b)) join(i->b.v, from);
    } else return false;
    return true;
}
TLS float loopW;
static void touch(int v, int pos, float w) {
    if (pos < vStart[v]) vStart[v] = pos;
    if (pos > vEnd[v]) vEnd[v] = pos;
    vWeight[v] += w;
}
static void touchO(Opd o, int pos) {
    if (o.k == O_REG || o.k == O_DISP) touch(o.v, pos, loopW);
}
static void touchCond(Opd o, int pos) {
    if (isReg(o) && defI[o.v] >= 0 && I[defI[o.v]].fold) {
        Ins *i = &I[defI[o.v]];
        if (i->op == I_SET || i->op == I_FSET) {
            touchO(i->a, pos);
            touchO(i->b, pos);
        } else {
            touchCond(i->a, pos);
            if (i->op != I_NOT1) touchCond(i->b, pos);
        }
    } else touchO(o, pos);
}
enum { RAX, RCX, RDX, RBX, RSP, RBP, RSI, RDI, R8, R9, R10, R11, R12, R13, R14, R15 };
static const u8 argReg[4] = {RCX, RDX, R8, R9};
static const u8 volatileRegs[] = {R10, RCX, RDX, R9, R8}, savedRegs[] = {RBX, RSI, RDI, RBP, R14, R15, R12, R13};
TLS int nParam, paramV[80], outArgs, frame, pushed, pushes[8], *callsBefore, cCalls, *loopD, *bucket, cBucket, *nextV,
    cNextV;
static float density(int v) { return vWeight[v] / (float)(vEnd[v] - vStart[v] + 2); }

static void allocate(void) {
    int npos = nI * 2 + 2;
    if (npos + 2 > cBucket) {
        cBucket = npos * 2 + 64;
        bucket = mem(bucket, (size_t)cBucket * 4);
    }
    memset(bucket, 255, (size_t)(npos + 2) * 4);
    if (nV > cNextV) {
        cNextV = cV;
        nextV = mem(nextV, (size_t)cNextV * 4);
    }
    for (int v = nV - 1; v >= 0; v--)
        if (vEnd[v] >= 0) {
            nextV[v] = bucket[vStart[v]];
            bucket[vStart[v]] = v;
        }
    int owner[16];
    for (int r = 0; r < 16; r++) owner[r] = -1;
    u32 usedSaved = 0;
    for (int pos = 0; pos <= npos; pos++)
        for (int v = bucket[pos]; v >= 0; v = nextV[v]) {
            bool cross = callsBefore[(vEnd[v] + 1) / 2] > callsBefore[(vStart[v] + 1) / 2];
            int best = -1, h = vHint[v];
#define FREE(r) (owner[r] < 0 || vEnd[owner[r]] < pos)
            if (h >= 0 && FREE(h) && (!cross || h == RBX || h == RBP || h == RSI || h == RDI || h >= R12)) best = h;
            if (best < 0 && !cross)
                for (int k = 0; k < 5; k++)
                    if (FREE(volatileRegs[k])) {
                        best = volatileRegs[k];
                        break;
                    }
            if (best < 0)
                for (int k = 0; k < 8; k++)
                    if (FREE(savedRegs[k]) && (cross || (usedSaved >> savedRegs[k] & 1))) {
                        best = savedRegs[k];
                        break;
                    }
            if (best < 0)
                for (int k = 0; k < 8; k++)
                    if (FREE(savedRegs[k])) {
                        best = savedRegs[k];
                        break;
                    }
            if (best < 0) {
                float low = density(v);
                int r0 = -1;
                for (int k = 0; k < 8; k++) {
                    float d = density(owner[savedRegs[k]]);
                    if (d < low) {
                        low = d;
                        r0 = savedRegs[k];
                    }
                }
                if (!cross)
                    for (int k = 0; k < 5; k++) {
                        float d = density(owner[volatileRegs[k]]);
                        if (d < low) {
                            low = d;
                            r0 = volatileRegs[k];
                        }
                    }
                if (r0 < 0) continue;
                vReg[owner[r0]] = -1;
                best = r0;
            }
            owner[best] = v;
            vReg[v] = best;
            if (best == RBX || best == RBP || best == RSI || best == RDI || best >= R12) usedSaved |= 1u << best;
        }
    pushed = 0;
    u32 live = 0;
    for (int v = 0; v < nV; v++)
        if (vEnd[v] >= 0 && vReg[v] >= 0) live |= 1u << vReg[v];
    for (int k = 0; k < 8; k++)
        if (live >> savedRegs[k] & 1) pushes[pushed++] = savedRegs[k];
}

/* ── x86-64 ─────────────────────────────────────────────────────────────────────────────────────────────── */
#define T (&sec[TEXT])
typedef struct {
    int base, idx, scale, sym;
    i64 disp;
} Mem;
static void b1(int v) {
    room(T, 16);
    T->b[T->n++] = (u8)v;
}
static void b4(i64 v) {
    i32 x = (i32)v;
    put(T, &x, 4);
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
static void rr(int op, int w, int r, int m) {
    rex(w == 8, r, 0, m, w == 1 && (r >= 4 || m >= 4));
    opc(op);
    b1(0xC0 | (r & 7) << 3 | (m & 7));
}
/* `tail`: the bytes of immediate that follow, which a RIP displacement counts from. */
static void rm(int prefix, int op, int w, int r, Mem m, int tail) {
    if (prefix) b1(prefix);
    rex(w == 8, r, m.idx >= 0 ? m.idx : 0, m.base >= 0 ? m.base : 0, w == 1 && r >= 4);
    opc(op);
    r = (r & 7) << 3;
    if (m.sym >= 0) {
        b1(r | 5);
        rel(T, T->n, m.sym, 4);
        b4(m.disp - tail);
        return;
    }
    if (m.disp != (i32)m.disp) die("displacement", 0);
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
    Mem m = {base, -1, 1, -1, d};
    return m;
}
static Mem slotOf(int v) { return at(RSP, vSlot[v]); }
static void movRI(int r, i64 v) {
    if (!v) rr(0x31, 4, r, r);
    else if ((u64)v >> 32 == 0) {
        rex(0, 0, 0, r, false);
        b1(0xB8 | (r & 7));
        b4((i64)(i32)v);
    } else if (v == (i32)v) {
        rr(0xC7, 8, 0, r);
        b4(v);
    } else {
        rex(1, 0, 0, r, false);
        b1(0xB8 | (r & 7));
        put(T, &v, 8);
    }
}
static void movRR(int d, int s) {
    if (d != s) rr(0x89, 8, s, d);
}
static Mem memOf(Opd o, int scratch) { /* the place the address `o` names */
    if (o.k == O_FRAME) return at(RSP, frOff[o.v] + o.d);
    if (o.k == O_SYM) {
        Mem m = {-1, -1, 1, o.v, o.d};
        return m;
    }
    if (o.k == O_IMM) {
        movRI(scratch, o.d);
        return at(scratch, 0);
    }
    int r = vReg[o.v];
    if (r < 0) {
        rm(0, 0x8B, 8, scratch, slotOf(o.v), 0);
        r = scratch;
    }
    return at(r, o.d);
}
static void into(int r, Opd o) {
    if (o.k == O_IMM) movRI(r, o.d);
    else if (o.k == O_REG) {
        if (vReg[o.v] >= 0) movRR(r, vReg[o.v]);
        else rm(0, 0x8B, 8, r, slotOf(o.v), 0);
    } else if (o.k == O_NONE) movRI(r, 0);
    else {
        Mem m = memOf(o, r);
        rm(0, 0x8D, 8, r, m, 0);
    }
}
static int inReg(Opd o, int scratch) {
    if (o.k == O_REG && vReg[o.v] >= 0) return vReg[o.v];
    into(scratch, o);
    return scratch;
}
static void out(int v, int r) {
    if (v < 0 || vEnd[v] < 0) return;
    if (vReg[v] >= 0) movRR(vReg[v], r);
    else rm(0, 0x89, 8, r, slotOf(v), 0);
}
static int dest(int v) { return vReg[v] >= 0 ? vReg[v] : RAX; }

typedef struct {
    int dreg;
    i64 dmem;
    int k;
    int reg;
    i64 mem;
    Opd o;
    int w;
    bool done;
} Mv; /* source k: 0 other, 1 a register (+ d), 2 a slot */
static void source(Mv *m, Opd o) {
    m->o = o;
    m->k = 0;
    m->reg = -1;
    m->mem = -1;
    if (o.k == O_REG || o.k == O_DISP) {
        if (vReg[o.v] >= 0) {
            m->k = 1;
            m->reg = vReg[o.v];
        } else {
            m->k = 2;
            m->mem = vSlot[o.v];
        }
    }
}
static void oneMove(Mv *m) {
    int d = m->dreg >= 0 ? m->dreg : R11;
    if (m->k == 1) {
        if (m->w == 1) rr(0x0FB6, 1, d, m->reg);
        else if (m->w == 4) rr(0x8B, 4, d, m->reg);
        else if (m->o.k == O_DISP) rm(0, 0x8D, 8, d, at(m->reg, m->o.d), 0);
        else if (m->dreg < 0) d = m->reg;
        else movRR(d, m->reg);
    } else if (m->k == 2) {
        if (m->w == 1) rm(0, 0x0FB6, 4, d, at(RSP, m->mem), 0);
        else rm(0, 0x8B, m->w == 4 ? 4 : 8, d, at(RSP, m->mem), 0);
        if (m->o.k == O_DISP) rm(0, 0x8D, 8, d, at(d, m->o.d), 0);
    } else if (m->o.k == O_IMM && m->dreg < 0 && m->o.d == (i32)m->o.d) {
        rm(0, 0xC7, 8, 0, at(RSP, m->dmem), 4);
        b4(m->o.d);
        return;
    } else into(d, m->o);
    if (m->dreg < 0) rm(0, 0x89, 8, d, at(RSP, m->dmem), 0);
}
static bool feeds(Mv *d, Mv *s) {
    return d->dreg >= 0 ? s->k == 1 && s->reg == d->dreg : s->k == 2 && s->mem == d->dmem;
}
static void moves(Mv *m, int n) {
    int left = n;
    for (int i = 0; i < n; i++) {
        m[i].done = m[i].k == 1 && m[i].reg == m[i].dreg && m[i].o.k == O_REG && m[i].w == 8;
        if (!m[i].done) m[i].done = m[i].k == 2 && m[i].dreg < 0 && m[i].mem == m[i].dmem && m[i].o.k == O_REG;
        if (m[i].done) left--;
    }
    while (left) {
        bool any = false;
        for (int i = 0; i < n; i++)
            if (!m[i].done) {
                bool blocked = false;
                for (int j = 0; j < n && !blocked; j++) blocked = j != i && !m[j].done && feeds(&m[i], &m[j]);
                if (!blocked) {
                    oneMove(&m[i]);
                    m[i].done = true;
                    left--;
                    any = true;
                }
            }
        if (!any)
            for (int i = 0; i < n; i++)
                if (!m[i].done) { /* a cycle: keep what this one overwrites */
                    if (m[i].dreg >= 0) movRR(RAX, m[i].dreg);
                    else rm(0, 0x8B, 8, RAX, at(RSP, m[i].dmem), 0);
                    for (int j = 0; j < n; j++)
                        if (j != i && !m[j].done && feeds(&m[i], &m[j])) {
                            m[j].k = 1;
                            m[j].reg = RAX;
                        }
                    break;
                }
    }
}

TLS u32 *labPos;
TLS int nLab, cLab;
TLS struct Fix {
    u32 at;
    int lab;
} *fix;
TLS int nFix, cFix;
TLS bool zeroX;
static int newLab(void) {
    GROW(labPos, nLab, cLab);
    labPos[nLab] = UINT32_MAX;
    return nLab++;
}
static void setLab(int l) {
    labPos[l] = T->n;
    zeroX = false;
}
static void jmpTo(int cc, int l) { /* cc < 0: always */
    if (labPos[l] != UINT32_MAX) {
        i64 d = (i64)labPos[l] - (T->n + 2);
        if (d >= -128) {
            b1(cc < 0 ? 0xEB : 0x70 | cc);
            b1((int)d);
            return;
        }
    }
    if (cc < 0) b1(0xE9);
    else {
        b1(0x0F);
        b1(0x80 | cc);
    }
    GROW(fix, nFix, cFix);
    fix[nFix].at = T->n;
    fix[nFix++].lab = l;
    b4(0);
}
static int flip(int cc) {
    switch (cc) {
    case CC_B: return CC_A;
    case CC_A: return CC_B;
    case CC_AE: return CC_BE;
    case CC_BE: return CC_AE;
    case CC_L: return CC_G;
    case CC_G: return CC_L;
    case CC_LE: return CC_GE;
    case CC_GE: return CC_LE;
    default: return cc;
    }
}
static int cmp(Ins *i) {
    Opd a = i->a, b = i->b;
    int cc = i->cc, w = i->w;
    if (a.k != O_REG && b.k == O_REG) {
        Opd x = a;
        a = b;
        b = x;
        cc = flip(cc);
    }
    i64 v = w == 1 ? (int8_t)b.d : w == 4 ? (i32)b.d : b.d;
    bool im = b.k == O_IMM && v == (i32)v;
    if (a.k == O_REG && vReg[a.v] < 0 && im) {
        rm(0, w == 1 ? 0x80 : v == (int8_t)v ? 0x83 : 0x81, w, 7, slotOf(a.v), w == 1 || v == (int8_t)v ? 1 : 4);
        if (w == 1 || v == (int8_t)v) b1((int)v);
        else b4(v);
        return cc;
    }
    int r = inReg(a, RAX);
    if (im) {
        if (!v && (cc == CC_E || cc == CC_NE)) rr(w == 1 ? 0x84 : 0x85, w, r, r);
        else if (w == 1) {
            rr(0x80, 1, 7, r);
            b1((int)v);
        } else if (v == (int8_t)v) {
            rr(0x83, w, 7, r);
            b1((int)v);
        } else {
            rr(0x81, w, 7, r);
            b4(v);
        }
        return cc;
    }
    if (b.k == O_REG && vReg[b.v] < 0) rm(0, w == 1 ? 0x3A : 0x3B, w, r, slotOf(b.v), 0);
    else {
        int s = inReg(b, R11);
        rr(w == 1 ? 0x38 : 0x39, w, s, r);
    }
    return cc;
}
static void movX(int x, Opd o) {
    zeroX = false;
    if (o.k == O_IMM && !o.d) {
        rr(0x0F57, 4, x, x);
        return;
    }
    if (o.k == O_REG && vReg[o.v] < 0) {
        rm(0xF3, 0x0F7E, 4, x, slotOf(o.v), 0);
        return;
    }
    int r = inReg(o, RAX);
    b1(0x66);
    rr(0x0F6E, 8, x, r);
}
static int fcmp(Ins *i) { /* the flag to test; F_OEQ and F_UNE also test P */
    Opd a = i->a, b = i->b;
    if (i->cc == F_OLT || i->cc == F_OLE) {
        Opd x = a;
        a = b;
        b = x;
    }
    movX(0, a);
    movX(1, b);
    b1(0x66);
    rr(0x0F2E, 4, 0, 1);
    switch (i->cc) {
    case F_UNO: return CC_P;
    case F_OEQ: return CC_E;
    case F_ONE:
    case F_UNE: return CC_NE;
    case F_OLT:
    case F_OGT: return CC_A;
    default: return CC_AE;
    }
}
static void test(int cc, int t, int f, int fall) {
    if (fall == f) jmpTo(cc, t);
    else if (fall == t) jmpTo(cc ^ 1, f);
    else {
        jmpTo(cc, t);
        jmpTo(-1, f);
    }
}
static void cond(Opd o, int t, int f, int fall) {
    if (o.k == O_IMM) {
        int l = o.d ? t : f;
        if (l != fall) jmpTo(-1, l);
        return;
    }
    Ins *i = defI[o.v] >= 0 ? &I[defI[o.v]] : 0;
    if (i && i->op == I_OVF && i->fold && i->d2 == o.v) {
        test(CC_O, t, f, fall);
        return;
    }
    if (!i || !i->fold) {
        if (vReg[o.v] >= 0) rr(0x84, 1, vReg[o.v], vReg[o.v]);
        else {
            rm(0, 0x80, 1, 7, slotOf(o.v), 1);
            b1(0);
        }
        test(CC_NE, t, f, fall);
        return;
    }
    if (i->op == I_NOT1) {
        cond(i->a, f, t, fall);
        return;
    }
    if (i->op == I_AND) {
        int l = newLab();
        cond(i->a, l, f, l);
        labPos[l] = T->n;
        cond(i->b, t, f, fall);
        return;
    }
    if (i->op == I_OR) {
        int l = newLab();
        cond(i->a, t, l, l);
        labPos[l] = T->n;
        cond(i->b, t, f, fall);
        return;
    }
    if (i->op == I_SET) {
        test(cmp(i), t, f, fall);
        return;
    }
    int cc = fcmp(i);
    if (i->cc == F_OEQ) jmpTo(CC_P, f);
    else if (i->cc == F_UNE) jmpTo(CC_P, t);
    test(cc, t, f, fall);
}
static bool phiMoves(int from, int to, bool emit) {
    Mv m[512];
    int n = 0;
    for (int f = B[to].phi; f >= 0; f = P[f].next)
        for (int k = 0; k < P[f].en; k++) {
            PhiE *e = &E[P[f].e0 + k];
            if (e->pred != from) continue;
            for (int half = 0; half < 2; half++) {
                int d = half ? P[f].dhi : P[f].dlo;
                if (d < 0 || vEnd[d] < 0) continue;
                if (n == 512) die("too many phis", 0);
                source(&m[n], half ? e->val.hi : e->val.lo);
                m[n].dreg = vReg[d];
                m[n].dmem = vSlot[d];
                m[n].w = 8;
                n++;
            }
            break;
        }
    if (emit) moves(m, n);
    return n > 0;
}
static void zero16(Mem m) {
    if (!zeroX) {
        rr(0x0F57, 4, 0, 0);
        zeroX = true;
    }
    rm(0, 0x0F11, 4, 0, m, 0);
}
static void epilogue(void) {
    if (frame) {
        if (frame < 128) {
            rr(0x83, 8, 0, RSP);
            b1(frame);
        } else {
            rr(0x81, 8, 0, RSP);
            b4(frame);
        }
    }
    for (int k = pushed - 1; k >= 0; k--) {
        rex(0, 0, 0, pushes[k], false);
        b1(0x58 | (pushes[k] & 7));
    }
    b1(0xC3);
}

static void emit(int n, int next) {
    Ins *i = &I[n];
    Opd a = i->a, b = i->b;
    if (i->fold && i->op != I_OVF) return;
    if (i->d >= 0 && vEnd[i->d] < 0 && pure(i->op)) return;
    switch (i->op) {
    case I_NOP:
    case I_ENTRY: break;
    case I_MOV: {
        int d = dest(i->d);
        into(d, a);
        out(i->d, d);
        break;
    }
    case I_LD: {
        int d = dest(i->d);
        Mem m = memOf(a, R11);
        if (i->w == 1) rm(0, 0x0FB6, 4, d, m, 0);
        else rm(0, 0x8B, i->w, d, m, 0);
        out(i->d, d);
        break;
    }
    case I_ST: {
        Mem m = memOf(a, R11);
        i64 v = i->w == 1 ? (int8_t)b.d : i->w == 4 ? (i32)b.d : b.d;
        if (b.k == O_IMM && v == (i32)v) {
            int t = i->w == 1 ? 1 : 4;
            rm(0, i->w == 1 ? 0xC6 : 0xC7, i->w, 0, m, t);
            if (t == 1) b1((int)v);
            else b4(v);
            break;
        }
        int r = inReg(b, RAX);
        rm(0, i->w == 1 ? 0x88 : 0x89, i->w, r, m, 0);
        break;
    }
    case I_ST0: zero16(memOf(a, R11)); break;
    case I_ZERO: {
        Mem m = memOf(a, R11);
        int k = 0;
        for (; k + 16 <= i->x; k += 16) {
            zero16(m);
            m.disp += 16;
        }
        if (k < i->x) {
            rm(0, 0xC7, 8, 0, m, 4);
            b4(0);
        }
        break;
    }
    case I_ADD:
    case I_SUB:
    case I_AND:
    case I_OR:
    case I_XOR:
    case I_MUL: {
        int d = dest(i->d), w = i->w == 8 ? 8 : 4;
        if (i->op != I_SUB &&
            (a.k == O_IMM || (b.k == O_REG && vReg[b.v] == d && d != RAX && !(a.k == O_REG && vReg[a.v] == d)))) {
            Opd x = a;
            a = b;
            b = x;
        }
        if (i->op == I_SUB && b.k == O_REG && vReg[b.v] == d && d != RAX) {
            movRR(R11, d);
            into(d, a);
            rr(0x29, w, R11, d);
            out(i->d, d);
            break;
        }
        if (i->op == I_ADD && w == 8 && a.k == O_REG && vReg[a.v] >= 0 && vReg[a.v] != d && b.k == O_IMM &&
            b.d == (i32)b.d) {
            rm(0, 0x8D, 8, d, at(vReg[a.v], b.d), 0);
            out(i->d, d);
            break;
        }
        into(d, a);
        static const u8 rmOp[] = {0x03, 0x2B, 0, 0x23, 0x0B, 0x33}, ext[] = {0, 5, 0, 4, 1, 6};
        int k = i->op - I_ADD;
        if (i->op == I_MUL) {
            if (b.k == O_IMM && b.d == (i32)b.d) {
                rr(0x69, w, d, d);
                b4(b.d);
            } else if (b.k == O_REG && vReg[b.v] < 0) rm(0, 0x0FAF, w, d, slotOf(b.v), 0);
            else rr(0x0FAF, w, d, inReg(b, R11));
        } else if (b.k == O_IMM && b.d == (int8_t)b.d) {
            rr(0x83, w, ext[k], d);
            b1((int)b.d);
        } else if (b.k == O_IMM && b.d == (i32)b.d) {
            rr(0x81, w, ext[k], d);
            b4(b.d);
        } else if (b.k == O_REG && vReg[b.v] < 0) rm(0, rmOp[k], w, d, slotOf(b.v), 0);
        else rr(rmOp[k], w, d, inReg(b, R11));
        out(i->d, d);
        break;
    }
    case I_SHL:
    case I_SHR: {
        if (b.k != O_IMM) die("a shift by a value", 0);
        int d = dest(i->d);
        into(d, a);
        rr(0xC1, i->w, i->op == I_SHL ? 4 : 5, d);
        b1((int)b.d);
        out(i->d, d);
        break;
    }
    case I_ZX8:
    case I_ZX16: {
        int d = dest(i->d), op = i->op == I_ZX8 ? 0x0FB6 : 0x0FB7;
        if (a.k == O_REG && vReg[a.v] < 0) rm(0, op, 4, d, slotOf(a.v), 0);
        else rr(op, i->op == I_ZX8 ? 1 : 4, d, inReg(a, RAX));
        out(i->d, d);
        break;
    }
    case I_ZX32: {
        int d = dest(i->d);
        if (vReg[a.v] < 0) rm(0, 0x8B, 4, d, slotOf(a.v), 0);
        else rr(0x8B, 4, d, vReg[a.v]);
        out(i->d, d);
        break;
    }
    case I_SX32: {
        int d = dest(i->d);
        if (vReg[a.v] < 0) rm(0, 0x63, 8, d, slotOf(a.v), 0);
        else rr(0x63, 8, d, vReg[a.v]);
        out(i->d, d);
        break;
    }
    case I_IDX: {
        int d = dest(i->d), x = inReg(b, RAX), s = i->x;
        if (s != 1 && s != 2 && s != 4 && s != 8) {
            movRR(RAX, x);
            x = RAX;
            if (s == 16) {
                rr(0xC1, 8, 4, RAX);
                b1(4);
            } else {
                rr(0x69, 8, RAX, RAX);
                b4(s);
            }
            s = 1;
        }
        Mem m = memOf(a, R11);
        if (m.sym >= 0) {
            rm(0, 0x8D, 8, R11, m, 0);
            m = at(R11, 0);
        }
        if (m.base == RSP && s == 1) {
            m.idx = x;
            m.scale = 1;
        } else {
            m.idx = x;
            m.scale = s;
        }
        rm(0, 0x8D, 8, d, m, 0);
        out(i->d, d);
        break;
    }
    case I_SET: {
        int cc = cmp(i);
        if (vReg[i->d] >= 0) rr(0x0F90 | cc, 1, 0, vReg[i->d]);
        else rm(0, 0x0F90 | cc, 1, 0, slotOf(i->d), 0);
        break;
    }
    case I_FSET: {
        int cc = fcmp(i);
        rr(0x0F90 | cc, 1, 0, RAX);
        if (i->cc == F_OEQ) {
            rr(0x0F9B, 1, 0, R11);
            rr(0x21, 4, R11, RAX);
        } else if (i->cc == F_UNE) {
            rr(0x0F9A, 1, 0, R11);
            rr(0x09, 4, R11, RAX);
        }
        out(i->d, RAX);
        break;
    }
    case I_NOT1: {
        int d = dest(i->d);
        into(d, a);
        rr(0x83, 4, 6, d);
        b1(1);
        out(i->d, d);
        break;
    }
    case I_FADD:
    case I_FSUB:
    case I_FMUL:
    case I_FDIV: {
        movX(0, a);
        movX(1, b);
        b1(0xF2);
        rr(i->op == I_FADD ? 0x0F58 : i->op == I_FSUB ? 0x0F5C : i->op == I_FMUL ? 0x0F59 : 0x0F5E, 4, 0, 1);
        int d = dest(i->d);
        b1(0x66);
        rr(0x0F7E, 8, 0, d);
        out(i->d, d);
        break;
    }
    case I_OVF: {
        into(RAX, a);
        if (b.k == O_IMM && b.d != (i32)b.d) { into(R11, b); }
        int k = i->cc;
        if (b.k == O_IMM && b.d == (i32)b.d) {
            if (k == I_MUL) {
                rr(0x69, 8, RAX, RAX);
                b4(b.d);
            } else {
                rr(0x81, 8, k == I_ADD ? 0 : 5, RAX);
                b4(b.d);
            }
        } else {
            int r = b.k == O_IMM ? R11 : inReg(b, R11);
            rr(k == I_ADD ? 0x03 : k == I_SUB ? 0x2B : 0x0FAF, 8, RAX, r);
        }
        if (!i->fold && vEnd[i->d2] >= 0) {
            if (vReg[i->d2] >= 0) rr(0x0F90, 1, 0, vReg[i->d2]);
            else rm(0, 0x0F90, 1, 0, slotOf(i->d2), 0);
        }
        out(i->d, RAX);
        break;
    }
    case I_DIV:
    case I_REM: {
        int w = i->w;
        into(R11, b);
        into(RAX, a);
        if (w == 8) b1(0x48);
        b1(0x99);
        rr(0xF7, w, 7, R11);
        out(i->d, i->op == I_DIV ? RAX : RDX);
        break;
    }
    case I_SEL: {
        into(R11, b);
        into(RAX, a);
        if (vReg[i->x] >= 0) rr(0x84, 1, vReg[i->x], vReg[i->x]);
        else {
            rm(0, 0x80, 1, 7, slotOf(i->x), 1);
            b1(0);
        }
        rr(0x0F44, 8, RAX, R11);
        out(i->d, RAX);
        break;
    }
    case I_CALL: {
        Mv m[4];
        int nm = 0;
        zeroX = false;
        for (int k = 4; k < i->y; k++) {
            Mv s;
            struct Arg *g = &A[i->x + k];
            source(&s, g->o);
            s.dreg = -1;
            s.dmem = 32 + 8 * (k - 4);
            s.w = g->t == T_I1 || g->t == T_I8 ? 1 : 8;
            if (g->t == T_I8 && g->o.k == O_IMM) s.o.d &= 255;
            oneMove(&s);
        }
        if (a.k != O_SYM) into(R11, a);
        for (int k = 0; k < i->y && k < 4; k++) {
            struct Arg *g = &A[i->x + k];
            if (g->t == T_DBL) {
                if (g->o.k != O_IMM) die("a double argument", 0);
                movRI(RAX, g->o.d);
                b1(0x66);
                rr(0x0F6E, 8, k, RAX);
                continue;
            }
            source(&m[nm], g->o);
            if (g->t == T_I8 && g->o.k == O_IMM) m[nm].o.d &= 255;
            m[nm].dreg = argReg[k];
            m[nm].dmem = -1;
            m[nm].w = g->t == T_I1 || g->t == T_I8 ? 1 : g->t == T_I32 ? 4 : 8;
            nm++;
        }
        moves(m, nm);
        if (a.k == O_SYM) {
            b1(0xE8);
            rel(T, T->n, a.v, 4);
            b4(0);
        } else rr(0xFF, 4, 2, R11);
        bool hi = i->d2 >= 0 && vEnd[i->d2] >= 0;
        if (hi && i->d >= 0 && vEnd[i->d] >= 0 && vReg[i->d] == RDX) {
            movRR(R11, RDX);
            movRR(RDX, RAX);
            out(i->d2, R11);
        } else {
            if (i->d >= 0) out(i->d, RAX);
            if (hi) out(i->d2, RDX);
        }
        break;
    }
    case I_RET:
        if (i->w != T_VOID) {
            into(RAX, a);
            if (i->w == T_II) into(RDX, b);
        }
        epilogue();
        break;
    case I_JMP:
        phiMoves(cur, i->x, true);
        if (i->x != next) jmpTo(-1, i->x);
        break;
    case I_BR: {
        bool pt = phiMoves(cur, i->x, false), pf = phiMoves(cur, i->y, false);
        if (!pt && !pf) {
            int fall = i->x == next ? i->x : i->y;
            cond(a, i->x, i->y, fall);
            if (fall != next) jmpTo(-1, fall);
            break;
        }
        int t = pt ? newLab() : i->x, f = pf ? newLab() : i->y;
        if (pt) {
            cond(a, t, f, t);
            setLab(t);
            phiMoves(cur, i->x, true);
            if (pf || i->x != next) jmpTo(-1, i->x);
            if (pf) {
                setLab(f);
                phiMoves(cur, i->y, true);
                if (i->y != next) jmpTo(-1, i->y);
            }
        } else {
            cond(a, t, f, f);
            setLab(f);
            phiMoves(cur, i->y, true);
            if (i->y != next) jmpTo(-1, i->y);
        }
        break;
    }
    default: die("not written", 0);
    }
}

/* ── One function ───────────────────────────────────────────────────────────────────────────────────────── */
TLS struct BackE {
    int s, t;
} *back;
TLS int nBack, cBack;
static int bySrc(const void *a, const void *b) { return ((const struct BackE *)a)->s - ((const struct BackE *)b)->s; }
static void function(const char *p, int symbol, const char *params) {
    gen++;
    usedN = 0;
    nI = nV = nA = nF = nB = nO = nP = nE = nRetE = nFix = nLab = nBack = scopes = outArgs = nParam = 0;
    cur = -1;
    int entry = newB();
    nameOf("entry", 5, 0, true)->blk = entry;
    place(entry);
    add(I_ENTRY);
    for (const char *q = params; *q != ')';) {
        eat(&q, ", ");
        int t = type(&q);
        need(&q, " %");
        int n;
        const char *s = ident(&q, &n);
        int v = newV();
        paramV[nParam++] = v;
        defI[v] = 0;
        Val x = {(u8)t, reg(v), NONE};
        nameOf(s, n, 0, false)->val = x;
        if (nParam == 80) die("parameters", params);
    }
    body(p, 0, -1, 0, -1);

    /* The phis' entries: names now known, predecessors where their block really ends; inlined returns gathered. */
    for (int k = 0; k < nE; k++) {
        if (E[k].name) {
            Name *m = nameOf(E[k].name, E[k].len, E[k].scope, false);
            if (m->val.t == 255) die("a phi of an unknown value", E[k].name);
            E[k].val = m->val;
        }
        E[k].pred = B[E[k].pred].exit;
    }
    if (nRetE)
        for (int f = 0; f < nP; f++)
            if (P[f].e0 < 0) {
                P[f].e0 = nE;
                for (int k = 0; k < nRetE; k++)
                    if (retE[k].phi == f) {
                        GROW(E, nE, cE);
                        memset(&E[nE], 0, sizeof *E);
                        E[nE].pred = retE[k].pred;
                        E[nE++].val.lo = retE[k].o;
                        P[f].en++;
                    }
            }

    for (int k = 0; k < nI; k++) useI(&I[k], 1);
    for (int f = 0; f < nP; f++)
        for (int k = 0; k < P[f].en; k++) {
            useO(E[P[f].e0 + k].val.lo, 1);
            if (P[f].dhi >= 0) useO(E[P[f].e0 + k].val.hi, 1);
        }
    for (int v = nV - 1; v >= 0; v--)
        if (!useN[v]) drop(v);
    for (bool again = true; again;) {
        again = false;
        for (int f = nP - 1; f >= 0; f--)
            for (int half = 0; half < 2; half++) {
                int d = half ? P[f].dhi : P[f].dlo;
                if (d < 0 || useN[d]) continue;
                again = true;
                if (half) P[f].dhi = -1;
                else P[f].dlo = -1;
                for (int k = 0; k < P[f].en; k++) {
                    Opd o = half ? E[P[f].e0 + k].val.hi : E[P[f].e0 + k].val.lo;
                    useO(o, -1);
                    if (o.k == O_REG || o.k == O_DISP) drop(o.v);
                }
            }
    }

    for (int o = 0; o < nO; o++) {
        Blk *b = &B[order[o]];
        if (b->term < 0) die("a block without an end", 0);
        Ins *t = &I[b->term];
        if (t->op == I_BR && isReg(t->a)) {
            int d = defI[t->a.v];
            if (!join(t->a.v, b->start) && d >= b->start && I[d].op == I_OVF && I[d].d2 == t->a.v &&
                useN[t->a.v] == 1) {
                bool close_ = true;
                for (int k = d + 1; k < b->term && close_; k++) close_ = I[k].op == I_NOP;
                I[d].fold = close_;
            }
        }
        for (int e = 0; e < 2; e++) {
            if (t->op == I_RET || (t->op == I_JMP && e)) break;
            int s = e ? t->y : t->x;
            if (!B[s].placed) die("a jump to an unknown block", 0);
            if (B[s].start <= b->start) {
                GROW(back, nBack, cBack);
                back[nBack].s = b->term;
                back[nBack++].t = B[s].start;
            }
        }
    }
    qsort(back, (size_t)nBack, sizeof *back, bySrc);
    if (nI + 2 > cCalls) {
        cCalls = nI * 2 + 64;
        callsBefore = mem(callsBefore, (size_t)cCalls * 4);
        loopD = mem(loopD, (size_t)cCalls * 4);
    }
    memset(loopD, 0, (size_t)(nI + 1) * 4);
    for (int k = 0; k < nBack; k++) {
        loopD[back[k].t]++;
        loopD[back[k].s + 1]--;
    }
    int calls = 0, depth = 0;
    static const float weight[] = {1, 8, 64, 512};
    for (int k = 0; k < nI; k++) {
        callsBefore[k] = calls;
        depth += loopD[k];
        loopW = weight[depth > 3 ? 3 : depth < 0 ? 0 : depth];
        Ins *i = &I[k];
        if (i->op == I_NOP || (i->fold && i->op != I_OVF)) continue;
        if (i->op == I_CALL || i->op == I_DIV || i->op == I_REM) calls++;
        if (i->op == I_BR) touchCond(i->a, 2 * k);
        else {
            touchO(i->a, 2 * k);
            touchO(i->b, 2 * k);
        }
        if (i->op == I_SEL) touch(i->x, 2 * k, loopW);
        if (i->op == I_CALL) {
            if (i->y > outArgs) outArgs = i->y;
            for (int g = 0; g < i->y; g++) {
                touchO(A[i->x + g].o, 2 * k);
                if (g < 4 && isReg(A[i->x + g].o)) vHint[A[i->x + g].o.v] = argReg[g];
            }
        }
        if (i->d >= 0 && useN[i->d]) touch(i->d, 2 * k + 1, loopW);
        if (i->d2 >= 0 && useN[i->d2] && !(i->op == I_OVF && i->fold)) touch(i->d2, 2 * k + 1, loopW);
    }
    callsBefore[nI] = callsBefore[nI + 1] = calls;
    loopW = 1;
    for (int k = 0; k < nParam; k++)
        if (useN[paramV[k]]) {
            touch(paramV[k], 0, 1);
            if (k < 4 && vHint[paramV[k]] < 0) vHint[paramV[k]] = -1;
        }
    for (int f = 0; f < nP; f++)
        for (int half = 0; half < 2; half++) {
            int d = half ? P[f].dhi : P[f].dlo;
            if (d < 0) continue;
            touch(d, 2 * B[P[f].blk].start, 1);
            for (int k = 0; k < P[f].en; k++) {
                PhiE *e = &E[P[f].e0 + k];
                int t = B[e->pred].term;
                if (t < 0) die("a phi from an unknown block", 0);
                touch(d, 2 * t + 1, 1);
                touchO(half ? e->val.hi : e->val.lo, 2 * t);
            }
        }
    for (int v = 0; v < nV; v++)
        if (vEnd[v] >= 0)
            for (int k = 0; k < nBack; k++)
                if (vStart[v] < 2 * back[k].t && vEnd[v] >= 2 * back[k].t && vEnd[v] < 2 * back[k].s + 1)
                    vEnd[v] = 2 * back[k].s + 1;
    allocate();

    /* The frame: outgoing arguments, allocas, slots; a parameter without a register stays where the caller put it. */
    int off = 32 + 8 * (outArgs > 4 ? outArgs - 4 : 0);
    off = (off + 15) & ~15;
    for (int k = 0; k < nF; k++) {
        frOff[k] = off;
        off += frSize[k];
    }
    int npos = nI * 2 + 2, nFree = 0;
    static _Thread_local int *freeS, cFree;
    memset(bucket, 255, (size_t)(npos + 2) * 4);
    for (int v = 0; v < nParam; v++)
        if (vEnd[paramV[v]] >= 0 && vReg[paramV[v]] < 0) vSlot[paramV[v]] = -2 - v;
    { /* slots reused once the word in them is dead */
        static _Thread_local int *starts, cStarts;
        if (npos + 2 > cStarts) {
            cStarts = npos * 2 + 64;
            starts = mem(starts, (size_t)cStarts * 4);
        }
        memset(starts, 255, (size_t)(npos + 2) * 4);
        for (int v = nV - 1; v >= 0; v--)
            if (vEnd[v] >= 0 && vReg[v] < 0 && vSlot[v] == -1) {
                nextV[v] = starts[vStart[v]];
                starts[vStart[v]] = v;
            }
        for (int pos = 0; pos <= npos; pos++) {
            for (int v = starts[pos], nx; v >= 0; v = nx) {
                nx = nextV[v];
                if (nFree) vSlot[v] = freeS[--nFree];
                else {
                    vSlot[v] = off;
                    off += 8;
                }
                nextV[v] = bucket[vEnd[v]];
                bucket[vEnd[v]] = v;
            }
            for (int v = bucket[pos]; v >= 0; v = nextV[v]) {
                GROW(freeS, nFree, cFree);
                freeS[nFree++] = vSlot[v];
            }
        }
    }
    frame = off;
    if ((8 + 8 * pushed + frame) % 16) frame += 8;
    for (int v = 0; v < nParam; v++)
        if (vSlot[paramV[v]] <= -2) vSlot[paramV[v]] = frame + 8 * pushed + 8 + 8 * v;

    alignSec(T, 16, 0xCC);
    u32 begin = T->n;
    S[symbol].sec = TEXT;
    S[symbol].off = begin;
    u8 codes[64];
    int nc = 0;
    u8 ends[10];
    for (int k = 0; k < pushed; k++) {
        rex(0, 0, 0, pushes[k], false);
        b1(0x50 | (pushes[k] & 7));
        ends[k] = (u8)(T->n - begin);
    }
    if (frame >= 4096) {
        b1(0xB8);
        b4(frame);
        b1(0xE8);
        rel(T, T->n, symOf("__chkstk", 8), 4);
        b4(0);
        rr(0x29, 8, RAX, RSP);
    } else if (frame < 128) {
        rr(0x83, 8, 5, RSP);
        b1(frame);
    } else {
        rr(0x81, 8, 5, RSP);
        b4(frame);
    }
    u8 prolog = (u8)(T->n - begin);
    codes[nc++] = prolog;
    if (frame <= 128) codes[nc++] = (u8)(2 | (frame / 8 - 1) << 4);
    else if (frame < 512 * 1024 - 8) {
        codes[nc++] = 1;
        codes[nc++] = (u8)(frame / 8);
        codes[nc++] = (u8)(frame / 8 >> 8);
    } else {
        codes[nc++] = 0x11;
        for (int k = 0; k < 4; k++) codes[nc++] = (u8)((u32)frame >> 8 * k);
    }
    for (int k = pushed - 1; k >= 0; k--) {
        codes[nc++] = ends[k];
        codes[nc++] = (u8)(pushes[k] << 4);
    }

    {
        Mv m[80];
        int n = 0;
        for (int k = 0; k < nParam; k++) {
            int v = paramV[k];
            if (vEnd[v] < 0) continue;
            if (k >= 4 && vReg[v] < 0) continue;
            m[n].o = reg(v);
            if (k < 4) {
                m[n].k = 1;
                m[n].reg = argReg[k];
                m[n].mem = -1;
            } else {
                m[n].k = 2;
                m[n].reg = -1;
                m[n].mem = frame + 8 * pushed + 8 + 8 * k;
            }
            m[n].dreg = vReg[v];
            m[n].dmem = vSlot[v];
            m[n].w = 8;
            n++;
        }
        moves(m, n);
    }
    for (int k = 0; k < nB; k++) newLab();
    for (int o = 0; o < nO; o++) {
        cur = order[o];
        int next = o + 1 < nO ? order[o + 1] : -1;
        setLab(cur);
        for (int k = B[cur].start; k <= B[cur].term; k++) emit(k, next);
    }
    for (int k = 0; k < nFix; k++) {
        i32 d = (i32)(labPos[fix[k].lab] - (fix[k].at + 4));
        memcpy(T->b + fix[k].at, &d, 4);
    }

    Sec *x = &sec[XDATA], *pd = &sec[PDATA];
    alignSec(x, 4, 0);
    u32 info = x->n;
    u8 head[4] = {1, prolog, (u8)(nc / 2), 0};
    put(x, head, 4);
    put(x, codes, (u32)nc);
    alignSec(x, 4, 0);
    rel(pd, pd->n, -TEXT, 3);
    put4(pd, begin);
    rel(pd, pd->n, -TEXT, 3);
    put4(pd, T->n);
    rel(pd, pd->n, -XDATA, 3);
    put4(pd, info);
}

/* ── One unit ───────────────────────────────────────────────────────────────────────────────────────────── */
static int hex(char c) { return c <= '9' ? c - '0' : (c | 32) - 'a' + 10; }
static void global(const char *p) {
    p++;
    int n;
    const char *s = ident(&p, &n);
    int y = symOf(s, n);
    need(&p, " = ");
    bool local = false, ext = false, ro = false;
    for (;;) {
        if (eat(&p, "private ") || eat(&p, "internal ")) local = true;
        else if (eat(&p, "external ")) ext = true;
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
    Sec *d = &sec[ro ? RDATA : DATA];
    if (t != T_ARR || *p != 'c') alignSec(d, t == T_ARR ? 4 : 8, 0);
    S[y].sec = ro ? RDATA : DATA;
    S[y].ext = !local;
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
            need(&p, "i32 ");
            put4(d, (u32)number(&p));
        }
    } else {
        if (t != T_PTR && t != T_I64) die("a global's type", p);
        Opd o = operand(t, &p, 0).lo;
        i64 v = o.d;
        if (o.k == O_SYM) rel(d, d->n, o.v, 1);
        put(d, &v, 8);
    }
    if (*p == '"' || *p == ']') p++;
    tail(p);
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
/* Reads the unit `text` (ending with a line end and a 0) and leaves its object in obj; false, with `why`, when refused.
 */
static bool translate(char *text) {
    fnName = 0;
    fnLen = 0;
    nS = nInl = 0;
    capS = 0;
    obj.n = 0;
    for (int k = 1; k < NSEC; k++) sec[k].n = 0, sec[k].nr = 0;
    if (setjmp(refused)) return false;
    for (const char *p = text; *p;) {
        const char *end = strchr(p, '\n');
        if (*p == '@') global(p);
        else if (*p == 'd' && eat(&p, "define ")) {
            const char *q = p;
            bool in_ = eat(&q, "internal ");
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
            if (in_ && strstr(q, "alwaysinline") && strstr(q, "alwaysinline") < end) {
                GROW(inl, nInl, cInl);
                Inline *g = &inl[nInl];
                memset(g, 0, sizeof *g);
                g->body = b;
                while (*q != ')') {
                    eat(&q, ", ");
                    type(&q);
                    need(&q, " %");
                    g->param[g->np].s = ident(&q, &g->param[g->np].n);
                    g->np++;
                }
                for (const char *r = b; (r = strstr(r, "\n  ret ")) && r < close; r++) g->rets++;
                S[y].inl = nInl++;
            } else {
                S[y].ext = !in_;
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
    /* The object: header, sections, relocations, symbols (one a section, then the names), strings. */
    static const char secName[NSEC][8] = {"", ".text", ".rdata", ".data", ".xdata", ".pdata"};
    static const u32 flags[NSEC] = {0, 0x60500020, 0x40500040, 0xC0500040, 0x40300040, 0x40300040};

    u32 at[NSEC], rat[NSEC], pos = 20 + 40 * (NSEC - 1);
    for (int k = 1; k < NSEC; k++) {
        at[k] = pos;
        pos += sec[k].n;
        rat[k] = pos;
        pos += 10u * (u32)(sec[k].nr + (sec[k].nr >= 0xffff));
    }
    int ns = NSEC - 1;
    for (int k = 0; k < nS; k++) {
        Sym *y = &S[k];
        if (y->inl >= 0) continue;
        bool local = y->sec && !y->ext;
        if (!local) y->coff = ns++;
    }
    /* Undefined names that nothing uses are left out by marking them first. */
    static _Thread_local bool *used;
    used = mem(used, (size_t)nS + 1);
    memset(used, 0, (size_t)nS + 1);
    for (int k = 1; k < NSEC; k++)
        for (int r = 0; r < sec[k].nr; r++)
            if (sec[k].r[r].sym >= 0) used[sec[k].r[r].sym] = true;
    ns = NSEC - 1;
    for (int k = 0; k < nS; k++) {
        Sym *y = &S[k];
        y->coff = -1;
        if (y->inl >= 0 || (y->sec && !y->ext) || (!y->sec && !used[k])) continue;
        y->coff = ns++;
    }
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
static void sha256(const u8 *p, size_t n, char *hexOut) {
    u32 h[8] = {0x6a09e667, 0xbb67ae85, 0x3c6ef372, 0xa54ff53a, 0x510e527f, 0x9b05688c, 0x1f83d9ab, 0x5be0cd19};
    size_t k = 0;
    for (; k + 64 <= n; k += 64) shaBlock(h, p + k);
    u8 last[128] = {0};
    size_t r = n - k, z = r < 56 ? 64 : 128;
    memcpy(last, p + k, r);
    last[r] = 0x80;
    for (int i = 0; i < 8; i++) last[z - 1 - (size_t)i] = (u8)((u64)n * 8 >> 8 * i);
    shaBlock(h, last);
    if (z == 128) shaBlock(h, last + 64);
    for (int i = 0; i < 8; i++) snprintf(hexOut + 8 * i, 9, "%08x", h[i]);
}
static wchar_t *wide(const char *s) {
    int n = MultiByteToWideChar(CP_UTF8, 0, s, -1, 0, 0);
    wchar_t *w = malloc((size_t)(n + 1) * sizeof *w);
    if (w) {
        w[0] = 0;
        MultiByteToWideChar(CP_UTF8, 0, s, -1, w, n);
    }
    return w;
}
/* A whole file, a line end and a 0 after it, its CRLF as LF; null when it cannot be read. */
static char *readFile(const wchar_t *path) {
    FILE *f = path ? _wfopen(path, L"rb") : 0;
    if (!f) return 0;
    char *text = 0;
    long long size = -1;
    if (!_fseeki64(f, 0, SEEK_END) && (size = _ftelli64(f)) >= 0 && !_fseeki64(f, 0, SEEK_SET) &&
        (text = malloc((size_t)size + 2))) {
        if (fread(text, 1, (size_t)size, f) != (size_t)size) {
            free(text);
            text = 0;
        } else {
            if (memchr(text, '\r', (size_t)size)) {
                long long w = 0;
                for (long long k = 0; k < size; k++)
                    if (text[k] != '\r') text[w++] = text[k];
                size = w;
            }
            text[size] = '\n';
            text[size + 1] = 0;
        }
    }
    fclose(f);
    return text;
}
static bool writeFile(const wchar_t *path, const void *p, size_t n) {
    FILE *f = path ? _wfopen(path, L"wb") : 0;
    if (!f) return false;
    bool ok = fwrite(p, 1, n, f) == n;
    return !fclose(f) && ok;
}

/* ── The command ────────────────────────────────────────────────────────────────────────────────────────── */
typedef struct {
    const char *in, *to;
    char said[600];
} Job;
static Job *jobs;
static int nJob;
static volatile LONG nextJob;
static void unit(Job *j) {
    wchar_t *in = wide(j->in), *to = wide(j->to);
    char *text = readFile(in), digest[65];
    if (!text) snprintf(j->said, sizeof j->said, "failed cannot read %s", j->in);
    else if (!translate(text)) snprintf(j->said, sizeof j->said, "refused %s", why);
    else if (!writeFile(to, obj.b, obj.n)) snprintf(j->said, sizeof j->said, "failed cannot write %s", j->to);
    else {
        sha256(obj.b, obj.n, digest);
        snprintf(j->said, sizeof j->said, "ok %s", digest);
    }
    free(text);
    free(in);
    free(to);
}
static DWORD WINAPI worker(LPVOID x) {
    (void)x;
    for (;;) {
        LONG k = InterlockedIncrement(&nextJob) - 1;
        if (k >= nJob) return 0;
        unit(&jobs[k]);
    }
}

int wmain(int argc, wchar_t **argv) {
    const wchar_t *list = 0, *report = 0;
    int threads = 1;
    if (argc == 3 && argv[1][0] != '-') {
        char path[2][4096];
        for (int k = 0; k < 2; k++)
            if (!WideCharToMultiByte(CP_UTF8, 0, argv[k + 1], -1, path[k], 4096, 0, 0)) return 1;
        Job one = {path[0], path[1], ""};
        unit(&one);
        if (strncmp(one.said, "ok ", 3)) fprintf(stderr, "fletobj: %s\n", one.said);
        return one.said[0] == 'o' ? 0 : one.said[0] == 'r' ? 3 : 1;
    }
    for (int k = 1; k + 1 < argc; k += 2) {
        if (!wcscmp(argv[k], L"-j")) threads = _wtoi(argv[k + 1]);
        else if (!wcscmp(argv[k], L"-list")) list = argv[k + 1];
        else if (!wcscmp(argv[k], L"-report")) report = argv[k + 1];
    }
    if (!list || !report) {
        fprintf(stderr, "usage: fletobj -j <threads> -list <file> -report <file> | fletobj unit.ll object.o\n");
        return 2;
    }
    char *text = readFile(list);
    if (!text) {
        fprintf(stderr, "fletobj: cannot read the list\n");
        return 1;
    }
    int lines = 0;
    for (char *p = text; *p; p++) lines += *p == '\n';
    jobs = calloc((size_t)lines + 1, sizeof *jobs);
    if (!jobs) return 1;
    for (char *p = text; *p;) {
        char *end = strchr(p, '\n'), *tab = memchr(p, '\t', (size_t)(end - p));
        *end = 0;
        if (tab) {
            *tab = 0;
            jobs[nJob].in = p;
            jobs[nJob++].to = tab + 1;
        } else if (*p) {
            fprintf(stderr, "fletobj: a line of the list without a tab\n");
            return 1;
        }
        p = end + 1;
    }
    if (threads > nJob) threads = nJob;
    if (threads > 64) threads = 64;
    if (threads < 1) threads = 1;
    /* A thread that cannot be started leaves its units to the others. */
    HANDLE h[64];
    int started = 0;
    for (int k = 0; k < threads; k++) {
        HANDLE t = CreateThread(0, 16 << 20, worker, 0, 0, 0);
        if (t) h[started++] = t;
    }
    if (!started) worker(0);
    for (int k = 0; k < started; k++) {
        WaitForSingleObject(h[k], INFINITE);
        CloseHandle(h[k]);
    }
    size_t n = 0;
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
    if (!writeFile(report, all, at)) {
        fprintf(stderr, "fletobj: cannot write the report\n");
        return 1;
    }
    return 0;
}
