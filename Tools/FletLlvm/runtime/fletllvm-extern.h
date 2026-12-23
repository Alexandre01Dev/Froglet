/* What a program's extern file (Tools/FletLlvm/Ir/ExternCalls.flet writes it, compiled beside the program's units) and
 * fletllvm-full-rt.c share: a descriptor for each extern function, and a C function that makes its call. */
#ifndef FLETLLVM_EXTERN_H
#define FLETLLVM_EXTERN_H

#include <stdbool.h>
#include <stddef.h>
#include <stdint.h>

/* What crosses, one for each argument and for the result, but two for a list given with its count and one for each
 * field of a record. An integer or a Bool is widened as its C type says. */
typedef union FletLlvmSlot {
    int64_t whole;
    double real;
    float single;
    void *address;
} FletLlvmSlot;

/* A parameter: its name and its type as declared, for the error of an argument that is not of it, and its record, or -1. */
typedef struct FletLlvmParameter {
    const char *name;
    const char *type;
    int32_t record;
} FletLlvmParameter;

/* ExternDef (Tools/FletLlvm/Bytecode/Module.flet) says what each text holds; NULL for one it does not have. */
typedef struct FletLlvmExtern {
    const char *name;
    const char *library;
    const char *symbol;
    const char *release;
    const char *file;
    const char *folder;
    const char *returns;
    const char *parameters;
    const FletLlvmParameter *takes;
    int32_t record;
    void (*call)(void *function, const FletLlvmSlot *in, FletLlvmSlot *out);
    /* The C function and the one that releases its String, looked up at the first call: `function` is written last. */
    void *function;
    void *releaser;
    /* `file` is the one the project gives: what is loaded must be it. */
    bool given;
} FletLlvmExtern;

#endif /* FLETLLVM_EXTERN_H */
