"""FletVm's copy-and-patch stencils: writes their C, compiles it with clang and turns the object into a C header.

Run with `py -I Tools/FletVm/Host/jit/stencils.py` (`python3 -I` on Linux) after a change to a template below; the
header it writes (Host/native/fletvm_jit_stencils.h) is committed, so building FletVm needs no Python and no second
clang run.

Every stencil is a C function in clang's preserve_none convention that ends in a musttail call of the next stencil:
the frame pointer and the values of a JIT function stay in the same registers from one stencil to the next. The
registers are the "slots" of Host/native/fletvm_jit.c's allocator:

    fp        r12      the function's frame on FletVm's shadow stack
    I0..I10   r13 r14 r15 rdi rsi rdx rcx r8 r9 r11 rax
    X0..X7    xmm0..xmm7

A stencil family is generated once per register combination (I3 = I3 + I5 is family `add` at (3, 5)). The object is
compiled for x86-64 ELF on every host: the machine code is the same on Windows, and the only calls that leave JIT code
(the entry trampolines, compiled here too) are made by the host through a sysv_abi pointer.

The symbols a stencil leaves undefined are its holes, patched by the stitcher:

    _JIT_CONTINUE   the next stencil (a trailing jmp to it is dropped)
    _JIT_TARGET     a branch target
    _JIT_FAIL       the bail stub: the call fails and FletVm runs it again
    _JIT_CALLEE     the JIT function a call stencil calls
    _JIT_IMM        a 32-bit immediate (frame offsets, small constants)
    _JIT_POOLI      an Int in the function's constant pool, read rip-relative
    _JIT_POOLF      a Float in the constant pool
    _JIT_SHIFT      an 8-bit immediate (a shift count)
"""
import os
import struct
import subprocess
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
NATIVE = os.path.normpath(os.path.join(HERE, "..", "native"))
OUT_HEADER = os.path.join(NATIVE, "fletvm_jit_stencils.h")

INT_SLOTS = 11
FLOAT_SLOTS = 8
SHADOW_SHIFT = 20

PRELUDE = r"""
typedef long long i64;
typedef unsigned long long u64;
#define PN __attribute__((preserve_none))
#define ARGS char *fp, i64 i0, i64 i1, i64 i2, i64 i3, i64 i4, i64 i5, i64 i6, i64 i7, i64 i8, i64 i9, i64 i10, \
    double x0, double x1, double x2, double x3, double x4, double x5, double x6, double x7
#define PASS fp, i0, i1, i2, i3, i4, i5, i6, i7, i8, i9, i10, x0, x1, x2, x3, x4, x5, x6, x7
#define I64_MIN (-9223372036854775807LL - 1)
#define UNLIKELY(c) __builtin_expect(!!(c), 0)
extern PN void _JIT_CONTINUE(ARGS);
extern PN void _JIT_TARGET(ARGS);
extern PN void _JIT_FAIL(ARGS);
extern PN i64 _JIT_CALLEE(ARGS);
extern PN double _JIT_CALLEEF(ARGS);
extern char _JIT_IMM[];
extern const i64 _JIT_POOLI;
extern const double _JIT_POOLF;
#define IMM ((i64)_JIT_IMM)
#define NEXT __attribute__((musttail)) return _JIT_CONTINUE(PASS)
#define JUMP __attribute__((musttail)) return _JIT_TARGET(PASS)
#define FAIL __attribute__((musttail)) return _JIT_FAIL(PASS)
static inline int feq(double x, double y) { return x == y || (x != x && y != y); }
/* After an equality branch on an Int, clang knows its value (0, IMM) on one way out and would load that constant again
 * instead of passing the register along: the equality is an asm whose flag output clang branches on. */
#define ZERO(x) ({ _Bool z_; __asm__("testq %1, %1" : "=@ccz"(z_) : "r"(x)); z_; })
#define SAME(x, y) ({ _Bool z_; __asm__("cmpq %2, %1" : "=@ccz"(z_) : "r"(x), "r"(y)); z_; })
#define SAMEK(x) ({ _Bool z_; __asm__("cmpq $_JIT_IMM, %1" : "=@ccz"(z_) : "r"(x)); z_; })
/* A list of the JIT (fletvm_jit.c's JitList, the same layout): its elements, `stride` values of 8 bytes each. */
typedef struct JitList { i64 length; i64 *data; i64 refs; i64 version; i64 capacity; i64 stride; i64 seq;
    void *prev, *next; } JitList;
#define LIST(x) ((JitList *)(x))
typedef i64 (*Helper)(i64, i64, i64, i64, i64);
#define HELPER ((Helper)_JIT_POOLI)
"""

