package dev.froglet.rt;

import dev.froglet.FrogletException;

/**
 * What the class files compiled from Froglet (Tools/FletJvm/Jvm/FullEmitter.flet) call where one JVM instruction is not
 * enough: checked arithmetic, operations on values whose type is only known when the program runs, equality, indexes,
 * iteration, failures. A value of the language is null, a Boolean, a Long, a Double, a String, or an instance of a
 * class of this package or of the program. The codes and messages are the virtual machine's (FROGLET_SPEC.md).
 */
public final class Rt {
    private Rt() {
    }

    // Failures.

    public static FrogletException fail(String code, String message) {
        return new FrogletException(code, message);
    }

    static FrogletException overflow() {
        return fail("FLET2003", "Integer arithmetic overflow.");
    }

    static FrogletException byZero() {
        return fail("FLET2002", "Division by zero.");
    }

    /** {@code Error(message)} and {@code Error(code, message)}. */
    public static FrogletException error(Object message) {
        if (!(message instanceof String)) {
            throw fail("FLET2005", "Error message must be a String.");
        }
        return fail("FLET4000", (String) message);
    }

    public static FrogletException error(Object code, Object message) {
        if (!(code instanceof String) || !(message instanceof String)) {
            throw fail("FLET2005", "Error code and message must be Strings.");
        }
        return fail((String) code, (String) message);
    }

    /** What {@code throw value} throws. */
    public static RuntimeException thrown(Object value) {
        if (value instanceof FrogletException) {
            return (FrogletException) value;
        }
        if (value instanceof FObject && ((FObject) value).isKindOf("Error")) {
            return new Thrown((FObject) value);
        }
        return fail("FLET4000", Text.str(value));
    }

    /**
     * The Error a catch block of the program gets for what was thrown: Java's own failures become one too. What the program
     * cannot go on from, its own stack that is full or a memory that is, goes past every catch.
     */
    public static Object caught(Throwable thrown) {
        if (thrown instanceof OutOfMemoryError || (thrown instanceof Error && isInProgram(thrown))) {
            throw (Error) thrown;
        }
        return thrown instanceof Thrown ? ((Thrown) thrown).value : failure(thrown);
    }

    /** {@code thrown} as a Froglet failure; an error of the machine itself (out of memory) is not one. */
    public static FrogletException failure(Throwable thrown) {
        if (thrown instanceof FrogletException) {
            return (FrogletException) thrown;
        }
        if (thrown instanceof ExceptionInInitializerError && thrown.getCause() != null) {
            return failure(thrown.getCause());
        }
        FrogletException failure;
        if (thrown instanceof StackOverflowError && isInProgram(thrown)) {
            failure = fail("FLET5002", "The call stack is too deep: a function calls itself without end, or nests too many calls.");
        } else if (thrown instanceof OutOfMemoryError) {
            throw (Error) thrown;
        } else if (thrown instanceof NullPointerException && isInProgram(thrown)) {
            failure = fail("FLET2401", "Field access requires a Froglet object.");
        } else if (thrown instanceof ClassCastException && isInProgram(thrown)) {
            failure = fail("FLET2005", "A value is not of the type the program takes it for: " + thrown.getMessage());
        } else {
            String message = thrown.getMessage();
            failure = fail(thrown.getClass().getSimpleName(), message == null ? thrown.getClass().getName() : message);
        }
        failure.initCause(thrown);
        failure.setStackTrace(thrown.getStackTrace());
        return failure;
    }

    /** Whether the program's own code threw it, or the runtime for it: not a Java method that it called, nor its Java caller. */
    static boolean isInProgram(Throwable thrown) {
        StackTraceElement[] trace = thrown.getStackTrace();
        if (trace.length == 0) {
            return false;
        }
        String file = trace[0].getFileName();
        String owner = trace[0].getClassName();
        return (file != null && file.contains(".flet")) || (owner.startsWith("dev.froglet.rt.") && !owner.startsWith("dev.froglet.rt.Bridge"));
    }

    /** A rethrow of a caught failure that the catch block's type does not take. */
    public static RuntimeException again(Throwable thrown) {
        if (thrown instanceof RuntimeException) {
            return (RuntimeException) thrown;
        }
        return failure(thrown);
    }

