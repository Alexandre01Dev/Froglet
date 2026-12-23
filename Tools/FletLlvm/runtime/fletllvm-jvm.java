// The Java side of a native Froglet program that calls Java (Tools/FletSelfHost/Foreign/JavaPlan.flet). Build runs when the
// program is built: it compiles the project's Java files and packs what the program carries; Maven runs for `frog add` and `install`. Loader
// and Host run in the Java machine the program starts: the C side is fletllvm-jvm.h, whose calls name the methods below.
//
// Compiled with --release 8, and written in what Java 8 has. No class is public, so that the file may have any name.
package dev.froglet.host;

import java.io.ByteArrayInputStream;
import java.io.ByteArrayOutputStream;
import java.io.DataOutputStream;
import java.io.File;
import java.io.IOException;
import java.io.InputStream;
import java.io.OutputStream;
import java.lang.invoke.MethodHandles;
import java.lang.invoke.MethodType;
import java.lang.ref.PhantomReference;
import java.lang.ref.ReferenceQueue;
import java.lang.reflect.Array;
import java.lang.reflect.Constructor;
import java.lang.reflect.InvocationHandler;
import java.lang.reflect.InvocationTargetException;
import java.lang.reflect.Method;
import java.lang.reflect.Modifier;
import java.lang.reflect.Proxy;
import java.net.URI;
import java.net.URL;
import java.net.URLClassLoader;
import java.net.URLConnection;
import java.net.URLStreamHandler;
import java.nio.ByteBuffer;
import java.nio.ByteOrder;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.nio.file.Path;
import java.nio.file.Paths;
import java.security.MessageDigest;
import java.util.ArrayList;
import java.util.Arrays;
import java.util.Collection;
import java.util.Collections;
import java.util.Enumeration;
import java.util.HashMap;
import java.util.HashSet;
import java.util.LinkedHashMap;
import java.util.LinkedHashSet;
import java.util.LinkedList;
import java.util.List;
import java.util.Locale;
import java.util.Map;
import java.util.Optional;
import java.util.OptionalDouble;
import java.util.OptionalInt;
import java.util.OptionalLong;
import java.util.Set;
import java.util.TreeMap;
import java.util.TreeSet;
import java.util.concurrent.ConcurrentHashMap;
import java.util.jar.Attributes;
import java.util.jar.Manifest;
import java.util.zip.CRC32;
import java.util.zip.DataFormatException;
import java.util.zip.Inflater;
import java.util.zip.ZipEntry;
import java.util.zip.ZipOutputStream;

/**
 * Finds the classes and the files of the jars that the program holds in its own bytes. Nothing is written on the disk, and the
 * folder a program is run in is never looked at.
 */
final class Loader extends ClassLoader {
    /** One file of one jar: where its bytes start, their length packed and not. */
    private static final class Entry {
        final int jar;
        final int start;
        final int packed;
        final int size;
        final boolean isPacked;

        Entry(int jar, int start, int packed, int size, boolean isPacked) {
            this.jar = jar;
            this.start = start;
            this.packed = packed;
            this.size = size;
            this.isPacked = isPacked;
        }
    }

    private final List<ByteBuffer> jars = new ArrayList<>();
    private final List<Map<String, Entry>> names = new ArrayList<>();
    private final List<Manifest> manifests = new ArrayList<>();
    private final URLStreamHandler handler = new URLStreamHandler() {
        @Override protected URLConnection openConnection(URL url) {
            return new Connection(url);
        }
    };

    Loader(ClassLoader parent, Object[] jars) throws IOException {
        super(parent);
        for (Object jar : jars)
            add(((ByteBuffer) jar).order(ByteOrder.LITTLE_ENDIAN));
    }

    /** Reads the directory at the end of a jar. */
    private void add(ByteBuffer jar) throws IOException {
        int at = jar.limit() - 22;
        while (at >= 0 && jar.getInt(at) != 0x06054b50)
            at--;
        if (at < 0)
            throw new IOException("a jar of the program is damaged");
        int count = jar.getShort(at + 10) & 0xFFFF;
        int next = jar.getInt(at + 16);
        int number = jars.size();
        Map<String, Entry> found = new HashMap<>(count * 2);
        List<String> versions = new ArrayList<>();
        for (int k = 0; k < count; k++) {
            int length = jar.getShort(next + 28) & 0xFFFF;
            byte[] name = new byte[length];
            for (int c = 0; c < length; c++)
                name[c] = jar.get(next + 46 + c);
            int local = jar.getInt(next + 42);
            int start = local + 30 + (jar.getShort(local + 26) & 0xFFFF) + (jar.getShort(local + 28) & 0xFFFF);
            String text = new String(name, StandardCharsets.UTF_8);
            found.put(text, new Entry(number, start, jar.getInt(next + 20), jar.getInt(next + 24), jar.getShort(next + 10) != 0));
            if (text.startsWith("META-INF/versions/") && !text.endsWith("/"))
                versions.add(text);
            next += 46 + length + (jar.getShort(next + 30) & 0xFFFF) + (jar.getShort(next + 32) & 0xFFFF);
        }
        jars.add(jar);
        names.add(found);
        Entry told = found.get("META-INF/MANIFEST.MF");
        Manifest manifest = told == null ? new Manifest() : new Manifest(new ByteArrayInputStream(read(told)));
        manifests.add(manifest);
        if ("true".equalsIgnoreCase(String.valueOf(manifest.getMainAttributes().getValue("Multi-Release"))))
            choose(found, versions);
    }

    /** A jar for several versions of Java: the newest form of each file that this one runs. */
    private static void choose(Map<String, Entry> found, List<String> versions) {
        String running = System.getProperty("java.specification.version");
        int feature = Integer.parseInt(running.startsWith("1.") ? running.substring(2) : running);
        Map<String, Integer> chosen = new HashMap<>();
        for (String name : versions) {
            int slash = name.indexOf('/', 18);
            int version;
            try {
                version = Integer.parseInt(name.substring(18, slash));
            } catch (RuntimeException notAVersion) {
                continue;
            }
            String plain = name.substring(slash + 1);
            Integer known = chosen.get(plain);
            if (version <= feature && (known == null || known < version)) {
                chosen.put(plain, version);
                found.put(plain, found.get(name));
            }
        }
    }

