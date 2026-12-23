#include <stdio.h>
#include "geo.h"

int main(void) {
    geo_runtime *geo = NULL;
    if (geo_runtime_create(&geo) != GEO_OK) return 1;

    int64_t result = 0;
    if (geo_area(geo, 6, 7, &result) == GEO_OK) printf("%lld\n", (long long)result);
    if (geo_area(geo, -1, 7, &result) != GEO_OK) printf("%s\n", geo_error_message(geo));

    geo_runtime_destroy(geo);
    return 0;
}
