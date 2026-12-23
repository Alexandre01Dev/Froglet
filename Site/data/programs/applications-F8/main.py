from ctypes import CDLL, POINTER, byref, c_char_p, c_int64, c_void_p

geo = CDLL("build/libgeo.dylib")
geo.geo_error_message.restype = c_char_p
runtime = c_void_p()
geo.geo_runtime_create(byref(runtime))

result = c_int64()
if geo.geo_area(runtime, c_int64(6), c_int64(7), byref(result)) == 0:
    print(result.value)
if geo.geo_area(runtime, c_int64(-1), c_int64(7), byref(result)) != 0:
    print(geo.geo_error_message(runtime).decode())

geo.geo_runtime_destroy(runtime)
