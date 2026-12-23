#include "past.h"
#include <string.h>
struct Pond { int depth; };
static struct Pond two[2];
void position(double *at) { at[0] = 1; at[1] = 2; at[2] = 3; }
void bounds(Point *box) { box[0] = (Point){ 0, 0 }; box[1] = (Point){ 1, 1 }; }
void name_of(char *out) { strcpy(out, "a very long name for a colour"); }
void identity(double *m, int n) { for (int i = 0; i < n * n; i++) m[i] = i % (n + 1) == 0; }
void ponds(Pond **pond) { pond[0] = &two[0]; pond[1] = &two[1]; }
void quiet(double *at) { *at = 4; }
