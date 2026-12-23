# Sources read to build the coverage matrix

One section per reading pass (see README.md). Paths are relative to each repository; `<coordination>` and `<session-notes>` are the team's coordination files outside the repositories.

## Pass A (A-language)

### 5. Files read (path relative to froglet/; size in lines (L) or bytes (B))


#### Spec and docs

- FROGLET_SPEC.md, 4447 L: §1-13 in full, plus the §15/§16 parts that were needed.
- FROGLET_DELIVERED_FEATURES.md, 553 L: used for status only.
- Docs/froglet/json.md, 104 L.
- Docs/froglet/memory.md, 278 L.
- Docs/froglet/reference-safety.md, 117 L.
- Docs/froglet/overloads-vs-named-constructors.md, 122 L.
- Docs/collections.md, 262 L.


#### Interfaces (std surface)

- Froglet/Interfaces/std.fleti, 692 L.
- Froglet/Interfaces/http.fleti, 140 L.
- EngineContracts/core.fleti, 219 L.
- EngineContracts/studio.fleti, 167 L.
- Froglet.Fory/Interfaces/fory.fleti, 34 L.
- Froglet.Fory/Interfaces/codec.fleti, 21 L.


#### Std implementation, compiler and runtime

- Froglet/StandardLibrary: Process, Platform, Permissions, Memory, Trace, Dom/DomApi.cs, Dom/StandardJsonModule.cs.
- Froglet/StandardLibrary/Sync/sync.flet, 7139 B.
- Froglet/StandardLibrary/Streams/streams.flet, 15846 B.
- Froglet/StandardLibrary/Actors/actors.flet, 20188 B.
- Froglet/StandardLibrary/Workers/workers.flet, 2101 B.
- StandardFletModule.cs: the Print part only.
- Froglet/Compilation/C/FletCDom.cs: ~L60-140.
- Froglet.Js/Web/JsPageNatives.cs: searched with grep only.
- Froglet/Lexing/Lexer.cs, 553 L.
- Froglet/Syntax/SyntaxFacts.cs.
- Froglet/Parsing/Parser.cs: the try, throw and annotation parts.
- Froglet/Runtime/FletVirtualMachine.cs: ~L1255-1300.


#### Examples/Froglet (all 97 files listed, sizes in bytes)

Top-level .flet files and project.pad:

- casts 2056
- classes 426
- collections 650
- constructors 1944
- control_flow 189
- error_handling 1041
- events 302
- functions 449
- generated_native_attributes 2601
- hello 351
- il_numeric_kernel 222
- il_runner 538
- il_runnercopy 337
- memory 2067
- nullability_defaults 1043
- optional_collections 525
- resource_cleanup 596
- source_events 444
- structs_static 953
- project.pad 106

actors/:

- debounced_room 1722
- game_room 2477
- supervised_room 1681

c_library/:

- .gitignore 109
- README 2006
- main.c 3745
- rust/Cargo.toml 378
- rust/build.rs 889
- rust/src/main.rs 8048
- scoring.flet 2471
- scoring.py 7601

c_library_closures/:

- README 1554
- main.c 1659
- processes.flet 736
- tree.flet 2117

core/:

- project.pad 116
- sprite_movement 605

data_structures/:

- 01 1693
- 02 2291
- 03 2308
- 04 2278
- 05 1937
- 06 2103
- 07 1819
- README 3345

dialogue/:

- expected-output 427
- main 645
- tavern.dlg 484

ecs/:

- README 11403 (first 80 lines read)
- core-ecs/froglet-package.json 3212 (not read in full)
- ecs.flet 14095 (not read in full)
- main 6395
- project.pad 409

errors/:

- instruction_budget.flet 67

fory/:

- messages.flet 1779

gpu/:

- blur 1374
- gpu_array 1385
- integers 1874
- saxpy 2209

interop/:

- .gitignore 109
- README 2673
- player 294

interop/cpp:

- main 592
- project.pad 135
- wordbag.cpp 4950
- wordbag.flet 2365

interop/curl:

- curl.flet 2180
- main 406
- project.pad 131

interop/rust:

- Cargo.lock 157
- Cargo.toml 536
- frogrs.flet 2510
- main 449
- project.pad 126
- src/lib.rs 4864

interop/sqlite:

- main 1383
- project.pad 139
- sqlite.flet 5859

interop/zlib:

- main 482
- project.pad 88
- zlib.flet 3265

modules/:

- game/math 250
- main 90

packages/:

- example-shortcuts/froglet-package.json 4685
- froglet-package.schema.json 12489
- project.pad 317
- shortcuts.flet 510

project_startup/:

- game 77
- project.pad 215

qualified_modules/:

- game/math 69
- main 90

type_modules/:

- main 278
- models/player 463

web_server/:

- README 2801
- server.flet 5563

workers/:

- move 1191
- noise 5432

The Rust, C and Python host files and the package JSON files were only skimmed; they belong to the ffi and packages areas (agent B and others).


## Pass B (B-modules-ffi)

### Files read (path, size in bytes)

Main documents:

- FROGLET_SPEC.md (304715; §14 to the end, L2208-4448)
- FROGLET_DELIVERED_FEATURES.md (44524)
- FROGLET_IMPLEMENTATION_ROADMAP.md (83498)
- FROGLET_NEXT_IMPLEMENTATIONS_PROMPT.md (18606)

Docs/froglet:

- Docs/froglet/c-abi.md (34503)
- Docs/froglet/ffi-ownership.md (13343)
- Docs/froglet/ffi-mutants.md (6894)
- Docs/froglet/dom.md (13985)
- Docs/froglet/web.md (26486)
- Docs/froglet/embed-protocol.md (10748)
- Docs/froglet/gpu.md (6703)
- Docs/froglet/platforms.md (7921)
- Docs/froglet/security.md (18538)
- Docs/froglet/wasm-playground.md (9680)

Platforms and workbench designs:

- Docs/platforms/HANDOVER.md (14341)
- Docs/platforms/QUESTIONS.md (14472)
- Docs/PLATFORMS-DESIGN.md (71467)
- Docs/DESIGN-LANG-WORKBENCH.md (55709)

EngineContracts:

- EngineContracts/README.md (1495)
- EngineContracts/core.fleti (8448)
- EngineContracts/studio.fleti (7545)
- EngineContracts/CoreFletModule.cs.txt (29731; the registrations, skimmed by grep)
- EngineContracts/CoreFletEventNames.cs.txt (354)

Examples/FrogForeignLibraries:

- README.md (1573)
- run-sample.sh (3479)
- app/project.pad (235)
- app/main.flet (360)
- app/errors.flet (248)
- app/il.flet (345)
- fnv/project.pad (451)
- fnv/fnv.flet (200)
- fnv/csrc/fnv1a.c (694; head only)
- fnv/LICENSE (719; head only)
- stats/project.pad (519)
- stats/stats.flet (852)
- stats/shim/shim.cpp (949)
- stats/shim/ministats.hpp (771)
- stats/LICENSE (719; not read, MIT like fnv)
- adler/adler32.c (659; head only)

Examples/FrogletForeignGlue:

- README.md (3803)
- project.pad (498)
- greeter.flet (587)
- greeter.android.flet (536)
- greeter.ios.flet (497)
- greeting.flet (477)
- host/main.c (2178)
- ios/Greeter.swift (717)
- android/dev/froglet/greeting/Greeter.java (784)
- expected-jvm.txt (254)
- expected-swift.txt (190)

Examples/FrogletJsDemo:

- README.md (5221)
- demo.flet (179)
- demo.html (1217)
- adapter.js (429)
- Program.cs (200)
- FrogletJsDemo.csproj (633)
- AssemblyInfo.cs (94)
- DemoGenerator.cs (6851; first 80 lines)

Examples/FrogletMobileHaptics:

- project.pad (401)
- main.flet (69)
- haptics.flet (309)
- haptics.android.flet (481)
- haptics.ios.flet (433)
- platforms/android/AndroidManifest.xml (227)
- android/FrogletHaptics.kt (1309)
- ios/FrogletHaptics.swift (858)

Examples/FrogletPlatforms:

- README.md (3441)
- project.pad (656)
- system.flet (2227)

Code checks (grep and excerpts, not read whole):