    private byte[] read(Entry entry) throws IOException {
        ByteBuffer jar = jars.get(entry.jar).duplicate();
        byte[] packed = new byte[entry.packed];
        jar.position(entry.start);
        jar.get(packed);
        if (!entry.isPacked)
            return packed;
        byte[] whole = new byte[entry.size];
        Inflater inflater = new Inflater(true);
        try {
            inflater.setInput(packed);
            int done = 0;
            while (done < whole.length) {
                int more = inflater.inflate(whole, done, whole.length - done);
                if (more == 0)
                    throw new IOException("a jar of the program is damaged");
                done += more;
            }
        } catch (DataFormatException damaged) {
            throw new IOException("a jar of the program is damaged");
        } finally {
            inflater.end();
        }
        return whole;
    }

    @Override protected Class<?> findClass(String name) throws ClassNotFoundException {
        String path = name.replace('.', '/') + ".class";
        for (int k = 0; k < names.size(); k++) {
            Entry entry = names.get(k).get(path);
            if (entry == null)
                continue;
            try {
                byte[] bytes = read(entry);
                int dot = name.lastIndexOf('.');
                if (dot > 0)
                    offerPackage(name.substring(0, dot), manifests.get(k));
                return defineClass(name, bytes, 0, bytes.length);
            } catch (IOException damaged) {
                throw new ClassNotFoundException(name, damaged);
            }
        }
        throw new ClassNotFoundException(name);
    }

    @SuppressWarnings("deprecation")
    private void offerPackage(String name, Manifest manifest) {
        if (getPackage(name) != null)
            return;
        Attributes of = manifest.getMainAttributes();
        try {
            definePackage(name, of.getValue(Attributes.Name.SPECIFICATION_TITLE), of.getValue(Attributes.Name.SPECIFICATION_VERSION),
                of.getValue(Attributes.Name.SPECIFICATION_VENDOR), of.getValue(Attributes.Name.IMPLEMENTATION_TITLE),
                of.getValue(Attributes.Name.IMPLEMENTATION_VERSION), of.getValue(Attributes.Name.IMPLEMENTATION_VENDOR), null);
        } catch (IllegalArgumentException already) {
            // Another thread was first.
        }
    }

    @SuppressWarnings("deprecation")
    private URL url(int jar, String name) {
        try {
            return new URL("froglet", null, -1, "/" + jar + "/" + name, handler);
        } catch (IOException never) {
            return null;
        }
    }

    @Override protected URL findResource(String name) {
        for (int k = 0; k < names.size(); k++)
            if (names.get(k).containsKey(name))
                return url(k, name);
        return null;
    }

    @Override protected Enumeration<URL> findResources(String name) {
        List<URL> found = new ArrayList<>();
        for (int k = 0; k < names.size(); k++)
            if (names.get(k).containsKey(name))
                found.add(url(k, name));
        return Collections.enumeration(found);
    }

    private final class Connection extends URLConnection {
        private byte[] bytes;

        Connection(URL url) {
            super(url);
        }

        @Override public void connect() throws IOException {
            if (bytes != null)
                return;
            String path = url.getPath();
            int slash = path.indexOf('/', 1);
            Entry entry = names.get(Integer.parseInt(path.substring(1, slash))).get(path.substring(slash + 1));
            if (entry == null)
                throw new IOException("no " + path + " in the program");
            bytes = read(entry);
            connected = true;
        }

        @Override public InputStream getInputStream() throws IOException {
            connect();
            return new ByteArrayInputStream(bytes);
        }

        @Override public long getContentLengthLong() {
            try {
                connect();
            } catch (IOException missing) {
                return -1;
            }
            return bytes.length;
        }
    }
}

/** An Error of the Froglet program on its way through Java code: the C side makes it that Error again. */
final class FrogletError extends RuntimeException {
    private static final long serialVersionUID = 1;
    final String code;
    /** The number under which the C side keeps the Error itself. */
    final long number;

    FrogletError(String code, String message, long number) {
        super(message, null, false, false);
        this.code = code;
        this.number = number;
    }

    @Override public String toString() {
        return "Froglet's " + code + ": " + getMessage();
    }
}

/** What the C side asks of Java: values it cannot make or read alone, and the functions of the program that Java calls. */
final class Host {
    private Host() {
    }

    /** Calls the function numbered `kept`, whose types `shape` describes. */
    static native Object call(long kept, long shape, Object[] given);

    /** Nothing in Java holds the function numbered `kept` any more. */
    static native void letGo(long kept);

    /** Libraries look for their files and services through the thread. */
    static void enter() {
        Thread.currentThread().setContextClassLoader(Host.class.getClassLoader());
    }

    /** The class, not initialized: its first use does it, and a program may only ask whether an object is of it. */
    static Class<?> find(String name) throws ClassNotFoundException {
        return Class.forName(name.replace('/', '.'), false, Host.class.getClassLoader());
    }

    // ── Errors ──

    static Throwable error(String code, String message, long number) {
        return new FrogletError(code, message, number);
    }

    static long parked(Throwable thrown) {
        return thrown instanceof FrogletError ? ((FrogletError) thrown).number : 0;
    }

    /** The code and the message of the Error that `thrown` becomes, and where in Java it was thrown, or null. */
    static String[] failure(Throwable thrown) {
        if (thrown instanceof FrogletError)
            return new String[] { ((FrogletError) thrown).code, thrown.getMessage(), null };
        Class<?> type = thrown.getClass();
        while (type.getSimpleName().isEmpty())
            type = type.getSuperclass();
        String message;
        try {
            message = thrown.getMessage();
            if (message == null)
                message = thrown.getCause() == null ? type.getName() : thrown.getCause().toString();
        } catch (Throwable another) {
            message = type.getName();
        }
        return new String[] { type.getSimpleName(), message == null ? type.getName() : message, place(thrown.getStackTrace()) };
    }

    /** Whether the class is of the project or of its libraries. */
    private static boolean isOwn(String name) {
        ClassLoader own = Host.class.getClassLoader();
        try {
            return !name.startsWith("dev.froglet.host.") && Class.forName(name, false, own).getClassLoader() == own;
        } catch (ClassNotFoundException | LinkageError elsewhere) {
            return false;
        }
    }

    /** The first line of the project's Java, or of its libraries, on the way to where it was thrown; else the JDK's own. */
    private static String place(StackTraceElement[] trace) {
        StackTraceElement at = trace.length == 0 ? null : trace[0];
        for (int k = trace.length - 1; k >= 0; k--)
            if (isOwn(trace[k].getClassName()))
                at = trace[k];
        return at == null ? null : "at " + at.getClassName() + "." + at.getMethodName() + (at.getFileName() == null ? "" :
            " (" + at.getFileName() + (at.getLineNumber() > 0 ? ":" + at.getLineNumber() : "") + ")");
    }

    // ── Values ──

