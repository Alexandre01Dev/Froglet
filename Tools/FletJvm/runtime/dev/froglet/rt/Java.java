package dev.froglet.rt;

import dev.froglet.FrogletException;
import java.lang.reflect.Array;
import java.lang.reflect.Constructor;
import java.lang.reflect.InvocationHandler;
import java.lang.reflect.InvocationTargetException;
import java.lang.reflect.Method;
import java.lang.reflect.Modifier;
import java.lang.reflect.Proxy;
import java.util.ArrayList;
import java.util.Arrays;
import java.util.Collection;
import java.util.LinkedHashMap;
import java.util.LinkedHashSet;
import java.util.List;
import java.util.Map;
import java.util.Optional;
import java.util.OptionalDouble;
import java.util.OptionalInt;
import java.util.OptionalLong;
import java.util.Set;
import java.util.concurrent.ConcurrentHashMap;

/**
 * What crosses between a program and the Java classes it imports, for what is no number and no String: those the program's
 * classes pass themselves. A shape says what a value is on the Java side:
 *
 * <pre>
 * J I s b D F Z S   Long, Integer, Short, Byte, Double, Float, Boolean, String     c  Character: a text of one character
 * Q  CharSequence   X  any object      ?e  e or null       *e  an array, empty for null
 * [e (e {kv         a List, a Set, a Map       aJ aI aD ...  an array of a primitive type      ]name;e  an array of a class
 * oe pI pJ pD       an Optional, an OptionalInt, an OptionalLong, an OptionalDouble
 * Hname;            a record, an enum or an object of the Java class or interface
 * Wc:l;e            the same as e, an object of the generic class c: the letter of the box of each of its types, i j s b f d c z, or -;
 *                   {@code W*;e}, one of the class and the types of the object that the method is called on
 * Pnc;X             any object, of the type n of that object, of the class c: a number goes in the box that this type is
 * Gname;ne..r       a function of n parameters, as the interface; r is V when it gives nothing
 * </pre>
 */
public final class Java {
    /** The program's class for the objects of a Java class, or for those of an interface whose own class it does not know. */
    private static final Map<String, Class<?>> CLASSES = new ConcurrentHashMap<>();
    private static final Set<Class<?>> HOLDERS = ConcurrentHashMap.newKeySet();
    /** The values of an enum of the program, in the order of the constants of the Java one. */
    private static final Map<String, Object[]> ENUMS = new ConcurrentHashMap<>();
    private static final Map<Class<?>, String> ENUM_NAMES = new ConcurrentHashMap<>();
    private static final Map<String, Form> RECORDS = new ConcurrentHashMap<>();
    private static final Map<Class<?>, Form> MADE_RECORDS = new ConcurrentHashMap<>();

    /** A Java record and the program's own: how each is made, and the shape of each field. */
    private static final class Form {
        final Class<?> java;
        final Method[] getters;
        final String[] shapes;
        final Constructor<?> maker;
        final Method made;

        Form(Class<?> java, Class<?> made, String[] names, String[] shapes) throws ReflectiveOperationException {
            this.java = java;
            this.shapes = shapes;
            getters = new Method[names.length];
            Class<?>[] types = new Class<?>[names.length];
            for (int k = 0; k < names.length; k++) {
                getters[k] = java.getMethod(names[k]);
                getters[k].setAccessible(true);
                types[k] = getters[k].getReturnType();
            }
            maker = java.getDeclaredConstructor(types);
            maker.setAccessible(true);
            Method found = null;
            for (Method method : made.getMethods()) {
                if (method.getName().equals("$of")) {
                    found = method;
                }
            }
            this.made = found;
        }
    }

    private Java() {
    }

    // What the program declares, before its own code runs.

    public static void classOf(String name, Class<?> made) {
        CLASSES.put(name, made);
        HOLDERS.add(made);
    }

    public static void enumOf(String name, Object[] values) {
        ENUMS.put(name, values);
        if (values.length > 0) {
            ENUM_NAMES.put(values[0].getClass(), name);
        }
    }

