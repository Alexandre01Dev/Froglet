/* JNI, the functions by which native code and a Java machine call each other: its types, and the place of each function in its
 * tables, as its specification fixes them for every version since Java 1.2. No header of a JDK is needed to compile them.
 *
 * A native program that calls Java includes it (fletllvm-jvm.h), and so does the bridge of a library that Java calls
 * (bindings/java.template). */
#ifndef FLETLLVM_JNI_H
#define FLETLLVM_JNI_H

#include <stdint.h>

typedef union FletJavaValue {
    uint8_t z;
    int8_t b;
    uint16_t c;
    int16_t s;
    int32_t i;
    int64_t j;
    float f;
    double d;
    void *l;
} FletJavaValue;

/* JNIEnv * and JavaVM *: the address of a table of functions. */
typedef void *const **FletJavaEnv;
typedef void *const **FletJavaMachine;

typedef struct FletJavaNative {
    char *name;
    char *signature;
    void *function;
} FletJavaNative;

/* Each function used, and its place in the table (JNI specification, chapter 4). */
#define FLET_JNI_FUNCTIONS(F) \
    F(DefineClass, 5, void *, const char *, void *, const int8_t *, int32_t) \
    F(FindClass, 6, void *, const char *) \
    F(Throw, 13, int32_t, void *) \
    F(ThrowNew, 14, int32_t, void *, const char *) \
    F(ExceptionOccurred, 15, void *) \
    F(ExceptionClear, 17, void) \
    F(PushLocalFrame, 19, int32_t, int32_t) \
    F(PopLocalFrame, 20, void *, void *) \
    F(NewGlobalRef, 21, void *, void *) \
    F(DeleteGlobalRef, 22, void, void *) \
    F(DeleteLocalRef, 23, void, void *) \
    F(IsSameObject, 24, uint8_t, void *, void *) \
    F(NewLocalRef, 25, void *, void *) \
    F(NewObjectA, 30, void *, void *, void *, const FletJavaValue *) \
    F(IsInstanceOf, 32, uint8_t, void *, void *) \
    F(GetMethodID, 33, void *, void *, const char *, const char *) \
    F(CallObjectMethodA, 36, void *, void *, void *, const FletJavaValue *) \
    F(CallBooleanMethodA, 39, uint8_t, void *, void *, const FletJavaValue *) \
    F(CallByteMethodA, 42, int8_t, void *, void *, const FletJavaValue *) \
    F(CallCharMethodA, 45, uint16_t, void *, void *, const FletJavaValue *) \
    F(CallShortMethodA, 48, int16_t, void *, void *, const FletJavaValue *) \
    F(CallIntMethodA, 51, int32_t, void *, void *, const FletJavaValue *) \
    F(CallLongMethodA, 54, int64_t, void *, void *, const FletJavaValue *) \
    F(CallFloatMethodA, 57, float, void *, void *, const FletJavaValue *) \
    F(CallDoubleMethodA, 60, double, void *, void *, const FletJavaValue *) \
    F(CallVoidMethodA, 63, void, void *, void *, const FletJavaValue *) \
    F(GetFieldID, 94, void *, void *, const char *, const char *) \
    F(GetObjectField, 95, void *, void *, void *) \
    F(GetBooleanField, 96, uint8_t, void *, void *) \
    F(GetByteField, 97, int8_t, void *, void *) \
    F(GetCharField, 98, uint16_t, void *, void *) \
    F(GetShortField, 99, int16_t, void *, void *) \
    F(GetIntField, 100, int32_t, void *, void *) \
    F(GetLongField, 101, int64_t, void *, void *) \
    F(GetFloatField, 102, float, void *, void *) \
    F(GetDoubleField, 103, double, void *, void *) \
    F(SetObjectField, 104, void, void *, void *, void *) \
    F(SetBooleanField, 105, void, void *, void *, uint8_t) \
    F(SetByteField, 106, void, void *, void *, int8_t) \
    F(SetCharField, 107, void, void *, void *, uint16_t) \
    F(SetShortField, 108, void, void *, void *, int16_t) \
    F(SetIntField, 109, void, void *, void *, int32_t) \
    F(SetLongField, 110, void, void *, void *, int64_t) \
    F(SetFloatField, 111, void, void *, void *, float) \
    F(SetDoubleField, 112, void, void *, void *, double) \
    F(GetStaticMethodID, 113, void *, void *, const char *, const char *) \
    F(CallStaticObjectMethodA, 116, void *, void *, void *, const FletJavaValue *) \
    F(CallStaticBooleanMethodA, 119, uint8_t, void *, void *, const FletJavaValue *) \
    F(CallStaticByteMethodA, 122, int8_t, void *, void *, const FletJavaValue *) \
    F(CallStaticCharMethodA, 125, uint16_t, void *, void *, const FletJavaValue *) \
    F(CallStaticShortMethodA, 128, int16_t, void *, void *, const FletJavaValue *) \
    F(CallStaticIntMethodA, 131, int32_t, void *, void *, const FletJavaValue *) \
    F(CallStaticLongMethodA, 134, int64_t, void *, void *, const FletJavaValue *) \
    F(CallStaticFloatMethodA, 137, float, void *, void *, const FletJavaValue *) \
    F(CallStaticDoubleMethodA, 140, double, void *, void *, const FletJavaValue *) \
    F(CallStaticVoidMethodA, 143, void, void *, void *, const FletJavaValue *) \
    F(GetStaticFieldID, 144, void *, void *, const char *, const char *) \
    F(GetStaticObjectField, 145, void *, void *, void *) \
    F(GetStaticBooleanField, 146, uint8_t, void *, void *) \
    F(GetStaticByteField, 147, int8_t, void *, void *) \
    F(GetStaticCharField, 148, uint16_t, void *, void *) \
    F(GetStaticShortField, 149, int16_t, void *, void *) \
    F(GetStaticIntField, 150, int32_t, void *, void *) \
    F(GetStaticLongField, 151, int64_t, void *, void *) \
    F(GetStaticFloatField, 152, float, void *, void *) \
    F(GetStaticDoubleField, 153, double, void *, void *) \
    F(SetStaticObjectField, 154, void, void *, void *, void *) \
    F(SetStaticBooleanField, 155, void, void *, void *, uint8_t) \
    F(SetStaticByteField, 156, void, void *, void *, int8_t) \
    F(SetStaticCharField, 157, void, void *, void *, uint16_t) \
    F(SetStaticShortField, 158, void, void *, void *, int16_t) \
    F(SetStaticIntField, 159, void, void *, void *, int32_t) \
    F(SetStaticLongField, 160, void, void *, void *, int64_t) \
    F(SetStaticFloatField, 161, void, void *, void *, float) \
    F(SetStaticDoubleField, 162, void, void *, void *, double) \
    F(NewString, 163, void *, const uint16_t *, int32_t) \
    F(GetStringLength, 164, int32_t, void *) \
    F(NewStringUTF, 167, void *, const char *) \
    F(GetArrayLength, 171, int32_t, void *) \
    F(NewObjectArray, 172, void *, int32_t, void *, void *) \
    F(GetObjectArrayElement, 173, void *, void *, int32_t) \
    F(SetObjectArrayElement, 174, void, void *, int32_t, void *) \
    F(NewBooleanArray, 175, void *, int32_t) \
    F(NewByteArray, 176, void *, int32_t) \
    F(NewCharArray, 177, void *, int32_t) \
    F(NewShortArray, 178, void *, int32_t) \
    F(NewIntArray, 179, void *, int32_t) \
    F(NewLongArray, 180, void *, int32_t) \
    F(NewFloatArray, 181, void *, int32_t) \
    F(NewDoubleArray, 182, void *, int32_t) \
    F(GetBooleanArrayRegion, 199, void, void *, int32_t, int32_t, void *) \
    F(GetByteArrayRegion, 200, void, void *, int32_t, int32_t, void *) \
    F(GetCharArrayRegion, 201, void, void *, int32_t, int32_t, void *) \
    F(GetShortArrayRegion, 202, void, void *, int32_t, int32_t, void *) \
    F(GetIntArrayRegion, 203, void, void *, int32_t, int32_t, void *) \
    F(GetLongArrayRegion, 204, void, void *, int32_t, int32_t, void *) \
    F(GetFloatArrayRegion, 205, void, void *, int32_t, int32_t, void *) \
    F(GetDoubleArrayRegion, 206, void, void *, int32_t, int32_t, void *) \
    F(SetBooleanArrayRegion, 207, void, void *, int32_t, int32_t, const void *) \
    F(SetByteArrayRegion, 208, void, void *, int32_t, int32_t, const void *) \
    F(SetCharArrayRegion, 209, void, void *, int32_t, int32_t, const void *) \
    F(SetShortArrayRegion, 210, void, void *, int32_t, int32_t, const void *) \
    F(SetIntArrayRegion, 211, void, void *, int32_t, int32_t, const void *) \
    F(SetLongArrayRegion, 212, void, void *, int32_t, int32_t, const void *) \
    F(SetFloatArrayRegion, 213, void, void *, int32_t, int32_t, const void *) \
    F(SetDoubleArrayRegion, 214, void, void *, int32_t, int32_t, const void *) \
    F(RegisterNatives, 215, int32_t, void *, const FletJavaNative *, int32_t) \
    F(GetJavaVM, 219, int32_t, FletJavaMachine *) \
    F(GetStringRegion, 220, void, void *, int32_t, int32_t, uint16_t *) \
    F(NewWeakGlobalRef, 226, void *, void *) \
    F(ExceptionCheck, 228, uint8_t) \
    F(NewDirectByteBuffer, 229, void *, const void *, int64_t)

#define FLET_JNI_TYPE(NAME, PLACE, RESULT, ...) \
    typedef RESULT (*FletJni##NAME)(FletJavaEnv, ##__VA_ARGS__); \
    enum { FletJniPlace##NAME = PLACE };
FLET_JNI_FUNCTIONS(FLET_JNI_TYPE)
#undef FLET_JNI_TYPE

/* A call of JNI, with the environment in `env`. */
#define JNI(NAME, ...) ((FletJni##NAME)(*env)[FletJniPlace##NAME])(env, ##__VA_ARGS__)

#endif /* FLETLLVM_JNI_H */
