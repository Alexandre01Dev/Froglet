/* @symbol names, an overload's suffix, the ABI version and a class handle with its subclass (c-abi.md). */
#include "geo.h"

#include <stdio.h>

int main(void) {
    printf("abi version %d, header %d\n", (int)geo_abi_version(), GEO_ABI_VERSION);
    geo_runtime *runtime = NULL;
    if (geo_runtime_create(&runtime) != GEO_OK)
        return 1;
    double value = 0;
    printf("geo_area_of_circle: status %d, %g\n", (int)geo_area_of_circle(runtime, 2.0, &value), value);
    printf("geo_area_float_float: status %d, %g\n", (int)geo_area_float_float(runtime, 2.0, 3.0, &value), value);
    geo_Point *point = NULL;
    printf("geo_Point_new: status %d\n", (int)geo_Point_new(runtime, 3.0, 4.0, &point));
    printf("geo_point_norm2: status %d, %g\n", (int)geo_point_norm2(runtime, point, &value), value);
    printf("geo_Point_set_x: status %d\n", (int)geo_Point_set_x(runtime, point, 1.0));
    geo_Point_get_x(runtime, point, &value);
    printf("x %g\n", value);
    geo_Point3 *cube = NULL;
    printf("geo_Point3_new: status %d\n", (int)geo_Point3_new(runtime, 2.0, 3.0, 4.0, &cube));
    printf("geo_Point3_volume: status %d\n", (int)geo_Point3_volume(runtime, cube, &value));
    printf("volume %g\n", value);
    printf("a Point3 where a Point is expected: status %d\n", (int)geo_point_norm2(runtime, geo_Point3_as_Point(cube), &value));
    printf("norm2 %g\n", value);
    geo_status status = geo_Point3_volume(runtime, (geo_Point3 *)(void *)point, &value);
    printf("a Point where a Point3 is expected: status %d, code '%s'\n", (int)status, geo_error_code(runtime));
    status = geo_point_norm2(runtime, NULL, &value);
    printf("a NULL handle: status %d, code '%s'\n", (int)status, geo_error_code(runtime));
    geo_Point *again = geo_Point_retain(point);
    geo_Point_release(point);
    printf("retained: status %d\n", (int)geo_point_norm2(runtime, again, &value));
    geo_Point_release(again);
    geo_Point3_release(cube);
    geo_runtime_destroy(runtime);
    return 0;
}
