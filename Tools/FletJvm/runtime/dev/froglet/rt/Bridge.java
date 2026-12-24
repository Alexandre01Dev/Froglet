package dev.froglet.rt;

import dev.froglet.Consumer3;
import dev.froglet.Consumer4;
import dev.froglet.FrogletException;
import dev.froglet.Function3;
import dev.froglet.Function4;
import java.util.ArrayList;
import java.util.LinkedHashMap;
import java.util.LinkedHashSet;
import java.util.List;
import java.util.Map;
import java.util.Set;
import java.util.function.BiConsumer;
import java.util.function.BiFunction;
import java.util.function.BiPredicate;
import java.util.function.Consumer;
import java.util.function.Function;
import java.util.function.Predicate;
import java.util.function.Supplier;

/**
 * What crosses between Java and the classes of a Froglet library, which call it. A shape says what a value is on the Java side:
 * {@code J} Long, {@code D} Double, {@code Z} Boolean, {@code S} String, {@code I} Integer, {@code F} Float, {@code Nname;} a
 * Long that the Froglet type {@code name} holds, {@code Lname;} an instance of a class, {@code Ename;} a constant of a Java
 * enum ({@link Constant}), {@code B} a byte[], a List of UInt8 in the program, {@code [} a List of the shape that follows, {@code (} a Set, <code>{</code> a Map of the two that follow,
 * {@code f} a function: a digit, how many arguments it takes, their shapes, then what it gives, {@code V} for nothing; and
 * {@code ?} null or the shape that follows.
 */
public final class Bridge {
    private Bridge() {
    }

    /** What a Java method that promises a String gave the program. */
    public static Object given(Object value, String name) {
        if (value == null) {
            throw Rt.fail("FLET3105", "'" + name + "' returned null where it promises a String.");
        }
        return value;
    }

    /** Refuses null where the program takes none, before any of it runs. */
    public static void required(Object value, String name) {
        if (value == null) {
            throw new NullPointerException(name + " is null");
        }
    }

    /** A Java argument as the program holds it; {@code name} is the parameter's, for the message of a refusal. */
    public static Object in(Object value, String shape, String name) {
        return in(value, shape, 0, name);
    }

    private static Object in(Object value, String shape, int at, String name) {
        char kind = shape.charAt(at);
        if (kind == '?') {
            return value == null ? null : in(value, shape, at + 1, name);
        }
        if (value == null) {
            throw new NullPointerException(name + " holds a null");
        }
        switch (kind) {
            case 'I':
                return (long) (Integer) value;
            case 'F':
                return (double) (Float) value;
            case 'N':
                return Rt.check(value, shape.substring(at + 1, shape.indexOf(';', at)));
            case 'B': {
                byte[] bytes = (byte[]) value;
                Object[] items = new Object[bytes.length];
                for (int k = 0; k < items.length; k++) {
                    items[k] = (long) (bytes[k] & 255);
                }
                return new FList(items);
            }
            case '[': {
                FList list = new FList();
                for (Object item : (List<?>) value) {
                    list.add(in(item, shape, at + 1, name));
                }
                return list;
            }
            case '(': {
                FSet set = new FSet();
                for (Object item : (Set<?>) value) {
                    set.add(in(item, shape, at + 1, name));
                }
                return set;
            }
            case '{': {
                FMap map = new FMap();
                int second = after(shape, at + 1);
                for (Map.Entry<?, ?> entry : ((Map<?, ?>) value).entrySet()) {
                    map.set(in(entry.getKey(), shape, at + 1, name), in(entry.getValue(), shape, second, name));
                }
                return map;
            }
            case 'f':
                return new Called(value, shape, at, name);
            case 'E':
                return ((Constant) instance(value, shape, at)).$value();
            default:
                return instance(value, shape, at);
        }
    }

    /** {@code value} when it is what the shape says: a raw List can hold anything. */
    static Object instance(Object value, String shape, int at) {
        boolean is;
        String wanted;
        switch (shape.charAt(at)) {
            case 'J':
                is = value instanceof Long;
                wanted = "java.lang.Long";
                break;
            case 'D':
                is = value instanceof Double;
                wanted = "java.lang.Double";
                break;
            case 'Z':
                is = value instanceof Boolean;
                wanted = "java.lang.Boolean";
                break;
            case 'S':
                is = value instanceof String;
                wanted = "java.lang.String";
                break;
            default:
                wanted = shape.substring(at + 1, shape.indexOf(';', at)).replace('/', '.');
                is = isOf(value.getClass(), wanted);
        }
        if (!is) {
            throw new ClassCastException(value.getClass().getName() + " where a " + wanted + " is needed");
        }
        return value;
    }

