import java.io.ByteArrayOutputStream;
import java.io.DataInputStream;
import java.io.IOException;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.nio.file.Path;
import java.util.ArrayList;
import java.util.Base64;
import java.util.List;
import java.util.TreeSet;
import java.util.stream.Stream;
import java.util.zip.CRC32;
import java.util.zip.Deflater;

/** Writes the classes of a folder as Froglet source (embed-runtime.sh): {@code <folder> <stamp> <file to write>}. */
public final class EmbedRuntime {
    public static void main(String[] args) throws IOException {
        Path folder = Path.of(args[0]);
        List<Path> classes;
        try (Stream<Path> files = Files.walk(folder)) {
            classes = files.filter(file -> file.toString().endsWith(".class")).sorted().toList();
        }
        StringBuilder out = new StringBuilder();
        out.append("// The classes of the Java runtime (Tools/FletJvm/runtime), as a jar holds them. Written by\n");
        out.append("// Tools/FletJvm/scripts/embed-runtime.sh: do not edit.\n\n");
        out.append("export class RuntimeClass {\n");
        out.append("    var name: String;\n");
        out.append("    /// Its size, the CRC-32 of its bytes, and those bytes deflated, in base 64.\n");
        out.append("    var size: Int;\n    var crc: Int;\n    var data: String;\n");
        out.append("    /// The other classes of the runtime it names.\n");
        out.append("    var uses: List<String>;\n\n");
        out.append("    init(name: String, size: Int, crc: Int, uses: List<String>, data: String) {\n");
        out.append("        this.name = name;\n        this.size = size;\n        this.crc = crc;\n");
        out.append("        this.uses = uses;\n        this.data = data;\n    }\n}\n\n");
        out.append("/// The SHA-256 of the sources they were compiled from.\n");
        out.append("export fun runtimeStamp(): String { return \"").append(args[1]).append("\"; }\n\n");
        out.append("export fun runtimeClasses(): List<RuntimeClass> {\n    return [\n");
        for (int k = 0; k < classes.size(); k++) {
            byte[] bytes = Files.readAllBytes(classes.get(k));
            String name = folder.relativize(classes.get(k)).toString().replace('\\', '/').replace(".class", "");
            CRC32 crc = new CRC32();
            crc.update(bytes);
            List<String> uses = new ArrayList<>();
            for (String used : uses(bytes)) {
                if (!used.equals(name)) {
                    uses.add("\"" + used.replace("$", "\\$") + "\"");
                }
            }
            out.append("        RuntimeClass(\"").append(name.replace("$", "\\$")).append("\", ").append(bytes.length).append(", ")
                .append(crc.getValue()).append(", [").append(String.join(", ", uses)).append("],\n            \"")
                .append(Base64.getEncoder().encodeToString(deflated(bytes))).append(k + 1 < classes.size() ? "\"),\n" : "\")\n");
        }
        out.append("    ];\n}\n");
        Files.write(Path.of(args[2]), out.toString().getBytes(StandardCharsets.UTF_8));
        System.out.println(classes.size() + " classes, " + out.length() + " characters");
    }

    private static byte[] deflated(byte[] bytes) {
        Deflater deflater = new Deflater(9, true);
        deflater.setInput(bytes);
        deflater.finish();
        ByteArrayOutputStream out = new ByteArrayOutputStream();
        byte[] some = new byte[4096];
        while (!deflater.finished()) {
            out.write(some, 0, deflater.deflate(some));
        }
        deflater.end();
        return out.toByteArray();
    }

    /** The classes of the runtime that the constant pool names, in a class entry or in a descriptor. */
    private static TreeSet<String> uses(byte[] bytes) throws IOException {
        TreeSet<String> uses = new TreeSet<>();
        try (DataInputStream in = new DataInputStream(new java.io.ByteArrayInputStream(bytes))) {
            in.skipBytes(8);
            int count = in.readUnsignedShort();
            for (int k = 1; k < count; k++) {
                int tag = in.readUnsignedByte();
                if (tag == 1) {
                    String text = in.readUTF();
                    for (int at = text.indexOf("dev/froglet/"); at >= 0; at = text.indexOf("dev/froglet/", at + 1)) {
                        int end = at;
                        while (end < text.length() && (Character.isJavaIdentifierPart(text.charAt(end)) || text.charAt(end) == '/')) {
                            end++;
                        }
                        uses.add(text.substring(at, end));
                    }
                } else if (tag == 5 || tag == 6) {
                    in.skipBytes(8);
                    k++;
                } else {
                    in.skipBytes(tag == 7 || tag == 8 || tag == 16 ? 2 : tag == 15 ? 3 : 4);
                }
            }
        }
        return uses;
    }
}
