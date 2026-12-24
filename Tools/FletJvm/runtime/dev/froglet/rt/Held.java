package dev.froglet.rt;

/**
 * An object that lives in a library compiled for the machine: an instance of the class that frog writes for its class stands
 * for it, and for it alone. The library lets go of the object once nothing in Java holds that instance any more.
 */
public abstract class Held extends FObject {
    /** What the library knows it by. The bridge reads it from the instance, which is then in use until the call ends. */
    long $handle;

    protected abstract Library $library();

    /** For a constructor: the object that the library made. */
    protected final void $hold(long handle) {
        $library().hold(this, handle);
    }

    @Override
    final void $letGo() {
        $library().release(this);
    }

    /** What the library knows it by, for a call. */
    final long $lent() {
        long handle = $handle;
        if (handle == 0) {
            throw new IllegalStateException(Library.GONE);
        }
        return handle;
    }

    @Override
    protected String $kinds() {
        return $typeName();
    }

    // Its fields are the library's.

    @Override
    protected final String $fieldNames() {
        return "";
    }

    @Override
    protected final Object $field(int index) {
        return null;
    }

    @Override
    protected final void $setField(int index, Object value) {
    }
}