    static Object box(char letter, long whole) {
        switch (letter) {
            case 'z': return whole != 0;
            case 'b': return (byte) whole;
            case 'c': return (char) whole;
            case 's': return (short) whole;
            case 'i': return (int) whole;
            default: return whole;
        }
    }

    static Object real(char letter, double value) {
        if (letter == 'f')
            return (float) value;
        return value;
    }

    static long whole(Object box) {
        if (box instanceof Boolean)
            return (Boolean) box ? 1 : 0;
        return box instanceof Character ? (Character) box : ((Number) box).longValue();
    }

    static double decimal(Object box) {
        return ((Number) box).doubleValue();
    }

    /**
     * How a value whose type nothing says crosses: a letter of the C side's, or 0 for null and 'H' for an object that only
     * Java understands.
     */
    static char kind(Object value) {
        if (value == null)
            return 0;
        if (value instanceof String)
            return 'T';
        if (value instanceof Boolean)
            return 'z';
        if (value instanceof Long || value instanceof Integer || value instanceof Short || value instanceof Byte)
            return 'j';
        if (value instanceof Double || value instanceof Float)
            return 'd';
        if (value instanceof Character)
            return 'c';
        if (value instanceof Set)
            return 'U';
        if (value instanceof Map)
            return 'M';
        if (value instanceof byte[])
            return 'Y';
        if (value instanceof char[])
            return 'X';
        if (value instanceof List || value.getClass().isArray())
            return 'L';
        return value instanceof Optional ? 'O' : 'H';
    }

    /** What an Optional of any of the four kinds holds, or null. */
    static Object present(Object optional) {
        if (optional instanceof OptionalInt)
            return ((OptionalInt) optional).isPresent() ? ((OptionalInt) optional).getAsInt() : null;
        if (optional instanceof OptionalLong)
            return ((OptionalLong) optional).isPresent() ? ((OptionalLong) optional).getAsLong() : null;
        if (optional instanceof OptionalDouble)
            return ((OptionalDouble) optional).isPresent() ? ((OptionalDouble) optional).getAsDouble() : null;
        return ((Optional<?>) optional).orElse(null);
    }

    static Object optional(char kind, Object value) {
        switch (kind) {
            case 'I': return value == null ? OptionalInt.empty() : OptionalInt.of((Integer) value);
            case 'J': return value == null ? OptionalLong.empty() : OptionalLong.of((Long) value);
            case 'D': return value == null ? OptionalDouble.empty() : OptionalDouble.of((Double) value);
            default: return Optional.ofNullable(value);
        }
    }

    /** The text of an object, or the name of a class: `java.lang.String`. */
    static String name(Object value) {
        return value instanceof Class ? ((Class<?>) value).getName() : String.valueOf(value);
    }

    /** Numbers at once; null when one of them is null. */
    static long[] wholes(Object[] items) {
        long[] all = new long[items.length];
        for (int k = 0; k < all.length; k++) {
            if (items[k] == null)
                return null;
            all[k] = ((Number) items[k]).longValue();
        }
        return all;
    }

    static double[] decimals(Object[] items) {
        double[] all = new double[items.length];
        for (int k = 0; k < all.length; k++) {
            if (items[k] == null)
                return null;
            all[k] = ((Number) items[k]).doubleValue();
        }
        return all;
    }

    static Object[] boxes(char letter, long[] numbers) {
        Object[] all = new Object[numbers.length];
        for (int k = 0; k < all.length; k++)
            all[k] = box(letter, numbers[k]);
        return all;
    }

    static Object[] reals(char letter, double[] numbers) {
        Object[] all = new Object[numbers.length];
        for (int k = 0; k < all.length; k++)
            all[k] = real(letter, numbers[k]);
        return all;
    }

    static Object[] items(Object several) {
        if (several instanceof Collection)
            return ((Collection<?>) several).toArray();
        if (several instanceof Object[])
            return (Object[]) several;
        List<Object> all = new ArrayList<>();
        if (several instanceof Iterable) {
            for (Object item : (Iterable<?>) several)
                all.add(item);
        } else {
            for (int k = 0; k < Array.getLength(several); k++)
                all.add(Array.get(several, k));
        }
        return all.toArray();
    }

    static Object[] pairs(Map<?, ?> map) {
        List<Object> all = new ArrayList<>(map.size() * 2);
        for (Map.Entry<?, ?> entry : map.entrySet()) {
            all.add(entry.getKey());
            all.add(entry.getValue());
        }
        return all.toArray();
    }

    /** A list given to Java, which says whether it was changed there. */
    static final class Lent extends ArrayList<Object> {
        private static final long serialVersionUID = 1;
        private final int start;
        private boolean isSet;

        Lent(Object[] items) {
            super(Arrays.asList(items));
            start = modCount;
        }

        @Override public Object set(int index, Object item) {
            isSet = true;
            return super.set(index, item);
        }

        boolean isChanged() {
            return isSet || modCount != start;
        }
    }

    static Object list(char kind, Object[] items) {
        return kind == 'l' ? new LinkedList<>(Arrays.asList(items)) : new Lent(items);
    }

    static Object set(char kind, Object[] items) {
        return kind == 't' ? new TreeSet<>(Arrays.asList(items)) : new LinkedHashSet<>(Arrays.asList(items));
    }

    static Object map(char kind, Object[] pairs) {
        Map<Object, Object> made = kind == 't' ? new TreeMap<>() : kind == 'c' ? new ConcurrentHashMap<>() : new LinkedHashMap<>();
        for (int k = 0; k + 1 < pairs.length; k += 2)
            made.put(pairs[k], pairs[k + 1]);
        return made;
    }

    static Object[] copy(Object[] items) {
        return items.clone();
    }

    /** What a list or an array given to Java holds now, when that is not `before`. */
    static Object[] changed(Object given, Object[] before) {
        if (given instanceof Lent)
            return ((Lent) given).isChanged() ? ((Lent) given).toArray() : null;
        if (!(given instanceof Object[]))
            return null;
        Object[] now = (Object[]) given;
        for (int k = 0; k < now.length; k++)
            if (now[k] != before[k])
                return now;
        return null;
    }

    // ── Functions of the program ──

    private static final Object[] NOTHING = new Object[0];

    /**
     * The functions that a thread of the program gave to Java. The program keeps each one as long as Java can call it: until
     * its object is collected. The machine sees no hurry in that, so that it is asked when the functions kept have doubled.
     */
    private static final class Functions {
        final ReferenceQueue<Object> gone = new ReferenceQueue<>();
        final Set<Given> given = new HashSet<>();
        final Map<Long, Integer> uses = new HashMap<>();
        int most = 4096;