    /** Froglet.release. */
    public static void release(Object value) {
        if (value instanceof FObject) {
            ((FObject) value).$letGo();
        }
    }

    // Types and conversions.

    /** The name {@code typeOf} gives a value. */
    public static String typeName(Object value) {
        if (value == null) {
            return "Null";
        }
        if (value instanceof Long) {
            return "Int";
        }
        if (value instanceof Double) {
            return "Float";
        }
        if (value instanceof Boolean) {
            return "Bool";
        }
        if (value instanceof String) {
            return "String";
        }
        if (value instanceof Value) {
            return ((Value) value).$typeName();
        }
        if (value instanceof FrogletException) {
            return "Error";
        }
        return "Any";
    }

    static FrogletException mismatch(String expected, Object value) {
        return fail("FLET2005", "Expected a value of type '" + expected + "', found '" + typeName(value) + "'"
            + (value instanceof FRecord ? " (record type identity does not match)" : "") + ".");
    }

    public static long toInt(Object value) {
        if (value instanceof Long) {
            return (Long) value;
        }
        throw mismatch("Int", value);
    }

    /** A Float, or the Float of an Int. */
    public static double toFloat(Object value) {
        if (value instanceof Double) {
            return (Double) value;
        }
        if (value instanceof Long) {
            return (double) (Long) value;
        }
        throw mismatch("Float", value);
    }

    public static boolean toBool(Object value) {
        if (value instanceof Boolean) {
            return (Boolean) value;
        }
        throw mismatch("Bool", value);
    }

    public static String toText(Object value) {
        if (value instanceof String) {
            return (String) value;
        }
        throw mismatch("String", value);
    }

    /** CheckType of a class: the value when it is an instance, or null where {@code nullable} allows it. */
    public static Object check(Object value, Class<?> type, String name, boolean nullable) {
        if (type.isInstance(value) || (value == null && nullable)) {
            return value;
        }
        throw mismatch(name, value);
    }

    /** What a Float's place holds of a value whose type was not known: an Int becomes that Float. */
    public static Object widen(Object value) {
        return value instanceof Long ? (Object) (double) (Long) value : value;
    }

    public static boolean is(Object value, Class<?> type, boolean nullable) {
        return type.isInstance(value) || (value == null && nullable);
    }

    /** Whether it is a value of this enum and this variant of it. */
    public static boolean isVariant(Object value, Class<?> type, int tag) {
        return type.isInstance(value) && ((FEnum) value).$tag == tag;
    }

    /** A cast the program wrote, {@code value as T}: FLET2012. */
    public static Object cast(Object value, Class<?> type, String name, boolean nullable) {
        if (type.isInstance(value) || (value == null && nullable)) {
            return value;
        }
        throw badCast(value, name);
    }

    public static FrogletException badCast(Object value, String name) {
        if (value == null) {
            return fail("FLET2012", "Cannot cast null to '" + name + "'.");
        }
        String actual = typeName(value);
        String article = !actual.isEmpty() && "AEIOU".indexOf(actual.charAt(0)) >= 0 ? "an" : "a";
        return fail("FLET2012", "Cannot cast " + article + " '" + actual + "' to '" + name + "'.");
    }

    /** A value of the type {@code name}: what a name that is not a class says of a value (Int8, Number, Any). */
    public static Object check(Object value, String name) {
        if (is(value, name)) {
            return widened(value, name);
        }
        throw mismatch(name, value);
    }

    public static Object cast(Object value, String name) {
        if (is(value, name)) {
            return value;
        }
        throw badCast(value, name);
    }

    /** An Int stored under a Float's name becomes that Float. */
    private static Object widened(Object value, String name) {
        return value instanceof Long && name.startsWith("Float") ? (Object) (double) (Long) value : value;
    }

