#ifndef MADE_H
#define MADE_H
typedef struct { double x, y; } Point;
typedef struct { Point from, to; int width; char name[8]; } Line;
Line line(int width);
#endif
