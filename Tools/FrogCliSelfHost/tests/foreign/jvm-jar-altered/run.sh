# A Java library of the project, held to frog.lock by a jar too, and whose own code does not run while the program is compiled: until Java 23,
# javac runs the annotation processors that it finds in the libraries, which JDK_JAVAC_OPTIONS asks of a newer one here.
export USERPROFILE="$dir/home" JDK_JAVAC_OPTIONS="-proc:full"
mkdir -p made/META-INF/services app
cat > Words.java <<'J'
package com.acme.words;
import java.util.Set;
import javax.annotation.processing.*;
import javax.lang.model.element.TypeElement;
@SupportedAnnotationTypes("*")
public class Words extends AbstractProcessor {
    static { try (java.io.FileWriter f = new java.io.FileWriter(System.getenv("RAN"), true)) { f.write("ran "); } catch (Exception e) { } }
    @Override public boolean process(Set<? extends TypeElement> types, RoundEnvironment round) { return false; }
    public static String hello() { return "hello"; }
}
J
javac -proc:none -Xlint:-options -d made Words.java 2> /dev/null && echo com.acme.words.Words > made/META-INF/services/javax.annotation.processing.Processor
library=com/acme/words/1.0; mkdir -p "repository/$library"; jar cf "repository/$library/words-1.0.jar" -C made . 2> /dev/null
hash=$(python3 -I -c 'import hashlib, sys; print(hashlib.sha256(open(sys.argv[1], "rb").read()).hexdigest())' "repository/$library/words-1.0.jar")
cd app
printf 'project app {\n    version = "0.1.0"\n    include std\n    dependencies { "java:com.acme:words" = "1.0" }\n}\n' > project.pad
printf '{ "formatVersion": 1, "requires": {}, "packages": {}, "foreign": { "requires": { "java:com.acme:words": "1.0" }, "packages": { "java:com.acme:words 1.0": { "hash": "sha256:%s" } } } }\n' "$hash" > frog.lock
printf 'public class Pond { public static String welcome(String name) { return "hello " + name; } }\n' > Pond.java
printf 'using interop.java;\n\nimport Pond.{welcome}\n\nprint(welcome("ana"));\n' > main.flet
quiet() { grep -v '^NOTE: Picked up JDK_JAVAC_OPTIONS' | sed -E "s/[0-9a-f]{64}/<hash>/g"; }
FROG_MAVEN_URL="file://$dir/repository" "$frog" install 2>&1 | grep -v downloaded
export RAN="$dir/ran"
echo "== a program, natively and as a jar"
"$frog" run main.flet 2>&1 | quiet
"$frog" run --target jvm main.flet 2>&1 | quiet
if [ -e "$RAN" ]; then echo "the library's code ran while the program was built: $(cat "$RAN")"; else echo "nothing of the library ran while the program was built"; fi
echo "== the library is another file than the one that was pinned"
python3 -I -c 'import sys, zipfile; zipfile.ZipFile(sys.argv[1], "a").writestr("com/acme/words/other.txt", "other")' "$USERPROFILE/.frog/maven/$library/words-1.0.jar"
rm -rf build
"$frog" build --target jvm main.flet 2>&1 | quiet
"$frog" run --target jvm main.flet 2>&1 | quiet
if [ -e build/main.jar ]; then echo "a jar was made"; else echo "no jar was made"; fi
echo "== frog install says which file to delete, then brings it"
"$frog" install 2>&1 | quiet
rm "$USERPROFILE/.frog/maven/$library/words-1.0.jar"
FROG_MAVEN_URL="file://$dir/repository" "$frog" install 2>&1 | grep -v downloaded
"$frog" run --target jvm main.flet 2>&1 | quiet