- Froglet.Js/README.md (8350), read whole
- Froglet.Js/Web/*.cs and Froglet.Js/*.cs: FLETJS codes
- Froglet/Compilation/C/FletCFallbackReason.cs, FletCCompiler.cs, FletCLibrary.cs, CFunctionEmitter*.cs,
  CValueModel.cs and CObjectModel.cs: FLETC codes
- Froglet/Compilation/Il/FletIlFallbackReason.cs and FletIlSupportMatrix.cs: FLETIL codes and support levels
- Tools/FrogCli/Cli.Run.cs (RunNative), Cli.Project.cs (help texts for run and lower), Cli.Build.cs and
  Tools/FrogletNativeCoverage/Program.cs (header)
- Froglet.Workbench/FgramReader.cs (blocks and the language block), WorkbenchEditor.cs (API) and the list of
  Froglet.Workbench/*.cs files
- Editors/Languages/dialogue/ (listing)


## Pass C (C-toolchain)

### Files read by the part's lead (path relative to froglet/, size in bytes)

- Tools/FrogCli/Cli.Ai.cs (10599)
- Tools/FrogCli/Cli.Build.cs (23937)
- Tools/FrogCli/Cli.BuildWeb.cs (4984)
- Tools/FrogCli/Cli.Check.cs (6809)
- Tools/FrogCli/Cli.Debug.cs (743)
- Tools/FrogCli/Cli.Diagnostics.cs (5214)
- Tools/FrogCli/Cli.Explain.cs (8375)
- Tools/FrogCli/Cli.Lower.cs (5539)
- Tools/FrogCli/Cli.Migrate.cs (6630)
- Tools/FrogCli/Cli.Natives.cs (8468)
- Tools/FrogCli/Cli.New.cs (9438)
- Tools/FrogCli/Cli.NewLanguage.cs (2392)
- Tools/FrogCli/Cli.Project.cs (32955)
- Tools/FrogCli/Cli.Registry.cs (15301)
- Tools/FrogCli/Cli.Run.cs (37429)
- Tools/FrogCli/Cli.Setup.cs (43432)
- Tools/FrogCli/Cli.Test.cs (5787)
- Tools/FrogCli/Cli.Trace.cs (2351)
- Tools/FrogCli/Cli.cs (37823)
- Tools/FrogCli/CliArguments.cs (5488)
- Tools/FrogCli/FrogCommandLine.cs (2447)
- Tools/FrogCli/Frogs.cs (4591), skimmed
- Tools/FrogCli/LanguagePackageTemplate.cs (3739)
- Tools/FrogCli/Program.cs (68)
- Tools/FrogCli/RiverLoader.cs (13394), skimmed
- Tools/FrogCli/Terminal.cs (3632)
- Tools/FrogCli/publish.sh (2704)
- Tools/FrogCli/FrogCli.csproj (3405)
- Froglet.Packages/FrogDiagnosticCatalog.cs (51891)
- Froglet.Packages/FrogDiagnosticCodes.cs (6185)
- Froglet.Packages/FrogToolchain.cs (18445)
- Froglet.Packages/FrogProject.cs (12259)
- Froglet.Packages/FrogResolver.cs (27068), partly
- Froglet.Packages/FrogTemplates.cs (20741)
- Froglet.Packages/FrogTestRunner.cs (8206)
- Froglet.Packages/FrogTraceReports.cs (6703)
- Froglet/ProjectSystem/FletProjectManifest.cs (11974), partly
- Froglet/ProjectSystem/FletTestConventions.cs (2488)
- Docs/MANIFEST.md (16330)
- Docs/PACKAGES.md (62676)
- Docs/FROGPKG.md (18804)
- Docs/PUBLISHING.md (5556)
- Docs/README.md (2911)
- Docs/froglet-packaging.md (9809)
- README.md (3764)
- HANDOVER.md (9783)
- HANDOVER-froglet-memory.md (8204)
- HANDOVER-paged-packages.md (24077)
- QUESTIONS.md (2454)
- QUESTIONS-froglet-memory.md (7437)
- VERIF-WINDOWS.md (11376)
- VERIF-WINDOWS-froglet-memory.md (5657)
- Tools/FrogletMcp/README.md (9513)
- Tools/FletSelfHost/COMPARISON.md (7654)
- Tools/FletSelfHost/GAPS.md (13600)
- Tools/FletSelfHost/project.pad (558)
- Tools/ForyInterop/README.md (1917)
- Tools/ForyInterop/interop.sh (1993)
- Tools/FrogletCli/Program.cs (886)
- Tools/FrogletNativeCoverage/Program.cs (3426)
- Tools/FrogletBenchmarks/README.md (68825)
- Tools/FrogletBenchmarks/BenchmarkOptions.cs (7776)
- Tools/FrogletBenchmarks/CompileTimes/README.md (7100)
- Tools/FrogletBenchmarks/Reports/allocator-windows-2026-12-05.md (16529)
- Tools/FrogletBenchmarks/Reports/compile-times-2026-12-05-windows.md (22968)
- Tools/FrogletBenchmarks/Reports/ecs-2026-11-21.md (7608)
- Tools/FrogletBenchmarks/Reports/serialization-2026-11-21.md (1003)
- Tools/FrogletBenchmarks/Reports/suite-2026-11-20.md (53081), summary sections
- Tools/FrogletBenchmarks/Reports/suite-2026-11-21.md (51660), summary sections
- Tools/FrogletBenchmarks/Reports/suite-2026-11-21-evening.md (49293), summary sections
- Tools/FrogletBenchmarks/Reports/suite-2026-11-21-il-typed.md (50698), summary sections
- Tools/FrogletBenchmarks/Reports/suite-2026-11-21-merged.md (53009), summary sections
- Tools/FrogletBenchmarks/Reports/vm-speed-2026-11-21.md (11326), first 4 KB
- Tools/FrogletBenchmarks/Reports/workers-2026-11-22.md (2186)
- Repository-wide grep for FROG_* / FROGLET_* environment variables (all .cs, .c, .h, .sh, .md)

---



### Files read (path relative to froglet/, size in bytes)

Read in full or in the relevant sections:

| Size | File |
|---:|---|
| 23711 | Editors/PARITY.md |
| 10791 | Editors/README.md |
| 17357 | Editors/VSCode/package.json |
| 28248 | Editors/VSCode/README.md |
| 9949 | Editors/VSCode/CHANGELOG.md |
| 37700 | Editors/VSCode/src/extension.js |
| 15728 | Editors/VSCode/src/froglet-lsp-client.js |
| 20009 | Editors/VSCode/src/froglet-lsp-resolve.js |
| 3938 | Editors/VSCode/src/froglet-debug.js |
| 5198 | Editors/VSCode/src/froglet-debug-resolve.js |
| 3203 | Editors/VSCode/src/froglet-trust.js |
| 2813 | Editors/VSCode/src/froglet-formatting.js |
| 6585 | Editors/VSCode/src/froglet-contracts.js |
| 5333 | Editors/VSCode/src/froglet-languages.js |
| 1058 | Editors/VSCode/src/generated-registry.js |
| 944 | Editors/VSCode/language-configuration.json |
| 1024 | Editors/VSCode/moss-language-configuration.json |
| 10402 | Editors/VSCode/snippets/froglet.json |
| 2722 | Editors/VSCode/scripts/bundle-server.js |
| 20843 | Editors/JetBrains/README.md |
| 1991 | Editors/JetBrains/build.gradle.kts |
| 6682 | Editors/JetBrains/src/main/resources/META-INF/plugin.xml |
| 7438 | Editors/JetBrains/src/main/java/com/frogengine/froglet/lsp/FrogletLspServerLocator.java |
| 4380 | Editors/JetBrains/src/main/java/com/frogengine/froglet/lsp/FrogletLspServerSupportProvider.java |
| 8339 | Editors/JetBrains/src/main/java/com/frogengine/froglet/run/FrogletRunDialog.java |
| 3543 | Editors/JetBrains/src/main/java/com/frogengine/froglet/run/FrogletRunFileAction.java |
| 9111 | Editors/JetBrains/src/main/java/com/frogengine/froglet/run/FrogletRunnerCommand.java |
| 3348 | Editors/JetBrains/src/main/java/com/frogengine/froglet/generation/FrogletGenerateClassMemberAction.java |
| 4378 | Editors/JetBrains/src/main/java/com/frogengine/froglet/generation/FrogletGenerateDeclarationAction.java |
| 2942 | Editors/JetBrains/src/main/java/com/frogengine/froglet/highlighting/FrogletColorSettingsPage.java |
| 1249 | Editors/JetBrains/src/main/java/com/frogengine/froglet/formatting/FrogletLanguageCodeStyleSettingsProvider.java |
| 918 | Editors/JetBrains/src/main/java/com/frogengine/froglet/interfaces/FrogletInterfaceWritingAccessProvider.java |
| 4602 | Editors/JetBrains/src/main/java/com/frogengine/froglet/project/FrogletProjectAnnotator.java |
| 3886 | Editors/JetBrains/src/main/java/com/frogengine/froglet/generated/FrogletGeneratedLanguages.java |
| 10391 | Editors/Neovim/README.md |
| 583 | Editors/Neovim/ftdetect/froglet.lua |
| 658 | Editors/Neovim/ftdetect/moss.lua |
| 385 | Editors/Neovim/ftplugin/froglet.lua |
| 1576 | Editors/Neovim/lsp/froglet_lsp.lua |
| 4209 | Editors/Neovim/lua/froglet/init.lua |
| 9835 | Editors/Neovim/lua/froglet/server.lua |
| 6575 | Editors/Neovim/lua/froglet/languages.lua |
| 567 | Editors/Neovim/lua/froglet/registry.lua |
| 1613 | Editors/Neovim/syntax/froglet.vim |
| 292 | Editors/Neovim/syntax/fletx.vim |
| 1311 | Editors/Languages/froglet/language.json |
| 1490 | Editors/Languages/froglet-interface/language.json |
| 1104 | Editors/Languages/froglet-project/language.json |
| 565 | Editors/Languages/froglet-web/language.json |
| 461 | Editors/Languages/froglet-native/language.json |
| 594 | Editors/Languages/froglet-mobile/language.json |
| 595 | Editors/Languages/froglet-tablet/language.json |
| 602 | Editors/Languages/froglet-desktop/language.json |
| 1350 | Editors/Languages/fletx/language.json |
| 1609 | Editors/Languages/moss/language.json |
| 773 | Editors/Languages/dialogue/language.json |
| 13457 | Editors/Languages/registry.schema.json |
| 107460 | Editors/Language/froglet-language.json (structure, counts and diagnostic families; not every entry) |
| 94971 | Editors/Language/generate.mjs (output list, L20-170) |
| 24537 | Editors/Language/registry.mjs (constants and regexes) |
| 27860 | Editors/Language/docs-site.mjs (header and purpose) |
| 10855 | Tools/FrogletLanguageServer/Program.cs |
| 4571 | Tools/FrogletLanguageServer/ServerOptions.cs |
| 1000 | Tools/FrogletLanguageServer/FrogletServerInfo.cs |
| 4095 | Tools/FrogletLanguageServer/FrogletLanguageServer.csproj |
| 20503 | Tools/FrogletLanguageServer/Handlers/LanguageFeatureHandlers.cs |
| 17578 | Tools/FrogletLanguageServer/Handlers/ComfortHandlers.cs |
| 5336 | Tools/FrogletLanguageServer/Handlers/CodeActionHandlers.cs |
| 5423 | Tools/FrogletLanguageServer/Handlers/DocumentSyncHandler.cs |
| 2800 | Tools/FrogletLanguageServer/Handlers/ContractAccessEndpoint.cs |
| 5925 | Tools/FrogletLanguageServer/Handlers/IntrospectionEndpoints.cs |
| 9616 | Tools/FrogletLanguageServer/Handlers/NativeNavigation.cs |
| 11340 | Tools/FrogletLanguageServer/Analysis/AnalysisScheduler.cs |
| 3018 | Tools/FrogletLanguageServer/Analysis/DiagnosticTranslator.cs |
| 24387 | Tools/FrogletLanguageServer/Analysis/FrogletAnalyzer.cs |
| 18388 | Tools/FrogletLanguageServer/Analysis/ManifestDocumentAnalyzer.cs |
| 17469 | Tools/FrogletLanguageServer/Analysis/MossDocumentAnalyzer.cs |
| 13102 | Tools/FrogletLanguageServer/Analysis/WorkbenchDocumentAnalyzer.cs |
| 13910 | Tools/FrogletLanguageServer/Analysis/LanguageAnalyzers.cs |
| 1405 | Tools/FrogletLanguageServer/Analysis/WebTargetSupport.cs |
| 7825 | Tools/FrogletLanguageServer/Registry/InitializePeek.cs |
| 5390 | Tools/FrogletLanguageServer/Registry/LanguagesEndpoint.cs |
| 4502 | Tools/FrogletLanguageServer/Registry/ServedLanguages.cs |
| 14899 | Tools/FrogletLanguageServer/Engine/EngineAwareness.cs |
| 11514 | Tools/FrogletLanguageServer/Engine/StudioProject.cs |
| 19890 | Tools/FrogletLanguageServer/Language/LanguageFeatures.cs |
| 31423 | Froglet.DebugAdapter/FrogletDebugSession.cs |
| 4761 | Froglet.DebugAdapter/DapChannel.cs |
| 743 | Tools/FrogCli/Cli.Debug.cs |
| 16317 | Docs/guide/debugging.html |
| 46637 | FROGLET_PLUGIN_HANDOFF.md (§0 only) |
| 62014 | LSP_SERVER_HANDOFF.md (progress, decisions, honesty, results, still to do) |
| 13125 | FROGLET_PLUGIN_HANDOFFS/01-il-fallback-classification.md (summary, editor work) |
| 9023 | FROGLET_PLUGIN_HANDOFFS/02-semantic-lowering-boundaries.md (summary, editor work) |
| 13648 | FROGLET_PLUGIN_HANDOFFS/03-value-realtime-policies.md (summary, editor work) |
| 20579 | FROGLET_PLUGIN_HANDOFFS/04-json-language-modding.md (summary, editor work) |

Skimmed or searched only (grep hits, constants, headers):

| Size | File |
|---:|---|
| 43432 | Tools/FrogCli/Cli.Setup.cs |
| 22792 | Tools/FrogletLanguageServer/Registry/LanguageManifest.cs (constants) |
| 20620 | Tools/FrogletLanguageServer/Registry/LanguageRegistry.cs (constants) |
| 2441 | Editors/Neovim/syntax/moss.vim |
| 17578 | Editors/VSCode/src/froglet-runner.js |
| 1571 | Froglet.DebugAdapter/DapOutputWriter.cs |
| 10294 | Tools/FrogletLanguageServer/Analysis/DiagnosticsPublisher.cs |
| 9802 | Tools/FrogletLanguageServer/Engine/ContractAccess.cs (through PARITY.md and the endpoint) |

Other files are cited in rows as directory listings only (file names, no content read): Editors/VSCode/test/, Editors/Neovim/test/, the corpus folders, and the JetBrains packages for formatting, lexer, intentions, navigation and moss.

---


### Files read (path relative to froglet/, size in bytes, how)

Legend: full = read entirely; part = headings, sections, head, or grep only.

- Packages/README.md, 6036 bytes, full
- Packages/run-tests.sh, 3276 bytes, full
- Packages/tools/mutants-report.md, 2371 bytes, full
- Packages/measurements/README.md, 2436 bytes, full
- Packages/measurements/project.pad, 380 bytes, full
- Packages/frog_memory/csrc/fm/VERSION, 68 bytes, full
- Packages/frog_memory/examples/frame_loop.out, 670 bytes, full
- Packages/frog_memory/examples/worker.out, 206 bytes, full
- Packages/frog_memory/tools/vendor.sh, 828 bytes, full
- Packages/paged_list/docs/packages.md, 4016 bytes, full
- Packages/paged_list/paged_list/future.flet, 2078 bytes, full
- Packages/append_log/README.md, 3890 bytes, full
- Packages/append_log/project.pad, 547 bytes, full
- Packages/block_storage/README.md, 1935 bytes, full
- Packages/block_storage/project.pad, 413 bytes, full
- Packages/bounded_cache/README.md, 2442 bytes, full
- Packages/bounded_cache/project.pad, 468 bytes, full
- Packages/byte_buffer/README.md, 2100 bytes, full
- Packages/byte_buffer/project.pad, 413 bytes, full
- Packages/file_storage/README.md, 1795 bytes, full
- Packages/file_storage/project.pad, 936 bytes, full
- Packages/frog_memory/README.md, 5504 bytes, full
- Packages/frog_memory/project.pad, 1338 bytes, full
- Packages/lz4_block/README.md, 2264 bytes, full
- Packages/lz4_block/project.pad, 342 bytes, full
- Packages/paged_list/README.md, 7021 bytes, full
- Packages/paged_list/project.pad, 541 bytes, full
- Packages/paged_map/README.md, 3022 bytes, full
- Packages/paged_map/project.pad, 501 bytes, full
- Packages/paged_queue/README.md, 2328 bytes, full
- Packages/paged_queue/project.pad, 539 bytes, full
- Examples/FrogPackages/README.md, 2105 bytes, full
- Examples/FrogPackages/libraries/json/README.md, 674 bytes, full
- Examples/FrogPackages/libraries/json/docs/examples/report.flet, 171 bytes, full
- Examples/FrogPackages/libraries/json/docs/guide.md, 341 bytes, full
- Examples/FrogPackages/libraries/json/json.flet, 885 bytes, full
- Examples/FrogPackages/libraries/json/json/format.flet, 278 bytes, full
- Examples/FrogPackages/libraries/json/project.pad, 325 bytes, full
- Examples/FrogPackages/libraries/text/README.md, 165 bytes, full
- Examples/FrogPackages/libraries/text/project.pad, 282 bytes, full
- Examples/FrogPackages/libraries/text/text.flet, 452 bytes, full
- Examples/FrogPackages/run-frogpkg.sh, 4528 bytes, full
- Examples/FrogPackages/run-sample.sh, 2333 bytes, full
- Examples/FrogPackages/walkthroughs/README.md, 2032 bytes, full
- Examples/FrogPackages/walkthroughs/add.md, 1785 bytes, full
- Examples/FrogPackages/walkthroughs/lock.md, 2125 bytes, full
- Examples/FrogPackages/walkthroughs/publish.md, 2591 bytes, full
- Examples/FrogPackages/walkthroughs/report/main.flet, 205 bytes, full
- Examples/FrogPackages/walkthroughs/report/project.pad, 286 bytes, full
- Examples/FrogPackages/walkthroughs/text-0.1.1/README.md, 165 bytes, full
- Examples/FrogPackages/walkthroughs/text-0.1.1/project.pad, 299 bytes, full
- Examples/FrogPackages/walkthroughs/text-0.1.1/text.flet, 452 bytes, full
- Examples/FrogPackages/walkthroughs/walkthrough.sh, 2746 bytes, full
- Examples/FrogPackages/walkthroughs/yank.md, 1688 bytes, full
- Examples/FrogPackages/weather/main.flet, 186 bytes, full
- Examples/FrogPackages/weather/project.pad, 293 bytes, full
- Docs/guide/index.html, 34282 bytes, part
- Docs/guide/debugging.html, 16317 bytes, part
- Docs/guide/guide.js, 4887 bytes, part
- Packages/file_storage/LICENSE, 1082 bytes, part
- Packages/frog_memory/tools/test.sh, 3041 bytes, part
- Packages/tools/doc-examples.py, 9397 bytes, part
- Packages/tools/fill-outputs.py, 1735 bytes, part
- Packages/tools/mutants.py, 7948 bytes, part
- Packages/measurements/speed.flet, 3467 bytes, part
- Packages/frog_memory/frog_memory.flet, 39958 bytes, part
- Packages/paged_list/paged_list/codecs.flet, 4078 bytes, part
- Packages/append_log/append_log.flet, 43244 bytes, part
- Packages/block_storage/block_storage.flet, 9925 bytes, part
- Packages/bounded_cache/bounded_cache.flet, 13575 bytes, part
- Packages/byte_buffer/byte_buffer.flet, 19675 bytes, part
- Packages/file_storage/file_storage.flet, 6382 bytes, part
- Packages/lz4_block/lz4_block.flet, 9928 bytes, part
- Packages/paged_list/paged_list.flet, 40570 bytes, part
- Packages/paged_map/paged_map.flet, 14479 bytes, part
- Packages/paged_queue/paged_queue.flet, 10348 bytes, part
- Packages/append_log/docs/design.md, 4252 bytes, part
- Packages/append_log/docs/examples.md, 14172 bytes, part
- Packages/append_log/docs/guarantees.md, 4119 bytes, part
- Packages/append_log/docs/how-it-works.md, 6559 bytes, part
- Packages/append_log/docs/packages.md, 1555 bytes, part
- Packages/block_storage/docs/examples.md, 5429 bytes, part
- Packages/block_storage/docs/how-it-works.md, 3965 bytes, part
- Packages/block_storage/docs/packages.md, 1558 bytes, part
- Packages/bounded_cache/docs/examples.md, 6027 bytes, part
- Packages/bounded_cache/docs/how-it-works.md, 3826 bytes, part
- Packages/bounded_cache/docs/packages.md, 1558 bytes, part
- Packages/byte_buffer/docs/examples.md, 8988 bytes, part
- Packages/byte_buffer/docs/how-it-works.md, 4588 bytes, part
- Packages/byte_buffer/docs/packages.md, 1556 bytes, part
- Packages/file_storage/docs/examples.md, 1565 bytes, part
- Packages/file_storage/docs/how-it-works.md, 3872 bytes, part
- Packages/file_storage/docs/packages.md, 1557 bytes, part
- Packages/frog_memory/docs/examples.md, 15062 bytes, part
- Packages/frog_memory/docs/how-it-works.md, 7435 bytes, part
- Packages/frog_memory/docs/mutants.md, 6783 bytes, part
- Packages/frog_memory/docs/threads.md, 6741 bytes, part
- Packages/lz4_block/docs/examples.md, 2116 bytes, part
- Packages/lz4_block/docs/how-it-works.md, 4724 bytes, part
- Packages/lz4_block/docs/packages.md, 1554 bytes, part
- Packages/paged_list/docs/design.md, 6210 bytes, part
- Packages/paged_list/docs/examples.md, 21150 bytes, part
- Packages/paged_list/docs/guarantees.md, 4126 bytes, part
- Packages/paged_list/docs/how-it-works.md, 7612 bytes, part
- Packages/paged_map/docs/examples.md, 8009 bytes, part
- Packages/paged_map/docs/how-it-works.md, 3447 bytes, part
- Packages/paged_map/docs/packages.md, 1554 bytes, part
- Packages/paged_queue/docs/examples.md, 6023 bytes, part
- Packages/paged_queue/docs/how-it-works.md, 3303 bytes, part
- Packages/paged_queue/docs/packages.md, 1556 bytes, part

Not read: the *_test.flet files, the C sources (csrc/), Packages/frog_memory/tools/examples.py and mutate.py (known only from the docs), Packages/frog_memory/examples/*.flet (only their .out files), Packages/measurements/main.flet, Docs/guide/styles.css, Docs/guide/images/*.png.

---


### Files read (path relative to froglet/, size in bytes)

Read in full: the docs, deploy/**, most installer files, FrogPublishRules.cs, FletDependencyLock.cs, RegistryApp.cs,
RegistryService.cs, Program.cs, RegistryOptions.cs, Worker.cs, Secrets.cs, Html.cs, WebAuth.cs, RunHost.cs. The others
were read in part or by targeted search (their doc comments, constants, messages).

| File | Bytes |
|---|---|
| DESIGN-FROGPKG.md | 15558 |
| Docs/FROGPKG.md | 18804 |
| Docs/PUBLISHING.md | 5556 |
| QUESTIONS.md | 2454 |
| Froglet.Registry/Froglet.Registry.csproj | 1845 |
| Froglet.Registry/Program.cs | 12771 |
| Froglet.Registry/RegistryOptions.cs | 4768 |
| Froglet.Registry/RegistryApp.cs | 44545 |
| Froglet.Registry/RegistryService.cs | 22832 |
| Froglet.Registry/Worker.cs | 7898 |
| Froglet.Registry/Security/Html.cs | 4633 |
| Froglet.Registry/Security/SafeMarkdown.cs | 16266 |
| Froglet.Registry/Security/Secrets.cs | 5367 |
| Froglet.Registry/Store/Blobs.cs | 15889 |
| Froglet.Registry/Store/RegistryDb.cs | 20696 |
| Froglet.Registry/Store/Repository.cs | 34619 |
| Froglet.Registry/Web/WebAuth.cs | 12717 |
| Froglet.Registry/Web/RunHost.cs | 7072 |
| Froglet.Registry/Web/Pages.cs | 54718 |
| Froglet.Registry/Web/Layout.cs | 7913 |
| Froglet.Registry/Web/Ui.cs | 8959 |
| Froglet.Registry/Web/Assets/app.js | 5763 |
| Froglet.Registry/Web/Assets/theme-init.js | 360 |
| Froglet.Registry/Docs/DocBuilder.cs | 27573 |
| deploy/frogpkg/README.md | 1103 |
| deploy/frogpkg/compose.yaml | 1668 |
| deploy/frogpkg/Caddyfile | 189 |
| deploy/frogpkg/simple.env | 885 |
| deploy/frogpkg/large.env | 697 |
| deploy/frogpkg/lan/README.md | 3196 |
| deploy/frogpkg/lan/frogpkg.env | 316 |
| deploy/frogpkg/lan/frogpkg.service | 842 |
| deploy/frogpkg/lan/frogpkg-backup.service | 258 |
| deploy/frogpkg/lan/frogpkg-backup.timer | 135 |
| deploy/frogpkg/lan/backup.sh | 1943 |
| deploy/frogpkg/lan/publish.sh | 573 |
| deploy/frogpkg/lan/frogpkg-admin.sh | 770 |
| installer/README.md | 5395 |
| installer/windows/frog.iss | 11092 |
| installer/frog/install.ps1 | 12743 |
| installer/frog/install.sh | 15246 |
| installer/homebrew/README.md | 2405 |
| installer/homebrew/frog.rb.in | 3153 |
| installer/homebrew/update-tap.sh | 1140 |
| installer/release/build-release.sh | 10884 |
| installer/release/publish-release.ps1 | 4487 |
| Froglet.Packages/FrogResolver.cs | 27068 |
| Froglet.Packages/FrogInstaller.cs | 38589 |
| Froglet.Packages/FrogArchive.cs | 19071 |
| Froglet.Packages/FrogSignatures.cs | 9992 |
| Froglet.Packages/FrogGitSources.cs | 12294 |
| Froglet.Packages/FrogNativeInstaller.cs | 43327 |
| Froglet.Packages/FrogNativeFetcher.cs | 12437 |
| Froglet.Packages/FrogNativeBuild.cs | 4109 |
| Froglet.Packages/FrogPublishRules.cs | 10370 |
| Froglet.Packages/FrogRegistry.cs | 17538 |
| Froglet.Packages/FrogHttpRegistry.cs | 9456 |
| Froglet.Packages/FrogRegistryServer.cs | 26069 |
| Froglet.Packages/FrogRegistryTokens.cs | 10258 |
| Froglet.Packages/FrogRegistryModels.cs | 9848 |
| Froglet.Packages/FrogDocPackage.cs | 26136 |
| Froglet.Packages/FrogDocModel.cs | 21871 |
| Froglet.Packages/FrogRunnableExamples.cs | 5270 |
| Froglet.Packages/FrogRunnableWorkspace.cs | 7331 |
| Froglet.Packages/FrogSourceScan.cs | 3361 |
| Froglet.Packages/FrogToolchain.cs | 18445 |
| Froglet.Packages/FrogProject.cs | 12259 |
| Froglet/ProjectSystem/FletDependencyLock.cs | 20627 |
| Froglet/ProjectSystem/FletCapabilities.cs | 4223 |
| Froglet/ProjectSystem/FletDeviceCapabilities.cs | 5893 |
| Froglet/ProjectSystem/FletVersionRange.cs | 15353 |
| Froglet/ProjectSystem/FletGitSource.cs | 4944 |
| Froglet/ProjectSystem/FletProjectManifest.cs | 11974 |
| Froglet.Packages.Native/FrogNativeTools.cs | 13333 |
| Froglet.Packages.Native/FrogNativeBuilder.cs | 28043 |
| Tools/FrogCli/Cli.Registry.cs (search only) | 15301 |
| Tools/FrogCli/Cli.Project.cs (search only) | 32955 |

Not read (in scope but only referenced): Froglet.Registry/Web/Assets/theme.css (31758), Froglet.Registry/Web/frog-docs-style.css
(22961); the tests under Tests/Froglet.Registry.Tests; Docs/PACKAGES.md (62676, the v1 protocol and manifest, likely
another slice); Docs/froglet/embed-protocol.md (10748); Examples/FrogPackages/run-frogpkg.sh (4528, the end-to-end demo).


## Pass D (D-commits)

### Files read (path, size in bytes)

- <work-folder>\FORMAT.md, 2,032
- froglet/Directory.Build.props, 331
- froglet/Editors\VSCode\CHANGELOG.md, 9,949 (and its versions at ad850779, 39b143e6, 45af608a)
- froglet/Editors\VSCode\package.json, 17,357 (version line, and at ad850779/39b143e6/45af608a)
- froglet/Editors\JetBrains\build.gradle.kts, 1,991 (version line)
- froglet/Editors\JetBrains\gradle.properties (4 lines)
- froglet/Froglet\Froglet.csproj, 4,089 (version line); Froglet.Generators.csproj and
  Froglet.InterfaceModel.csproj (version lines by grep)
- froglet/Froglet.Packages\FrogHttpRegistry.cs, 9,456 (FrogVersion, lines 165-172)
- froglet/installer\release\build-release.sh, 10,884 (lines 1-60, 157-167)
- froglet/FROGLET_SPEC.md, 304,715 (headings and version mentions by grep; lines 4395-4470)
- froglet/FROGLET_DELIVERED_FEATURES.md, 44,524 (lines 1-40)
- froglet/FROGLET_IMPLEMENTATION_ROADMAP.md (version mentions by grep only)
- froglet/README.md, 3,764 (version mention by grep)
- Git objects: all 1001 commit subjects; the first 4 to 7 body lines of every non-merge, non-handover, non-test
  commit (2,411 lines, 210 KB digest); full bodies of 1e7c6d33, 36a8dd2e, 98c6456e, c996920d, eacb64e9, 02b224cd,
  822219de, e83c3daa, 1067205c, 5a3ca327, 0ffc01d8, b540f6d9, ecbf6e1d, 247d6b4e, 40724adc, 44c3de6e, bc7a39ff,
  031a4365, 4e4cc2d3, b5ffc092, 9ed1f2d4, e81cc756, 0ac5795d, a1328bb1, 17019d40, c2a1e994, abc6bd2a, 6e13311e,
  131af939, b1f35313; file stats of the 21 July commits; the 19 unmerged branches' logs and Markdown diffstats.


## Pass E (E-lilyframe)

### Files read by part 0 (path, bytes)

- `<work-folder>/FORMAT.md` 2 032
- `<work-folder>/HANDOVER-fletx-moss.md` 50 715 (the froglet branch head; the `frogpkg-ui` copy is 50 300)
- `<work-folder>/Docs/froglet/fletx.md` 13 880
- `<work-folder>/Docs/froglet/system.md` 5 391
- `<work-folder>/Examples/Froglet/fletx/README.md` 796
- `<work-folder>/Examples/Froglet/fletx/styles/app.moss` 702
- `<work-folder>/Froglet/StandardLibrary/Ui/StandardUiSource.cs` 33 604 (header and exports)
- `<work-folder>/Froglet.Moss/MossSourceModuleProvider.cs` 12 911 (doc comments and diagnostics)
- `<work-folder>/Froglet.Moss/Froglet.Moss.csproj` 1 173
- `<work-folder>/Froglet/Compilation/FletPage.cs` 11 229 (doc comments)
- `<work-folder>/Froglet/Compilation/SourceModuleGraph.cs` 65 157 (FLET1280 to FLET1283 sites)
- `<work-folder>/Tools/FrogCli/Cli.Build.cs` 26 180 (`--lib` and `--page` lines)
- `<work-folder>/Froglet.Js/Web/FletWebSite.cs` 19 295 (doc comments)
- froglet `git diff origin/main...feat/fletx-moss`: `FrogDiagnosticCodes.cs`, `froglet-page.js`, `froglet-lib.js`
  (diff hunks only)
- froglet `origin/main`: `Editors/Languages/fletx/language.json` and `Editors/Languages/moss/language.json`
  (first 40 lines each)
- `<work-folder>/froglet/Froglet.Registry/Web/Ui/site.moss` 32 030 (tokens, breakpoints, page)
- `<work-folder>/froglet/Tools/frogpkg-ui/README.md` 9 554 (first 60 lines)
- `FrogEngine-Csharp/docs/lilyframe/LILYFRAME_FLETX_MOSS_PLAN.md` 24 834
- `lilyframe/docs/moss.md` 36 124 (main; outline and §Syntax)
- lilyframe `feat/moss-frogpkg`:`docs/moss.md` 70 418 (whole)
- lilyframe `feat/moss-frogpkg`:`docs/moss-scalpel-gap.md` 25 344 (status sections)
- lilyframe `feat/moss-frogpkg`:`docs/moss-native.md` 22 237 (diffed against main)
- `lilyframe/docs/moss-native.md` 22 128 (whole)
- `lilyframe/docs/froglet-page-logic.md` 35 882 (lines 1 to 400)
- `lilyframe/src/LilyFrame.Style/Moss/Semantics/MossPlatforms.cs` 2 945 (grep)
- lilyframe `feat/fletx-moss`:`native/unbound-electron/tools/scalpel-window/v4/scalpel.moss` 44 684 (tokens, page)
- Commit subjects:
  - `c-me.txt`, 178 lines, 39 436 bytes: every hit for fletx, moss, froglet, `.flet`, site and frog.
  - The other 474 hits went to the sub-parts as `c-sub1` to `c-sub4`; the five files together cover all 652
    matching commits.
  - Commit and diff lists of `feat/fletx-moss` and `feat/moss-frogpkg` in both repositories.

---


### Files read (path, bytes)

- <work-folder>\FORMAT.md — 2,032
- docs/froglight.md — 112,996 (all 1,216 lines)
- docs/mobile.md — 7,063
- native/froglight/android/MOBILE.md — 9,629
- examples/AppIdentity/README.md — 1,774
- examples/StaticHtmlPreview/README.md — 2,369
- scripts/check-froglight-targets.sh — 1,254
- <home>\AppData\Local\Temp\claude\s\662646625240\scratchpad\lf\c-sub1.txt — 81,729 (all 352 lines;
  long subjects read in full)
- native/froglight/src/main.rs — 260,054 (read: L640-1240 parse/Args/main entry; grep for every `"--` flag, env var
  reads and comments around them; not read whole)
- native/lilyframe-host/src/grants.rs — 32,632 (L1-200)
- native/lilyframe-host/src/memory.rs — 31,966 (L400-484)
- native/lilyframe-host/src/plugins.rs — 16,630 (header)
- native/froglight/src/engine.rs — 44,269 (find(), L563-690)
- Module headers (first ~30 lines) of native/froglight/src: app.rs 18,705; batch.rs 13,202; cpu.rs 110,546; damage.rs
  8,300; resident.rs 7,536; memory_budget.rs 7,375; window_motion.rs 30,999; view_out.rs 20,651; view_surface.rs
  47,167; electron.rs 45,937; android.rs 23,820; memmap.rs 23,845; cpuprof.rs 16,814; heapprof.rs 12,460; sys.rs
  14,356; host.rs 48,844; js.rs 14,406; snapshot.rs 10,588 (header and env lines only).
- Grep only (env vars and comments): inspector.rs 94,592; media.rs 43,097; window_stats.rs 17,659; frame_shots.rs
  4,617; screen.rs 6,195; diff.rs 8,256; identity.rs 22,088; proc_server.rs 23,551; webview.rs 21,545; lilyframe-host
  src (input.rs, scripts.rs, view.rs, video.rs, shadow.rs, inspect_embed.rs, pty.rs: grep lines only).
- Git: commit bodies of about 60 commits (git log -1 --format=%b), `git log --remotes --not origin/main -- native/froglight`,
  stats of bc72cb41 and e0bcbbf4.



### Files read (path relative to lilyframe unless absolute; size in bytes)

| File | Bytes | How |
| --- | --- | --- |
| native/lilyframe-jsbridge/README.md | 56845 | whole |
| native/lilyframe-jsbridge/DOM.md | 11574 | whole |
| native/lilyframe-jsbridge/vendor/quickjs-ng/LILYFRAME.md | 2801 | whole |
| native/lilyframe-jsbridge/include/lilyframe_jsbridge.h | 14499 | whole |
| native/lilyframe-jsbridge/src/lilyjs.h | 7452 | whole |
| native/lilyframe-jsbridge/Cargo.toml | 2600 | whole |
| native/lilyframe-jsbridge/src/caps.rs | 29928 | doc header |
| native/lilyframe-jsbridge/src/trust.rs | 22246 | doc header |
| native/lilyframe-jsbridge/src/net/mod.rs | 51765 | doc header |
| native/lilyframe-jsbridge/src/dom/js/09-host.js | 119749 | makeLilyframe, lines 660-860 |
| native/lilyframe-jsbridge/src/dom/js/088-xpath.js | 32637 | header |
| native/lilyframe-jsbridge/src/dom/js/089-opaque-range.js | 7290 | header |
| native/lilyframe-jsbridge/src/dom/js/*.js | various | section headers only |
| native/lilyframe-jsbridge/src/crypto/mod.rs | 87715 | cfg lines |
| native/lilyframe-webview/README.md | 5034 | whole |
| native/lilyframe-webview/include/lilyframe_webview.h | 9340 | whole (declarations and comments) |
| native/lilyframe-cronet/lfnet/README.md | 12679 | whole |
| native/lilyframe-cronet/lfnet/lfnet.h | 14549 | whole (declarations and comments) |
| native/lilyframe-cronet/Cargo.toml | 864 | whole |
| native/lilyframe-cronet/src/service.rs | 8493 | doc header |
| docs/cronet.md | 68757 | whole |
| docs/node-isolate.md | 29510 | whole |
| docs/electron-compat.md | 246929 | lines 1-1850 and 2386-2514 read; 1851-2385 (memory detail) skimmed |
| docs/electron-compat-inventory.md | 59477 | lines 1-80, 274-330, 549-600 and headings |
| native/unbound-electron/package/README.md | 4645 | whole |
| examples/NodeBackend/README.md | 2862 | whole |
| <work-folder>\FORMAT.md | 2032 | whole |
| scratchpad lf\c-sub2.txt (the caller's commit list) | 43371 | whole |

Git: `git branch -a --contains` for c-sub2's commits and 4ccbd075; `git ls-tree origin/main` for
native/lilyframe-cronet. Blob fetches for some commits failed (the promisor remote was not reachable over ssh);
commit messages were enough, so no retry was needed.



### Files read (path, size in bytes)

- <work-folder>\FORMAT.md, 2,032 (read fully)
- lilyframe\docs\rust-ui-retained-abi.md, 116,182 (read fully, 1,405 lines)
- lilyframe\native\lilyframe-ui\include\lilyframe_ui.h, 131,218 (read fully, 1,911 lines)
- lilyframe\native\lilyframe-ui\tests\c_abi_smoke.c, 34,604 (size and static_assert count only)
- lilyframe\native\lilyframe-ui\src\ffi\document.rs, 129,966 (grep only: status constants, command-budget refusal)
- lilyframe\native\lilyframe-ui\src\retained.rs, 173,799 (grep and excerpt L25-L30, L4205-L4226: MAX_FONTS, MAX_TEXT_BYTES, MAX_TRANSACTION_WORK)
- lilyframe\native\lilyframe-ui\src\retained\paint.rs, 119,328 (grep and excerpt L166-L176, L621-L629: command budget)
- lilyframe\native\lilyframe-ui\src\layout.rs, 6,797 (grep only: MAX_DEPTH 128)
- lilyframe\native\lilyframe-ui\src (all .rs, grep for extern "C" fn names: 34 exports, identical to the header's)
- lilyframe\src\LilyFrame.UI.Interop\RustUiDocument.cs, 44,707 (grep only: EXPECTED_DOCUMENT_ABI_VERSION)
- Commits (git log -1 / git show --name-status; --stat failed because blobs were not fetched, SSH key error, no fetch done): 13899785, 722c3907, 58ca41b4, 83db8ad2, 6a4af0de, 326a3525, 4017e2db, 706a9333; plus, found by git log --grep, ad67b72d, 515f60c2, 8d102678, 0dc1f7c0, 736c1e2b, ad6c5dc8 (messages read), and one-line subjects of 53937640, b20e52ca.

---


### Files read (path, bytes)

Read in full:

- <work-folder>\FORMAT.md (2,032)
- native/lilyframe-compiler/PORT.md (85,627)
- docs/fidelity.md (55,601)
- scripts/fidelity/README.md (8,570)
- src/LilyFrame.Layout/README.md (8,392)
- native/lilyframe-compiler/include/lilyframe_compiler.h (2,073)
- native/lilyframe-compiler/src/lib.rs (1,238)
- native/lilyframe-compiler/src/device.rs (10,063)
- native/lilyframe-compiler/Cargo.toml (672)
- scripts/fidelity/tolerances.json (2,072)

Read up to line 200 (the whole C ABI):

- native/lilyframe-compiler/src/ffi.rs (7,094)

Header and argument handling only:

- native/lilyframe-compiler/examples/compile_site.rs (20,642)
- native/lilyframe-compiler/examples/compile_wpt.rs (10,133)
- native/lilyframe-compiler/examples/restyle_props.rs (3,202)
- native/lilyframe-compiler/examples/depth_probe.rs (5,159)
- native/lilyframe-compiler/examples/matched_check.rs (2,747)
- native/lilyframe-compiler/examples/svg_markup.rs (1,500)
- native/lilyframe-compiler/examples/woff2_check.rs (1,625)
- native/lilyframe-compiler/examples/brotli_check.rs (2,111)

Excerpts and greps (constants, record tags, flags):

- native/lilyframe-compiler/src/record.rs (51,972)
- native/lilyframe-compiler/src/css_parser.rs (29,024)
- native/lilyframe-compiler/src/selector.rs (89,305)
- native/lilyframe-compiler/src/cascade.rs (138,577)
- native/lilyframe-compiler/src/compiler/apply.rs (84,680)
- native/lilyframe-compiler/src/values.rs (43,092)
- native/lilyframe-compiler/src/site.rs (116,354)
- native/lilyframe-compiler/src/woff.rs (21,249)
- native/lilyframe-compiler/src/compiler/mathml.rs (83,542)
- native/lilyframe-compiler/src/compiler/build.rs (136,769)
- native/lilyframe-compiler/src/html.rs (41,680)
- native/lilyframe-compiler/src/states.rs (10,804)
- native/lilyframe-ui/include/lilyframe_ui.h (131,218): the two defines only

Excerpts:

- native/froglight/src/main.rs (260,054): the arguments struct, --device, --platform, --site, usage

Fidelity scripts, header comments (fast.mjs also lines 1-100 and its flags):

- scripts/fidelity/analyze.mjs (15,616)
- scripts/fidelity/benchall.mjs (5,319)
- scripts/fidelity/compare.mjs (8,139)
- scripts/fidelity/corpusmeta.mjs (18,489)
- scripts/fidelity/diffreport.mjs (8,632)
- scripts/fidelity/edge.mjs (3,516)
- scripts/fidelity/edgeboxes.mjs (4,734)
- scripts/fidelity/edgeref.mjs (8,160)
- scripts/fidelity/fast.mjs (17,605)
- scripts/fidelity/flcapture.mjs (3,382)
- scripts/fidelity/follow.mjs (1,453)
- scripts/fidelity/generate.mjs (17,920)
- scripts/fidelity/overlay.mjs (7,908)
- scripts/fidelity/pixdiff.mjs (5,121)
- scripts/fidelity/shadowproof.mjs (2,872)
- scripts/fidelity/system-command.mjs (1,539)
- scripts/fidelity/system-command.test.mjs (5,247)
- scripts/fidelity/walkdiff.mjs (6,313)
- scripts/fidelity/runs/2026-11-24.json (5,030): its first 1,500 bytes

C# layout oracle:

- tests/LilyFrame.Layout.Tests/oracle.mjs (9,455): header and environment variables
- src/LilyFrame.Layout/LilyFrame.Layout.csproj (304)
- src/LilyFrame.Layout/LayoutEngine.cs (14,497): grep
- src/LilyFrame.Layout/LayoutNode.cs (4,828): grep

Commit messages (git log -1), all 19 cited:

- d24d767e, ff25eacc, c50b3dfa, c7e2ce4b, fe81d024, 44d43ecb, 4017e2db, 1fa2d0af, be0d8570, 501f45ad, 4ca6a378,
  f643837d, 53f8c2c1, dfdc8afa, 82577ac0, 3dea1741, 7b62aa29, d635f642, 9ba3830a.
- The file lists of the first ten could not be read: blob fetches failed, because the forge refused the key from Git
  Bash's ssh. The commit messages were enough.
- `git ls-files` of native/lilyframe-compiler (75 test files), scripts/fidelity and LilyFrame.Layout.

---


### Files read (path, size in bytes)

Read fully:
- native/lilyframe-host/include/lilyframe_host.h (41,324)
- native/lilyframe-host/src/lib.rs (14,658)
- native/lilyframe-host/src/grants.rs (32,632)

Read in part (module docs plus the sections named):
- native/lilyframe-host/src/froglet.rs (145,520): L1-130, 130-340, 395-500, 590-600, 775-830
- native/lilyframe-host/src/froglet/dom.rs (191,015): L1-140, 248-330, 409-420, 800-833, 885-1500
- native/lilyframe-host/src/ffi.rs (110,929): L1-28, consts grep, L1541-1700
- native/lilyframe-host/src/ffi_inspect.rs (28,968): module doc
- native/lilyframe-host/src/jsbridge.rs (32,091): L1-40
- native/lilyframe-host/src/scrollbar.rs (27,694): L9-21, 317-330
- native/lilyframe-host/src/pinch.rs (7,639): module doc, L7-55 grep
- native/lilyframe-host/examples/inspect_embed.c (7,674): L1-30
- docs/froglet-page-logic.md (35,882): headings, L33-72, L191-235, L351-366
- src/LilyFrame.UI.Interop/RustHostView.cs (5,858): L1-60
- src/LilyFrame.UI.Interop/LfhRenderTypes.cs (7,087): L120-160
- native/froglight/src/js.rs, main.rs, cpu.rs: grep for FrogletWorld only (sizes not taken)

Module docs (//!) and/or grep only (sizes from wc -c):
app_window.rs 56,262; approvals.rs 4,606; blackbox.rs 16,840; bundle.rs 18,049; bytecode.rs 3,950; clusters.rs 4,458;
core.rs 21,077; date_picker.rs 10,370; dates.rs 12,214; decode.rs 62,376; desktop.rs 63,237; document.rs 87,141;
draw.rs 100,394; electron.rs 74,044; external.rs 12,865; field.rs 11,576; files.rs 44,443; frames.rs 52,507;
hit_stacking_tests.rs 15,601; images.rs 67,197; inflate.rs 1,620; input.rs 77,610; inspect.rs 116,258;
inspect_agent.rs 35,121; inspect_device.rs 8,160; inspect_document.rs 54,825; inspect_embed.rs 24,644;
inspect_panels.rs 33,572; json.rs 12,556; live.rs 124,465; memory.rs 31,966; motion.rs 134,801; node.rs 17,164;
page.rs 105,056; paint.rs 19,629; paint_order.rs 24,048; plugins.rs 16,630; project.rs 17,751; pty.rs 45,488;
raster.rs 5,669; remembered.rs 7,600; rounded.rs 18,159; scripts.rs 134,978; scroll.rs 11,650; selection.rs 20,905;
session.rs 25,788; shadow.rs 90,628; style.rs 20,345; svg.rs 352; test_host.rs 4,460; text_lines.rs 10,520;
trace.rs 1,965; truetype.rs 554; video.rs 47,969; view.rs 314,337; view_link.rs 32,269; view_pages.rs 87,087;
*_tests.rs files (module docs only). Other C# files: RustHostView.Engine.cs 2,268, .Frame.cs 3,283, .Live.cs 7,646,
.Memory.cs 3,985, .Render.cs 11,377, LfhFrameTypes.cs 3,139, LfhLiveTypes.cs 4,053, LfhTypes.cs 4,420 (grep of public
API and of "lfh_*" export names). Docs sizes only: docs/inspector.md 32,056, docs/mobile.md 7,063,
docs/electron-compat.md 246,929, docs/node-isolate.md 29,510, docs/froglight.md 112,996.

Listed only: `git ls-files native/lilyframe-host` (200 files: inspector/*.js|css|html, tests/*.rs, tests/c/*.c,
tests/froglet_dom fixtures, examples).

Commit messages read (`git log -1 --format=%B`): 3097b2b8 7b62aa29 e4a9d607 ca939063 5c31144e 2822d9b1 9de48207
26e6f75a 0c7fb277 3785a07e 8fcdd4c6 047b3a92 4f58b6b1 17bdb49a 7aec454d f4a69d48 c4410b9c 01f07bce 1ac90a0f fe81d024
b2746d3e 426d5e4a 28173d6b 9c50481c 0ffc2645 6d9b1be7. File lists fetched for 01f07bce 28173d6b 426d5e4a 3785a07e
e4a9d607 3097b2b8 (blob:none clone, via Windows OpenSSH).


### Slice D: files read (path, size in bytes)

All under lilyframe (origin/main 616a7efd).

- docs/rust-ui-spike.md 14908
- docs/rust-ui-flex.md 9708
- docs/rust-ui-grid.md 16153
- docs/rust-ui-tables.md 12611
- docs/rust-ui-floats.md 9616
- docs/rust-ui-inline.md 17699
- docs/rust-ui-text.md 13242
- docs/rust-ui-writing-modes.md 4080
- docs/rust-ui-paint.md 16436
- docs/rust-ui-input.md 7828
- docs/rust-ui-focus.md 6940
- docs/rust-ui-accessibility.md 5718
- docs/rust-ui-reuse.md 8608
- docs/rust-ui-retained-spike.md 9641
- docs/rust-ui-layout-conformance.md 13588
- docs/rust-ui-layout-speed.md 10960
- docs/web-emitter.md 11445
- docs/css-assets.md 9873
- docs/markup-import-spike.md 7772
- native/lilyframe-svg/README.md 4628
- native/lilyframe-svg/src/lib.rs (L205-L242 and grep of `pub fn` / `const MAX_` only)
- native/lilyframe-svg/tests/untrusted_svg.rs (first 30 lines)
- native/lilyframe-svg/examples/svg_depth.rs (first 15 lines)
- native/lilyframe-wpt/README.md 4218
- native/vendor/taffy/README.md 453
- examples/RustUiProbe/README.md 1835
- examples/RustPaintScene/README.md 7848
- examples/NativePaintScene/README.md 7348
- native/lilyframe-ui/include/lilyframe_ui.h (grep of lf_svg only; read in full by slice A)
- <home>\AppData\Local\Temp\claude\s\662646625240\scratchpad\lf\c-sub3.txt 47458 (all 141 lines)
- Commit bodies: d40b97a1, 8fa70f10, 0d4243d8, ab70dcc9, 1bd2b20b, f00ed020, 0fa77d0c, aaa6a852, 2ab4435d, 5474819e, 706a9333
- `git ls-files` of native/lilyframe-host, native/lilyframe-svg, native/lilyframe-wpt, src/LilyFrame.Web, src/LilyFrame.Style

The other sources of the brief (docs/rust-ui-retained-abi.md, docs/fidelity.md, src/LilyFrame.Layout/README.md, native/lilyframe-compiler/PORT.md, scripts/fidelity/README.md, both C headers, the lilyframe-host sources) are listed in the slice A, B and C sections above.



### Files read (path relative to the repo unless absolute; size in bytes)

| File | Bytes |
|---|---|
| <work-folder>\FORMAT.md | (read whole; ~1.9 KB) |
| <home>\AppData\Local\Temp\claude\s\662646625240\scratchpad\lf\c-sub4.txt | 75 lines (all read) |
| docs/scalpel-cli.md | 10392 |
| docs/scalpel-memory.md | 18950 |
| docs/scalpel-reports.md | 12354 |
| HANDOVER-scalpel-reports.md | 19738 |
| native/unbound-electron/skills/scalpel/SKILL.md | 7630 |
| native/unbound-electron/tools/scalpel-report/samples/README.md | 1950 |
| native/unbound-electron/tools/scalpel-report/samples/ScalpelSample-20261203-145403/resume.md | 2429 |
| native/unbound-electron/tools/scalpel-report/samples/EcoleDemo-20261203-145408/resume.md | 2284 |
| samples/EcoleDemo-20261203-145408/.frog-trace-report | 27 |
| samples/EcoleDemo-20261203-145408/logs.txt | 788 (first 600 bytes) |
| docs/scalpel-reports/ | listed: 29 PNG pictures (black-box-*, chrome-trace-*, compare-two-reports, example-report, froglight-memory, logs-*, scalpel-measure, tracy-*, two-reports-side-by-side) |
| docs/inspector.md | 32056 |
| examples/Inspector/README.md | 5577 |
| scripts/inspector-mcp.py | 33557 (docstring, constants, TOOLS table, main; tool function bodies skimmed by name) |
| docs/studio-spec.md | 18736 |
| docs/spec.md | 37996 |
| docs/vscompiled-web-memory.md | 25891 |
| docs/README.md | 2819 |
| README.md | 4533 |
| AGENTS.md | 7152 |
| scripts/dashboard/README.md | 6126 |
| scripts/dashboard/dashboard.mjs | header comment and option names only |
| scripts/dashboard/fidelity.mjs | header comment and option names only |
| docs/electron-compat.md | 246929 (read only #### What the memory is made of, L2005-L2287) |
| docs/froglight.md | L198-L225 only (FROGLIGHT_STATS, --scalpel-proc) plus grep hits |
| docs/froglet-page-logic.md | L380-L470 only (Scalpel v2, v3) plus grep hits |
| native/unbound-electron/tools/scalpel.cjs | 31535 (header L1-L80) |
| native/lilyframe-host/src/blackbox.rs | 16840 (L1-L60) |
| native/lilyframe-host/src/project.rs | grep of blackbox parser lines only |
| src/LilyFrame.Model/Nodes/NodeKind.cs | read whole (small) |
| origin/feat/fletx-moss:native/unbound-electron/tools/scalpel-site.cjs | 5872 (read whole) |
| origin/feat/fletx-moss:.../scalpel-window/v4/scalpel.fletx, scalpel.native.fletx, froglet.fletproj | read whole (small) |
| origin/feat/fletx-moss:.../v4/source.fletx | head (60 lines) |
| origin/feat/fletx-moss:.../v4/source.web.fletx | head (40 lines) |
| origin/feat/fletx-moss:.../v4/frame.fletx | declarations and doc comments only |
| origin/feat/fletx-moss:native/unbound-electron/tools/scalpel-site-check.cjs, scalpel-v4-compare.cjs | headers |
| origin/feat/fletx-moss:native/lilyframe-host/tests/froglet_dom.rs | grep hits for scalpel |
| git log subjects | `git log --all | grep -i scalpel` (140 commits; 65 not in c-sub4.txt, listed and status-checked) |
| commit bodies | ~70 read in full or first 1.5 KB (all c-sub4 entries of substance, the v4 commits, the main Scalpel feature commits) |

Statuses come from `git merge-base --is-ancestor <sha> origin/main` and `git branch -r --contains`. Of the c-sub4 commits,
these are not on main: bbe926ae, ad8ed687, 94695455, d4a86835, cbbdd655, 34ad0c3d and 58d21c50 (feat/fletx-moss,
feat/moss-frogpkg), and 1d1619fb (wip/2026-12-02/lf-froglet-j1-step4, a WIP snapshot "not for main"; it has no row). All
the others are on main. Of the scalpel commits outside c-sub4, 21 are on feat/fletx-moss only: e0ba661e, d1ce8375,
13ba8202, 87db9035, 9af48c51, 1dbd2b51, d9b33530, 53ba8e1e, 55b6c201, 74641b5a, 75447a1b, c5c072d8, c1ee47c6, d6194c88,
9cb613cb, 5c322ab1, 6686afcd, 005b1da4, 5e1d9420, 8d895ebd and c7c6e566.

c-sub4 commits that yield no row of their own (merges, bumps, Sonar fixes): 4fdabd5b, 1784605e, cf041c79, f1d55fcc (I cited the
last two in the memory-budget row), 2bfdedf3, e20898c1, 9b15bc5c, 187e4068, 34ad0c3d, 41de92d9, 0a8ee850, b0c1ca59,
0d4243d8, 5cca5a95 (lilyframe-svg font paths: SVG part). The fidelity bench commits (f7153362, c67a3459, 9d03407e,
1fa2d0af, f057362c) are only cited by the dashboard rows; the testing part presumably owns the bench.


## Pass F (F-satellites)

### 5. Files read (path, size in bytes, coverage)


#### frog-docs (frog-docs)
- README.md 1704 (full)
- DESIGN.md 11166 (full)
- FORMAT.md 9790 (full)
- HANDOVER.md 2126 (full)
- QUESTIONS.md 1768 (full)
- VERIF-WINDOWS.md 3925 (first 1500 bytes)
- docs/01-quickstart.md 1693 (full)
- docs/02-configuration.md 2741 (full)
- docs/03-writing.md 3527 (full)
- docs/froglet/01-who-froglet-is-for.md 4150 (full)
- docs/froglet/02-working-with-an-ai.md 2799 (full)
- frog-docs.toml 177 (full)
- assets/style.css (token lines 9-63), conformance/ (listing), all commit subjects


#### frog-site (frog-site)
- QUESTIONS.md 1354, README.md 573, docs/documentation.md 1501, docs/getting-started.md 637, docs/index.md 1643,
  docs/products.md 1876, docs/status.md 2369, build.sh 795, frog-docs.toml 527 (all full); all commit subjects


#### frog-graph (frog-graph)
- DESIGN.md 14427 (parts), HANDOVER.md 10335 (full), QUESTIONS.md 12998 (full), README.md 4350 (full)
- docs/TADPOLE-DESIGN.md 23181 (full), docs/TADPOLE-WORKBENCH.md 42737 (large parts)
- docs/TADPOLE-NODE-EDITOR.md 9454 (headings and limits), docs/TADPOLE-NODE-EDITOR-DECISIONS.md 8425 (headings)
- docs/TADPOLE-AUDIT-REVIEW2.md 17904 (headings), docs/TADPOLE-AUDIT-SLICE1.md 4892 (headings); all commit subjects


#### frog-gpu (frog-gpu)
- README.md 3953, DESIGN.md 14704, HANDOVER.md 3381, QUESTIONS.md 2182 (full); include/frog_gpu.h 16647 (grep of functions and enums); all commit subjects


#### frog-memory (frog-memory)
- README.md 7532, HANDOVER.md 2644, QUESTIONS.md 1687, docs/FROGLET-CONTRACT.md 9162, docs/FROGLET-PACKAGE.md 3105 (full); include/frog_memory.h 25424 (grep of functions); all commit subjects


#### frog-work (frog-work)
- README.md 24905 (most), QUESTIONS.md 10845 (headings); all commit subjects


#### FrogEngine-CPP, FrogEngine-Csharp, EcoleAce, froglet (only where they touch Froglet or the toolchain)
- FrogEngine-CPP\BLACKBOX.md 9400 (parts); commits filtered by the brief's grep
- FrogEngine-Csharp Core/Scripting/FrogletBindings/Interfaces/core.fleti 8229 (full); FrogletGameRuntime.cs and FrogletRuntimeOptions.cs (grep of budgets and tier); commits filtered by the grep
- EcoleAce: commit and file grep only (no Froglet feature; "moss" hits are textures)
- froglet main (read-only clone <work-folder>): Docs/froglet/embed-protocol.md 10605 (first 60 lines); branch list and merge state against origin/main 1faa9c3


#### Coordination files (<coordination>)
- DECISIONS.md 72153 (full), QUESTIONS-OUVERTES.md 14425 (full), CONSIGNES.md 10207 (full), CONSIGNES-v2.md 8157 (first 3000 bytes)
- HANDOVER-froglet-dom.md 5159, HANDOVER-j1-review.md 4989, HANDOVER-j2.md 2642, HANDOVER-merge-2026-12-02.md 2790 (full)
- HANDOVER-perf-froglight.md 41061 (grep and headings), HANDOVER-ram-2026-12-02.md 11581 (grep and headings)
- ANALYSE-PROJET-2026-12-02.md 95537 (headings, sections 4 and 9)


#### Side-session notes (<session-notes>), all full
- allocator-windows-handover.md 1055, compile-times-windows-baseline.md 4121, frog-installers-handover.md 1672,
  froglet-caps-mods-progress.md 7748, frogpkg-lan-handover.md 5282, frogpkg-ui-handover.md 4752,
  frogpkg-ui-phase1-table.md 5339, gpu-trim-progress.md 2954, lang-workbench-handover.md 4254,
  lilyframe-frogpkg-frog-bind-gaps.md 4923, manifest-froglet-block-handover.md 6619,
  native-compile-speed-handover.md 3445, owner-names-handover.md 7444, packs-handover.md 994,
  private-deps-design.md 8493, project-creator-progress.md 4842, tool-commands-design.md 14205,
  vscode-lsp-out-of-box-handover.md 1531


### Not read in full (coverage gaps)
- frog-graph DESIGN.md, TADPOLE-WORKBENCH.md and the three audit/decision files beyond headings and parts.
- frog-work README tail and QUESTIONS body (internal tool).
- HANDOVER-perf-froglight.md and HANDOVER-ram-2026-12-02.md bodies (FrogLight performance, outside Froglet).
- ANALYSE-PROJET-2026-12-02.md outside sections 4 and 9.
- Two blobs in partial clones could not be fetched (promisor fetch refused, publickey); read from the full froglet clone instead.


## Pass G (G-internals)

### Files read (path, size in bytes)

On origin/main (1faa9c3), in froglet/ (whole file, or its doc comments and headings via grep/sed):

- DESIGN-FROGPKG.md (15558)
- Docs/DESIGN-LANG-WORKBENCH.md (55709)
- Docs/FROGPKG.md (18804)
- Docs/MANIFEST.md (16330)
- Docs/PACKAGES.md (62676)
- Docs/froglet/c-abi.md (34503)
- Docs/froglet/dom.md (13985)
- Docs/froglet/ffi-mutants.md (6894)
- Docs/froglet/gpu.md (6703)
- Docs/froglet/memory.md (21022)
- Docs/froglet/wasm-playground.md (9680)
- Docs/froglet/web.md (26486)
- Editors/Language/generate.mjs (94971)
- Editors/PARITY.md (23711)
- Froglet.DebugAdapter/FrogletDebugSession.cs (31423)
- Froglet.Fory/README.md (18400)
- Froglet.Generators/README.md (6174)
- Froglet.Js/FletJsCompiler.cs (3459)
- Froglet.Js/README.md (8350)
- Froglet.Js/SyntaxEmitter.cs (11106)
- Froglet.Js/Web/FletWebCompiler.cs (19892)
- Froglet.Js/Web/FletWebSite.cs (13398)
- Froglet.Js/Web/JsFunctionEmitter.cs (65577)
- Froglet.Js/Web/froglet-page.js (10976)
- Froglet.Packages/FrogProject.cs (12259)
- Froglet.Workbench/Declaration.cs (6243)
- Froglet.Workbench/FgramReader.cs (50862)
- Froglet.Workbench/LoweredDocument.cs (6212)
- Froglet.Workbench/WorkbenchBinder.cs (9312)
- Froglet.Workbench/WorkbenchCatalog.cs (6552)
- Froglet.Workbench/WorkbenchEditor.cs (14723)
- Froglet.Workbench/WorkbenchLexer.cs (9019)
- Froglet.Workbench/WorkbenchLowerer.cs (12541)
- Froglet.Workbench/WorkbenchParser.cs (15414)
- Froglet.Workbench/WorkbenchSourceModuleProvider.cs (3427)
- Froglet/Bytecode/FletDebugInfo.cs (10390)
- Froglet/Bytecode/FletOverloadNames.cs (2981)
- Froglet/Bytecode/Instruction.cs (504)
- Froglet/Bytecode/OpCode.cs (3365)
- Froglet/Compilation/AsyncLowerer.cs (86207)
- Froglet/Compilation/BytecodeCompiler.Async.cs (22430)
- Froglet/Compilation/BytecodeCompiler.Futures.cs (15290)
- Froglet/Compilation/BytecodeCompiler.Generics.cs (36942)
- Froglet/Compilation/BytecodeCompiler.Narrowing.cs (7796)
- Froglet/Compilation/BytecodeCompiler.Newtypes.cs (12405)
- Froglet/Compilation/BytecodeCompiler.Overloads.cs (43813)
- Froglet/Compilation/BytecodeCompiler.RefSafety.cs (25602)
- Froglet/Compilation/BytecodeCompiler.ReifiedNatives.cs (16503)
- Froglet/Compilation/BytecodeCompiler.WorkerChecks.cs (46178)
- Froglet/Compilation/BytecodeCompiler.Workers.cs (41844)
- Froglet/Compilation/BytecodeCompiler.cs (325297)
- Froglet/Compilation/C/CFunctionEmitter.StackText.cs (9537)
- Froglet/Compilation/C/CFunctionEmitter.cs (193754)
- Froglet/Compilation/C/CLocalLiveness.cs (6298)
- Froglet/Compilation/C/CLoopFacts.cs (19590)
- Froglet/Compilation/C/CObjectModel.Escapes.cs (27700)
- Froglet/Compilation/C/CObjectModel.cs (63410)
- Froglet/Compilation/C/CTryRegions.cs (6487)
- Froglet/Compilation/C/CValueModel.cs (40718)
- Froglet/Compilation/C/FletCCompiler.cs (40514)
- Froglet/Compilation/C/FletCDom.cs (77180)
- Froglet/Compilation/C/FletCFallbackReason.cs (3138)
- Froglet/Compilation/C/FletCLibrary.cs (102547)
- Froglet/Compilation/C/FletCLibraryExports.cs (25930)
- Froglet/Compilation/FletCompilation.cs (14737)
- Froglet/Compilation/FletDomSynthesis.cs (22498)
- Froglet/Compilation/FletExternGlueSynthesis.cs (21487)
- Froglet/Compilation/Foreign/FletForeignBindings.cs (36840)
- Froglet/Compilation/Il/DynamicMethodEmitter.cs (154755)
- Froglet/Compilation/Il/FletIlBudgetMode.cs (491)
- Froglet/Compilation/Il/FletIlCompiledModule.cs (28929)
- Froglet/Compilation/Il/FletIlCompiler.cs (17275)
- Froglet/Compilation/Il/FletIlSupportMatrix.cs (18016)
- Froglet/Compilation/Il/IlGeneratedTypes.cs (59038)
- Froglet/Compilation/Il/IlStructAnalysis.cs (9747)
- Froglet/Compilation/Il/TypedBytecodeLowerer.cs (113520)
- Froglet/Compilation/Lowering/FletLoweredModule.cs (8581)
- Froglet/Compilation/Platforms/FletPlatformFile.cs (38910)
- Froglet/Compilation/Platforms/FletPlatformSelection.cs (24054)
- Froglet/Compilation/Semantics/FletNarrowingAnalysis.cs (35575)
- Froglet/Compilation/Semantics/GenericTypeNames.cs (10649)
- Froglet/Compilation/SourceModuleGraph.cs (64713)
- Froglet/Debugging/FletDebugger.cs (24188)
- Froglet/Extensions/FletActiveSyntaxSet.cs (10191)
- Froglet/Extensions/FletExtensionLowerer.cs (71484)
- Froglet/Extensions/FletExtensionPipeline.cs (7383)
- Froglet/Extensions/FletLoweringHandlers.cs (9828)
- Froglet/Extensions/FletPackageLock.cs (10983)
- Froglet/Extensions/FletPackageResolver.cs (15265)
- Froglet/Hosting/FletBuildTarget.cs (2302)
- Froglet/Hosting/FletHost.cs (18088)
- Froglet/Hosting/FletHostBuilder.cs (23440)
- Froglet/Hosting/FletModuleProviders.cs (13246)
- Froglet/Hosting/IFletScheduler.cs (4608)
- Froglet/Lexing/InterpolatedStringTokenValue.cs (572)
- Froglet/Lexing/Lexer.cs (19069)
- Froglet/Native/froglet-rt.h (178047)
- Froglet/Parsing/Parser.cs (80939)
- Froglet/ProjectSystem/FletCapabilities.cs (4223)
- Froglet/ProjectSystem/FletDependencyLock.cs (20627)
- Froglet/ProjectSystem/FletInstalledPackages.cs (9759)
- Froglet/ProjectSystem/FletManifestDirectives.cs (3318)
- Froglet/ProjectSystem/FletProjectManifest.cs (11974)
- Froglet/ProjectSystem/FletProjectManifestLoader.cs (29077)
- Froglet/ProjectSystem/Manifest/FletManifestLowering.cs (25603)
- Froglet/ProjectSystem/Manifest/FletManifestMigration.cs (32074)
- Froglet/ProjectSystem/Manifest/FletManifestSyntax.cs (26921)
- Froglet/ProjectSystem/SystemFiles/FletSystemFiles.cs (40483)
- Froglet/README.md (58243)
- Froglet/Runtime/FletExecutionOptions.cs (287)
- Froglet/Runtime/FletRuntimeTypeCheck.cs (6808)
- Froglet/Runtime/FletTypeFacts.cs (28918)
- Froglet/Runtime/FletValue.cs (49984)
- Froglet/Runtime/FletValueKind.cs (704)
- Froglet/Runtime/FletVirtualMachine.Fast.cs (113720)
- Froglet/Runtime/FletVirtualMachine.cs (126007)
- Froglet/Runtime/Workers/FletWorker.cs (6649)
- Froglet/Runtime/Workers/FletWorkerTransfer.cs (15694)
- Froglet/StandardLibrary/FletMemoryDiagnostics.cs (12213)
- Froglet/Syntax/SyntaxTree.cs (1768)
- Froglet/Text/FletSourceMap.cs (6659)
- LSP_SERVER_HANDOFF.md (62014)
- Site/SITEMAP.md (5006)
- Tests/Froglet.Conformance/platforms/README.md (6356)
- Tests/Froglet.Corpus/README.md (6498)
- Tests/Froglet.Corpus/corpus.json (27092)
- Tests/Froglet.Tests/CorpusTests.cs (9538)
- Tools/FletSelfHost/COMPARISON.md (7654)
- Tools/FrogCli/Cli.Build.cs (23937)
- Tools/FrogCli/Cli.Run.cs (37429)
- Tools/FrogletLanguageServer/Analysis/AnalysisScheduler.cs (11340)
- Tools/FrogletLanguageServer/Analysis/FrogletAnalyzer.cs (24387)
- Tools/FrogletLanguageServer/Analysis/LanguageAnalyzers.cs (13910)
- Tools/FrogletLanguageServer/Analysis/WorkbenchDocumentAnalyzer.cs (13102)
- Tools/FrogletLanguageServer/Documents/DocumentChangeBroker.cs (10263)
- Tools/FrogletLanguageServer/Engine/InterfaceBackedModule.cs (12889)
- Tools/FrogletLanguageServer/Engine/StudioProject.cs (11514)
- Tools/FrogletLanguageServer/Handlers/CodeActionHandlers.cs (5336)
- Tools/FrogletLanguageServer/Handlers/ComfortHandlers.cs (17578)
- Tools/FrogletLanguageServer/Handlers/LanguageFeatureHandlers.cs (20503)
- Tools/FrogletLanguageServer/Registry/LanguageManifest.cs (22792)
- Tools/FrogletLanguageServer/Registry/LanguageRegistry.cs (20620)
- Tools/FrogletLanguageServer/Workspace/WorkspaceIndex.cs (13730)
- Tools/FrogletMcp/README.md (9513)
- scripts/hand_mutants.py (4389)

On branches (git show), whole or doc comments:

- origin/feat/fletx-moss:HANDOVER-fletx-moss.md (50715)
- origin/feat/fletx-moss:Froglet/Compilation/FletPage.cs (11229)
- origin/feat/caps-fletmod:Froglet/Bytecode/Serialization/FletBytecodeFile.cs (10552)
- origin/feat/caps-fletmod:Froglet/Mods/FletBytecodeVerifier.cs (34899)
- origin/feat/caps-fletmod:Docs/PACKAGES.md (72061)
- git diff --stat / git log of origin/feat/fletx-moss, feat/caps-forbid, feat/caps-grants, feat/caps-fletmod,
  claude/frog-bind-96f1ad, perf/native-compile-speed, perf/vm-il-memory, perf/native-c, perf/native-alloc (listings only)

Directory listings (names and sizes, not contents): Froglet/* (every file of Bytecode, Compilation, Debugging,
Diagnostics, Extensions, Hosting, Interfaces, Lexing, Native, Parsing, ProjectSystem, Runtime, StandardLibrary,
Syntax, Text), Tools/FrogletLanguageServer, Tools/FletSelfHost, Tools/FrogCli, Froglet.Js/Web, Froglet.Workbench,
Froglet.Packages, Froglet.Gpu, Web/*, Editors/*, Tests/* (every suite), Packages/, scripts/.

Also read: <work-folder>\FORMAT.md (2032), codes-main.txt (4232, first 60 lines),
B-modules-ffi.jsonl (21782, first 3 rows, for style).

## Pass H (what changed from 6 to 22 December 2026, main 0e6089a8)

The files that the rows of this pass cite, 241 in all; the rows give the lines. 68 rows also rest on a program that was run.

- `Bundled/froglet.lowering`: README.md
- `Bundled/std.cli`: README.md
- `Bundled/std.core/interfaces`: std.fleti
- `Bundled/std.fs`: README.md
- `Bundled/std.math`: README.md
- `Bundled/std.parallel`: README.md
- `Bundled/std.workers`: README.md
- `(root)`: CLAUDE.md, DESIGN-ZERO-CONFIG.md, FROGLET_SPEC.md, HANDOVER-bare-conditions.md, HANDOVER-contracts-z3.md,
  HANDOVER-fast-frontend.md, HANDOVER-fast-native.md, HANDOVER-fix-table.md, HANDOVER-frog-debug.md,
  HANDOVER-include-css.md, HANDOVER-include-html.md, HANDOVER-installed-run.md, HANDOVER-lib-c-abi.md,
  HANDOVER-selfhost-under-30s.md, HANDOVER-shortcuts.md, HANDOVER-web-runtime-one.md, HANDOVER-web-weight.md,
  README.md, SPEC.md, TASK.md
- `Docs`: CANON_EXAMPLES.md, DATA.md, FROGPKG.md, LANGUAGE-STUDIO.md, MANIFEST.md, MODS.md, MODULAR.md, PACKAGES.md,
  POND.md, PROJECTS.md
- `Docs/froglet`: compute.md, contracts-z3.md, contracts.md, copy-control.md, debugging.md, dom.md, editions.md,
  fletx.md, guarantees.md, hybrid.md, iterators.md, java.md, plugins.md, python.md, security.md, shader.md, store.md,
  wasm-playground.md, web.md
- `Examples/Froglet/debugging`: orders.flet
- `Examples/Froglet/fix_table_library`: README.md
- `Examples/Froglet/shaders`: blur.dew, lamps.dew, main.flet, sea.dew, world.dew
- `Froglet.Js/Web`: froglet-lib.js
- `Froglet.Packages.Native/Bind`: FrogBindRules.cs
- `Froglet/Bytecode/Serialization`: FletPackageExports.cs
- `Froglet/Native`: froglet-rt-collections.h, froglet-rt-text.h, froglet-rt.c, froglet-rt.h
- `Froglet/ProjectSystem`: FletDependencyLock.cs, FletProjectManifestLoader.cs
- `Froglet/StandardLibrary/SystemInfo`: StandardSystemModule.cs
- `Froglet/StandardLibrary/Ui`: StandardUiSource.cs
- `Packages/canon`: TODO.md
- `Packages/canon/all`: README.md
- `Packages/canon/cli`: README.md
- `Packages/canon/compress`: README.md
- `Packages/canon/concurrent`: README.md
- `Packages/canon/crypto`: README.md
- `Packages/canon/data`: README.md
- `Packages/canon/db`: README.md
- `Packages/canon/fs`: README.md
- `Packages/canon/http`: README.md
- `Packages/canon/i18n`: README.md
- `Packages/canon/image`: README.md
- `Packages/canon/log`: README.md
- `Packages/canon/math`: README.md
- `Packages/canon/net`: README.md, net.flet
- `Packages/canon/path`: README.md
- `Packages/canon/process`: README.md
- `Packages/canon/regex`: README.md
- `Packages/canon/sys`: README.md
- `Packages/canon/test`: README.md
- `Packages/canon/text`: README.md
- `Packages/canon/time`: README.md
- `Packages/canon/ws`: README.md
- `Packages/flint`: README.md
- `Site`: WRITING.md
- `Tests/Froglet.Corpus/programs`: float-stores.flet
- `Tools/Ccmel`: README.md, bootstrap.sh, host-surface.txt
- `Tools/Ccmel/src/Ccmel`: BytecodeWriter.flet
- `Tools/Ccmel/src/Host`: Numbers.flet
- `Tools/FletJvm`: DESIGN.md
- `Tools/FletLlvm/Ir`: FullEmitter.flet, Kinds.flet
- `Tools/FletLlvm/runtime`: fletllvm-full-rt.c, fletobj.c
- `Tools/FletSelfHost/Bundled/graphic.shader`: shader.flet
- `Tools/FletSelfHost/Bundled/std.contracts`: contracts.flet
- `Tools/FletSelfHost/Bundled/std.webgl.names`: names.flet
- `Tools/FletSelfHost/Bytecode`: FletExternFunction.flet, OpCode.flet
- `Tools/FletSelfHost`: COMPARISON.md, CompileDriver.flet, GAPS.md
- `Tools/FletSelfHost/Compilation`: AsyncLowerer.flet, BodyRecords.flet, BytecodeCompiler.flet, DewFiles.flet,
  FletSourceSynthesis.flet, ModuleGrammar.flet, SourceModuleGraph.flet
- `Tools/FletSelfHost/Compilation/Semantics`: FletNarrowingAnalysis.flet
- `Tools/FletSelfHost/Dew`: DewChecker.flet, DewFlow.flet, DewFold.flet, DewFroglet.flet, DewGlsl.flet,
  DewInPlace.flet, DewLanguage.flet, DewLayout.flet, DewLexer.flet, DewMerge.flet, DewModule.flet, DewParser.flet,
  DewProcessor.flet, DewSlang.flet
- `Tools/FletSelfHost/Diagnostics`: FixTable.flet, Hints.flet, ScreenChecks.flet
- `Tools/FletSelfHost/Extensions`: ContractsLowering.flet, FletBundledLowering.flet, FletSyntaxPolicy.flet,
  FletValidationPolicy.flet, LibrarySlotsPass.flet, ParallelLowering.flet
- `Tools/FletSelfHost/Host`: Numbers.flet
- `Tools/FletSelfHost/Html`: HtmlModule.flet
- `Tools/FletSelfHost/Lexing`: Lexer.flet
- `Tools/FletSelfHost/Moss`: MossCss.flet, MossLexer.flet, MossParser.flet, MossResolver.flet, MossValues.flet
- `Tools/FletSelfHost/Parsing`: Parser.flet
- `Tools/FletSelfHost/ProjectSystem`: FletEditions.flet, FletInstalledPackages.flet, FletSyntaxSettings.flet
- `Tools/FletSelfHost/Runtime`: FletTypeFacts.flet
- `Tools/FletSelfHost/tests/backends`: TABLE.md
- `Tools/FletSelfHost/tests`: dew.sh, flint.sh, library_slots.sh, moss_widths.sh, webgl_runtime.mjs
- `Tools/FletSelfHost/tests/dew`: functions.dew, parts.dew, rules.dew
- `Tools/FletVm/Bytecode`: DebugTable.flet
- `Tools/FletVm`: COMPARISON.md, Embed.flet
- `Tools/FletVm/Runtime`: FletVirtualMachine.flet, Values.flet
- `Tools/FletVm/bench/results`: 2026-12-13.md
- `Tools/FrogCli`: Cli.AiSkills.cs, Cli.Api.cs, Cli.Bind.cs, Cli.BuildPackage.cs, Cli.Config.cs, Cli.Extension.cs,
  Cli.Run.cs, Cli.Setup.cs, Cli.cs, CliArguments.cs, HybridBuild.cs
- `Tools/FrogCliSelfHost/Docs`: Lsp.md
- `Tools/FrogCliSelfHost`: README.md, assemble.sh, selfcompile.sh
- `Tools/FrogCliSelfHost/src/Cli`: AnalysisSession.flet, Audit.flet, BuildCache.flet, CliArgs.flet, Commands.flet,
  Contracts.flet, DebugExpression.flet, DebugSession.flet, DefaultHostSurface.flet, Dew.flet, Diagnostics.flet,
  Fix.flet, Hook.flet, LibEmitter.flet, Lookup.flet, Lsp.flet, Mcp.flet, Migrate.flet, NativeModule.flet,
  NativeToolchain.flet, PageRuntime.flet, PageShake.flet, PageWriter.flet, ProjectManifest.flet, Watch.flet,
  WebEmitter.flet
- `Tools/FrogCliSelfHost/surface`: cli-host-surface.txt
- `Tools/FrogCliSelfHost/tests`: Audit.sh, CLibraryCompact.sh, Debug.sh, Guarantees.sh, InstalledRun.sh,
  LongRunning.sh
- `Tools/FrogCliSelfHost/web`: froglet-vm.js, generate.sh
- `Tools/FrogletBenchmarks`: README.md
- `Tools/FrogletEvals/reports`: Q3-messages.md, rust-twins.md, screens-first-trial.md, skills-three-models.md
- `installer`: CHANGELOG.md, README.md
- `installer/ai`: README.md
- `installer/npm/create-lilyframe`: index.js
- `installer/npm/froglet/bin`: frog.js
- `installer/npm`: install.sh, platforms.json
- `installer/release`: build-release.sh

Commits: 00abc55f, 01b2bfff, 02b224cd, 072fd1be, 0d95dbbb, 0dafc858, 0e6089a8, 183402a8, 18dcb77c, 19eac62d, 24aeb27d,
  29247b2b, 321c57f5, 3ec804a5, 572ccf49, 58714a6d, 5b311f19, 5c9029de, 5e3a7a37, 62a850b5, 63df932f, 65406a7d,
  68ffe192, 6bc0664f, 7273fb83, 72f51f33, 7583638a, 75d6d242, 792bba14, 7bfc03f4, 7d40c7dd, 81a50b7f, 82b6f60a,
  85b09d7b, 85c0fbdc, 872054c6, 882efacd, 89b9fc58, 9039384a, 926a4e53, 943dc896, a2af695b, a9173b7f, ab619121,
  ac599339, ad10a453, ad850779, ade038a0, ae7f7148, b018a8e0, b62947df, b8dd63e7, b90ffba6, bc153b82, c1f2d5c6,
  c884f0ab, cdc70442, d5ceb140, d7c7a0e0, dec5b300, df762abf, e377fa4f, e5e185b6, ea3ced6c, ebc66cf4, ebf54dc7,
  ec611547, ed5d117c, f24d7b66, f2f6034d, f45391d8, fced6b8a
