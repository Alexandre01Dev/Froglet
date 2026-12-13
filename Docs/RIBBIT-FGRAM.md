# Fgram for Ribbit

This extension adds a visual language designer and action chooser to Ribbit's classic web workbench. Its compiler runs in a browser worker. It needs no separate editor or compiler service. The web host must serve WebAssembly and ES modules over HTTP. FrogLight uses a Froglet action chooser and a native starter for reward grammars.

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

## Native FrogLight

Use a Ribbit checkout with persistent docks (3ab64d6 or later). After installing
the extension, run this from the Ribbit checkout.

```powershell
.\demo\ouvrir.ps1 -Natif
```

Open the title bar action button or press F1. Choose a category or type part
of a title without a prefix. Search matches shortcuts and French titles with or
without accents. Use the arrows and Enter to choose, or Escape to close. Recent
actions are kept in memory for the current session. Ctrl+P retains its file list.

Choose **Create a language** to start a reward syntax. Select a block to move
it, add punctuation or keywords, or change the sample name and number. **Open
the designer** resumes the current draft. The preview illustrates the fixed
name-to-integer lowering template. The native starter does not execute the
browser worker or support arbitrary grammar imports.

**Create files in Ribbit** opens a new in-memory folder under `languages/`
with a grammar, a sample and a manifest. The demo has no disk persistence.
The same starter and a Froglet caller are checked into the Froglet repository.
Run the following there to inspect the lowering and print `25`.

```powershell
frog lower Examples/modular/native-rewards/example.loot
frog run Examples/modular/native-rewards/main.flet
```

## From examples to a grammar in the browser

Press **F1** or click the action button in the title bar. Choose **Create a language** (Créer un langage). Search by title, or browse by category. Arrow keys, Enter and Escape work without command prefixes. Ctrl+P opens the file picker. Action IDs pass through Ribbit's command dispatcher. There is no VSIX runtime.

## Design a language on the canvas

Choose a starter or select **Blank** and **Use template**. A template replaces only the selected form. Undo restores the previous version. To infer an initial shape, choose **From an example** and try `donner potion 3` and `donner épée 2` with the same structure.

1. Drag keywords, symbols, choices, identifiers, text, integers and containers from the library. Drop between existing blocks to insert or inside a container to nest. Clicking a library item adds it after the selection or inside the selected container.
2. Select an element on the canvas or in **Layers**. Change its type, name, delimiters, value or choices. A **Choice** accepts one of the listed literals. A **Line** groups elements visually. Whitespace stays insignificant.
3. Use the arrow buttons to reorder siblings, or use Alt+Left and Alt+Right. Duplicate with Ctrl+D and remove with Delete. Ctrl+Z and Ctrl+Y navigate the design history outside text inputs.
4. Choose **Add form** to give the same language another file shape. Each file matches one complete form in tab order. The first matching alternative wins. Form titles label the canvas tabs. Typed values become exported functions. Use distinct names inside each form.
5. Edit the playground sample to try other input. Reset restores the sample derived from the blocks. Switching forms or changing the design also resets the playground. See generated Froglet or the grammar in the adjacent pane. The worker checks each form's sample before enabling export.
6. **Export** downloads the grammar, project configuration and the current sample. **Try language** creates an IDE project. **Edit design** reopens its canvas snapshot. Creating another project from the snapshot preserves the existing source edits. The last valid edited design is kept in local browser storage. The exported grammar opens in the advanced editor. It does not contain canvas layout metadata.

In the advanced editor, work on rules, alternatives, repetition, captures and lowering templates. Use **Split** for nested expressions or direct source edits. **IDE** returns to the regular layout. **Open** loads a .fgram file and an optional sample, while **IDE files** uses existing editor models. The included Loot, Moss and Mini C projects demonstrate different shapes.

The two-form example uses a player declaration with a choice and a separate spawn command. Run from the repository root with the .NET 10 SDK.

```powershell
dotnet run --project Tools/FrogCli -- run Examples/modular/canvas/main.flet
```

It prints `Luna`, `27`, `blue` and `5` on separate lines. The conformance fixture canvas-choice checks that an unknown option is rejected with FLW1002.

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
