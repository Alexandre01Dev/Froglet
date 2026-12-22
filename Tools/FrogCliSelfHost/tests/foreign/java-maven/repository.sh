#!/usr/bin/env bash
# Makes a Maven repository of two libraries in the folder `repository`: `words`, which needs `text`. No network.
set -eu
for bin in "${JAVA_HOME:-/none}/bin" /opt/homebrew/opt/openjdk*/bin /usr/lib/jvm/*/bin; do [ -x "$bin/javac" ] && break; done
mkdir -p made/words/com/acme/words made/text/com/acme/text
cat > made/text/Text.java <<'E'
package com.acme.text;
/** What words are made of. */
public final class Text {
    private final String held;
    public Text(String held) { this.held = held; }
    public Text twice() { return new Text(held + held); }
    @Override public String toString() { return held; }
}
E
cat > made/words/Words.java <<'E'
package com.acme.words;
import com.acme.text.Text;
import java.util.*;
public final class Words {
    private Words() { }
    /** The words of the file that is in the library. */
    public static List<Text> all() {
        List<Text> all = new ArrayList<>();
        try (Scanner file = new Scanner(Words.class.getResourceAsStream("words.txt"), "UTF-8")) { while (file.hasNext()) all.add(new Text(file.next())); }
        return all;
    }
}
E
echo "frog grenouille 🐸" > made/words/com/acme/words/words.txt
"$bin/javac" --release 8 -Xlint:-options -d made/text made/text/Text.java
"$bin/javac" --release 8 -Xlint:-options -encoding UTF-8 -cp made/text -d made/words made/words/Words.java
rm made/text/Text.java made/words/Words.java
publish() { # <artifact> <version> <the rest of its POM>
    mkdir -p "repository/com/acme/$1/$2"
    "$bin/jar" cf "repository/com/acme/$1/$2/$1-$2.jar" -C "made/$1" .
    echo "<project><parent><groupId>com.acme</groupId><artifactId>all</artifactId><version>1</version></parent><artifactId>$1</artifactId><version>$2</version>$3</project>" > "repository/com/acme/$1/$2/$1-$2.pom"
}
publish text 2.1 ""
publish words 1.0 '<dependencies><dependency><groupId>${project.groupId}</groupId><artifactId>text</artifactId></dependency><dependency><groupId>junit</groupId><artifactId>junit</artifactId><version>4</version><scope>test</scope></dependency></dependencies>'
mkdir -p repository/com/acme/all/1
echo '<project><groupId>com.acme</groupId><artifactId>all</artifactId><version>1</version><packaging>pom</packaging><properties><text.version>2.1</text.version></properties><dependencyManagement><dependencies><dependency><groupId>com.acme</groupId><artifactId>text</artifactId><version>${text.version}</version></dependency></dependencies></dependencyManagement></project>' > repository/com/acme/all/1/all-1.pom
rm -rf made