    public static boolean is(Object value, String name) {
        if (name.endsWith("?")) {
            return value == null || is(value, name.substring(0, name.length() - 1));
        }
        switch (name) {
            case "Any":
                return value != null;
            case "Null":
            case "Void":
                return value == null;
            case "Bool":
                return value instanceof Boolean;
            case "String":
                return value instanceof String;
            case "Int":
            case "Int64":
            case "Pointer":
                return value instanceof Long;
            case "Number":
            case "Float":
            case "Float64":
            case "Duration":
            case "Angle":
                return value instanceof Double || value instanceof Long;
            case "Float32":
                return value instanceof Long || (value instanceof Double && fitsSingle((Double) value));
            case "Int8":
                return within(value, -128, 127);
            case "Int16":
                return within(value, -32768, 32767);
            case "Int32":
                return within(value, -2147483648L, 2147483647L);
            case "UInt8":
            case "Byte":
                return within(value, 0, 255);
            case "UInt16":
                return within(value, 0, 65535);
            case "UInt32":
                return within(value, 0, 4294967295L);
            case "UInt64":
                return within(value, 0, Long.MAX_VALUE);
            case "CLong":
                return IS_WINDOWS ? within(value, -2147483648L, 2147483647L) : value instanceof Long;
            case "CULong":
                return within(value, 0, IS_WINDOWS ? 4294967295L : Long.MAX_VALUE);
            case "Error":
                return value instanceof FrogletException || (value instanceof FObject && ((FObject) value).isKindOf("Error"));
            default:
                return value instanceof FObject && ((FObject) value).isKindOf(name);
        }
    }

    static final boolean IS_WINDOWS = System.getProperty("os.name", "").startsWith("Windows");

    private static boolean within(Object value, long low, long high) {
        return value instanceof Long && (Long) value >= low && (Long) value <= high;
    }

    private static boolean fitsSingle(double value) {
        return Double.isNaN(value) || Double.isInfinite(value) || Math.abs(value) <= Float.MAX_VALUE;
    }

    // Int arithmetic: FLET2003 where 64 bits are not enough, FLET2002 for a division by 0.

    public static long add(long a, long b) {
        long r = a + b;
        if (((a ^ r) & (b ^ r)) < 0) {
            throw overflow();
        }
        return r;
    }

    public static long sub(long a, long b) {
        long r = a - b;
        if (((a ^ b) & (a ^ r)) < 0) {
            throw overflow();
        }
        return r;
    }

    public static long mul(long a, long b) {
        try {
            return Math.multiplyExact(a, b);
        } catch (ArithmeticException tooLarge) {
            throw overflow();
        }
    }

    public static long div(long a, long b) {
        if (b == 0) {
            throw byZero();
        }
        if (b == -1 && a == Long.MIN_VALUE) {
            throw overflow();
        }
        return a / b;
    }

    public static long rem(long a, long b) {
        if (b == 0) {
            throw byZero();
        }
        if (b == -1 && a == Long.MIN_VALUE) {
            throw overflow();
        }
        return a % b;
    }

    public static long neg(long a) {
        if (a == Long.MIN_VALUE) {
            throw overflow();
        }
        return -a;
    }

    public static double div(double a, double b) {
        if (b == 0) {
            throw byZero();
        }
        return a / b;
    }

    public static double rem(double a, double b) {
        if (b == 0) {
            throw byZero();
        }
        return a % b;
    }

    // Arithmetic on values whose type is not known when compiling. The operators are numbered as their opcodes.

    private static final int ADD = 17, SUB = 18, MUL = 19, DIV = 20;

    public static Object add(Object a, Object b) {
        if (a instanceof Long && b instanceof Long) {
            return add((long) (Long) a, (long) (Long) b);
        }
        if (a instanceof String && b instanceof String) {
            return ((String) a).concat((String) b);
        }
        return arithmetic(ADD, a, b);
    }

    public static Object sub(Object a, Object b) {
        return arithmetic(SUB, a, b);
    }

    public static Object mul(Object a, Object b) {
        return arithmetic(MUL, a, b);
    }

    public static Object div(Object a, Object b) {
        return arithmetic(DIV, a, b);
    }

    public static Object rem(Object a, Object b) {
        return arithmetic(21, a, b);
    }

    static boolean isNumber(Object value) {
        return value instanceof Long || value instanceof Double;
    }

    static double number(Object value) {
        return value instanceof Long ? (double) (Long) value : (Double) value;
    }

    private static String symbol(int op) {
        return op == ADD ? "+" : op == SUB ? "-" : op == MUL ? "*" : op == DIV ? "/" : "%";
    }