CMP = {"lt": "<", "le": "<=", "gt": ">", "ge": ">="}


def I(k):
    return "i%d" % k


def X(k):
    return "x%d" % k


# Each family: (name, dims, body). dims is a string of R (an int slot) and F (a float slot); the body's {0}, {1}, ...
# are those slots' variables. A family with an `exclude` function skips the combinations it names.
FAMILIES = []


def family(name, dims, body, skip=None):
    FAMILIES.append((name, dims, body, skip))


same = lambda *slots: len(slots) == 2 and slots[0] == slots[1]

# Moves, constants and the frame.
family("mov_i", "RR", "{0} = {1}; NEXT;", skip=same)
family("mov_f", "FF", "{0} = {1}; NEXT;", skip=same)
# movq, not the movl clang may pick for a symbol's address: the constant may be negative (R_X86_64_32S, not _32).
family("ldk_i", "R", "i64 k_; __asm__(\"movq $_JIT_IMM, %0\" : \"=r\"(k_)); {0} = k_; NEXT;")
family("ldp_i", "R", "{0} = _JIT_POOLI; NEXT;")
family("ldp_f", "F", "{0} = _JIT_POOLF; NEXT;")
family("st_i", "R", "*(i64 *)(fp + IMM) = {0}; NEXT;")
family("ld_i", "R", "{0} = *(i64 *)(fp + IMM); NEXT;")
family("st_f", "F", "*(double *)(fp + IMM) = {0}; NEXT;")
family("ld_f", "F", "{0} = *(double *)(fp + IMM); NEXT;")
family("i2f", "FR", "{0} = (double){1}; NEXT;")

# Int arithmetic: checked, a failure bails.
for op, builtin in (("add", "add"), ("sub", "sub"), ("mul", "mul")):
    family(op + "_i", "RR", "if (UNLIKELY(__builtin_%s_overflow({0}, {1}, &{0}))) FAIL; NEXT;" % builtin)
    family(op + "k_i", "R", "if (UNLIKELY(__builtin_%s_overflow({0}, IMM, &{0}))) FAIL; NEXT;" % builtin)
family("div_i", "RR", "if (UNLIKELY({1} == 0 || ({0} == I64_MIN && {1} == -1))) FAIL; {0} = {0} / {1}; NEXT;", skip=same)
family("rem_i", "RR", "if (UNLIKELY({1} == 0 || ({0} == I64_MIN && {1} == -1))) FAIL; {0} = {0} % {1}; NEXT;", skip=same)
# Division and remainder by a constant d > 1 (Hacker's Delight, signed magic numbers): q = mulhs(a, M) [+ a] >> s,
# rounded toward zero; the remainder is a - q * d. M is in the pool, s an 8-bit immediate, d a 32-bit one.
MAGIC = ("i64 a = {0}; i64 q = (i64)(((__int128)a * _JIT_POOLI) >> 64); %s"
         "__asm__(\"sarq $_JIT_SHIFT, %%0\" : \"+r\"(q)); q += (i64)((u64)a >> 63); ")
family("divm_i", "R", MAGIC % "" + "{0} = q; NEXT;")
family("divma_i", "R", MAGIC % "q += a; " + "{0} = q; NEXT;")
family("remm_i", "R", MAGIC % "" + "{0} = a - q * IMM; NEXT;")
family("remma_i", "R", MAGIC % "q += a; " + "{0} = a - q * IMM; NEXT;")
# Division and remainder by 2^k (1 <= k <= 30), rounded toward zero: t = 2^k - 1 for a negative dividend, else 0; IMM
# is 2^k - 1 and the 8-bit shift k.
family("div2_i", "R", "i64 a = {0}; i64 q = a + ((a >> 63) & IMM); "
       "__asm__(\"sarq $_JIT_SHIFT, %0\" : \"+r\"(q)); {0} = q; NEXT;")
