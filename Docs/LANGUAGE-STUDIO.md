# Ribbit Language Studio

Ribbit Language Studio is a local web application for designing module languages.
The three editor panes use Ribbit Embed. The preview calls the same FgramReader and WorkbenchEngine
as the compiler. Editing a grammar or sample refreshes the generated Froglet and diagnostics.

## Start the application

On Windows with the .NET 10 SDK and Ribbit built in `%USERPROFILE%\develop\ribbit\embed\dist`,
run this from the Froglet repository root.

```powershell
dotnet run --project Tools/FrogletLanguageStudio
```

For another Ribbit checkout, point MSBuild at the directory containing `embed.html`,
`embed.js`, `froglet-page.js` and `ribbit.css`.

```powershell
dotnet publish Tools/FrogletLanguageStudio -c Release -p:RibbitDist="D:\ribbit\embed\dist" -o .\studio-build
.\studio-build\FrogletLanguageStudio.exe
```

The published folder includes Ribbit and the sample files. It requires the ASP.NET Core 10 runtime.
The executable opens the default browser on http://127.0.0.1:51739. Close the console or press Ctrl+C
to stop the server. Use `--no-browser` to skip launching the browser or `--port 0` for a free port.
The server accepts loopback requests and works on submitted text. It never runs the generated program.

## Try a language

1. Open **Loot tables**. Change `ruby` to `gem` in the sample and watch the exported function change.
2. Select a token in **Tokens** to reveal it. **Completions** tests the end of the sample or the start of
   a chosen token. Select the position of `at` to see the suggestion after `drop gem`.
3. Select a **Source map** entry to locate a verbatim substitution in both panes.
   Remove a required word and select the diagnostic in **Problems** to navigate to its location.
4. Choose **Moss styles** or **Mini C** to try another grammar. **New** creates a greeting language
   with a custom name and extension. **Open** accepts one grammar and optionally one sample together.
5. Drag the dividers or focus one and use the arrow keys. Ctrl+Enter requests a preview.
   Drafts are stored in the browser for that port. **Export project** downloads a ZIP with
   `project.pad`, `language.fgram`, the sample and a CLI command. The generated pane has a separate download.

For a new language with extension `hi`, extract the ZIP and run `frog lower example.hi` to see
the generated function or `frog lower example.hi --map` for the map. A complete consumer is checked in.

```powershell
dotnet run --project Tools/FrogCli -- lower Examples/modular/studio/example.hi
dotnet run --project Tools/FrogCli -- run Examples/modular/studio/main.flet
```

The second command prints `Hello, world!`. The greeting grammar reads `hello` followed by an identifier.
The generated function is imported by a normal Froglet module.

## Scope

This version previews one standalone module grammar and one sample at a time. External runtimes and
embedded-only grammars require a regular project. Ribbit uses its built-in Froglet highlighting in the
editors. The token inspector uses the grammar's semantic categories. The completions panel uses
WorkbenchEditor. The inspector shows up to 500 tokens and 500 verbatim ranges. Diagnostics cover grammar
validation, parsing, binding, lowering and generated Froglet syntax. Run the compiler on a consumer for type
checking and execution. Imported files are limited to 512 KiB each. Export before clearing browser storage.

## Browser verification

Run against the published folder with Node.js, Playwright Core and Edge. The smoke test opens an
ephemeral server, edits both Ribbit panes, checks recovery, suggestions, storage, import and ZIP export,
and stops its own server. Set PLAYWRIGHT_CORE to a local module directory if needed.

```powershell
$env:CHANNEL = 'msedge'
$env:STUDIO_EXE = (Resolve-Path .\studio-build\FrogletLanguageStudio.exe).Path
$env:TEST_OUTPUT = $env:TEMP
node Tools/FrogletLanguageStudio/smoke.cjs
```
