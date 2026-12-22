package dev.froglet.rt;

import dev.froglet.FrogletException;
import java.util.ArrayDeque;
import java.util.Collections;
import java.util.IdentityHashMap;
import java.util.Set;

/**
 * What crosses from one worker to another (FROGLET_SPEC.md §10.6): a value that is immutable all the way down, which both
 * then hold, or a mutable one that its owner gives up with {@code move}. The compiler has proved it of every value whose type
 * it knows; one typed Any is looked at here.
 */
final class Crossing {
    private Crossing() {
    }

    /** What keeps the value from being shared, or null. */
    static String unshareable(Object value) {
        ArrayDeque<Object> left = new ArrayDeque<>();
        push(left, value);
        while (!left.isEmpty()) {
            Object one = left.pop();
            if (one instanceof FRecord || one instanceof FEnum || one instanceof FVector || one instanceof FDict) {
                pushParts(left, one);
            } else if (!(one instanceof Boolean || one instanceof Long || one instanceof Double || one instanceof String
                || one instanceof FrogletException || one instanceof Length || one instanceof LengthUnit
                || one instanceof FWorker || one instanceof FChannel)) {
                return described(one);
            }
        }
        return null;
    }

    /** What keeps the value from being given up; {@code isKnown} when the compiler proved what it holds immutable. */
    static String unmovable(Object value, boolean isKnown) {
        if (value instanceof FObject && ((FObject) value).$isStruct()) {
            return "a struct, which is copied on every assignment and has nothing to move";
        }
        if (value instanceof Counted && !(value instanceof FVector) && !(value instanceof FDict) || value instanceof FObject) {
            if (!isKnown) {
                ArrayDeque<Object> parts = new ArrayDeque<>();
                pushParts(parts, value);
                for (Object part : parts) {
                    String problem = unshareable(part);
                    if (problem != null) {
                        return "it holds " + problem;
                    }
                }
            }
            return null;
        }
        return unshareable(value) == null ? null : described(value) + ", which cannot move";
    }

    /** What keeps a worker's result from going back to who joins it, or null: its own memory ends with it. */
    static String unreturnable(Object value) {
        Set<Object> seen = Collections.newSetFromMap(new IdentityHashMap<Object, Boolean>());
        ArrayDeque<Object> left = new ArrayDeque<>();
        push(left, value);
        while (!left.isEmpty()) {
            Object one = left.pop();
            if (one instanceof Fn || one instanceof FFuture || one instanceof Ref) {
                return described(one);
            }
            if (one instanceof Value && seen.add(one)) {
                pushParts(left, one);
            }
        }
        return null;
    }

    private static void push(ArrayDeque<Object> left, Object value) {
        if (value != null) {
            left.push(value);
        }
    }

    private static void pushParts(ArrayDeque<Object> left, Object value) {
        if (value instanceof FRecord) {
            FRecord record = (FRecord) value;
            for (int k = 0; k < record.$fieldCount(); k++) {
                push(left, record.$field(k));
            }
        } else if (value instanceof FEnum) {
            for (Object part : ((FEnum) value).values) {
                push(left, part);
            }
        } else if (value instanceof FObject) {
            for (Object part : ((FObject) value).values()) {
                push(left, part);
            }
        } else if (value instanceof FQueue) {
            for (Object part : ((FQueue) value).items()) {
                push(left, part);
            }
        } else if (value instanceof Walked) {
            Walked walked = (Walked) value;
            for (int k = 0; k < walked.count(); k++) {
                push(left, walked.walk(k));
                if (walked instanceof Keyed && !((Value) walked).$typeName().equals("SortedSet")) {
                    push(left, ((Keyed) walked).valueAt(k));
                }
            }
        }
    }

    static String described(Object value) {
        if (value instanceof FObject) {
            return (((FObject) value).$isStruct() ? "a struct '" : "an instance of the class '") + Rt.typeName(value) + "'";
        }
        if (value instanceof Fn) {
            return "a function";
        }
        if (value instanceof FFuture) {
            return "a Future";
        }
        if (value instanceof Ref) {
            return "a reference";
        }
        return (value instanceof Counted ? "a mutable " : "a ") + Rt.typeName(value);
    }
}