        void collect(boolean asks) {
            if (asks)
                System.gc();
            try {
                Object next = asks ? gone.remove(100) : gone.poll();
                while (next != null) {
                    Given one = (Given) next;
                    given.remove(one);
                    int left = uses.get(one.kept) - 1;
                    if (left == 0) {
                        uses.remove(one.kept);
                        letGo(one.kept);
                    } else {
                        uses.put(one.kept, left);
                    }
                    next = asks ? gone.remove(2) : gone.poll();
                }
            } catch (InterruptedException stopped) {
                Thread.currentThread().interrupt();
            }
        }
    }

    private static final class Given extends PhantomReference<Object> {
        final long kept;

        Given(Object object, ReferenceQueue<Object> gone, long kept) {
            super(object, gone);
            this.kept = kept;
        }
    }

    private static final ThreadLocal<Functions> FUNCTIONS = new ThreadLocal<Functions>() {
        @Override protected Functions initialValue() {
            return new Functions();
        }
    };

    /** The function numbered `kept`, as an object of the interface `type`. */
    static Object function(Class<?> type, long kept, long shape) {
        Functions functions = FUNCTIONS.get();
        Object made = Proxy.newProxyInstance(type.getClassLoader() == null ? Host.class.getClassLoader() : type.getClassLoader(),
            new Class<?>[] { type }, new Called(kept, shape, Thread.currentThread()));
        functions.given.add(new Given(made, functions.gone, kept));
        Integer uses = functions.uses.get(kept);
        functions.uses.put(kept, uses == null ? 1 : uses + 1);
        functions.collect(functions.given.size() > functions.most);
        if (functions.given.size() > functions.most)
            functions.most = functions.given.size() * 2;
        return made;
    }

    private static final class Called implements InvocationHandler {
        private final long kept;
        private final long shape;
        private final Thread owner;

        Called(long kept, long shape, Thread owner) {
            this.kept = kept;
            this.shape = shape;
            this.owner = owner;
        }

        @Override public Object invoke(Object self, Method method, Object[] given) throws Throwable {
            int count = given == null ? 0 : given.length;
            String name = method.getName();
            if (count == 0 && name.equals("toString") && method.getReturnType() == String.class)
                return "a function of the Froglet program";
            if (count == 0 && name.equals("hashCode") && method.getReturnType() == int.class)
                return System.identityHashCode(self);
            if (count == 1 && name.equals("equals") && method.getReturnType() == boolean.class && method.getParameterTypes()[0] == Object.class)
                return self == given[0];
            if (method.isDefault())
                return inherited(self, method, given);
            if (Thread.currentThread() != owner)
                throw new FrogletError("FLET3108", "Java called a function of the program from the thread '" + Thread.currentThread().getName() +
                    "': it can be called only on the thread that gave it.", 0);
            return call(kept, shape, given == null ? NOTHING : given);
        }
    }

    /** A method that the interface itself writes: `comparator.reversed()`. */
    private static Object inherited(Object self, Method method, Object[] given) throws Throwable {
        Class<?> type = method.getDeclaringClass();
        try {
            // Java 16 and later have a method for it.
            Method direct = InvocationHandler.class.getMethod("invokeDefault", Object.class, Method.class, Object[].class);
            return direct.invoke(null, self, method, given);
        } catch (InvocationTargetException thrown) {
            throw thrown.getCause();
        } catch (NoSuchMethodException older) {
            MethodHandles.Lookup lookup = MethodHandles.lookup();
            MethodType signature = MethodType.methodType(method.getReturnType(), method.getParameterTypes());
            try {
                return lookup.findSpecial(type, method.getName(), signature, type).bindTo(self).invokeWithArguments(given == null ? NOTHING : given);
            } catch (IllegalAccessException java8) {
                Constructor<MethodHandles.Lookup> open = MethodHandles.Lookup.class.getDeclaredConstructor(Class.class);
                open.setAccessible(true);
                return open.newInstance(type).unreflectSpecial(method, type).bindTo(self).invokeWithArguments(given == null ? NOTHING : given);
            }
        }
    }
}

/**
 * Compiles the project's Java files and packs their classes in a jar, which the program holds:
 *
 * <pre>
 *   java -cp folder dev.froglet.host.Build --host host.jar          packs Loader and Host themselves
 *   java -cp folder dev.froglet.host.Build program.c program.jar program.d
 * </pre>
 *
 * What to do is written at the head of program.c, a word and its value on a line of comment, up to `// end`: `source`, `root`, `jar`,
 * `release`, and `member` for each member that frog read from a source, which the compiled class must have. program.d lists the
 * files that were read, one a line.
 */
final class Build {
    private final List<String> sources = new ArrayList<>();
    private final List<String> roots = new ArrayList<>();
    private final List<String> jars = new ArrayList<>();
    private final List<String[]> members = new ArrayList<>();
    private String release = "";

    public static void main(String[] arguments) throws Exception {
        Locale.setDefault(Locale.ENGLISH);
        if (arguments[0].equals("--host")) {
            packHost(arguments[1]);
            return;
        }
        Build build = new Build();
        build.readRequest(arguments[0]);
        if (!build.checkJars() || (!build.sources.isEmpty() && !build.compile(arguments[1], arguments[2])))
            System.exit(1);
    }

    private static void packHost(String to) throws Exception {
        Path folder = Paths.get(Build.class.getProtectionDomain().getCodeSource().getLocation().toURI()).resolve("dev/froglet/host");
        Map<String, byte[]> classes = new TreeMap<>();
        File[] files = folder.toFile().listFiles();
        for (File file : files == null ? new File[0] : files)
            if (file.getName().endsWith(".class") && !file.getName().startsWith("Build") && !file.getName().startsWith("Maven"))
                classes.put("dev/froglet/host/" + file.getName(), Files.readAllBytes(file.toPath()));
        // The loader comes first, and what it is made of: the machine is given these one by one.
        List<byte[]> loader = new ArrayList<>();
        loader.add(classes.remove("dev/froglet/host/Loader.class"));
        for (String name : classes.keySet().toArray(new String[0]))
            if (name.startsWith("dev/froglet/host/Loader"))
                loader.add(classes.remove(name));
        try (DataOutputStream out = new DataOutputStream(Files.newOutputStream(Paths.get(to + ".loader")))) {
            for (byte[] bytes : loader) {
                out.writeInt(bytes.length);
                out.write(bytes);
            }
        }
        pack(classes, to);
    }

