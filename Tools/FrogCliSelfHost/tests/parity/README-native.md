# Checking the native frog

Use an absolute executable from selfcompile.sh. A bare frog can be a .NET launcher.
The existing hosted tests and bootstrap stages can still need that separate executable.

    python3 -I Tools/FrogCliSelfHost/tests/parity/commands.py --check
    python3 -I Tools/FrogCliSelfHost/tests/parity/registry_cli.py "$NATIVE"

Pass --reference followed by the full C# executable path for a separate, equivalent run.
The two inputs must refer to different files. The test script gives each executable its
own temporary home, registry, projects and PATH. It checks files, JSON and error codes.
Use --group with one or more of info, install, corrupt, migrate, moved, vm, bytecode, systems, greet,
renamed, shims and compatibility to narrow a run. Repeat --group for each selection. Assertions must be enabled.
The shims group checks that removing a project launcher never uninstalls an account tool.
It also tests project selection and pruning after a temporary project has moved.

The optional kit group runs only with --unbound followed by the path to the reviewed
Unbound-Frog/registry folder. This test runs the kit's native code with the account's
rights. It first verifies that approving ffi alone leaves no installed tool. It then
approves that specific package, runs the test command and checks removal. No test
needs the user's default registry, tokens, setup or installed tools.

The source inventory follows runCli, dispatch and runPorted. The presence of an
option means that the scanner found a read, possibly in shared code. It gives no
guarantee that a value, a flag combination or a platform is supported.