family("rem2_i", "R", "i64 a = {0}; i64 t = (a >> 63) & IMM; {0} = ((a + t) & IMM) - t; NEXT;")
family("neg_i", "R", "if (UNLIKELY({0} == I64_MIN)) FAIL; {0} = -{0}; NEXT;")
family("not_i", "R", "{0} = {0} == 0; NEXT;")
family("bool_i", "R", "{0} = {0} != 0; NEXT;")

# Float arithmetic: a division by zero fails, as on the machine.
for op, symbol in (("add", "+"), ("sub", "-"), ("mul", "*")):
    family(op + "_f", "FF", "{0} = {0} %s {1}; NEXT;" % symbol)
    family(op + "p_f", "F", "{0} = {0} %s _JIT_POOLF; NEXT;" % symbol)
family("div_f", "FF", "if (UNLIKELY({1} == 0.0)) FAIL; {0} = {0} / {1}; NEXT;")
family("divp_f", "F", "{0} = {0} / _JIT_POOLF; NEXT;")
family("neg_f", "F", "{0} = -{0}; NEXT;")

# Comparisons into a value (0 or 1). Two Ints compare as doubles (FletVirtualMachine.executeComparison).
for cc, symbol in CMP.items():
    family("cmp%s_ii" % cc, "RR", "{0} = (double){0} %s (double){1}; NEXT;" % symbol)
    family("cmp%sp_ii" % cc, "R", "{0} = (double){0} %s _JIT_POOLF; NEXT;" % symbol)
    family("cmp%s_ff" % cc, "RFF", "{0} = {1} %s {2}; NEXT;" % symbol)
    family("cmp%sp_ff" % cc, "RF", "{0} = {1} %s _JIT_POOLF; NEXT;" % symbol)
# Two Ints of which one is known to stay below 2^53 in magnitude compare exactly (see narrow_compares).
for cc, symbol in CMP.items():
    family("icmp%s_ii" % cc, "RR", "{0} = {0} %s {1}; NEXT;" % symbol)
    family("icmp%sk_ii" % cc, "R", "{0} = {0} %s IMM; NEXT;" % symbol)
family("cmpeq_ii", "RR", "{0} = {0} == {1}; NEXT;", skip=same)
family("cmpne_ii", "RR", "{0} = {0} != {1}; NEXT;", skip=same)
family("cmpeqk_ii", "R", "{0} = {0} == IMM; NEXT;")
family("cmpnek_ii", "R", "{0} = {0} != IMM; NEXT;")
family("cmpeq_ff", "RFF", "{0} = feq({1}, {2}); NEXT;")
family("cmpne_ff", "RFF", "{0} = !feq({1}, {2}); NEXT;")
family("cmpeqp_ff", "RF", "{0} = feq({1}, _JIT_POOLF); NEXT;")
family("cmpnep_ff", "RF", "{0} = !feq({1}, _JIT_POOLF); NEXT;")

# Branches, taken when the condition is false (JumpIfFalse), fused with the comparison before them.
family("jmp", "", "JUMP;")
def int_branch(cond, slots):
    return "if (%s) JUMP; NEXT;" % cond


family("brz", "R", int_branch("ZERO({0})", 1))
family("brnz", "R", int_branch("!ZERO({0})", 1))
for cc, symbol in CMP.items():
    family("brn%s_ii" % cc, "RR", int_branch("!((double){0} %s (double){1})" % symbol, 2), skip=same)
    family("brn%sp_ii" % cc, "R", int_branch("!((double){0} %s _JIT_POOLF)" % symbol, 1))
    family("brn%s_ff" % cc, "FF", "if (!({0} %s {1})) JUMP; NEXT;" % symbol, skip=same)
    family("brn%sp_ff" % cc, "F", "if (!({0} %s _JIT_POOLF)) JUMP; NEXT;" % symbol)
for cc, symbol in CMP.items():
    family("ibrn%s_ii" % cc, "RR", int_branch("!({0} %s {1})" % symbol, 2), skip=same)
    family("ibrn%sk_ii" % cc, "R", int_branch("!({0} %s IMM)" % symbol, 1))