    private void readRequest(String path) throws IOException {
        for (String written : Files.readAllLines(Paths.get(path), StandardCharsets.UTF_8)) {
            String line = written.startsWith("// ") ? written.substring(3) : written;
            int space = line.indexOf(' ');
            String word = space < 0 ? line : line.substring(0, space);
            String value = space < 0 ? "" : line.substring(space + 1);
            switch (word) {
                case "source": sources.add(value); break;
                case "root": roots.add(value); break;
                case "jar": jars.add(value); break;
                case "release": release = value; break;
                case "member": members.add(value.split(" ", 6)); break;
                case "end": return;
                default:
            }
        }
    }

    /** `jar <SHA-256> <path>`: one that is not what frog.lock says does not go into a program. */
    /** The SHA-256 of a file. */
    static String hashOf(Path file) throws Exception {
        StringBuilder hash = new StringBuilder();
        for (byte part : MessageDigest.getInstance("SHA-256").digest(Files.readAllBytes(file)))
            hash.append(String.format("%02x", part));
        return hash.toString();
    }

    private boolean checkJars() throws Exception {
        for (int k = 0; k < jars.size(); k++) {
            String hash = jars.get(k).substring(0, 64);
            String path = jars.get(k).substring(65);
            String found = hashOf(Paths.get(path));
            if (!found.equals(hash)) {
                System.err.println("error FLET1396: " + path + " is not the file frog.lock names: its SHA-256 is " + found + ", and " + hash +
                    " was expected. Delete it, then `frog install` downloads it again.");
                return false;
            }
            jars.set(k, path);
        }
        return true;
    }

    private boolean compile(String to, String known) throws Exception {
        javax.tools.JavaCompiler compiler = javax.tools.ToolProvider.getSystemJavaCompiler();
        if (compiler == null) {
            System.err.println("error FLET1392: " + System.getProperty("java.home") + " runs Java and does not compile it: install a JDK.");
            return false;
        }
        List<String> options = new ArrayList<>(Arrays.asList("-parameters", "-g", "-proc:none", "-encoding", "UTF-8", "-Xlint:-options", "-implicit:class"));
        if (!release.isEmpty()) {
            boolean isOld = System.getProperty("java.specification.version").startsWith("1.");
            options.addAll(isOld ? Arrays.asList("-source", release, "-target", release) : Arrays.asList("--release", release));
        }
        options.addAll(Arrays.asList("-classpath", String.join(File.pathSeparator, jars)));
        options.addAll(Arrays.asList("-sourcepath", String.join(File.pathSeparator, roots)));
        Map<String, byte[]> classes = new TreeMap<>();
        Set<String> read = new LinkedHashSet<>(sources);
        javax.tools.StandardJavaFileManager files = compiler.getStandardFileManager(null, Locale.ENGLISH, StandardCharsets.UTF_8);
        List<File> asked = new ArrayList<>();
        for (String source : sources)
            asked.add(new File(source));
        javax.tools.JavaCompiler.CompilationTask task = compiler.getTask(null, new Kept(files, classes, read), null, options, null, files.getJavaFileObjectsFromFiles(asked));
        if (!task.call())
            return false;
        if (!check(classes))
            return false;
        pack(classes, to);
        Files.write(Paths.get(known), read, StandardCharsets.UTF_8);
        return true;
    }

    /** A source that javac found alone: one it reads is an input of the build too. */
    private static final class Found extends javax.tools.ForwardingJavaFileObject<javax.tools.JavaFileObject> {
        private final Set<String> read;

        Found(javax.tools.JavaFileObject file, Set<String> read) {
            super(file);
            this.read = read;
        }

        javax.tools.JavaFileObject file() {
            return fileObject;
        }

        @Override public CharSequence getCharContent(boolean ignoresErrors) throws IOException {
            read.add(Paths.get(toUri()).toString());
            return super.getCharContent(ignoresErrors);
        }
    }

    /** Keeps the classes javac makes instead of writing them, and notes the sources it reads. */
    private static final class Kept extends javax.tools.ForwardingJavaFileManager<javax.tools.JavaFileManager> {
        private final Map<String, byte[]> classes;
        private final Set<String> read;

        Kept(javax.tools.JavaFileManager files, Map<String, byte[]> classes, Set<String> read) {
            super(files);
            this.classes = classes;
            this.read = read;
        }

        @Override public Iterable<javax.tools.JavaFileObject> list(Location location, String inPackage, Set<javax.tools.JavaFileObject.Kind> kinds,
                boolean deep) throws IOException {
            Iterable<javax.tools.JavaFileObject> all = super.list(location, inPackage, kinds, deep);
            if (location != javax.tools.StandardLocation.SOURCE_PATH)
                return all;
            List<javax.tools.JavaFileObject> found = new ArrayList<>();
            for (javax.tools.JavaFileObject file : all)
                found.add(new Found(file, read));
            return found;
        }

        @Override public String inferBinaryName(Location location, javax.tools.JavaFileObject file) {
            return super.inferBinaryName(location, file instanceof Found ? ((Found) file).file() : file);
        }

        @Override public boolean isSameFile(javax.tools.FileObject one, javax.tools.FileObject other) {
            return super.isSameFile(one instanceof Found ? ((Found) one).file() : one, other instanceof Found ? ((Found) other).file() : other);
        }

        @Override public javax.tools.JavaFileObject getJavaFileForOutput(Location location, String name, javax.tools.JavaFileObject.Kind kind,
                javax.tools.FileObject sibling) {
            final String path = name.replace('.', '/') + kind.extension;
            return new javax.tools.SimpleJavaFileObject(URI.create("memory:///" + path.replace("$", "%24")), kind) {
                @Override public OutputStream openOutputStream() {
                    return new ByteArrayOutputStream() {
                        @Override public void close() {
                            classes.put(path, toByteArray());
                        }
                    };
                }
            };
        }
    }

    /**
     * frog read the project's classes from their text, without a compiler: here each member it calls is held to what javac made
     * of it, so that a wrong reading is an error of the build and not of the program.
     */
    private boolean check(final Map<String, byte[]> classes) throws Exception {
        List<URL> places = new ArrayList<>();
        for (String jar : jars)
            places.add(Paths.get(jar).toUri().toURL());
        ClassLoader loader = new URLClassLoader(places.toArray(new URL[0]), ClassLoader.getSystemClassLoader().getParent()) {
            @Override protected Class<?> findClass(String name) throws ClassNotFoundException {
                byte[] bytes = classes.get(name.replace('.', '/') + ".class");
                return bytes == null ? super.findClass(name) : defineClass(name, bytes, 0, bytes.length);
            }
        };
        boolean isRight = true;
        for (String[] member : members) {
            String found = find(loader, member);
            if (found != null) {
                System.err.println("error FLET1390: frog read `" + member[1].replace('/', '.').replace('$', '.') + "." + member[2] + "` as " + member[3] + ", and javac " +
                    found + ": tell the authors of Froglet, with the file.");
                isRight = false;
            }
        }
        return isRight;
    }

