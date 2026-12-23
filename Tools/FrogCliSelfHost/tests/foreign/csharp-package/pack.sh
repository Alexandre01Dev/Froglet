# Makes two packages as NuGet keeps them on a machine: Tiny.Greeting, which needs Tiny.Words.
set -e
export DOTNET_NOLOGO=1 DOTNET_CLI_TELEMETRY_OPTOUT=1
sdk=$(dotnet --list-sdks | tail -1)
folder=${sdk#*\[}; folder=${folder%\]}/${sdk%% *}
references=$(ls -d "$folder"/../../packs/Microsoft.NETCore.App.Ref/*/ref/net* | tail -1)
make() { # <name> <version> <framework> <nuspec's dependencies> <C#> [reference]
    lower=$(printf %s "$1" | tr 'A-Z' 'a-z')
    place=packages/$lower/$2
    mkdir -p "$place/lib/$3"
    printf '%s' "$5" > "$1.txt"
    dotnet exec "$folder/Roslyn/bincore/csc.dll" /noconfig /nostdlib+ /nologo /target:library "/reference:$references/System.Runtime.dll" ${6:+"/reference:$6"} \
        "/out:$place/lib/$3/$1.dll" "$1.txt"
    printf '<package><metadata><id>%s</id><version>%s</version><dependencies>%s</dependencies></metadata></package>' "$1" "$2" "$4" > "$place/$lower.nuspec"
}
make Tiny.Words 1.2.0 netstandard2.0 '' 'namespace Tiny { public static class Words { public static string Hello() { return "hello"; } } }'
make Tiny.Greeting 2.0.0 net8.0 \
    '<group targetFramework=".NETStandard2.0"><dependency id="Nothing.Here" version="9.0.0" /></group><group targetFramework="net8.0"><dependency id="Tiny.Words" version="1.1.0" /><dependency id="System.Buffers" version="4.5.1" /></group>' \
    'namespace Tiny { public static class Greeting { public static string To(string name) { return Words.Hello() + " " + name; } } }' \
    packages/tiny.words/1.2.0/lib/netstandard2.0/Tiny.Words.dll