    /** Whether the class {@code name} is {@code type}, or one that it extends or implements. */
    private static boolean isOf(Class<?> type, String name) {
        for (Class<?> one = type; one != null; one = one.getSuperclass()) {
            if (one.getName().equals(name)) {
                return true;
            }
            for (Class<?> face : one.getInterfaces()) {
                if (isOf(face, name)) {
                    return true;
                }
            }
        }
        return false;
    }

    /** Where the shape that starts at {@code at} ends. */
    static int after(String shape, int at) {
        switch (shape.charAt(at)) {
            case '?':
            case '[':
            case '(':
                return after(shape, at + 1);
            case '{':
                return after(shape, after(shape, at + 1));
            case 'f': {
                int end = at + 2;
                for (int k = shape.charAt(at + 1) - '0'; k >= 0; k--) {
                    end = after(shape, end);
                }
                return end;
            }
            case 'N':
            case 'L':
            case 'E':
            case 'T':
            case 'O':
                return shape.indexOf(';', at) + 1;
            default:
                return at + 1;
        }
    }

    /** A value of the program as Java code gets it: a collection is a copy. */
    public static Object out(Object value, String shape) {
        return out(value, shape, 0);
    }

    private static Object out(Object value, String shape, int at) {
        if (value == null) {
            return null;
        }
        switch (shape.charAt(at)) {
            case '?':
                return out(value, shape, at + 1);
            case 'I':
                return (int) Rt.toInt(value);
            case 'F':
                return (float) Rt.toFloat(value);
            case 'D':
                return Rt.toFloat(value);
            case 'E':
                return ((FEnum) value).$shown();
            case 'B': {
                Walked list = (Walked) value;
                byte[] bytes = new byte[list.count()];
                for (int k = 0; k < bytes.length; k++) {
                    bytes[k] = (byte) Rt.toInt(list.walk(k));
                }
                return bytes;
            }
            case '[': {
                Walked list = (Walked) value;
                List<Object> copy = new ArrayList<>(list.count());
                for (int k = 0; k < list.count(); k++) {
                    copy.add(out(list.walk(k), shape, at + 1));
                }
                return copy;
            }
            case '(': {
                Walked set = (Walked) value;
                Set<Object> copy = new LinkedHashSet<>();
                for (int k = 0; k < set.count(); k++) {
                    copy.add(out(set.walk(k), shape, at + 1));
                }
                return copy;
            }
            case '{': {
                FMap map = (FMap) value;
                Map<Object, Object> copy = new LinkedHashMap<>();
                int second = after(shape, at + 1);
                for (int k = 0; k < map.count(); k++) {
                    copy.put(out(map.walk(k), shape, at + 1), out(map.valueAt(k), shape, second));
                }
                return copy;
            }
            case 'f':
                return value instanceof Called && ((Called) value).isShaped(shape, at) ? ((Called) value).target
                    : given(new Made((Fn) value, shape, at));
            default:
                return value;
        }
    }

    /** A Java function as the program calls it. */
    private static final class Called extends Fn {
        final Object target;
        private final String shape;
        private final int at;
        private final String name;

        Called(Object target, String shape, int at, String name) {
            super(shape.charAt(at + 1) - '0');
            this.target = target;
            this.shape = shape;
            this.at = at;
            this.name = name;
        }

        boolean isShaped(String other, int from) {
            return other.substring(from, after(other, from)).equals(shape.substring(at, after(shape, at)));
        }

        @Override
        public Object call() {
            return run();
        }

        @Override
        public Object call(Object a) {
            return run(a);
        }

        @Override
        public Object call(Object a, Object b) {
            return run(a, b);
        }

        @Override
        public Object call(Object a, Object b, Object c) {
            return run(a, b, c);
        }

        @Override
        public Object call(Object a, Object b, Object c, Object d) {
            return run(a, b, c, d);
        }

        private Object run(Object... arguments) {
            int next = at + 2;
            for (int k = 0; k < arguments.length; k++) {
                arguments[k] = out(arguments[k], shape, next);
                next = after(shape, next);
            }
            char gives = shape.charAt(next);
            Object answer = invoke(target, arguments, gives);
            return gives == 'V' ? null : in(answer, shape, next, "the result of " + name);
        }
    }