    /** `how class name descriptor`: null when the class has it, else what it has. */
    private static String find(ClassLoader loader, String[] member) throws Exception {
        Class<?> type;
        try {
            type = Class.forName(member[1].replace('/', '.'), false, loader);
        } catch (ClassNotFoundException missing) {
            return "made no such class";
        }
        if (member[0].equals("field")) {
            for (java.lang.reflect.Field field : type.getDeclaredFields())
                if (field.getName().equals(member[2]) && letters(field.getType()).equals(member[3]))
                    return null;
            return "has no such field";
        }
        StringBuilder others = new StringBuilder();
        if (member[2].equals("<init>")) {
            for (Constructor<?> maker : type.getDeclaredConstructors()) {
                String own = letters(maker.getParameterTypes(), void.class);
                if (own.equals(member[3]))
                    return null;
                others.append(' ').append(own);
            }
        }
        for (Method method : type.getDeclaredMethods()) {
            if (!method.getName().equals(member[2]))
                continue;
            String own = letters(method.getParameterTypes(), method.getReturnType());
            if (own.equals(member[3]) && Modifier.isStatic(method.getModifiers()) == member[0].equals("static"))
                return null;
            others.append(' ').append(own);
        }
        return others.length() == 0 ? "has no such method" : "as" + others;
    }

    private static String letters(Class<?>[] given, Class<?> result) {
        StringBuilder all = new StringBuilder("(");
        for (Class<?> one : given)
            all.append(letters(one));
        return all.append(')').append(letters(result)).toString();
    }

    private static String letters(Class<?> type) {
        return type == void.class ? "V" : Array.newInstance(type, 0).getClass().getName().substring(1).replace('.', '/');
    }

    /** A jar whose bytes depend on nothing but its files. */
    private static void pack(Map<String, byte[]> files, String to) throws IOException {
        Path made = Paths.get(to + ".making");
        try (ZipOutputStream out = new ZipOutputStream(Files.newOutputStream(made))) {
            for (Map.Entry<String, byte[]> file : files.entrySet()) {
                ZipEntry entry = new ZipEntry(file.getKey());
                CRC32 sum = new CRC32();
                sum.update(file.getValue());
                entry.setMethod(ZipEntry.STORED);
                entry.setSize(file.getValue().length);
                entry.setCrc(sum.getValue());
                entry.setTime(315619200000L);
                out.putNextEntry(entry);
                out.write(file.getValue());
                out.closeEntry();
            }
        }
        Files.move(made, Paths.get(to), java.nio.file.StandardCopyOption.REPLACE_EXISTING);
    }
}

/**
 * Puts the Java libraries of a project in frog's cache, a folder laid out as a Maven repository, for `frog add`, `install` and `update`:
 *
 * <pre>
 *   java -cp folder dev.froglet.host.Maven cache repository answer resolver choose group:artifact:version...
 *   java -cp folder dev.froglet.host.Maven cache repository answer resolver place group:artifact:version:sha256...
 * </pre>
 *
 * `choose` has coursier, a resolver of Maven's dependencies, find every library that those asked for need, and its version; the
 * version `*` is the last one published. `place` takes exactly those named, each held to its SHA-256. `repository` is "" when nothing may be
 * downloaded, `resolver` the jar of coursier, or "" to take it from the repository. `answer` gets a line for each jar: its name, its
 * version, its SHA-256, then the libraries it needs, `group:artifact@version` each.
 */
final class Maven {
    /** coursier's Java interface, everything it needs inside; read by its names alone, so that nothing of it is needed to compile this. */
    private static final String RESOLVER = "io.get-coursier:interface", RESOLVER_VERSION = "1.0.31",
        RESOLVER_HASH = "e0ada7c299daf81d45419d25a615524de4a8b6d6e9558caa0ffa7f796a626258";

    private final Path cache;
    private final String repository;
    private final Map<String, Pom> read = new HashMap<>();

    private Maven(String cache, String repository) {
        this.cache = Paths.get(cache).toAbsolutePath();
        this.repository = repository.endsWith("/") ? repository.substring(0, repository.length() - 1) : repository;
    }

    /** What stops an install, in words for the developer. */
    private static final class Refused extends Exception {
        private static final long serialVersionUID = 1;

        Refused(String message) {
            super(message);
        }
    }

    /** A library that a POM names. */
    private static final class Needed {
        String name = "";
        String version = "";
        String scope = "";
        String type = "";
        String classifier = "";
        boolean isOptional;
    }

    /** A POM with what it inherits. */
    private static final class Pom {
        String packaging = "jar";
        String moved = "";
        final Map<String, String> properties = new HashMap<>();
        final Map<String, Needed> managed = new LinkedHashMap<>();
        final Map<String, Needed> needs = new LinkedHashMap<>();
    }

    public static void main(String[] arguments) throws Exception {
        Locale.setDefault(Locale.ENGLISH);
        Maven maven = new Maven(arguments[0], arguments[1]);
        List<String> asked = Arrays.asList(arguments).subList(5, arguments.length);
        try {
            Files.write(Paths.get(arguments[2]), arguments[4].equals("choose") ? maven.choose(arguments[3], asked) : maven.place(asked), StandardCharsets.UTF_8);
        } catch (Refused refused) {
            System.err.println(refused.getMessage());
            System.exit(1);
        }
    }

    private List<String> place(List<String> asked) throws Exception {
        List<String> answer = new ArrayList<>();
        for (String one : asked) {
            String[] parts = one.split(":");
            String name = parts[0] + ":" + parts[1];
            boolean wasHere = Files.exists(kept(name, parts[2], "jar"));
            Path jar = file(name, parts[2], "jar");
            String hash = Build.hashOf(jar);
            if (!hash.equals(parts[3])) {
                // What this command brought and frog.lock does not know is not left for other projects.
                if (!wasHere) {
                    Files.delete(jar);
                    Files.deleteIfExists(seen(address(name, parts[2], "jar")));
                }
                throw new Refused("java:" + name + " " + parts[2] + " is not the file frog.lock pins: its SHA-256 is " + hash + ", and " + parts[3] + " was expected.\n" +
                    "A published version never changes: do not use this one before you know why." + (wasHere ? " It was on this machine already: delete " + jar + ", then install again." : ""));
            }
            answer.add(name + " " + parts[2] + " " + hash);
        }
        return answer;
    }