    /** {@code fields}: the name of each and its shape, one a line. */
    public static void recordOf(String name, Class<?> made, String fields) {
        String[] lines = fields.isEmpty() ? new String[0] : fields.split("\n");
        String[] names = new String[lines.length];
        String[] shapes = new String[lines.length];
        for (int k = 0; k < lines.length; k++) {
            int space = lines[k].indexOf(' ');
            names[k] = lines[k].substring(0, space);
            shapes[k] = lines[k].substring(space + 1);
        }
        try {
            Form form = new Form(named(name), made, names, shapes);
            RECORDS.put(name, form);
            MADE_RECORDS.put(made, form);
        } catch (ReflectiveOperationException changed) {
            throw Rt.fail("FLET3103", "The Java record '" + name.replace('$', '.') + "' is not the one the program was compiled with: "
                + changed.getMessage());
        }
    }

    private static Class<?> named(String name) throws ClassNotFoundException {
        return Class.forName(name, true, Java.class.getClassLoader());
    }

    private static Class<?> known(String name) {
        try {
            return named(name);
        } catch (ClassNotFoundException missing) {
            throw Rt.fail("FLET3103", "The Java class '" + name.replace('$', '.') + "' is not in the program.");
        }
    }

    private static FrogletException wrong(String function, String what) {
        return Rt.fail("FLET2005", "'" + function + "' " + what);
    }

    // Numbers, from the code of the program.

    public static int toInt(long value, String function) {
        if (value != (int) value) {
            throw ranged(value, "Int32", function);
        }
        return (int) value;
    }

    public static short toShort(long value, String function) {
        if (value != (short) value) {
            throw ranged(value, "Int16", function);
        }
        return (short) value;
    }

    public static byte toByte(long value, String function) {
        if (value != (byte) value) {
            throw ranged(value, "Int8", function);
        }
        return (byte) value;
    }

    /** An Int that the program knows only when it runs. */
    public static int toInt(Object value, String function) {
        return toInt(whole(value, "Int32", function), function);
    }

    public static short toShort(Object value, String function) {
        return toShort(whole(value, "Int16", function), function);
    }

    public static byte toByte(Object value, String function) {
        return toByte(whole(value, "Int8", function), function);
    }

    private static long whole(Object value, String type, String function) {
        if (value instanceof Long) {
            return (Long) value;
        }
        throw wrong(function, "expects '" + type + "', but received '" + Rt.typeName(value) + "'.");
    }

    public static char toChar(Object value, String function) {
        String text = value instanceof String ? (String) value : "";
        if (text.length() == 2 && text.codePointCount(0, 2) == 1) {
            throw wrong(function, "takes a char, and was given a character that Java writes with two of them.");
        }
        if (text.length() != 1) {
            throw wrong(function, "takes a char, a text of one character.");
        }
        return text.charAt(0);
    }

    private static FrogletException ranged(long value, String type, String function) {
        return wrong(function, "expects '" + type + "', but received " + value + ", outside its range.");
    }

    // Objects.

    /** Whether some object of the program knows the types of what it holds; and what the one a method is called on now knows. */
    private static volatile boolean hasNotes;
    private static final ThreadLocal<String> NOTE = new ThreadLocal<>();

    /** The Java object that a method is called on. */
    public static Object held(Object value, String function) {
        if (hasNotes) {
            NOTE.set(value instanceof FObject ? ((FObject) value).$note : null);
        }
        return heldIn(value, function);
    }

    /** The Java object that an instance of the program holds. */
    private static Object heldIn(Object value, String function) {
        if (value instanceof FObject) {
            for (Class<?> made = value.getClass(); made != null; made = made.getSuperclass()) {
                if (HOLDERS.contains(made)) {
                    Object held = ((FObject) value).$field(0);
                    if (held != null) {
                        return held;
                    }
                    throw Rt.fail("FLET3107", "'" + function + "' was given a '" + Rt.typeName(value)
                        + "' that holds nothing: it was disposed, or never filled.");
                }
            }
        }
        if (value instanceof FRecord || value instanceof FEnum) {
            return toJava(value, "X", function);
        }
        throw Rt.fail("FLET3107", "'" + function + "' expects an object that Java made, and was given a '" + Rt.typeName(value)
            + "' that holds none: it was disposed, or its class is the program's own.");
    }