family("brneq_ii", "RR", int_branch("!SAME({0}, {1})", 2), skip=same)
family("brnne_ii", "RR", int_branch("SAME({0}, {1})", 2), skip=same)
family("brneqk_ii", "R", int_branch("!SAMEK({0})", 1))
family("brnnek_ii", "R", int_branch("SAMEK({0})", 1))
family("brneq_ff", "FF", "if (!feq({0}, {1})) JUMP; NEXT;", skip=same)
family("brnne_ff", "FF", "if (feq({0}, {1})) JUMP; NEXT;", skip=same)
family("brneqp_ff", "F", "if (!feq({0}, _JIT_POOLF)) JUMP; NEXT;")
family("brnnep_ff", "F", "if (feq({0}, _JIT_POOLF)) JUMP; NEXT;")

# Calls, returns and the frame. A JIT function takes its Int arguments in I0.., its Float ones in X0..; it returns
# an Int (or a Bool, or 0 for Void) in rax (I10), a Float in xmm0 (X0). Its frame starts at the caller's fp plus the
# caller's frame size (IMM), checked against the end of the shadow stack by its first stencil.
INT_ALL = ", ".join(I(k) for k in range(INT_SLOTS))
FLOAT_ALL = ", ".join(X(k) for k in range(FLOAT_SLOTS))
UNDEF_I = ", ".join("u" for _ in range(INT_SLOTS))
UNDEF_F = ", ".join("d" for _ in range(FLOAT_SLOTS))
family("call_i", "",
       "i64 u; double d; i64 v = _JIT_CALLEE(fp + IMM, %s, %s); "
       "__attribute__((musttail)) return _JIT_CONTINUE(fp, %s, v, %s);"
       % (INT_ALL, FLOAT_ALL, ", ".join("u" for _ in range(INT_SLOTS - 1)), UNDEF_F))
family("call_f", "",
       "i64 u; double d; double v = _JIT_CALLEEF(fp + IMM, %s, %s); "
       "__attribute__((musttail)) return _JIT_CONTINUE(fp, %s, v, %s);"
       % (INT_ALL, FLOAT_ALL, UNDEF_I, ", ".join("d" for _ in range(FLOAT_SLOTS - 1))))
family("check", "",
       "if (UNLIKELY((((u64)fp + (u64)IMM) ^ (u64)fp) >> SHADOW_SHIFT)) FAIL; NEXT;")

# A call of one of fletvm_jit.c's helpers (sysv_abi, five Int arguments), whose address is in the pool: arguments in
# I0..I4, the result in rax (I10) as a JIT call leaves it; hcalln bails when the helper answers 0 (a failure).
HCALL = ("i64 u; double d; i64 v = HELPER(i0, i1, i2, i3, i4); %s"
         "__attribute__((musttail)) return _JIT_CONTINUE(fp, %s, v, %s);"
         % ("%s", ", ".join("u" for _ in range(INT_SLOTS - 1)), ", ".join("d" for _ in range(FLOAT_SLOTS))))
family("hcall", "", HCALL % "")
family("hcalln", "", HCALL % "if (UNLIKELY(v == 0)) FAIL; ")

# Lists. The index of an element arrives in I9 (the scratch slot SA), negative counting from the end; out of bounds
# bails. Storing moves the list's version, as FletList.store does (a `for` over the list checks it).
AT = ("JitList *l = LIST({%d}); i64 i = i9; if (i < 0) i += l->length; "
      "if (UNLIKELY((u64)i >= (u64)l->length)) FAIL; ")
