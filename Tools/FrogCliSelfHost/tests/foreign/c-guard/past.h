#ifndef PAST_H
#define PAST_H
typedef struct { double x, y; } Point;
typedef struct Pond Pond;
/** Where it is: x, y and z, which only this comment says. */
void position(double *at);
void bounds(Point *box);
/** Writes the name of a colour: C believes that there is room for it. */
void name_of(char *out);
/** Writes n * n numbers. */
void identity(double *m, int n);
/** Writes two ponds. */
void ponds(Pond **pond);
void quiet(double *at);
#endif