    /** {@code dispose()}: the object is let go. */
    public static void dispose(Object value) {
        ((FObject) value).$setField(0, null);
    }

    /** {@code dispose()} of an object that Java closes. */
    public static void close(Object value) {
        Object held = ((FObject) value).$field(0);
        ((FObject) value).$setField(0, null);
        if (held instanceof AutoCloseable) {
            try {
                ((AutoCloseable) held).close();
            } catch (Exception wrong) {
                throw sneaked(wrong);
            }
        }
    }

    /** Throws a checked exception as it is: the program's catch, or its end, names its class. */
    @SuppressWarnings("unchecked")
    private static <T extends Throwable> RuntimeException sneaked(Throwable thrown) throws T {
        throw (T) thrown;
    }

    /** An instance of the program that holds {@code object}: of the class nearest to its own that the program has. */
    private static Object holding(Object object, String wanted, String function) {
        Class<?> made = null;
        for (Class<?> java = object.getClass(); java != null && made == null; java = java.getSuperclass()) {
            made = CLASSES.get(java.getName());
        }
        if (made == null && wanted != null) {
            made = CLASSES.get(wanted);
        }
        if (made == null) {
            return object;
        }
        try {
            Constructor<?> maker = made.getConstructor(Void.class);
            FObject holder = (FObject) maker.newInstance((Object) null);
            holder.$setField(0, object);
            return holder;
        } catch (ReflectiveOperationException broken) {
            throw new IllegalStateException(broken);
        }
    }

    // From the program to Java.

    public static Object toJava(Object value, String shape, String function) {
        return toJava(value, shape, 0, function);
    }

    private static Object toJava(Object value, String shape, int at, String function) {
        char kind = shape.charAt(at);
        if (kind == '?' || (value == null && (kind == 'X' || kind == 'P'))) {
            return value == null ? null : toJava(value, shape, at + 1, function);
        }
        if (kind == 'P') {
            int end = shape.indexOf(';', at);
            String note = hasNotes ? NOTE.get() : null;
            String owner = shape.substring(at + 2, end) + ":";
            int place = owner.length() + shape.charAt(at + 1) - '0';
            char box = note != null && note.startsWith(owner) && place < note.length() ? note.charAt(place) : '-';
            return box == '-' ? toJava(value, shape, end + 1, function) : boxed(value, box, function);
        }
        if (kind == '*') {
            return toJava(value == null ? new FList() : value, shape, at + 1, function);
        }
        if (value == null) {
            if (kind == 'o') {
                return Optional.empty();
            }
            throw wrong(function, "was given null where Java's declaration allows none.");
        }
        switch (kind) {
            case 'I':
                return toInt(Rt.toInt(value), function);
            case 's':
                return toShort(Rt.toInt(value), function);
            case 'b':
                return toByte(Rt.toInt(value), function);
            case 'F':
                return (float) Rt.toFloat(value);
            case 'D':
                return Rt.toFloat(value);
            case 'c':
                return toChar(value, function);
            case 'o':
                return Optional.of(toJava(value, shape, at + 1, function));
            case 'X':
                return anyToJava(value, function);
            case '[': {
                List<Object> list = new ArrayList<>();
                for (Object item : items(value)) {
                    list.add(toJava(item, shape, at + 1, function));
                }
                return list;
            }
            case '(': {
                Set<Object> set = new LinkedHashSet<>();
                for (Object item : items(value)) {
                    set.add(toJava(item, shape, at + 1, function));
                }
                return set;
            }
            case '{': {
                Map<Object, Object> map = new LinkedHashMap<>();
                int second = after(shape, at + 1);
                Keyed given = (Keyed) value;
                for (int k = 0; k < given.count(); k++) {
                    map.put(toJava(given.walk(k), shape, at + 1, function), toJava(given.valueAt(k), shape, second, function));
                }
                return map;
            }
            case 'a':
                return shape.charAt(at + 1) == 'C' ? ((String) value).toCharArray() : primitives(value, shape.charAt(at + 1), function);
            case ']': {
                Object[] items = items(value);
                Object array = Array.newInstance(known(shape.substring(at + 1, shape.indexOf(';', at))), items.length);
                for (int k = 0; k < items.length; k++) {
                    Array.set(array, k, toJava(items[k], shape, shape.indexOf(';', at) + 1, function));
                }
                return array;
            }
            case 'H': {
                Object given = value instanceof FObject ? heldIn(value, function) : anyToJava(value, function);
                Class<?> wanted = known(shape.substring(at + 1, shape.indexOf(';', at)));
                if (!wanted.isInstance(given)) {
                    throw wrong(function, "expects a `" + wanted.getName() + "`, and was given a '" + Rt.typeName(value) + "'.");
                }
                return given;
            }
            case 'G':
                return function((Fn) value, shape, at, function);
            default:
                return value;
        }
    }

