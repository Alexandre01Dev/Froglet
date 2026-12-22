package dev.froglet.rt;

import dev.froglet.FrogletException;
import java.util.Arrays;

/** The members of the built-in types, found by name on a value whose type is only known when the program runs. */
public final class Members {
    private Members() {
    }

    private static FrogletException missing(Object receiver, String kind, String name) {
        return Rt.fail("FLET3004", "Type '" + Rt.typeName(receiver) + "' has no " + kind + " '" + name + "'.");
    }

    public static Object get(Object receiver, String name) {
        if (receiver instanceof String) {
            String text = (String) receiver;
            switch (name) {
                case "length":
                    return (long) text.length();
                case "isEmpty":
                    return text.isEmpty();
                case "utf8Length":
                    return Text.utf8Length(text);
                default:
                    throw missing(receiver, "property", name);
            }
        }
        if (name.equals("length") && receiver instanceof Counted) {
            return (long) ((Counted) receiver).count();
        }
        if (receiver instanceof FList && name.equals("last")) {
            return ((FList) receiver).last();
        }
        if (receiver instanceof FDeque && (name.equals("front") || name.equals("back"))) {
            return name.equals("front") ? ((FDeque) receiver).front() : ((FDeque) receiver).back();
        }
        if (receiver instanceof FVector && name.equals("last")) {
            return ((FVector) receiver).last();
        }
        if (receiver instanceof FSorted && (name.equals("first") || name.equals("last"))) {
            return name.equals("first") ? ((FSorted) receiver).first() : ((FSorted) receiver).last();
        }
        if (receiver instanceof Length && name.equals("value")) {
            return ((Length) receiver).value;
        }
        if (receiver instanceof Length && name.equals("unit")) {
            return new LengthUnit(((Length) receiver).unit);
        }
        if (receiver instanceof FrogletException || receiver instanceof FObject) {
            Object part = errorPart(receiver, name);
            if (part != null) {
                return part;
            }
        }
        if (receiver instanceof FRecord) {
            int field = Arrays.asList(((FRecord) receiver).$fieldNames().split(",")).indexOf(name);
            if (field >= 0) {
                return ((FRecord) receiver).$field(field);
            }
        }
        if (receiver instanceof Native) {
            return ((Native) receiver).member(name, null);
        }
        throw missing(receiver, "property", name);
    }

    /** {@code code}, {@code message} or {@code filePath} of an Error, built in or of a class of the program. */
    private static Object errorPart(Object error, String name) {
        if (error instanceof FObject) {
            return ((FObject) error).fieldNamed(name);
        }
        FrogletException failure = (FrogletException) error;
        switch (name) {
            case "code":
                return failure.code();
            case "message":
                return String.valueOf(failure.getMessage());
            case "filePath":
                StackTraceElement[] trace = failure.getStackTrace();
                return trace.length > 0 ? String.valueOf(trace[0].getFileName()) : "";
            default:
                return null;
        }
    }

    public static String errorCode(Object error) {
        return (String) get(error, "code");
    }

    public static String errorMessage(Object error) {
        return (String) get(error, "message");
    }

    /** A call of a method that no class of the program has. */
    public static Object missing(Object receiver, Object[] arguments, String name) {
        throw Rt.noMethod(receiver, name);
    }

    /** The method {@code name} of a value, with these arguments. A Void method gives null. */
    public static Object call(Object receiver, Object[] a, String name) {
        Object result = receiver instanceof String ? ofString((String) receiver, name, a)
            : receiver instanceof FList ? ofList((FList) receiver, name, a)
            : receiver instanceof FMap ? ofMap((FMap) receiver, name, a)
            : receiver instanceof FSet ? ofSet((FSet) receiver, name, a)
            : receiver instanceof FDeque ? ofDeque((FDeque) receiver, name, a)
            : receiver instanceof FQueue ? ofQueue((FQueue) receiver, name, a)
            : receiver instanceof FSlots ? ofSlots((FSlots) receiver, name, a)
            : receiver instanceof FVector ? ofVector((FVector) receiver, name, a)
            : receiver instanceof FDict ? ofDict((FDict) receiver, name, a)
            : receiver instanceof FSorted ? ofSorted((FSorted) receiver, name, a)
            : receiver instanceof FFuture ? ofFuture((FFuture) receiver, name, a)
            : receiver instanceof Native ? ((Native) receiver).member(name, a)
            : Rt.isNumber(receiver) && name.equals("toFixed") ? Text.toFixed(receiver, a[0])
            : MISSING;
        if (result == MISSING) {
            throw missing(receiver, "method", name);
        }
        return result;
    }

    /** What a type gives for a name it has no method of. */
    static final Object MISSING = new Object();

    private static Object ofString(String text, String name, Object[] a) {
        switch (name) {
            case "contains":
                return Text.contains(text, a[0]);
            case "startsWith":
                return Text.startsWith(text, a[0]);
            case "endsWith":
                return Text.endsWith(text, a[0]);
            case "indexOf":
                return Text.indexOf(text, a[0]);
            case "substring":
                long start = a[0] instanceof Long ? (Long) a[0] : -1;
                return a.length == 1 ? Text.substring(text, start)
                    : Text.substring(text, start, a[1] instanceof Long ? (Long) a[1] : -1);
            case "replace":
                return Text.replace(text, a[0], a[1]);
            case "trim":
                return Text.trim(text);
            case "toUpper":
                return Text.toUpper(text);
            case "toLower":
                return Text.toLower(text);
            case "repeat":
                return Text.repeat(text, a[0]);
            case "padStart":
            case "padEnd":
                return Text.pad(text, a[0], a.length > 1 ? a[1] : " ", name.equals("padStart"));
            default:
                return MISSING;
        }
    }

