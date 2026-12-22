package dev.froglet.rt;

/** {@code Result<T, E>}: Ok(value) or Err(error). Futures make some too. */
public final class Result extends FEnum {
    public static final int OK = 0;

    public Result(int tag, String variant, Object[] values) {
        super(tag, variant, values);
    }

    public static Result ok(Object value) {
        return new Result(OK, "Ok", new Object[] {value});
    }

    public static Result err(Object error) {
        return new Result(1, "Err", new Object[] {error});
    }

    @Override
    protected String $typeName() {
        return "Result";
    }
}