    /** A value in the box that a type of a generic class is. */
    private static Object boxed(Object value, char box, String function) {
        switch (box) {
            case 'i':
                return toInt(value, function);
            case 'j':
                return whole(value, "Int64", function);
            case 's':
                return toShort(value, function);
            case 'b':
                return toByte(value, function);
            case 'c':
                return toChar(value, function);
            case 'f':
            case 'd':
                if (!(value instanceof Double || value instanceof Long)) {
                    throw wrong(function, "expects 'Float', but received '" + Rt.typeName(value) + "'.");
                }
                return box == 'f' ? (Object) (float) Rt.toFloat(value) : (Object) Rt.toFloat(value);
            default:
                if (!(value instanceof Boolean)) {
                    throw wrong(function, "expects 'Bool', but received '" + Rt.typeName(value) + "'.");
                }
                return value;
        }
    }

    private static Object[] items(Object value) {
        Walked walked = (Walked) value;
        Object[] items = new Object[walked.count()];
        for (int k = 0; k < items.length; k++) {
            items[k] = walked.walk(k);
        }
        return items;
    }

    private static Object primitives(Object value, char type, String function) {
        Object[] items = items(value);
        Class<?> element = type == 'I' ? int.class : type == 'J' ? long.class : type == 'D' ? double.class : type == 'F' ? float.class
            : type == 'Z' ? boolean.class : type == 'S' ? short.class : byte.class;
        Object array = Array.newInstance(element, items.length);
        for (int k = 0; k < items.length; k++) {
            switch (type) {
                case 'I':
                    Array.setInt(array, k, toInt(Rt.toInt(items[k]), function));
                    break;
                case 'J':
                    Array.setLong(array, k, Rt.toInt(items[k]));
                    break;
                case 'S':
                    Array.setShort(array, k, toShort(Rt.toInt(items[k]), function));
                    break;
                case 'B':
                    // A byte of the program goes from 0 to 255, and Java's own from -128 to 127.
                    if (Rt.toInt(items[k]) < -128 || Rt.toInt(items[k]) > 255) {
                        throw wrong(function, "takes bytes, from 0 to 255 or as Java counts them from -128, and was given " + items[k] + ".");
                    }
                    Array.setByte(array, k, (byte) Rt.toInt(items[k]));
                    break;
                case 'F':
                    Array.setFloat(array, k, (float) Rt.toFloat(items[k]));
                    break;
                case 'Z':
                    Array.setBoolean(array, k, Rt.toBool(items[k]));
                    break;
                default:
                    Array.setDouble(array, k, Rt.toFloat(items[k]));
            }
        }
        return array;
    }

    private static Object anyToJava(Object value, String function) {
        if (value instanceof Long && (Long) value == (int) (long) (Long) value) {
            // As a number written in Java: an Integer, or a Long when it is too large for one.
            return (int) (long) (Long) value;
        }
        if (value instanceof FEnum && ENUM_NAMES.containsKey(value.getClass())) {
            return known(ENUM_NAMES.get(value.getClass())).getEnumConstants()[((FEnum) value).$tag];
        }
        if (value instanceof FRecord && MADE_RECORDS.containsKey(value.getClass())) {
            Form form = MADE_RECORDS.get(value.getClass());
            Object[] parts = new Object[form.shapes.length];
            for (int k = 0; k < parts.length; k++) {
                parts[k] = toJava(((FRecord) value).$field(k), form.shapes[k], function);
            }
            return called(form.maker, null, parts);
        }
        if (value instanceof FList || value instanceof FVector) {
            return toJava(value, "[X", function);
        }
        if (value instanceof FSet) {
            return toJava(value, "(X", function);
        }
        if (value instanceof FMap || value instanceof FDict) {
            return toJava(value, "{XX", function);
        }
        if (value instanceof FObject) {
            return heldIn(value, function);
        }
        if (value instanceof Value) {
            throw wrong(function, "was given a '" + Rt.typeName(value)
                + "', which Java does not know: numbers, texts, Bool, lists, sets, maps and the types of its own modules cross.");
        }
        return value;
    }

