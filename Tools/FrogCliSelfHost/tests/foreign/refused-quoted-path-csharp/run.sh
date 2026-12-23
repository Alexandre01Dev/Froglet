# A folder whose name holds a `"`: the settings that the C# compiler reads have no way to write such a path, and frog says so.
export USERPROFILE="$dir/home"
mkdir 'a "b" c' && cd 'a "b" c' || exit
printf 'public static class Tools\n{\n    public static int Half(int n) => n / 2;\n}\n' > Tools.cs
printf 'using interop.csharp;\n\nimport Tools.{Half}\n\nprint(Half(4));\n' > main.flet
"$frog" run main.flet 2>&1