    /** The kind a message about an operator names: an Int is an Integer there. */
    private static String kindName(Object value) {
        return value instanceof Long ? "Integer" : value instanceof FObject ? "Object" : value instanceof FRecord ? "Record"
            : value instanceof FEnum ? "Enum" : typeName(value);
    }

    private static Object arithmetic(int op, Object a, Object b) {
        if (a instanceof Length || b instanceof Length) {
            return Length.arithmetic(symbol(op), a, b);
        }
        if (!isNumber(a) || !isNumber(b)) {
            throw fail("FLET2001", "Operator '" + symbol(op) + "' requires numeric operands, found " + kindName(a) + " and "
                + kindName(b) + ".");
        }
        if (a instanceof Long && b instanceof Long) {
            long x = (Long) a;
            long y = (Long) b;
            return op == ADD ? add(x, y) : op == SUB ? sub(x, y) : op == MUL ? mul(x, y) : op == DIV ? div(x, y) : rem(x, y);
        }
        double x = number(a);
        double y = number(b);
        return op == ADD ? x + y : op == SUB ? x - y : op == MUL ? x * y : op == DIV ? div(x, y) : rem(x, y);
    }

    public static Object neg(Object value) {
        if (value instanceof Long) {
            return neg((long) (Long) value);
        }
        if (value instanceof Double) {
            return -(Double) value;
        }
        if (value instanceof Length) {
            return new Length(-((Length) value).value, ((Length) value).unit);
        }
        throw fail("FLET2001", "Unary '-' requires a number, found " + kindName(value) + ".");
    }

    // Comparisons.

    /** -1, 0 or 1; 2 when a NaN makes every comparison false. */
    private static int compare(String symbol, Object a, Object b) {
        if (a instanceof Long && b instanceof Long) {
            return Long.compare((Long) a, (Long) b);
        }
        double x;
        double y;
        if (a instanceof Length && b instanceof Length) {
            if (((Length) a).unit != ((Length) b).unit) {
                throw fail("FLET2001", "Length comparison requires matching units.");
            }
            x = ((Length) a).value;
            y = ((Length) b).value;
        } else if (isNumber(a) && isNumber(b)) {
            x = number(a);
            y = number(b);
        } else {
            throw fail("FLET2001", "Operator '" + symbol + "' requires numeric operands, found " + kindName(a) + " and "
                + kindName(b) + ".");
        }
        return x < y ? -1 : x > y ? 1 : x == y ? 0 : 2;
    }

    public static boolean less(long a, long b) {
        return a < b;
    }

    public static boolean atMost(long a, long b) {
        return a <= b;
    }

    public static boolean greater(long a, long b) {
        return a > b;
    }

    public static boolean atLeast(long a, long b) {
        return a >= b;
    }

    public static boolean less(double a, double b) {
        return a < b;
    }

    public static boolean atMost(double a, double b) {
        return a <= b;
    }

    public static boolean greater(double a, double b) {
        return a > b;
    }

    public static boolean atLeast(double a, double b) {
        return a >= b;
    }

    public static boolean equal(long a, long b) {
        return a == b;
    }

    public static boolean equal(boolean a, boolean b) {
        return a == b;
    }

    public static boolean less(Object a, Object b) {
        return compare("<", a, b) == -1;
    }

    public static boolean atMost(Object a, Object b) {
        return compare("<=", a, b) <= 0;
    }

    public static boolean greater(Object a, Object b) {
        return compare(">", a, b) == 1;
    }

    public static boolean atLeast(Object a, Object b) {
        int order = compare(">=", a, b);
        return order == 0 || order == 1;
    }

    /** {@code ==} of two Floats: NaN equals NaN, 0 equals -0. */
    public static boolean equal(double a, double b) {
        return a == b || (a != a && b != b);
    }

    /** {@code ==}: numbers by value, Strings by their text, records, enums and persistent collections by content. */
    public static boolean equal(Object a, Object b) {
        if (a == b) {
            return true;
        }
        if (a == null || b == null) {
            return false;
        }
        if (a instanceof String) {
            return a.equals(b);
        }
        if (a instanceof Long) {
            return b instanceof Long ? ((Long) a).longValue() == (Long) b
                : b instanceof Double && equal((double) (Long) a, (double) (Double) b);
        }
        if (a instanceof Double) {
            return isNumber(b) && equal((double) (Double) a, number(b));
        }
        if (a instanceof Value) {
            return ((Value) a).$same(b);
        }
        if (a instanceof FrogletException) {
            return b instanceof FrogletException && ((FrogletException) a).code().equals(((FrogletException) b).code())
                && String.valueOf(((FrogletException) a).getMessage()).equals(((FrogletException) b).getMessage());
        }
        return a.equals(b);
    }

