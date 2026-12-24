/* What clang writes into the code that calls it (Cli/NativeToolchain.flet, inlined): the short functions of
 * fletllvm-collections.h and fletllvm-texts.h, which the runtime also has for a call that is not replaced. Compiled to bitcode,
 * not linked. */
#define FROGLET_FREES_ELSEWHERE 1
#define FROGLET_RELEASE_APART 1
#include "fletllvm-full-rt.h"
#include <math.h>
#include <stdlib.h>
#include <string.h>
#include "fletllvm-collections.h"
#include "fletllvm-texts.h"