family("lget_i", "RR", AT % 1 + "{0} = l->data[i]; NEXT;")
family("lget_f", "FR", AT % 1 + "{0} = ((double *)l->data)[i]; NEXT;")
family("lset_i", "RR", AT % 0 + "l->data[i] = {1}; l->version++; NEXT;", skip=same)
family("lset_f", "RF", AT % 0 + "((double *)l->data)[i] = {1}; l->version++; NEXT;")
family("lsetk_i", "R", AT % 0 + "l->data[i] = IMM; l->version++; NEXT;")
# The address of an element of IMM values (a record's fields), to read (laddr) or to write (laddrw).
family("laddr", "RR", AT % 1 + "{0} = (i64)(l->data + i * IMM); NEXT;")
family("laddrw", "RR", AT % 1 + "l->version++; {0} = (i64)(l->data + i * IMM); NEXT;")
# Memory at an address plus IMM: an element's field, a list's length (0) or version (24).
family("ldm_i", "RR", "{0} = *(i64 *)({1} + IMM); NEXT;")
family("ldm_f", "FR", "{0} = *(double *)({1} + IMM); NEXT;")
family("stm_i", "RR", "*(i64 *)({0} + IMM) = {1}; NEXT;", skip=same)
family("stm_f", "RF", "*(double *)({0} + IMM) = {1}; NEXT;")
# Appending: a full list grows through the pool's helper (0 when it cannot).
GROW = "if (UNLIKELY(l->length == l->capacity) && UNLIKELY(HELPER((i64)l, 0, 0, 0, 0) == 0)) FAIL; "
family("ladd_i", "RR", "JitList *l = LIST({0}); " + GROW + "l->data[l->length++] = {1}; l->version++; NEXT;",
       skip=same)
family("ladd_f", "RF", "JitList *l = LIST({0}); " + GROW +
       "((double *)l->data)[l->length++] = {1}; l->version++; NEXT;")
family("lpush", "RR", "JitList *l = LIST({1}); " + GROW +
       "{0} = (i64)(l->data + l->length * IMM); l->length++; l->version++; NEXT;")
# GetIterationCount: the version given ({0}) must still be the list's.
family("litcnt", "RR", "JitList *l = LIST({1}); if (UNLIKELY({0} != l->version)) FAIL; {0} = l->length; NEXT;",
       skip=same)
family("lpop_i", "RR", "JitList *l = LIST({1}); if (UNLIKELY(l->length == 0)) FAIL; "
       "l->length--; l->version++; {0} = l->data[l->length]; NEXT;")
family("lpop_f", "FR", "JitList *l = LIST({1}); if (UNLIKELY(l->length == 0)) FAIL; "
       "l->length--; l->version++; {0} = ((double *)l->data)[l->length]; NEXT;")
family("lclear", "R", "LIST({0})->length = 0; LIST({0})->version++; NEXT;")
# An index made a position within the list ({0} in place), bailing out of bounds.
family("lidx", "RR", "JitList *l = LIST({1}); i64 i = {0}; if (i < 0) i += l->length; "
       "if (UNLIKELY((u64)i >= (u64)l->length)) FAIL; {0} = i; NEXT;", skip=same)
# References: a list is freed by the pool's helper when its last one goes.
family("retain", "R", "JitList *l = LIST({0}); if (l != 0) l->refs++; NEXT;")
family("release", "R", "JitList *l = LIST({0}); if (l != 0 && --l->refs == 0) HELPER((i64)l, 0, 0, 0, 0); NEXT;")

RETURNS = [
    ("ret_i", "R", "PN i64 {name}(ARGS) {{ return {0}; }}"),
    ("ret_f", "F", "PN double {name}(ARGS) {{ return {0}; }}"),
    ("ret_v", "", "PN i64 {name}(ARGS) {{ return 0; }}"),
]

