import com.acme.text.Text;
import java.util.Locale;

/** A file of the project that uses a library. */
public class Shout {
    public static Text loud(Text text) { return new Text(text.toString().toUpperCase(Locale.ROOT) + "!"); }
}