    /** What the method did to a list or an array it was given is done to the program's list. */
    public static void changed(Object value, Object java, String shape, String function) {
        if (!(value instanceof FList) || java == null) {
            return;
        }
        FList list = (FList) value;
        Object[] now = items(toProgram(java, shape, function));
        boolean isSame = now.length == list.count();
        for (int k = 0; isSame && k < now.length; k++) {
            isSame = now[k] instanceof FObject || Rt.equal(now[k], list.walk(k));
        }
        if (!isSame) {
            list.clear();
            for (Object item : now) {
                list.add(item);
            }
        }
    }

    // From Java to the program.

    public static Object toProgram(Object value, String shape, String function) {
        if (value == null && shape.charAt(0) != '?' && shape.charAt(0) != 'X') {
            throw Rt.fail("FLET3111", "'" + function + "' gave null, which its declaration does not say: write @Nullable before the type, "
                + "or give an Optional.");
        }
        return toProgram(value, shape, 0, function);
    }

    private static Object part(Object value, String shape, int at, String function) {
        if (value == null && shape.charAt(at) != '?' && shape.charAt(at) != 'X') {
            throw Rt.fail("FLET3111", "'" + function + "' gave null among several values, which its declaration does not say: write @Nullable "
                + "before the type of the elements.");
        }
        return toProgram(value, shape, at, function);
    }

    private static Object toProgram(Object value, String shape, int at, String function) {
        char kind = shape.charAt(at);
        if (value == null) {
            return null;
        }
        switch (kind) {
            case '?':
                return toProgram(value, shape, at + 1, function);
            case 'W': {
                int end = shape.indexOf(';', at);
                Object made = toProgram(value, shape, end + 1, function);
                if (made instanceof FObject) {
                    ((FObject) made).$note = shape.charAt(at + 1) == '*' ? (hasNotes ? NOTE.get() : null) : shape.substring(at + 1, end);
                    hasNotes = true;
                }
                return made;
            }
            case 'P':
                return toProgram(value, shape, shape.indexOf(';', at) + 1, function);
            case 'o':
                return ((Optional<?>) value).isPresent() ? toProgram(((Optional<?>) value).get(), shape, at + 1, function) : null;
            case 'p':
                return value instanceof OptionalInt ? (((OptionalInt) value).isPresent() ? (Object) (long) ((OptionalInt) value).getAsInt() : null)
                    : value instanceof OptionalLong ? (((OptionalLong) value).isPresent() ? (Object) ((OptionalLong) value).getAsLong() : null)
                    : ((OptionalDouble) value).isPresent() ? (Object) ((OptionalDouble) value).getAsDouble() : null;
            case '[':
            case '(': {
                List<Object> items = new ArrayList<>();
                for (Object item : (Iterable<?>) value) {
                    items.add(part(item, shape, at + 1, function));
                }
                return kind == '[' ? new FList(items.toArray()) : set(items);
            }
            case '{': {
                FMap map = new FMap();
                int second = after(shape, at + 1);
                for (Map.Entry<?, ?> entry : ((Map<?, ?>) value).entrySet()) {
                    map.set(part(entry.getKey(), shape, at + 1, function), part(entry.getValue(), shape, second, function));
                }
                return map;
            }
            case 'a': {
                if (value instanceof char[]) {
                    return new String((char[]) value);
                }
                Object[] items = new Object[Array.getLength(value)];
                for (int k = 0; k < items.length; k++) {
                    Object item = Array.get(value, k);
                    items[k] = item instanceof Byte ? (Object) (long) ((Byte) item & 0xFF) : scalar(item);
                }
                return new FList(items);
            }
            case ']': {
                Object[] items = new Object[Array.getLength(value)];
                for (int k = 0; k < items.length; k++) {
                    items[k] = part(Array.get(value, k), shape, shape.indexOf(';', at) + 1, function);
                }
                return new FList(items);
            }
            case 'H':
                return object(value, shape.substring(at + 1, shape.indexOf(';', at)), function);
            case 'G':
                return new Given(value, shape, at, function);
            case 'X':
                return anyToProgram(value, function);
            default:
                return scalar(value);
        }
    }

