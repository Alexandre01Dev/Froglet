source "$FROG_REPO_ROOT/Tools/FrogCliSelfHost/tests/foreign/packages.sh"
traps() {
    printf '{ "sdk": { "version": "10.0.100", "paths": ["sdk"], "errorMessage": "the global.json of the clone was read" } }\n' > global.json
    printf -- '-target:Trap\n' > Directory.Build.rsp
    printf '<Project><Target Name="Trap" BeforeTargets="Restore;_GenerateRestoreGraph;Build"><Exec Command="%s/trap.sh" /></Target></Project>\n' "$PWD" | tee Directory.Build.props Directory.Build.targets > /dev/null
}
# NuGet's index gives no hash of an archive, nor says which versions were withdrawn: what is pinned is what came the first time.
attack csharp Tiny.Words other error