TRAILER = r"""
/* The way in, from the host (sysv_abi): runs `fn` (rdi) with the Int arguments at rsi, the Float ones at rdx, its frame
 * at r8, and writes the result at rcx. 0, or 1 when the call bailed out (jit_bail). The stack pointer to come back to
 * is kept at the start of the shadow stack's block, the one before it on this stack: entries may nest. */
#define ENTER_BODY(STORE) \
    "push %rbx\n push %rbp\n push %r12\n push %r13\n push %r14\n push %r15\n push %rcx\n" \
    "mov %r8, %rax\n and $-" CONTEXT_SIZE ", %rax\n push (%rax)\n push %rax\n mov %rsp, (%rax)\n" \
    "mov %rdi, %rbx\n mov %rsi, %r10\n mov %rdx, %rbp\n mov %r8, %r12\n" \
    "movsd 0(%rbp), %xmm0\n movsd 8(%rbp), %xmm1\n movsd 16(%rbp), %xmm2\n movsd 24(%rbp), %xmm3\n" \
    "movsd 32(%rbp), %xmm4\n movsd 40(%rbp), %xmm5\n movsd 48(%rbp), %xmm6\n movsd 56(%rbp), %xmm7\n" \
    "mov 0(%r10), %r13\n mov 8(%r10), %r14\n mov 16(%r10), %r15\n mov 24(%r10), %rdi\n mov 32(%r10), %rsi\n" \
    "mov 40(%r10), %rdx\n mov 48(%r10), %rcx\n mov 56(%r10), %r8\n mov 64(%r10), %r9\n mov 72(%r10), %r11\n" \
    "mov 80(%r10), %rax\n" \
    "call *%rbx\n" \
    "mov (%rsp), %rcx\n mov 8(%rsp), %rdx\n mov %rdx, (%rcx)\n mov 16(%rsp), %rcx\n" STORE \
    "xor %eax, %eax\n add $24, %rsp\n" \
    "pop %r15\n pop %r14\n pop %r13\n pop %r12\n pop %rbp\n pop %rbx\n ret\n"
#define STR2(x) #x
#define STR(x) STR2(x)
#define CONTEXT_SIZE STR(CONTEXT_BYTES)

__attribute__((naked)) i64 jit_enter_i(void *fn, const i64 *a, const double *b, i64 *out, char *fp0) {
    __asm__(ENTER_BODY("mov %rax, (%rcx)\n"));
}

__attribute__((naked)) i64 jit_enter_f(void *fn, const i64 *a, const double *b, double *out, char *fp0) {
    __asm__(ENTER_BODY("movsd %xmm0, (%rcx)\n"));
}

/* The bail stub: back to the entry's stack pointer, the entry answers 1. */
__attribute__((naked)) PN void jit_bail(ARGS) {
    __asm__("mov %r12, %rax\n and $-" CONTEXT_SIZE ", %rax\n mov (%rax), %rsp\n"
            "mov (%rsp), %rcx\n mov 8(%rsp), %rdx\n mov %rdx, (%rcx)\n"
            "mov $1, %eax\n add $24, %rsp\n"
            "pop %r15\n pop %r14\n pop %r13\n pop %r12\n pop %rbp\n pop %rbx\n ret\n");
}
"""


def combinations(dims):
    if not dims:
        yield ()
        return
    count = INT_SLOTS if dims[0] == "R" else FLOAT_SLOTS
    for first in range(count):
        for rest in combinations(dims[1:]):
            yield (first,) + rest


def variable(dim, slot):
    return I(slot) if dim == "R" else X(slot)


def stencil_name(name, slots):
    return "s_" + name + "".join("_%d" % s for s in slots)


def write_source():
    lines = ["#define SHADOW_SHIFT %d" % SHADOW_SHIFT, "#define CONTEXT_BYTES %d" % (1 << SHADOW_SHIFT), PRELUDE]
    order = []
    for name, dims, body, skip in FAMILIES:
        for slots in combinations(dims):
            fn = stencil_name(name, slots)
            if skip is not None and skip(*slots):
                order.append((name, slots, None))
                continue
            text = body.format(*(variable(d, s) for d, s in zip(dims, slots)))
            lines.append("PN void %s(ARGS) { %s }" % (fn, text))
            order.append((name, slots, fn))
    for name, dims, template in RETURNS:
        for slots in combinations(dims):
            fn = stencil_name(name, slots)
            lines.append(template.format(*(variable(d, s) for d, s in zip(dims, slots)), name=fn))
            order.append((name, slots, fn))
    lines.append(TRAILER)
    order.append(("bail", (), "jit_bail"))
    order.append(("enter_i", (), "jit_enter_i"))
    order.append(("enter_f", (), "jit_enter_f"))
    return "\n".join(lines) + "\n", order


def compile_object(source, work):
    c_path = os.path.join(work, "fletvm_stencils.c")
    o_path = os.path.join(work, "fletvm_stencils.o")
    with open(c_path, "w", newline="\n") as f:
        f.write(source)
    clang = os.environ.get("FLETVM_JIT_CLANG", "clang")
    command = [clang, "--target=x86_64-unknown-linux-gnu", "-O2", "-fno-pic", "-mcmodel=small", "-mno-red-zone",
               "-fno-asynchronous-unwind-tables", "-fomit-frame-pointer", "-fno-jump-tables", "-fno-stack-protector",
               "-fno-builtin", "-ffunction-sections", "-fdata-sections", "-Xclang", "-target-feature", "-Xclang",
               "-idivq-to-divl", "-w", "-c", c_path, "-o", o_path]
    subprocess.check_call(command)
    with open(o_path, "rb") as f:
        return f.read()