    /** The libraries that `asked` takes, by coursier: name to version, in the order it gives them. */
    private Map<String, String> resolved(Path resolver, List<String> asked) throws Exception {
        Map<String, String> chosen = new LinkedHashMap<>();
        ClassLoader above = ClassLoader.getSystemClassLoader().getParent();
        try (URLClassLoader loader = new URLClassLoader(new URL[] { resolver.toUri().toURL() }, above)) {
            Class<?> dependency = loader.loadClass("coursierapi.Dependency"), kind = loader.loadClass("coursierapi.Repository");
            Class<?> maven = loader.loadClass("coursierapi.MavenRepository"), store = loader.loadClass("coursierapi.Cache");
            Class<?> fetch = loader.loadClass("coursierapi.Fetch"), result = loader.loadClass("coursierapi.FetchResult");
            Object wanted = Array.newInstance(dependency, asked.size());
            for (int k = 0; k < asked.size(); k++) {
                String[] parts = asked.get(k).split(":");
                Array.set(wanted, k, dependency.getMethod("of", String.class, String.class, String.class)
                    .invoke(null, parts[0], parts[1], parts[2].equals("*") ? "latest.release" : parts[2]));
            }
            Object from = Array.newInstance(kind, 1);
            Array.set(from, 0, maven.getMethod("of", String.class).invoke(null, repository.isEmpty() ? cache.toUri().toString() : repository));
            Object kept = store.getMethod("withLocation", File.class).invoke(store.getMethod("create").invoke(null), seen().toFile());
            Object asks = fetch.getMethod("create").invoke(null);
            asks = fetch.getMethod("withDependencies", wanted.getClass()).invoke(asks, wanted);
            asks = fetch.getMethod("withRepositories", from.getClass()).invoke(asks, from);
            asks = fetch.getMethod("withCache", store).invoke(asks, kept);
            Object found = fetch.getMethod("fetchResult").invoke(asks);
            Class<?> module = loader.loadClass("coursierapi.Module");
            for (Object one : (List<?>) result.getMethod("getDependencies").invoke(found)) {
                Object of = dependency.getMethod("getModule").invoke(one);
                chosen.put(module.getMethod("getOrganization").invoke(of) + ":" + module.getMethod("getName").invoke(of), (String) dependency.getMethod("getVersion").invoke(one));
            }
        } catch (InvocationTargetException failed) {
            throw new Refused(String.valueOf(failed.getCause() == null ? failed : failed.getCause().getMessage()));
        }
        return chosen;
    }

    private List<String> choose(String given, List<String> asked) throws Exception {
        Path resolver = given.isEmpty() ? file(RESOLVER, RESOLVER_VERSION, "jar") : Paths.get(given);
        String hash = Build.hashOf(resolver);
        if (!hash.equals(RESOLVER_HASH))
            throw new Refused(resolver + " is not coursier's interface " + RESOLVER_VERSION + ": its SHA-256 is " + hash + ". Delete it, then try again.");
        Map<String, String> chosen = resolved(resolver, asked);
        for (String one : asked) {
            String name = one.substring(0, one.lastIndexOf(':'));
            if (!chosen.containsKey(name)) {
                Pom pom = pom(name, one.substring(one.lastIndexOf(':') + 1), 0);
                throw new Refused(name + (pom.moved.isEmpty() ? " is not what the repository gives for it." : " has moved: ask for java:" + pom.moved + " instead."));
            }
        }
        List<String> answer = new ArrayList<>();
        for (Map.Entry<String, String> one : chosen.entrySet()) {
            Pom pom = pom(one.getKey(), one.getValue(), 0);
            boolean isAsked = asked.stream().anyMatch(each -> each.startsWith(one.getKey() + ":"));
            if (pom.packaging.equals("pom") || pom.packaging.equals("war") || pom.packaging.equals("ear")) {
                // It only brings others.
                if (isAsked)
                    throw new Refused(one.getKey() + " " + one.getValue() + " is no library: Maven calls it a '" + pom.packaging + "'. Ask for the libraries it brings.");
                continue;
            }
            StringBuilder line = new StringBuilder(one.getKey() + " " + one.getValue() + " " + Build.hashOf(file(one.getKey(), one.getValue(), "jar")));
            for (Needed needed : pom.needs.values()) {
                boolean isUsed = (needed.scope.isEmpty() || needed.scope.equals("compile") || needed.scope.equals("runtime")) && !needed.isOptional;
                if (isUsed && chosen.containsKey(needed.name))
                    line.append(' ').append(needed.name).append('@').append(chosen.get(needed.name));
            }
            answer.add(line.toString());
        }
        return answer;
    }

    /** Where coursier keeps what it downloads. */
    private Path seen() {
        return cache.resolve(".coursier");
    }

    /** The file of a library in a repository, the cache among them. */
    private static String place(String name, String version, String extension) {
        String artifact = name.substring(name.indexOf(':') + 1);
        return name.substring(0, name.indexOf(':')).replace('.', '/') + "/" + artifact + "/" + version + "/" + artifact + "-" + version + "." + extension;
    }

    private Path kept(String name, String version, String extension) {
        return cache.resolve(place(name, version, extension));
    }

    private URL address(String name, String version, String extension) throws Exception {
        return new URI(repository + "/" + place(name, version, extension)).toURL();
    }

    /** Where coursier keeps what it downloaded from `url`. */
    private Path seen(URL url) {
        return seen().resolve(url.getProtocol()).resolve(url.getAuthority() == null ? "" : url.getAuthority().replace(":", "%3A")).resolve(url.getPath().replaceFirst("^/+", ""));
    }

