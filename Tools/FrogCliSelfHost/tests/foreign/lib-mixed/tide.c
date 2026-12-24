#include "tide.h"
#include <math.h>

double tide_height(double hours) { return 2.0 + cos(hours); }
