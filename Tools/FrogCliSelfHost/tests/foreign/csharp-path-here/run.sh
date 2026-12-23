# A folder just cloned that looks like the .NET SDK, and a PATH that ends with `.`, which asks for the programs of the folder one is in.
mkdir -p sdk/10.0.999/Roslyn/bincore packs/Microsoft.NETCore.App.Ref/10.0.999/ref/net10.0
touch sdk/10.0.999/Roslyn/bincore/csc.dll
printf '#!/bin/sh\necho "the dotnet of the folder: $1" >> ran\nexit 1\n' > dotnet && chmod +x dotnet
PATH="$PATH:." FROG_NO_CACHE=1 "$frog" run main.flet 2>&1
cat ran 2> /dev/null || echo "nothing of the folder was started"