    /** A hash that values equal in the language share: 1 and 1.0 are equal. */
    public static int hash(Object value) {
        if (value == null) {
            return 0;
        }
        if (value instanceof String) {
            return value.hashCode();
        }
        if (value instanceof Long) {
            long number = (Long) value;
            return number < EXACT && number > -EXACT ? mixed(number) : Double.valueOf((double) number).hashCode();
        }
        if (value instanceof Double) {
            double number = (Double) value;
            long whole = (long) number;
            return whole == number && whole < EXACT && whole > -EXACT ? mixed(whole) : value.hashCode();
        }
        if (value instanceof Value) {
            return ((Value) value).$hash();
        }
        if (value instanceof FrogletException) {
            return ((FrogletException) value).code().hashCode();
        }
        return value.hashCode();
    }

    /** Below it every Int is a Float exactly. */
    private static final long EXACT = 1L << 53;

    private static int mixed(long number) {
        return (int) (number ^ (number >>> 32)) * 0x9E3779B1;
    }

    public static boolean truthy(Object value) {
        if (value instanceof Boolean) {
            return (Boolean) value;
        }
        if (value == null) {
            return false;
        }
        if (value instanceof Long) {
            return (Long) value != 0;
        }
        if (value instanceof Double) {
            return (Double) value != 0;
        }
        if (value instanceof String) {
            return !((String) value).isEmpty();
        }
        return !(value instanceof Counted) || ((Counted) value).count() != 0;
    }

    // Structs are copied where they are assigned; every other value is shared.

    public static Object copy(Object value) {
        return value instanceof FObject && ((FObject) value).$isStruct() ? ((FObject) value).$copied() : value;
    }

    // Calls of function values.

    private static Fn function(Object value) {
        if (value instanceof Fn) {
            return (Fn) value;
        }
        throw fail("FLET2028", "The called value is not a function belonging to this runtime.");
    }

    public static Object call(Object function) {
        return function(function).call();
    }

    public static Object call(Object function, Object a) {
        return function(function).call(a);
    }

    public static Object call(Object function, Object a, Object b) {
        return function(function).call(a, b);
    }

    public static Object call(Object function, Object a, Object b, Object c) {
        return function(function).call(a, b, c);
    }

    public static Object call(Object function, Object a, Object b, Object c, Object d) {
        return function(function).call(a, b, c, d);
    }

    public static Object callAll(Object function, Object[] arguments) {
        return function(function).callAll(arguments);
    }

    /** The receiver of a method called by name, FLET2404 when it is no object. */
    public static FObject receiver(Object value) {
        if (value instanceof FObject) {
            return (FObject) value;
        }
        throw fail("FLET2404", "Method calls on Froglet objects require an object receiver.");
    }

    public static FrogletException noMethod(Object object, String name) {
        return fail("FLET2404", "Class '" + receiver(object).$typeName() + "' has no method '" + name + "'.");
    }

    // Indexes, slices, iteration.

    static FrogletException outside(String collection) {
        return fail("FLET2501", collection + " index must be an Int within bounds.");
    }

    /** The place an index names, counted from the end when negative, or -1. */
    static int place(Object index, int count) {
        return index instanceof Long ? place((long) (Long) index, count) : -1;
    }

    static int place(long index, int count) {
        long at = index < 0 ? index + count : index;
        return at >= 0 && at < count ? (int) at : -1;
    }

    public static Object get(Object receiver, long index) {
        if (receiver instanceof FList) {
            FList list = (FList) receiver;
            if (index >= 0 && index < list.size) {
                return list.items[(int) index];
            }
        }
        return get(receiver, (Object) index);
    }

    public static Object get(Object receiver, Object index) {
        if (receiver instanceof Indexed) {
            return ((Indexed) receiver).at(index);
        }
        if (receiver instanceof String) {
            return Text.at((String) receiver, index);
        }
        throw fail("FLET2503", "Type '" + typeName(receiver) + "' does not support indexing.");
    }

