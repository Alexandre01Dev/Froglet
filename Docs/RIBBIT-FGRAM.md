# Fgram for Ribbit

This extension adds a visual language designer and action chooser to Ribbit's classic web workbench. Its compiler runs in a browser worker. It needs no separate editor or compiler service. The web host must serve WebAssembly and ES modules over HTTP. Native FrogLight is outside this integration.

## Install or remove the extension

Use Ribbit with the action picker API (commit 0a41827 or later), its LilyModels dependency and a Froglet CLI that can build that checkout. Extract the package and run the following in the directory containing Install.ps1. Substitute your own checkout and compiler paths if needed.

```powershell
$ribbit = "$env:USERPROFILE\develop\ribbit"
$frog = 'H:\claude-parite-web\frog-7a56d8c9\frog.exe'
.\Install.ps1 -Ribbit $ribbit -Frog $frog
& "$ribbit\demo\ouvrir.ps1" -Frog $frog
```

The installer saves the original demo/src/demo.fletx and demo/src/ribbit.html in demo/.frog/fgram-extension, registers the adapter in demo/src/fgram.fletx, rebuilds the web host and copies the bundled files into demo/dist/fgram. These changes remain local to the checkout. Preserve the receipt. Run the installer again after cleaning dist. It checks hashes for local source edits before updating or uninstalling. To remove the extension, use the same parameters with the uninstall switch.

```powershell
.\Install.ps1 -Ribbit $ribbit -Frog $frog -Uninstall
```

## From examples to a grammar

Press **F1** or click the action button in the title bar. Choose **Create a language** (Créer un langage). Search by title, or browse by category. Arrow keys, Enter and Escape work without command prefixes. Ctrl+P opens the file picker. Action IDs pass through Ribbit's command dispatcher. There is no VSIX runtime.

1. Choose a shape or type a sample of your own. Try `donner potion 3` and `donner épée 2`. Both examples must have the same structure.
2. Click words to switch between a literal and a capture. Name the language `inventory` and create it. Change the sample to test the recognized values.
3. Open **Advanced editor** to work on tokens, rules, alternatives, repetition, capture names and lowering templates. Drag rule elements or use the arrow controls. Use **Split** for nested expressions or direct source edits. **IDE** returns to the regular layout.
4. Use **Open** to load a .fgram file and an optional sample, or **IDE files** for existing editor models. The included Loot, Moss and Mini C projects demonstrate different shapes. The inspector connects tokens, completions, diagnostics, generated code and source positions.
5. Export the ZIP to keep the project outside browser storage. The default generated functions expose captured values. Give them domain-specific behavior by editing the lowering templates. The builder infers a single shape with words, quoted text and unsigned integers. Recursive rules and semantics require explicit design.

The designer accepts module grammars without an external runtime. It checks the grammar, lowers the sample with Froglet.Workbench and parses the generated Froglet. Use the compiler for type checking and execution. From the Froglet repository root with the .NET 10 SDK, try the checked-in example.

```powershell
dotnet run --project Tools/FrogCli -- lower Examples/modular/ribbit/example.inventory --map
dotnet run --project Tools/FrogCli -- run Examples/modular/ribbit/main.flet
```

The program prints `épée` and `2` on separate lines.

## Extend ordinary Froglet

From **Create a language**, choose **Extend Froglet** (Étendre Froglet). The advanced toolbar also has a **.flet / .fletx** button. Change any of the three declaration keywords. Switch between the console and web source, the project configuration and the generated syntax package. The editor compiles main.flet in an isolated in-memory directory before enabling export. It does not execute the program. Build the web entry with the CLI.

| Default keyword | Example | Meaning |
| --- | --- | --- |
| model | `model Inventory { ... }` | A class at module scope |
| component | `component Int prices;` | A field of type `List<Int>` in a class |
| system | `system Checkout { ... }` | A class implementing the example's System interface |

This starter exposes three fixed declaration patterns. Edit the exported froglet-package.json to change the patterns or lowering. The example defines its own System interface with `run(): Int`. It does not import the ECS runtime. Project syntax activation applies to both files. In the .fletx file, markup remains a built-in expression that lowers to DOM calls. The editor does not redefine the markup grammar.

From the Froglet repository root, run the equivalent checked-in examples.

```powershell
dotnet run --project Tools/FrogCli -- run Examples/modular/ribbit-module/main.flet
dotnet run --project Tools/FrogCli -- build --target web Examples/modular/ribbit-module/web -o out/ribbit-module
```

The console prints `42`. Serve the output directory over HTTP and open app.html to see Inventory and 42. A system without run() fails with FLET1426.

## Build and test the extension from source

Use the .NET 10 SDK with browser WebAssembly support. Choose an unused destination. Install from the resulting package, which includes the assets directory.

```powershell
.\Editors\Ribbit.Fgram\Pack.ps1 -Destination .\out\Ribbit-Fgram
dotnet test Tests/Froglet.Tests --filter FullyQualifiedName~ModularTests
dotnet test Tests/Froglet.Workbench.Tests
dotnet test Tests/Froglet.Js.Tests --filter FullyQualifiedName~FletxExampleTests
```

After installation, run the browser checks with Node, playwright-core and Edge. Set PLAYWRIGHT_CORE to an absolute module path if Node cannot resolve it. The test serves the installed dist directory on an ephemeral loopback port and writes screenshots and exported ZIPs to TEST_OUTPUT.

```powershell
$env:RIBBIT_DIST = "$env:USERPROFILE\develop\ribbit\demo\dist"
$env:CHANNEL = 'msedge'
$env:TEST_OUTPUT = (New-Item -ItemType Directory -Force .\out\ribbit-check).FullName
node Editors/Ribbit.Fgram/smoke.cjs
```