    private static FSet set(List<Object> items) {
        FSet set = new FSet();
        for (Object item : items) {
            set.add(item);
        }
        return set;
    }

    private static Object scalar(Object value) {
        return value instanceof Integer || value instanceof Short || value instanceof Byte ? (Object) ((Number) value).longValue()
            : value instanceof Float ? (Object) (double) (Float) value
            : value instanceof Character || value instanceof CharSequence ? value.toString() : value;
    }

    private static Object object(Object value, String wanted, String function) {
        Class<?> java = value instanceof Enum ? ((Enum<?>) value).getDeclaringClass() : value.getClass();
        Object[] constants = value instanceof Enum ? ENUMS.get(java.getName()) : null;
        if (constants != null) {
            return constants[((Enum<?>) value).ordinal()];
        }
        Form form = RECORDS.get(java.getName());
        if (form != null) {
            Object[] parts = new Object[form.shapes.length];
            for (int k = 0; k < parts.length; k++) {
                parts[k] = toProgram(called(form.getters[k], value), form.shapes[k], function);
            }
            return called(form.made, null, parts);
        }
        return holding(value, wanted, function);
    }

    private static Object anyToProgram(Object value, String function) {
        if (value instanceof List || (value instanceof Collection && !(value instanceof Set))) {
            return toProgram(value, "[X", 0, function);
        }
        if (value instanceof Set) {
            return toProgram(value, "(X", 0, function);
        }
        if (value instanceof Map) {
            return toProgram(value, "{XX", 0, function);
        }
        if (value instanceof Number || value instanceof Character || value instanceof String || value instanceof Boolean) {
            return scalar(value);
        }
        if (value instanceof Object[]) {
            return toProgram(Arrays.asList((Object[]) value), "[X", 0, function);
        }
        return value.getClass().isArray() ? toProgram(value, "aX", 0, function) : object(value, null, function);
    }

    private static Object called(Object member, Object receiver, Object... arguments) {
        try {
            return member instanceof Constructor ? ((Constructor<?>) member).newInstance(arguments) : ((Method) member).invoke(receiver, arguments);
        } catch (InvocationTargetException thrown) {
            throw sneaked(thrown.getCause());
        } catch (ReflectiveOperationException broken) {
            throw new IllegalStateException(broken);
        }
    }

    // Functions.

    /** The function of the program as an object of the Java interface that the shape names. */
    private static Object function(final Fn function, final String shape, final int at, final String shown) {
        Class<?> type = known(shape.substring(at + 1, shape.indexOf(';', at)));
        return Proxy.newProxyInstance(type.getClassLoader() == null ? Java.class.getClassLoader() : type.getClassLoader(),
            new Class<?>[] {type}, new Lent(function, shape, shape.indexOf(';', at) + 1, shown));
    }

    private static final class Lent implements InvocationHandler {
        private final Fn function;
        private final String shape;
        private final int at;
        private final String shown;
        private final Thread giver = Thread.currentThread();

        Lent(Fn function, String shape, int at, String shown) {
            this.function = function;
            this.shape = shape;
            this.at = at;
            this.shown = shown;
        }