    public static void set(Object receiver, long index, Object value) {
        if (receiver instanceof FList) {
            FList list = (FList) receiver;
            if (index >= 0 && index < list.size) {
                list.items[(int) index] = value;
                list.version++;
                return;
            }
        }
        set(receiver, (Object) index, value);
    }

    public static void set(Object receiver, Object index, Object value) {
        if (!(receiver instanceof Indexed) || !((Indexed) receiver).put(index, value)) {
            throw fail("FLET2503", "Type '" + typeName(receiver) + "' does not support indexed assignment.");
        }
    }

    public static Object slice(Object receiver, Object start, Object end, Object step) {
        if (receiver instanceof FList) {
            return ((FList) receiver).slice(start, end, step);
        }
        throw fail("FLET2503", "Type '" + typeName(receiver) + "' does not support slicing.");
    }

    private static Walked walked(Object collection) {
        if (collection instanceof Walked) {
            return (Walked) collection;
        }
        throw fail("FLET2503", "Type '" + typeName(collection) + "' is not iterable.");
    }

    private static FrogletException modified() {
        return fail("FLET2504", "A collection cannot be modified while it is being iterated.");
    }

    /** The version a loop starts with: every change of the collection moves it. */
    public static long version(Object collection) {
        return collection instanceof FList ? ((FList) collection).version : walked(collection).version();
    }

    public static long count(Object collection, long version) {
        if (collection instanceof FList) {
            FList list = (FList) collection;
            if (list.version != version) {
                throw modified();
            }
            return list.size;
        }
        Walked walked = walked(collection);
        if (walked.version() != version) {
            throw modified();
        }
        return walked.count();
    }

    public static Object item(Object collection, long index, long version) {
        if (collection instanceof FList) {
            FList list = (FList) collection;
            if (list.version != version) {
                throw modified();
            }
            return list.items[(int) index];
        }
        Walked walked = walked(collection);
        if (walked.version() != version) {
            throw modified();
        }
        return walked.walk((int) index);
    }

    /** The value beside the key {@link #item} gives: {@code for (key, value in map)}. */
    public static Object value(Object collection, long index, long version) {
        if (!(collection instanceof Keyed)) {
            throw fail("FLET2503", "Type '" + typeName(collection)
                + "' has no values to iterate: for (key, value in …) takes a Map, SortedMap or PersistentMap.");
        }
        Walked walked = walked(collection);
        if (walked.version() != version) {
            throw modified();
        }
        return ((Keyed) collection).valueAt((int) index);
    }

    public static long step(long step) {
        if (step == 0) {
            throw fail("FLET2505", "A range step cannot be zero.");
        }
        return step;
    }

    // Several values in one array.

    public static Object[] pack(Object a) {
        return new Object[] {a};
    }

    public static Object[] pack(Object a, Object b) {
        return new Object[] {a, b};
    }

    public static Object[] pack(Object a, Object b, Object c) {
        return new Object[] {a, b, c};
    }

    public static Object[] pack(Object a, Object b, Object c, Object d) {
        return new Object[] {a, b, c, d};
    }

    // Lists and maps written in the program.

    public static FList list() {
        return new FList();
    }

    public static FList list(Object[] items) {
        return new FList(items);
    }

    public static FMap map() {
        return new FMap();
    }

    /** A Map of the keys and values that follow each other in {@code entries}. */
    public static FMap map(Object[] entries) {
        FMap map = new FMap();
        for (int k = 0; k < entries.length; k += 2) {
            map.set(entries[k], entries[k + 1]);
        }
        return map;
    }

    public static void children(Object into, Object value) {
        if (!(into instanceof FList)) {
            throw fail("FLET9020", "Child accumulator must be a List.");
        }
        ((FList) into).addChildren(value, null);
    }

    // References (ref parameters).

    private static Ref ref(Object value) {
        if (value instanceof Ref) {
            return (Ref) value;
        }
        throw fail("FLET2007", "Expected a ref value.");
    }

    public static Object load(Object reference) {
        return ref(reference).get();
    }

    /** Stores {@code value} where the reference names, and gives it back. */
    public static Object store(Object reference, Object value) {
        ref(reference).set(value);
        return value;
    }
}
