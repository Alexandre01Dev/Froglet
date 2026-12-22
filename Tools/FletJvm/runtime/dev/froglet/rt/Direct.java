package dev.froglet.rt;

/**
 * The members of String, List, Map, Set and Deque that a program calls most, for a receiver whose type is known when
 * compiling. {@link Members} has all of them, found by name.
 */
public final class Direct {
    private Direct() {
    }

    public static long length(Object text) {
        return ((String) text).length();
    }

    public static boolean isEmpty(Object text) {
        return ((String) text).isEmpty();
    }

    public static boolean contains(Object text, Object part) {
        return Text.contains((String) text, part);
    }

    public static boolean startsWith(Object text, Object part) {
        return Text.startsWith((String) text, part);
    }

    public static boolean endsWith(Object text, Object part) {
        return Text.endsWith((String) text, part);
    }

    public static long indexOf(Object text, Object part) {
        return Text.indexOf((String) text, part);
    }

    public static String substring(Object text, long start) {
        return Text.substring((String) text, start);
    }

    public static String substring(Object text, long start, long length) {
        return Text.substring((String) text, start, length);
    }

    public static String trim(Object text) {
        return Text.trim((String) text);
    }

    public static long size(Object list) {
        return ((FList) list).size;
    }

    public static void add(Object list, Object value) {
        ((FList) list).add(value);
    }

    public static Object pop(Object list) {
        return ((FList) list).pop();
    }

    public static Object last(Object list) {
        return ((FList) list).last();
    }

    public static Object removeAt(Object list, Object index) {
        return ((FList) list).removeAt(index);
    }

    public static boolean listContains(Object list, Object value) {
        return ((FList) list).contains(value);
    }

    public static long listIndexOf(Object list, Object value) {
        return ((FList) list).indexOf(value);
    }

    public static void clear(Object list) {
        ((FList) list).clear();
    }

    public static boolean containsKey(Object map, Object key) {
        return ((FMap) map).containsKey(key);
    }

    public static Object get(Object map, Object key) {
        return ((FMap) map).get(key);
    }

    public static Object get(Object map, Object key, Object otherwise) {
        return ((FMap) map).get(key, otherwise);
    }

    public static Object set(Object map, Object key, Object value) {
        ((FMap) map).set(key, value);
        return value;
    }

    public static boolean remove(Object map, Object key) {
        return ((FMap) map).remove(key);
    }

    public static boolean setAdd(Object set, Object value) {
        return ((FSet) set).add(value);
    }

    public static boolean setContains(Object set, Object value) {
        return ((FSet) set).contains(value);
    }

    public static boolean setRemove(Object set, Object value) {
        return ((FSet) set).remove(value);
    }

    public static void pushBack(Object deque, Object value) {
        ((FDeque) deque).pushBack(value);
    }

    public static void pushFront(Object deque, Object value) {
        ((FDeque) deque).pushFront(value);
    }

    public static Object popFront(Object deque) {
        return ((FDeque) deque).popFront();
    }

    public static Object popBack(Object deque) {
        return ((FDeque) deque).popBack();
    }
}
