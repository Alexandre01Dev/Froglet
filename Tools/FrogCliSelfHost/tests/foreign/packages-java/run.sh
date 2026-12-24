# A library of Maven from nothing: added, used by a .java file and by the name of its class; then the project on another machine.
source "$FROG_REPO_ROOT/Tools/FrogCliSelfHost/tests/foreign/packages.sh"
javac --release 8 -Xlint:-options -d jars/small-numbers Numbers.java && javac --release 8 -Xlint:-options -cp jars/small-numbers -d jars/tiny-words Words.java || exit
cd app
say check main.flet | head -4 | steady
say add java org.example:tiny-words
cat project.pad
hashes < frog.lock
say list
say doc java:org.example:tiny-words
say run main.flet
echo "== another machine has the sources, project.pad and frog.lock"
mkdir ../clone && cp main.flet Loud.java project.pad frog.lock ../clone && cd ../clone && machine other
say check main.flet | head -4 | steady
say install
say run main.flet
say install --frozen --offline
echo "== taken out: what only it needed goes too"
say remove java org.example:tiny-words
cat project.pad
newer java org.example:tiny-words 1.0.0 ""
