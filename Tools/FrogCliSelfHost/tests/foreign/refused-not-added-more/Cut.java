import java.util.List;
import com.google.common.base.Splitter;

public class Cut {
    public static int parts(String text) { return Splitter.on(",").splitToList(text).size(); }
}
