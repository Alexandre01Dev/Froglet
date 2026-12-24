#include "shape.h"
#include <stdlib.h>
#include <stdio.h>
Area area(double side) { Area made = { side * side }; return made; }
char *name_of(Area area) { char *text = malloc(32); snprintf(text, 32, "%.1f units", area.value); return text; }