    /** The file of a library, downloaded when the cache does not have it. */
    private Path file(String name, String version, String extension) throws Exception {
        int colon = name.indexOf(':');
        String artifact = name.substring(colon + 1);
        for (String part : new String[] { name.substring(0, colon), artifact, version })
            if (!part.matches("[A-Za-z0-9_.+-]+") || part.contains(".."))
                throw new Refused("'" + name + " " + version + "' is not the name of a library.");
        if (version.endsWith("-SNAPSHOT"))
            throw new Refused(name + " " + version + " changes with each build of it: frog.lock cannot pin it. Ask for a published version.");
        Path kept = kept(name, version, extension);
        if (Files.exists(kept))
            return kept;
        if (repository.isEmpty())
            throw new Refused(name + " " + version + " is not on this machine: no " + kept + ".");
        URL url = address(name, version, extension);
        Path known = seen(url);
        if (known.startsWith(seen()) && Files.isRegularFile(known)) {
            Files.createDirectories(kept.getParent());
            try {
                return Files.createLink(kept, known);
            } catch (IOException | UnsupportedOperationException apart) {
                return Files.copy(known, kept);
            }
        }
        URLConnection connection = url.openConnection();
        connection.setConnectTimeout(20000);
        connection.setReadTimeout(60000);
        connection.setRequestProperty("User-Agent", "frog");
        Files.createDirectories(kept.getParent());
        Path part = Paths.get(kept + ".part");
        try (InputStream from = connection.getInputStream()) {
            Files.copy(from, part, java.nio.file.StandardCopyOption.REPLACE_EXISTING);
            long length = connection.getContentLengthLong();
            if (length >= 0 && Files.size(part) != length)
                throw new Refused("the download of " + url + " was cut: " + Files.size(part) + " bytes of " + length + ".");
            Files.move(part, kept, java.nio.file.StandardCopyOption.REPLACE_EXISTING);
        } catch (java.io.FileNotFoundException absent) {
            throw new Refused(name + " " + version + " is not in " + repository + ": no " + place(name, version, extension) + ".");
        } catch (IOException failed) {
            throw new Refused("cannot download " + url + ": " + failed + ".");
        } finally {
            Files.deleteIfExists(part);
        }
        if (extension.equals("jar"))
            System.err.println("  downloaded " + url);
        return kept;
    }

    private Pom pom(String name, String version, int depth) throws Exception {
        Pom known = read.get(name + ":" + version);
        if (known != null)
            return known;
        if (depth > 16)
            throw new Refused("the POM of " + name + " " + version + " has too many parents.");
        javax.xml.parsers.DocumentBuilderFactory factory = javax.xml.parsers.DocumentBuilderFactory.newInstance();
        // A POM is data of someone else: it reads no other file.
        factory.setFeature("http://apache.org/xml/features/disallow-doctype-decl", true);
        org.w3c.dom.Element root = factory.newDocumentBuilder().parse(file(name, version, "pom").toFile()).getDocumentElement();
        Pom pom = new Pom();
        org.w3c.dom.Element parent = child(root, "parent");
        if (parent != null) {
            Pom above = pom(text(parent, "groupId") + ":" + text(parent, "artifactId"), text(parent, "version"), depth + 1);
            pom.properties.putAll(above.properties);
            pom.managed.putAll(above.managed);
            pom.needs.putAll(above.needs);
            pom.properties.put("project.parent.version", text(parent, "version"));
            pom.properties.put("project.parent.groupId", text(parent, "groupId"));
        }
        for (org.w3c.dom.Element property : children(child(root, "properties"), null))
            pom.properties.put(property.getTagName(), property.getTextContent().trim());
        String group = name.substring(0, name.indexOf(':'));
        for (String prefix : new String[] { "project.", "pom.", "" }) {
            pom.properties.put(prefix + "groupId", group);
            pom.properties.put(prefix + "artifactId", name.substring(name.indexOf(':') + 1));
            pom.properties.put(prefix + "version", version);
        }
        if (!text(root, "packaging").isEmpty())
            pom.packaging = text(root, "packaging");
        org.w3c.dom.Element moved = child(child(root, "distributionManagement"), "relocation");
        if (moved != null)
            pom.moved = or(filled(text(moved, "groupId"), pom), group) + ":" + or(filled(text(moved, "artifactId"), pom), name.substring(name.indexOf(':') + 1)) +
                " " + or(filled(text(moved, "version"), pom), version);
        for (org.w3c.dom.Element one : children(child(child(root, "dependencyManagement"), "dependencies"), "dependency")) {
            Needed managed = needed(one, pom);
            if (managed.scope.equals("import") && managed.type.equals("pom")) {
                for (Map.Entry<String, Needed> brought : pom(managed.name, managed.version, depth + 1).managed.entrySet())
                    if (!pom.managed.containsKey(brought.getKey()))
                        pom.managed.put(brought.getKey(), brought.getValue());
            } else {
                pom.managed.put(managed.name, managed);
            }
        }
        for (org.w3c.dom.Element one : children(child(root, "dependencies"), "dependency")) {
            Needed needed = needed(one, pom);
            Needed managed = pom.managed.get(needed.name);
            if (managed != null) {
                needed.version = or(needed.version, managed.version);
                needed.scope = or(needed.scope, managed.scope);
                needed.isOptional |= managed.isOptional;
            }
            pom.needs.put(needed.name, needed);
        }
        read.put(name + ":" + version, pom);
        return pom;
    }

    private static Needed needed(org.w3c.dom.Element one, Pom pom) {
        Needed needed = new Needed();
        needed.name = filled(text(one, "groupId"), pom) + ":" + filled(text(one, "artifactId"), pom);
        needed.version = filled(text(one, "version"), pom);
        needed.scope = filled(text(one, "scope"), pom);
        needed.type = filled(text(one, "type"), pom);
        needed.classifier = filled(text(one, "classifier"), pom);
        needed.isOptional = filled(text(one, "optional"), pom).equals("true");
        return needed;
    }

    /** `${name}` as the property it names. */
    private static String filled(String text, Pom pom) {
        String made = text;
        for (int times = 0; times < 16 && made.contains("${"); times++) {
            int start = made.indexOf("${");
            int end = made.indexOf('}', start);
            String value = end < 0 ? null : pom.properties.get(made.substring(start + 2, end));
            if (value == null)
                break;
            made = made.substring(0, start) + value + made.substring(end + 1);
        }
        return made;
    }

    private static String or(String text, String other) {
        return text.isEmpty() ? other : text;
    }

    private static org.w3c.dom.Element child(org.w3c.dom.Element of, String name) {
        List<org.w3c.dom.Element> found = children(of, name);
        return found.isEmpty() ? null : found.get(0);
    }

    private static List<org.w3c.dom.Element> children(org.w3c.dom.Element of, String name) {
        List<org.w3c.dom.Element> found = new ArrayList<>();
        for (org.w3c.dom.Node node = of == null ? null : of.getFirstChild(); node != null; node = node.getNextSibling())
            if (node instanceof org.w3c.dom.Element && (name == null || ((org.w3c.dom.Element) node).getTagName().equals(name)))
                found.add((org.w3c.dom.Element) node);
        return found;
    }

    private static String text(org.w3c.dom.Element of, String name) {
        org.w3c.dom.Element found = child(of, name);
        return found == null ? "" : found.getTextContent().trim();
    }
}