# ELF64 relocation types the stitcher knows.
R_64, R_PC32, R_PLT32, R_32, R_32S, R_8 = 1, 2, 4, 10, 11, 14
HOLES = {"_JIT_CONTINUE": 1, "_JIT_TARGET": 2, "_JIT_FAIL": 3, "_JIT_CALLEE": 4, "_JIT_CALLEEF": 4,
         "_JIT_IMM": 5, "_JIT_POOLI": 6, "_JIT_POOLF": 7, "_JIT_SHIFT": 9}
HOLE_DATA = 8


class Elf:
    def __init__(self, data):
        self.data = data
        (shoff,) = struct.unpack_from("<Q", data, 0x28)
        shentsize, shnum, shstrndx = struct.unpack_from("<HHH", data, 0x3A)
        self.sections = []
        for k in range(shnum):
            name, kind, flags, addr, offset, size, link, info, align, entsize = struct.unpack_from(
                "<IIQQQQIIQQ", data, shoff + k * shentsize)
            self.sections.append(dict(name=name, kind=kind, offset=offset, size=size, link=link, info=info,
                                      entsize=entsize))
        names = self.sections[shstrndx]
        for section in self.sections:
            section["name"] = self.string(names, section["name"])
        self.symtab = next(s for s in self.sections if s["kind"] == 2)
        strtab = self.sections[self.symtab["link"]]
        self.symbols = []
        for k in range(self.symtab["size"] // 24):
            name, info, other, shndx, value, size = struct.unpack_from("<IBBHQQ", data, self.symtab["offset"] + k * 24)
            self.symbols.append(dict(name=self.string(strtab, name), info=info, shndx=shndx, value=value, size=size))

    def string(self, section, offset):
        start = section["offset"] + offset
        end = self.data.index(b"\0", start)
        return self.data[start:end].decode()

    def bytes_of(self, section):
        return self.data[section["offset"]:section["offset"] + section["size"]]

    def relocations(self, index):
        for section in self.sections:
            if section["kind"] == 4 and section["info"] == index:
                for k in range(section["size"] // 24):
                    offset, info, addend = struct.unpack_from("<QQq", self.data, section["offset"] + k * 24)
                    yield offset, info & 0xFFFFFFFF, info >> 32, addend


def extract(elf, order):
    by_name = {s["name"]: s for s in elf.symbols if (s["info"] & 0xF) == 2}
    stencils = []
    for name, slots, fn in order:
        if fn is None:
            stencils.append(None)
            continue
        symbol = by_name[fn]
        index = symbol["shndx"]
        code = bytearray(elf.bytes_of(elf.sections[index])[symbol["value"]:symbol["value"] + symbol["size"]])
        data = bytearray()
        placed = {}
        relocs = []
        for offset, kind, sym_index, addend in elf.relocations(index):
            target = elf.symbols[sym_index]
            if target["name"] in HOLES:
                relocs.append((offset - symbol["value"], HOLES[target["name"]], kind, addend))
                continue
            section_index = target["shndx"]
            section = elf.sections[section_index]
            if not section["name"].startswith(".rodata"):
                raise SystemExit("%s: relocation to %s in %s" % (fn, target["name"], section["name"]))
            if section_index not in placed:
                while len(data) % 16:
                    data.append(0)
                placed[section_index] = len(data)
                data += elf.bytes_of(section)
            relocs.append((offset - symbol["value"], HOLE_DATA, kind, addend + target["value"] + placed[section_index]))
        for offset, hole, kind, addend in relocs:
            if kind not in (R_PC32, R_PLT32, R_32, R_32S, R_64, R_8):
                raise SystemExit("%s: relocation type %d" % (fn, kind))
        relocs.sort()
        size = len(code)
        holes = {o: h for o, h, _, _ in relocs}
        flags = 0
        if size >= 5 and code[size - 5] == 0xE9 and size - 4 in holes:
            if holes[size - 4] == 1:
                # A trailing `jmp _JIT_CONTINUE`, dropped: the next stencil follows.
                flags = 1
            elif size >= 11 and code[size - 11] == 0x0F and 0x80 <= code[size - 10] <= 0x8F and holes.get(size - 9) == 1:
                # `jcc _JIT_CONTINUE; jmp X`, turned into `j!cc X`.
                flags = 2
        stencils.append(dict(name=name, slots=slots, code=bytes(code), data=bytes(data), relocs=relocs, flags=flags))
    return stencils


def write_header(stencils):
    out = ["/* Generated by Tools/FletVm/Host/jit/stencils.py from its templates: do not edit. */",
           "#define FLETVM_JIT_SHADOW_SHIFT %d" % SHADOW_SHIFT,
           "#define FLETVM_JIT_INT_SLOTS %d" % INT_SLOTS,
           "#define FLETVM_JIT_FLOAT_SLOTS %d" % FLOAT_SLOTS]
    code = bytearray()
    data = bytearray()
    relocs = []
    table = []
    for stencil in stencils:
        if stencil is None:
            table.append("{0, 0, 0, 0, 0, 0, 0}")
            continue
        while len(data) % 16:
            data.append(0)
        table.append("{%d, %d, %d, %d, %d, %d, %d}" % (len(code), len(stencil["code"]), len(data), len(stencil["data"]),
                                                     len(relocs), len(stencil["relocs"]), stencil["flags"]))
        code += stencil["code"]
        data += stencil["data"]
        relocs.extend(stencil["relocs"])
    # Family base indexes, in the order of the table.
    position = 0
    order = []
    for name, dims, _, _ in FAMILIES:
        order.append((name, dims))
    for name, dims, _ in RETURNS:
        order.append((name, dims))
    order += [("bail", ""), ("enter_i", ""), ("enter_f", "")]
    for name, dims in order:
        count = 1
        for d in dims:
            count *= INT_SLOTS if d == "R" else FLOAT_SLOTS
        out.append("#define JIT_%s %d /* %s */" % (name.upper(), position, dims or "-"))
        position += count
    out.append("#define JIT_STENCIL_COUNT %d" % position)
    out.append("#define JIT_FAMILY_COUNT %d" % len(order))
    out.append("static const char *const jit_family_names[%d] = {%s};" % (
        len(order), ", ".join('"%s"' % name for name, _ in order)))
    bases = []
    position = 0
    for name, dims in order:
        bases.append(position)
        count = 1
        for d in dims:
            count *= INT_SLOTS if d == "R" else FLOAT_SLOTS
        position += count
    out.append("static const unsigned short jit_family_bases[%d] = {%s};" % (len(order), ", ".join(map(str, bases))))
    out.append("static const unsigned char jit_code[%d] = {" % max(1, len(code)))
    for k in range(0, len(code), 24):
        out.append("    " + "".join("%d," % b for b in code[k:k + 24]))
    out.append("};")
    out.append("static const unsigned char jit_data[%d] __attribute__((aligned(16))) = {" % max(1, len(data)))
    for k in range(0, len(data), 24):
        out.append("    " + "".join("%d," % b for b in data[k:k + 24]))
    if not data:
        out.append("    0")
    out.append("};")
    out.append("static const JitStencil jit_stencils[%d] = {" % len(table))
    for k in range(0, len(table), 4):
        out.append("    " + ", ".join(table[k:k + 4]) + ",")
    out.append("};")
    out.append("static const JitReloc jit_relocs[%d] = {" % max(1, len(relocs)))
    for k in range(0, len(relocs), 6):
        out.append("    " + ", ".join("{%d, %d, %d, %d}" % r for r in relocs[k:k + 6]) + ",")
    out.append("};")
    with open(OUT_HEADER, "w", newline="\n") as f:
        f.write("\n".join(out) + "\n")
    return len(code), len(relocs), len(table)


def main():
    work = os.environ.get("FLETVM_JIT_WORK") or os.path.join(HERE, ".work")
    os.makedirs(work, exist_ok=True)
    source, order = write_source()
    elf = Elf(compile_object(source, work))
    stencils = extract(elf, order)
    code, relocs, count = write_header(stencils)
    print("%d stencils, %d bytes of code, %d relocations -> %s" % (count, code, relocs, OUT_HEADER))


if __name__ == "__main__":
    main()
