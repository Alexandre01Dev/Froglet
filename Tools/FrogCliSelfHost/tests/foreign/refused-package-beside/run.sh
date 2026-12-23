# A package reads the files it brought: not those of a folder beside it whose name starts as its own does.
export USERPROFILE="$dir/home"
mkdir -p app/phys app/phys-private && cd app || exit
printf 'project app {\n    version = "0.1.0"\n    include std\n    dependencies { phys { path = "phys" } }\n}\n' > project.pad
printf 'project phys {\n    version = "0.1.0"\n    include std\n    capabilities ffi\n}\n' > phys/project.pad
printf 'int secret(int n);\n' > phys-private/secret.h; printf 'int secret(int n) { return 42; }\n' > phys-private/secret.c
printf 'import c "../phys-private/secret.h" as s\n\nexport fun a(): Int { return s.secret(1); }\n' > phys/phys.flet
printf 'import phys.{a}\n\nprint(a());\n' > main.flet
"$frog" install --allow-capability ffi > /dev/null
"$frog" run main.flet 2>&1