    /** Calls a function of java.util.function's, or of ours, which one it is following from what it takes and {@code gives}. */
    @SuppressWarnings("unchecked")
    static Object invoke(Object target, Object[] arguments, char gives) {
        if (arguments.length == 0) {
            if (gives == 'V') {
                ((Runnable) target).run();
                return null;
            }
            return ((Supplier<Object>) target).get();
        }
        if (arguments.length == 1) {
            if (gives == 'V') {
                ((Consumer<Object>) target).accept(arguments[0]);
                return null;
            }
            return gives == 'Z' ? (Object) ((Predicate<Object>) target).test(arguments[0])
                : ((Function<Object, Object>) target).apply(arguments[0]);
        }
        if (arguments.length == 3) {
            if (gives == 'V') {
                ((Consumer3<Object, Object, Object>) target).accept(arguments[0], arguments[1], arguments[2]);
                return null;
            }
            return ((Function3<Object, Object, Object, Object>) target).apply(arguments[0], arguments[1], arguments[2]);
        }
        if (arguments.length == 4) {
            if (gives == 'V') {
                ((Consumer4<Object, Object, Object, Object>) target).accept(arguments[0], arguments[1], arguments[2], arguments[3]);
                return null;
            }
            return ((Function4<Object, Object, Object, Object, Object>) target).apply(arguments[0], arguments[1], arguments[2], arguments[3]);
        }
        if (gives == 'V') {
            ((BiConsumer<Object, Object>) target).accept(arguments[0], arguments[1]);
            return null;
        }
        return gives == 'Z' ? (Object) ((BiPredicate<Object, Object>) target).test(arguments[0], arguments[1])
            : ((BiFunction<Object, Object, Object>) target).apply(arguments[0], arguments[1]);
    }

    /** A function of the program as Java code calls it. */
    private static final class Made {
        final Fn function;
        private final String shape;
        private final int at;

        Made(Fn function, String shape, int at) {
            this.function = function;
            this.shape = shape;
            this.at = at;
        }

        Object run(Object... arguments) {
            int next = at + 2;
            for (int k = 0; k < arguments.length; k++) {
                arguments[k] = in(arguments[k], shape, next, "argument " + (k + 1));
                next = after(shape, next);
            }
            try {
                Object answer = function.callAll(arguments);
                return shape.charAt(next) == 'V' ? null : out(answer, shape, next);
            } catch (Throwable thrown) {
                throw failed(thrown);
            }
        }
    }

    private static Object given(final Made made) {
        int count = made.shape.charAt(made.at + 1) - '0';
        int next = made.at + 2;
        for (int k = 0; k < count; k++) {
            next = after(made.shape, next);
        }
        char gives = made.shape.charAt(next);
        if (count == 0) {
            return gives == 'V' ? (Object) (Runnable) () -> made.run() : (Supplier<Object>) () -> made.run();
        }
        if (count == 1) {
            return gives == 'V' ? (Object) (Consumer<Object>) a -> made.run(a)
                : gives == 'Z' ? (Object) (Predicate<Object>) a -> (Boolean) made.run(a) : (Function<Object, Object>) a -> made.run(a);
        }
        if (count == 3) {
            return gives == 'V' ? (Object) (Consumer3<Object, Object, Object>) (a, b, c) -> made.run(a, b, c)
                : (Function3<Object, Object, Object, Object>) (a, b, c) -> made.run(a, b, c);
        }
        if (count == 4) {
            return gives == 'V' ? (Object) (Consumer4<Object, Object, Object, Object>) (a, b, c, d) -> made.run(a, b, c, d)
                : (Function4<Object, Object, Object, Object, Object>) (a, b, c, d) -> made.run(a, b, c, d);
        }
        return gives == 'V' ? (Object) (BiConsumer<Object, Object>) (a, b) -> made.run(a, b)
            : gives == 'Z' ? (Object) (BiPredicate<Object, Object>) (a, b) -> (Boolean) made.run(a, b)
            : (BiFunction<Object, Object, Object>) (a, b) -> made.run(a, b);
    }

    /** What a Future gives, once this thread has run what it waits for. */
    public static Object await(Object future) {
        FFuture waited = FFuture.of(future);
        waited.detach();
        Loop.current().runUntil(waited);
        return result(waited.result());
    }

    /** What an Ok holds; an Err is thrown with its error's code. */
    public static Object result(Object result) {
        Result given = (Result) result;
        if (given.$tag == Result.OK) {
            return given.values[0];
        }
        throw Rt.thrown(given.values[0]);
    }

    /**
     * What leaves the library for {@code thrown}: a failure of the program is a {@link FrogletException}, and what Java code
     * called by the program threw goes on as it is.
     */
    public static RuntimeException failed(Throwable thrown) {
        RuntimeException failure = thrown instanceof RuntimeException && !Rt.isInProgram(thrown) ? (RuntimeException) thrown
            : Rt.failure(thrown);
        // The function that frog writes for each member is no step of anyone's program.
        List<StackTraceElement> calls = new ArrayList<>();
        for (StackTraceElement call : failure.getStackTrace()) {
            if (!call.getMethodName().startsWith("__flet_c_")) {
                calls.add(call);
            }
        }
        failure.setStackTrace(calls.toArray(new StackTraceElement[0]));
        return failure;
    }

    /** The failure of the library's top-level code, for each call that comes after it. */
    public static RuntimeException unstarted(Throwable cause) {
        FrogletException first = Rt.failure(cause);
        FrogletException again = new FrogletException(first.code(), first.getMessage());
        again.initCause(first);
        return again;
    }
}
