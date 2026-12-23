import java.io.File;
import java.lang.reflect.*;
import java.net.URL;
import java.net.URLClassLoader;
import java.util.*;
import java.util.jar.JarFile;

/** Says what of a library's Java classes is in one of two jars only: SameApi one.jar other.jar. */
public class SameApi {
    static TreeSet<String> publicParts(String jar) throws Exception {
        TreeSet<String> parts = new TreeSet<>();
        try (JarFile file = new JarFile(jar); URLClassLoader loader = new URLClassLoader(new URL[] {new File(jar).toURI().toURL()}, null)) {
            for (Enumeration<java.util.jar.JarEntry> all = file.entries(); all.hasMoreElements(); ) {
                String name = all.nextElement().getName();
                if (!name.endsWith(".class") || name.startsWith("dev/froglet/rt/")) continue;
                Class<?> type = Class.forName(name.substring(0, name.length() - 6).replace('/', '.'), false, loader);
                if (type.isSynthetic()) continue;
                String own = type.getName();
                parts.add((Modifier.isPublic(type.getModifiers()) ? "public " : "") + (Modifier.isFinal(type.getModifiers()) ? "final " : "")
                    + (type.isInterface() ? "interface " : type.isEnum() ? "enum " : "class ") + own);
                for (Class<?> above = type.getSuperclass(); above != null; above = above.getSuperclass())
                    if (!above.getName().startsWith("dev.froglet.rt.") && !above.isSynthetic()) parts.add(own + " extends " + above.getName());
                for (Class<?> one : faces(type, new HashSet<>()))
                    if (!one.getName().startsWith("dev.froglet.rt.")) parts.add(own + " is a " + one.getName());
                for (Field field : type.getDeclaredFields())
                    if (Modifier.isPublic(field.getModifiers()) && !field.isSynthetic()) parts.add(field.toGenericString());
                for (Method method : type.getDeclaredMethods())
                    if (Modifier.isPublic(method.getModifiers()) && !method.isSynthetic() && !method.getName().contains("$")) parts.add(method.toGenericString() + names(method));
                for (Constructor<?> made : type.getDeclaredConstructors())
                    if (Modifier.isPublic(made.getModifiers()) && !made.isSynthetic()) parts.add(made.toGenericString() + names(made));
            }
        }
        return parts;
    }

    static Set<Class<?>> faces(Class<?> type, Set<Class<?>> found) {
        for (Class<?> at = type; at != null; at = at.getSuperclass())
            for (Class<?> one : at.getInterfaces())
                if (found.add(one)) faces(one, found);
        return found;
    }

    static String names(Executable made) {
        StringBuilder names = new StringBuilder();
        for (Parameter one : made.getParameters()) names.append(' ').append(one.getName());
        return names.toString();
    }

    public static void main(String[] args) throws Exception {
        TreeSet<String> first = publicParts(args[0]), second = publicParts(args[1]);
        TreeSet<String> all = new TreeSet<>(first);
        all.addAll(second);
        int same = 0;
        for (String part : all) {
            if (!second.contains(part)) System.out.println("only in the first: " + part);
            else if (!first.contains(part)) System.out.println("only in the second: " + part);
            else same++;
        }
        System.out.println(same + " parts are the same, " + (all.size() - same) + " are not");
    }
}