    private static Object ofList(FList list, String name, Object[] a) {
        switch (name) {
            case "add":
                list.add(a[0]);
                return null;
            case "removeAt":
                return list.removeAt(a[0]);
            case "contains":
                return list.contains(a[0]);
            case "indexOf":
                return list.indexOf(a[0]);
            case "clear":
                list.clear();
                return null;
            case "pop":
                return list.pop();
            case "join":
                return list.join(a.length > 0 ? a[0] : "");
            case "resize":
                list.resize(a[0], a[1]);
                return null;
            case "truncate":
                list.truncate(a[0]);
                return null;
            case "sort":
                if (a.length > 0) {
                    list.sort(a[0]);
                } else {
                    list.sort();
                }
                return null;
            default:
                return MISSING;
        }
    }

    private static Object ofMap(FMap map, String name, Object[] a) {
        switch (name) {
            case "containsKey":
                return map.containsKey(a[0]);
            case "get":
                return map.get(a[0], a.length > 1 ? a[1] : null);
            case "set":
                map.set(a[0], a[1]);
                return a[1];
            case "remove":
                return map.remove(a[0]);
            case "clear":
                map.clear();
                return null;
            default:
                return MISSING;
        }
    }

    private static Object ofSet(FSet set, String name, Object[] a) {
        switch (name) {
            case "add":
                return set.add(a[0]);
            case "remove":
                return set.remove(a[0]);
            case "contains":
                return set.contains(a[0]);
            case "clear":
                set.clear();
                return null;
            default:
                return MISSING;
        }
    }

    private static Object ofDeque(FDeque deque, String name, Object[] a) {
        switch (name) {
            case "pushFront":
                deque.pushFront(a[0]);
                return null;
            case "pushBack":
                deque.pushBack(a[0]);
                return null;
            case "popFront":
                return deque.popFront();
            case "popBack":
                return deque.popBack();
            case "clear":
                deque.clear();
                return null;
            default:
                return MISSING;
        }
    }

    private static Object ofQueue(FQueue queue, String name, Object[] a) {
        switch (name) {
            case "push":
                queue.push(a[0], a[1]);
                return null;
            case "pop":
                return queue.pop();
            case "peek":
                return queue.peek();
            case "clear":
                queue.clear();
                return null;
            default:
                return MISSING;
        }
    }

    private static Object ofSlots(FSlots slots, String name, Object[] a) {
        switch (name) {
            case "insert":
                return slots.insert(a[0]);
            case "get":
                return slots.get(a[0]);
            case "contains":
                return slots.contains(a[0]);
            case "set":
                return slots.set(a[0], a[1]);
            case "remove":
                return slots.remove(a[0]);
            case "handleAt":
                return slots.handleAt(a[0]);
            case "clear":
                slots.clear();
                return null;
            default:
                return MISSING;
        }
    }

    private static Object ofVector(FVector vector, String name, Object[] a) {
        switch (name) {
            case "add":
                return vector.add(a[0]);
            case "set":
                return vector.set(a[0], a[1]);
            case "removeLast":
                return vector.removeLast();
            case "contains":
                return vector.contains(a[0]);
            default:
                return MISSING;
        }
    }

    private static Object ofDict(FDict dict, String name, Object[] a) {
        switch (name) {
            case "containsKey":
                return dict.containsKey(a[0]);
            case "get":
                return dict.get(a[0], a.length > 1 ? a[1] : null);
            case "set":
                return dict.set(a[0], a[1]);
            case "remove":
                return dict.remove(a[0]);
            default:
                return MISSING;
        }
    }

    private static Object ofSorted(FSorted sorted, String name, Object[] a) {
        boolean isMap = sorted.$typeName().equals("SortedMap");
        switch (isMap && !name.equals("add") && !name.equals("contains") ? name : isMap ? "" : name) {
            case "add":
                return sorted.add(a[0]);
            case "contains":
            case "containsKey":
                return sorted.containsKey(a[0]);
            case "get":
                return sorted.get(a[0], a.length > 1 ? a[1] : null);
            case "set":
                sorted.set(a[0], a[1]);
                return a[1];
            case "remove":
                return sorted.remove(a[0]);
            case "floor":
                return sorted.floor(a[0]);
            case "ceiling":
                return sorted.ceiling(a[0]);
            case "range":
                return sorted.range(a[0], a[1]);
            case "clear":
                sorted.clear();
                return null;
            default:
                return MISSING;
        }
    }

    private static Object ofFuture(FFuture future, String name, Object[] a) {
        switch (name) {
            case "then":
                FFuture.then(future, a[0]);
                return null;
            case "detach":
                future.detach();
                return null;
            case "cancel":
                return future.cancel();
            default:
                return MISSING;
        }
    }
}
