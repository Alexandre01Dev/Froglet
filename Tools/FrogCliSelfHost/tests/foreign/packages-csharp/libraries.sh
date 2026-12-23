# Compiles the libraries that the registry puts in its two packages.
set -e
export DOTNET_NOLOGO=1 DOTNET_CLI_TELEMETRY_OPTOUT=1
sdk=$(dotnet --list-sdks | tail -1)
folder=${sdk#*\[}; folder=${folder%\]}/${sdk%% *}
references=$(ls -d "$folder"/../../packs/Microsoft.NETCore.App.Ref/*/ref/net* | tail -1)
make() { # <name> <C#> [reference]
    printf '%s' "$2" > "$1.txt"
    dotnet exec "$folder/Roslyn/bincore/csc.dll" /noconfig /nostdlib+ /nologo /nullable:enable /target:library "/reference:$references/System.Runtime.dll" ${3:+"/reference:$3"} "/out:$1.dll" "$1.txt"
}
make Small.Numbers 'namespace Small { public static class Numbers { public static int Twice(int n) => n * 2; } }'
make Tiny.Words 'namespace Tiny { public static class Words { public static string Shout(string text) => text.ToUpperInvariant() + "!"; public static int Twice(int n) => Small.Numbers.Twice(n); } }' Small.Numbers.dll