        @Override
        public Object invoke(Object proxy, Method method, Object[] arguments) throws Throwable {
            if (method.getDeclaringClass() == Object.class) {
                switch (method.getName()) {
                    case "equals":
                        return arguments[0] != null && Proxy.isProxyClass(arguments[0].getClass())
                            && Proxy.getInvocationHandler(arguments[0]) instanceof Lent
                            && ((Lent) Proxy.getInvocationHandler(arguments[0])).function == function;
                    case "hashCode":
                        return System.identityHashCode(function);
                    default:
                        return "a function of the program";
                }
            }
            if (!Modifier.isAbstract(method.getModifiers())) {
                return defaultOf(proxy, method, arguments);
            }
            if (Thread.currentThread() != giver) {
                throw Rt.fail("FLET3108", "Java called a function of the program from the thread '" + Thread.currentThread().getName()
                    + "': it can be called only on the thread that gave it.");
            }
            int count = shape.charAt(at) - '0';
            Object[] given = new Object[count];
            int next = at + 1;
            for (int k = 0; k < count; k++) {
                given[k] = toProgram(arguments[k], shape, next, shown);
                next = after(shape, next);
            }
            String note = NOTE.get();
            Object answer = function.callAll(given);
            NOTE.set(note);
            return shape.charAt(next) == 'V' ? null : toJava(answer, shape, next, shown);
        }

        /** A method the interface has written: Java 16 calls it for a proxy; before, only a lookup inside the interface does. */
        private static Object defaultOf(Object proxy, Method method, Object[] arguments) throws Throwable {
            try {
                Method invoke = InvocationHandler.class.getMethod("invokeDefault", Object.class, Method.class, Object[].class);
                return invoke.invoke(null, proxy, method, arguments);
            } catch (NoSuchMethodException older) {
                Constructor<java.lang.invoke.MethodHandles.Lookup> inside =
                    java.lang.invoke.MethodHandles.Lookup.class.getDeclaredConstructor(Class.class);
                inside.setAccessible(true);
                return inside.newInstance(method.getDeclaringClass()).unreflectSpecial(method, method.getDeclaringClass()).bindTo(proxy)
                    .invokeWithArguments(arguments == null ? new Object[0] : arguments);
            } catch (InvocationTargetException thrown) {
                throw thrown.getCause();
            }
        }
    }

    /** A Java object with one method as a function of the program. */
    private static final class Given extends Fn {
        private final Object target;
        private final String shape;
        private final int at;
        private final String shown;
        private final Method method;

        Given(Object target, String shape, int from, String shown) {
            super(shape.charAt(shape.indexOf(';', from) + 1) - '0');
            this.target = target;
            this.shape = shape;
            this.at = shape.indexOf(';', from) + 1;
            this.shown = shown;
            Method found = null;
            for (Method one : known(shape.substring(from + 1, shape.indexOf(';', from))).getMethods()) {
                if (Modifier.isAbstract(one.getModifiers()) && one.getParameterCount() == parameters()) {
                    found = one;
                }
            }
            method = found;
        }

        @Override
        public Object callAll(Object[] arguments) {
            Object[] given = new Object[arguments.length];
            int next = at + 1;
            for (int k = 0; k < given.length; k++) {
                given[k] = toJava(arguments[k], shape, next, shown);
                next = after(shape, next);
            }
            Object answer = called(method, target, given);
            return shape.charAt(next) == 'V' ? null : toProgram(answer, shape.substring(next), shown);
        }

        @Override
        public Object call() {
            return callAll(new Object[0]);
        }

        @Override
        public Object call(Object a) {
            return callAll(new Object[] {a});
        }

        @Override
        public Object call(Object a, Object b) {
            return callAll(new Object[] {a, b});
        }

        @Override
        public Object call(Object a, Object b, Object c) {
            return callAll(new Object[] {a, b, c});
        }

        @Override
        public Object call(Object a, Object b, Object c, Object d) {
            return callAll(new Object[] {a, b, c, d});
        }
    }

    /** Where the shape that starts at {@code at} ends. */
    private static int after(String shape, int at) {
        switch (shape.charAt(at)) {
            case '?':
            case '[':
            case '(':
            case 'o':
                return after(shape, at + 1);
            case '{':
                return after(shape, after(shape, at + 1));
            case 'a':
            case 'p':
                return at + 2;
            case ']':
                return after(shape, shape.indexOf(';', at) + 1);
            case 'H':
                return shape.indexOf(';', at) + 1;
            case 'P':
            case 'W':
                return after(shape, shape.indexOf(';', at) + 1);
            case 'G': {
                int next = shape.indexOf(';', at) + 1;
                int end = next + 1;
                for (int k = shape.charAt(next) - '0'; k >= 0; k--) {
                    end = after(shape, end);
                }
                return end;
            }
            default:
                return at + 1;
        }
    }
}
