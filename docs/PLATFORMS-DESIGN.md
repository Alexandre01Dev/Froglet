# Froglet multiplateforme : composants par plateforme et paramètres système

*Branche `feat/froglet-platforms`, VM `agents`, 03/12/2026. La spec est `FROGLET_SPEC.md` §15.4. Ce document en
donne les raisons, l'état de l'art, l'ancrage dans le code, la table des capacités et le plan des lots. Rien n'est
implémenté : la syntaxe attend les réponses de `docs/platforms/QUESTIONS.md`.*

## 0. En bref

La demande (02/12) : déclarer un composant par catégorie de plateforme, et que le compilateur n'exige une
implémentation que pour les plateformes que le projet vise ; puis régler les paramètres système (permissions, iOS,
Android, Windows) depuis un seul endroit.

**Ce qu'on fait, en partant de l'existant :**

1. **Les noms.** `windows macos linux android ios web`, les familles `pc` et `phone`, la cible `native`. Ce sont les
   valeurs que `std.platform.name()` et `data-platform` donnent déjà.
2. **Le manifeste.** Une ligne `platforms pc phone`. Sans cette ligne, rien ne change pour les projets existants.
3. **Les fichiers.** `nom.ios.flet`, `nom.phone.flet`, etc. Ils généralisent `nom.web.flet` et `nom.native.flet`,
   qui existent déjà (§15.3). Le fichier le plus précis gagne, et le contrat est vérifié.
4. **Les déclarations.** `abstract fun` dans un module donne le contrat. Les variantes se marquent avec
   `@platform(phone)`, et la plus précise gagne. `abstract` est déjà un mot-clé, et c'est le mot de l'utilisateur
   (« un système automatique d'abstract »). `@Nom(...)` est déjà dans la grammaire de base.
5. **`when platform { ios => … pc, web => … }`**, vérifié exhaustif contre le manifeste.
6. **Une compilation vérifie toutes les plateformes visées**, puis génère le code d'une seule. Une implémentation
   Linux manquante se voit donc depuis Windows.
7. **Les capacités.** On reprend la ligne `capability <nom> …` que les hôtes LilyFrame lisent déjà (`grants.rs`).
   On y ajoute les capacités de l'appareil, avec leur raison : `capability camera "…"`. À l'exécution,
   `std.permissions` les demande.
8. **Les paramètres.** Des lignes `app <clé>` (l'identité) et `<plateforme> <clé> <valeur>`. C'est la forme que
   FrogWeb utilise déjà pour `web route …`. Les fragments vont dans `platforms/<plateforme>/`. Info.plist,
   AndroidManifest et les autres fichiers sont toujours générés, jamais écrits à la main.

**Ce qui diffère de la proposition de départ, et pourquoi :**

| Proposition | Ici | Pourquoi |
|---|---|---|
| familles `desktop` / `mobile` | `pc` / `phone` | `mobile`, `tablet` et `desktop` désignent déjà le **format**, choisi à l'exécution. On les trouve dans `std.platform.form()`, dans `data-form-factor`, dans les fichiers `.mobile.fletx` du plan `.fletx` validé le 01/12, dans les blocs MOSS prévus et dans les variantes `froglet-mobile` du registre de langages. Un même mot aurait eu deux sens : sur iPad, `@platform(mobile)` serait vrai et `isMobile()` faux. `pc` et `phone` sont les mots de l'utilisateur. |
| `expect` / `actual` | `abstract fun` + `@platform(...)` | Aucun mot-clé nouveau : `abstract` existe déjà pour les méthodes, `@Nom(...)` existe déjà, et les extensions savent attacher une annotation à une déclaration (`FletExtensionLowerer`). |
| `platform android` en tête de fichier | `nom.android.flet` | Les fichiers par cible existent déjà et sont implémentés (`FletBuildTarget.ResolveSourceFile`). Les généraliser coûte quelques dizaines de lignes. |
| `web` plus tard | `web` dès maintenant | C'est déjà une cible, une valeur de `name()` et un suffixe de fichier. L'exclure aurait demandé du travail en plus. |
| `capability camera "raison"` | gardé tel quel | La ligne `capability` existe déjà côté LilyFrame, sous la même forme (mots, guillemets, `off`). Le mot `capabilities` (pluriel) reste le bac à sable des paquets. |
| sections `[ios]` | lignes `ios <clé> <valeur>` | Le manifeste se lit ligne par ligne et le premier mot décide de la ligne. Pour le web, FrogWeb a déjà `web target …` et `web route …`. |
| `when platform` : la plus précise gagne | les bras sont disjoints | Pour les déclarations, la règle « la plus précise gagne » vient de leur nombre. Dans un `when`, des bras qui se recouvrent se liraient de haut en bas comme un `match`, et le lecteur se tromperait. Disjoints, l'ordre ne compte plus. |
| deux compilateurs jumeaux | un seul compilateur Froglet (C#) | `native/lilyframe-compiler` est le compilateur HTML/CSS de LilyFrame, pas un compilateur Froglet. J'ai cherché sur les 332 branches de LilyFrame et dans tous les dépôts de la VM : le Rust ne fait que **lire** `froglet.fletproj` (`project.rs`, `grants.rs`) et charger les bibliothèques que `frog build --lib` produit. |

## 1. Ce qui existe déjà (lu le 03/12)

**Langage et compilateur (C#, `master` 0fd32691) :**

- **`FletBuildTarget`** (`Froglet/Hosting/FletBuildTarget.cs`, 52 lignes) :
  - les cibles `Native` et `Web` ;
  - `ResolveSourceFile` (:38-52) remplace `nom.flet` par `nom.<cible>.flet` quand ce fichier existe ;
  - l'appelant est `SourceModuleGraph.TryLocateModule` (`Compilation/SourceModuleGraph.cs:1326`) ;
  - le choix de la cible se fait par `FletHostBuilder.ForTarget` (:115).
- **`std.platform`** (`StandardLibrary/Platform/StandardPlatformModule.cs`) :
  - le module est du source Froglet généré par cible (`TextFor` :60-96, clé `std.platform:2:<cible>`) ;
  - `NativeSystem()` (:48-53) lit l'OS avec `OperatingSystem.Is…` ;
  - en C, `FletCDom.cs:525-560` définit `FROGLET_PLATFORM_SYSTEM` à partir de `__ANDROID__`, `_WIN32`,
    `TARGET_OS_IPHONE` et `__linux__` ;
  - sur le web, le module s'appelle `webplatform` (`FletWebCompiler.cs:392`).
- **Annotations `@Nom(args)`** :
  - le parseur générique est dans `Parsing/Parser.Extensions.cs:333-383` (`ParseAnnotationStatement`) ; seuls
    `allow` et `symbol` y prennent un argument positionnel (:349-358) ;
  - elles s'attachent à la déclaration suivante dans `Extensions/FletExtensionLowerer.cs:140-175` ; une annotation
    orpheline donne FLET1713 ;
  - `IsBuiltInAnnotation` (:434) ne connaît que `allow` et `symbol` ;
  - les noms réservés sont dans `FletPackageLimits.cs:139,146` (FLET1744) ;
  - les deux annotations intégrées ont chacune leur processeur : `FletAllowAnnotationProcessor.cs` et
    `C/FletCLibraryExports.cs:125`.
- **`abstract`** : c'est un mot-clé du lexer (`SyntaxFacts.cs:35`), accepté aujourd'hui devant `class`/`struct`
  (`Parser.cs:95`) et sur les méthodes (`Parser.cs:795-802`). Pas encore au niveau d'un module.
- **Manifeste** (`ProjectSystem/FletProjectManifestLoader.cs`, 567 lignes) :
  - lecture ligne par ligne, et le premier mot décide ;
  - les mots intégrés sont dans `BuiltInKeywords` (:139-140), un mot inconnu donne FLET1501 ;
  - les hôtes réclament leurs mots par `IFletManifestDirectiveProvider` (c'est ce que fait FrogWeb pour `web`).
- **Capacités des paquets** (`FletCapabilities.cs`) :
  - `net fs process env ffi`, vérifiées à la compilation (FLET1736 et FLET1737) ;
  - côté module, le champ est `FletModuleInfo.Capability`.
- **`frog build`** (`Tools/FrogCli/Cli.Build.cs:17-43`, `CliArguments.cs:14-24`) :
  - `--lib [--static|--shared] [--cc]`, ou `--target web` ;
  - `--target` n'accepte que `native` et `web` ;
  - pas d'empaquetage Android ni iOS ; la compilation croisée ne passe que par `--cc`.
- **Serveur de langage** :
  - `FrogletAnalyzer.cs:57-65,233` choisit la cible par le nom du fichier ;
  - les variantes `froglet-web`, `froglet-native`, `froglet-mobile`, `froglet-tablet` et `froglet-desktop` sont
    dans `Editors/Languages/*/language.json`. Les trois dernières désignent le format, et seul l'éditeur les
    utilise.
- **Corpus** : `Tests/Froglet.Corpus` (98 programmes, VM contre IL, `corpus.json` au format 1), plus les cas
  `Tests/Froglet.Js.Tests/Web/dom/<cas>/`, recopiés dans LilyFrame (`expected.txt` ligne à ligne).

**LilyFrame (Rust, `origin/main` 4106db52) :**

- **`lilyframe-host/src/project.rs`** :
  - il lit `froglet.fletproj`, mais seulement `dependency` et `native <lib> <rid> <chemin>` ;
  - `platform()` y renvoie un RID `win`, `osx` ou `linux`.
- **`lilyframe-host/src/grants.rs`** :
  - il lit les lignes `capability <nom> [mots…]` (`fs`, `fs-read`, `pty`, `node`, `clipboard-*`, `trusted-bytecode`,
    `open-external`, `plugin`, `froglet-native`, plus `net` et `storage` pour le pont JS) ;
  - les noms inconnus sont **ignorés** ;
  - une ligne est une demande, accordée seulement après l'approbation de l'utilisateur au premier lancement
    (`approvals.rs`, `froglight/src/main.rs:553-565`).
- **`lilyframe-host/src/froglet.rs:97-113`** : `PLATFORM` vient de `cfg!(target_os)`, et `FORM_FACTOR` vaut
  `"desktop"`.
- **`lilyframe-compiler/src/device.rs:35-37`** : `PLATFORMS = android ios windows macos linux web` et
  `FORM_FACTORS = mobile tablet desktop`. Ce sont exactement les noms de la spec.
- **MOSS** (`src/LilyFrame.Style/Moss/Semantics/MossPlatforms.cs:15`) :
  - les blocs existants sont `@windows @macos @linux @windows10 @windows11 @web @native` ;
  - le plan `.fletx` §3.3 ajoute `@mobile @tablet @desktop @android @ios`, qui sont des formats et des OS.

**Mobile et empaquetage** (aucune notion de permission nulle part) :

| Où | Quoi | Écrit comment |
|---|---|---|
| `Mobile/Android/FrogEngine.Android.Sample` (C#, net10.0-android) | `AndroidManifest.xml` | à la main : GLES3, aucune permission |
| `Mobile/iOS/FrogEngine.iOS.Sample` (brouillon jamais construit) | `Info.plist` | à la main : appareils, orientations ; ni raison d'usage ni entitlements |
| lilyframe `native/froglight/android/` | `AndroidManifest.xml` | à la main ; `build_apk.sh` (aapt2, min SDK 30, cible 36, apksigner) |
| `Tools/FrogEditor/app.manifest`, `Tools/LilyFrameDesktop/app.manifest`, `froglight.manifest` | manifestes Windows | à la main ; **aucun ne déclare Common Controls 6** |
| `build/package-macos.sh:57`, `unbound-electron/lib/app-bundle.cjs` | `Info.plist` | heredoc ou JS |
| `build/package-linux.sh` | — | pas de fichier `.desktop` |
| `build/package-windows.ps1` | — | Inno Setup ; ni MSIX ni Flatpak |

Les identités des applis sont écrites en dur à chaque endroit. C'est le problème que la « génération continue »
résout (§2, Expo).

## 2. État de l'art

Toutes les sources ont été ouvertes le 03/12/2026. **[NV]** veut dire non vérifié sur une page officielle.

### Kotlin Multiplatform

- **Le mécanisme.**
  - `expect` déclare sans corps dans `commonMain`, et chaque ensemble de sources de plateforme donne un `actual`.
  - Le modèle de hiérarchie par défaut crée `native`, puis `apple`, puis `ios`… selon les cibles déclarées. Chaque
    ensemble ne voit que l'API commune à ses cibles.
  - Les classes `expect`/`actual` sont **en bêta**. La doc conseille des interfaces avec des fonctions `expect`, ou
    de l'injection de dépendances.
- **Les défauts.**
  - Un `actual` manquant ne se voit qu'en compilant la cible concernée.
  - L'IDE et le compilateur peuvent résoudre un appel différemment. Kotlin 2.5 ajoute une compilation séparée
    [NV : billet JetBrains en 403].
- **On prend** les fonctions contrat, la complétude vérifiée par cible et la hiérarchie.
- **On refuse** les classes variantes, et la vérification limitée à la cible en cours de compilation.
- Sources :
  - https://kotlinlang.org/docs/multiplatform/multiplatform-expect-actual.html
  - https://kotlinlang.org/docs/multiplatform/multiplatform-hierarchy.html
  - https://kotlinlang.org/docs/multiplatform/multiplatform-discover-project.html

### Swift

- **Le mécanisme.**
  - `#if os(iOS)`, `canImport(UIKit)` et `targetEnvironment(simulator)`. Les branches inactives sont analysées
    syntaxiquement, mais leurs types ne sont pas vérifiés.
  - `@available(iOS 17, macOS 14, *)` et `if #available` : appeler une API indisponible pour la cible de déploiement
    est une erreur de compilation.
- **On prend** la disponibilité comme fait vérifié par le compilateur. C'est l'idée la plus forte de l'état de
  l'art, et notre FLET4123 en vient.
- **On refuse** le `#if` textuel, dont les branches mortes pourrissent sans que personne le voie.
- Sources :
  - https://docs.swift.org/swift-book/documentation/the-swift-programming-language/statements/
  - le source : https://github.com/swiftlang/swift-book/blob/main/TSPL.docc/ReferenceManual/Statements.md
  - et `Attributes.md`, `ControlFlow.md` (« Checking API Availability »)

### Rust

- **Le mécanisme.**
  - `#[cfg(target_os = "…")]`, combiné par `all`, `any` et `not`. La forme fausse est **retirée avant la
    vérification des types**.
  - `cfg!()` vaut `true` ou `false`, et les deux branches restent vérifiées.
  - check-cfg (depuis Rust 1.80) signale les noms inconnus, mais seulement dans le code atteignable.
- **On prend** un vocabulaire fermé et vérifié, avec des suggestions.
- **On refuse** la suppression avant vérification comme seul mécanisme : le code des autres cibles n'est vérifié
  qu'en compilant pour elles.
- Sources :
  - https://doc.rust-lang.org/reference/conditional-compilation.html
  - https://doc.rust-lang.org/rustc/check-cfg.html
  - https://blog.rust-lang.org/2024/05/06/check-cfg/

### Flutter

- **Le mécanisme.**
  - `MethodChannel` désigne la méthode par une chaîne. Pigeon génère des liaisons typées.
  - Les plugins fédérés se découpent en trois paquets : la façade, l'interface et les implémentations. La façade
    recommande une implémentation par plateforme (`flutter.plugin.platforms.<os>.default_package`).
  - pub.dev déduit les plateformes du graphe d'imports. Un champ `platforms:` du pubspec prend le pas sur cette
    déduction.
- **Les défauts.**
  - Une plateforme manquante se découvre à l'exécution (`MissingPluginException`).
  - Les noms de méthodes sont des chaînes.
- **On prend** le contrat explicite, la liste lisible des plateformes et les badges du registre.
- **On refuse** les canaux à chaînes et la découverte des manques à l'exécution.
- Sources :
  - https://docs.flutter.dev/platform-integration/platform-channels
  - https://docs.flutter.dev/packages-and-plugins/developing-packages
  - https://dart.dev/tools/pub/pubspec
  - https://pub.dev/help/scoring

### .NET MAUI

- **Le mécanisme.**
  - Le dossier `Platforms/<OS>/` n'est compilé que pour son OS.
  - Les conventions `*.Android.cs` et `*.iOS.cs` sont à activer à la main par des blocs MSBuild.
  - `#if ANDROID`.
  - Les membres `partial` doivent être implémentés « sur toutes les plateformes visées ».
  - L'identité partagée du `.csproj` est fusionnée avec le manifeste natif. Les permissions s'écrivent à la main
    dans `AndroidManifest.xml`, dans `Info.plist` et dans `Package.appxmanifest`.
- **Les défauts.**
  - CS8795 ne tombe qu'en compilant le framework concerné.
  - La connaissance des permissions est écrite trois fois.
  - Une capacité Windows oubliée échoue en silence.
- **On prend** les déclarations partielles refusées quand une moitié manque, et l'identité commune fusionnée dans
  les manifestes.
- **On refuse** les manifestes par plateforme édités à la main.
- Sources :
  - https://learn.microsoft.com/en-us/dotnet/maui/fundamentals/single-project
  - https://learn.microsoft.com/en-us/dotnet/maui/platform-integration/configure-multi-targeting
  - https://learn.microsoft.com/en-us/dotnet/maui/platform-integration/invoke-platform-code
  - https://learn.microsoft.com/en-us/dotnet/maui/platform-integration/appmodel/permissions

### Expo et React Native

- **Le mécanisme.**
  - **CNG** : `npx expo prebuild` génère `android/` et `ios/`, qui sont dans `.gitignore`, et `--clean` les
    régénère.
  - La config `ios.infoPlist`, `ios.entitlements`, `android.permissions` et `android.blockedPermissions`.
  - Les config plugins (`withInfoPlist`, `withAndroidManifest`). Le plugin d'`expo-camera` ajoute
    `NSCameraUsageDescription` et `CAMERA`.
  - Côté React Native, les fichiers `X.ios.js`, `X.android.js` et `X.native.js`.
- **Les défauts.**
  - Une retouche native est perdue au prochain prebuild.
  - Les mods « dangereux » travaillent par expressions régulières.
  - TypeScript ne vérifie l'accord de `X.ios.tsx` et `X.android.tsx` qu'avec un tsconfig par plateforme
    (`moduleSuffixes`).
- **On prend** la génération continue des manifestes, et les bibliothèques qui apportent leurs propres permissions.
  `android.blockedPermissions` devient chez nous `tools:node="remove"` dans un fragment.
- **On refuse** le code arbitraire comme point d'extension, et les paires de fichiers non vérifiées : chez nous le
  contrat de module est vérifié (FLET4120).
- Sources :
  - https://docs.expo.dev/workflow/continuous-native-generation/
  - https://docs.expo.dev/versions/latest/config/app/
  - https://docs.expo.dev/config-plugins/introduction/
  - https://docs.expo.dev/versions/latest/sdk/camera/
  - https://reactnative.dev/docs/platform-specific-code

### Tauri 2

- **Le mécanisme.**
  - Les fichiers `src-tauri/capabilities/*.json` portent `identifier`, `windows`, `permissions` et
    `platforms: ["iOS","android"]`.
  - Les permissions `<plugin>:<nom>` ont des portées (scopes).
  - La section `bundle` se décline par OS : `macOS.entitlements`, `iOS.developmentTeam`, `android.minSdkVersion`,
    `windows.wix` ou `nsis`, `linux.deb`.
  - `tauri.<os>.conf.json` est fusionné par JSON Merge Patch. Sur mobile, `gen/android` et `gen/apple` sont
    générés, et `Info.ios.plist` est fusionné dans le plist.
- **Les défauts.** Un mainteneur l'écrit : « There is no automatic mapping between capability and
  AndroidManifest.xml permissions » (PR #9311, brouillon ouvert). Il y a deux systèmes de permissions sans lien entre
  eux.
- **On prend** la portée par plateforme des capacités, les règles de fusion écrites et les fichiers générés.
- **On refuse** deux systèmes de permissions séparés. Chez nous, **une** ligne `capability` sert à la fois à
  l'approbation de l'hôte LilyFrame et aux manifestes des OS.
- Sources :
  - https://v2.tauri.app/security/capabilities/
  - https://v2.tauri.app/reference/config/
  - https://v2.tauri.app/develop/configuration-files/
  - https://github.com/tauri-apps/tauri/pull/9311

### Go et Haxe

- **Go.**
  - `//go:build linux && !android`, et les suffixes `_linux.go` et `_windows_amd64.go`.
  - `android` correspond aussi à `linux`.
  - Rien ne vérifie les autres OS.
  - https://pkg.go.dev/cmd/go#hdr-Build_constraints
- **Haxe.**
  - `#if js … #elseif cpp … #end`.
  - Les branches inactives sont analysées mais pas typées.
  - https://haxe.org/manual/lf-condition-compilation.html

### Synthèse

| Système | Où vit le code par plateforme | Autres plateformes vérifiées ? | Implémentation manquante | Manifestes d'OS |
|---|---|---|---|---|
| KMP | déclarations dans des dossiers par plateforme | le commun oui ; un `actual` seulement à la compilation de sa cible | erreur, pour cette cible | outils natifs, à la main |
| Swift | `#if` + `@available` | `#if` non ; `@available` oui | à la compilation de cette plateforme | Xcode, à la main |
| Rust | `cfg` | non | nom non résolu, pour cette cible | — |
| Flutter | paquets fédérés | Dart oui ; natif non | à l'exécution | à la main |
| .NET MAUI | dossiers, suffixes, `#if`, `partial` | à la compilation du framework | CS8795, pour ce framework | à la main + identité fusionnée |
| Expo / RN | fichiers `.ios.js`, `Platform.select` | non (sauf `moduleSuffixes`) | bundler ou exécution | **générés** |
| Tauri 2 | `cfg`, capacités, conf par OS | non | à l'exécution (IPC refusé) | générés, permissions Android à la main |
| **Froglet (ici)** | fichiers `nom.ios.flet`, `@platform`, `when platform` | **oui, toutes les plateformes visées à chaque compilation** | **erreur à chaque compilation, depuis n'importe quelle machine** | **générés** depuis le manifeste + fragments |

Trois idées fortes ressortent : la disponibilité de Swift, la complétude de KMP et la génération d'Expo. Froglet les
réunit, et ajoute ce qu'aucun des systèmes étudiés n'a : la vérification de toutes les plateformes à chaque
compilation. C'est possible parce que la sélection est une fonction pure, qu'un programme compile en quelques
millisecondes et qu'il n'y a que six plateformes.

## 3. Décisions de conception

1. **Trois axes, trois moments.**
   - La cible et la plateforme se fixent à la compilation, le format à l'exécution.
   - Le format n'est jamais un nom de plateforme (FLET4101 l'explique).
   - Les noms de plateforme sont ceux que tout l'écosystème utilise déjà : `device.rs`, `froglet.rs`, `std.platform`
     et MOSS.
2. **La validité se définit par sélection.** Un projet est valide si le programme sélectionné pour chaque
   plateforme visée est valide. Cette définition est déclarative, et l'implémentation n'a plus qu'à la respecter.
   Elle donne gratuitement :
   - la complétude (un trou est un nom absent dans le programme d'une plateforme) ;
   - la disponibilité (FLET4123) ;
   - un vérificateur de types inchangé : il ne voit jamais `@platform` ni `when platform`.
3. **Trois règles traversent les plateformes**, pour qu'un appel veuille dire la même chose partout : une signature
   par groupe, un contrat par module, un type par `when` valeur.
4. **Sans ligne `platforms`, on vise seulement la plateforme compilée.** Rien ne casse : les exemples FrogWeb, les
   projets Studio et les paquets continuent de compiler tels quels.
5. **Les types sont restreints, jamais variés**, comme le conseille Kotlin pour ses classes `expect`, encore en
   bêta. Une classe différente par plateforme passe par un fichier par plateforme ou par une interface.
6. **Le choix « la plus précise gagne »** s'applique aux variantes de déclaration (plateforme, puis famille, puis
   cible, puis base). Pour les fichiers, la question ne se pose pas : à chaque niveau, un seul nom couvre une
   plateforme. Pour `when`, les bras sont disjoints.
7. **Les capacités : deux mots, deux questions.**
   - `capabilities` dit jusqu'où le code d'un paquet peut aller (chaîne d'approvisionnement). Ce mot existe déjà.
   - `capability` dit ce que l'application demande au système. Ce mot existe déjà aussi : les hôtes LilyFrame le
     lisent.
   - Un paquet qui touche la caméra déclare `capabilities camera`, le lock l'accorde, et le projet garde sa ligne
     `capability camera "…"`. `frog add` annonce tout cela.
8. **La génération continue.**
   - Les fichiers natifs vont dans `.frog/build/<plateforme>/`, à chaque build, et sortent identiques octet pour
     octet.
   - Le manifeste dit l'essentiel. Les fragments disent le reste, avec des règles de fusion écrites (§15.4.9).
   - Un fragment ne peut pas retirer ce qu'une capacité exige (FLET4223).
9. **Le manifeste d'un `.exe` Windows** déclare toujours Common Controls 6, `supportedOS` Windows 10/11, `asInvoker`,
   PerMonitorV2, `longPathAware` et UTF-8. Le dialogue de choix du renderer d'École ACE ne s'affichait pas parce
   qu'il manquait Common Controls 6. Aujourd'hui, aucun des trois manifestes Windows du dépôt ne le déclare (§1).
10. **Il n'y a qu'un seul compilateur à changer.** Le Rust ne fait que lire le manifeste, et il tolère déjà les noms
    de capacité inconnus.

## 4. Implémenter la sélection : N passes d'abord, une passe ensuite

**Version 1 (recommandée) : une compilation de vérification par plateforme visée.**

- La sélection est une pré-passe sur l'arbre abaissé :
  1. elle résout les fichiers ;
  2. elle garde une déclaration par groupe ;
  3. elle remplace chaque `when`.
- On compile ensuite comme aujourd'hui, une fois par plateforme visée. La génération de code n'a lieu que pour la
  plateforme compilée.
- Les diagnostics sont dédoublonnés par (code, fichier, étendue, message), et on y ajoute les plateformes
  concernées.
- **Le coût est de N analyses**, avec N ≤ 6. Le corpus de 98 programmes compile en millisecondes par programme. Le
  plus gros projet Froglet connu, le scalpel v3 (environ 2 050 lignes), resterait sous la seconde pour six
  plateformes. **À mesurer au lot P1.**
- Avantage décisif : **le vérificateur de types et les backends ne changent pas**.

**Version 2 (plus tard, si le serveur de langage le demande) : une passe avec des ensembles de plateformes.**

- Chaque déclaration et chaque région reçoit un masque de six bits.
- Le code commun est vérifié une fois. Une variante est vérifiée sous son propre masque.
- Un appel est accepté si le masque de la région est inclus dans le masque de disponibilité de la cible appelée.
- Les diagnostics doivent rester ceux de la définition. Le corpus de conformance est là pour le vérifier.

## 5. Ancrage dans le code, fichier par fichier

Les estimations sont en jours d'agent et comptent les tests. Les tests viennent avec le travail : unitaires,
différentiels entre la VM, l'IL et le C quand la sélection change le programme, une régression par bogue, et un
fuzz à graine pour chaque lecteur de fragment.

### Compilateur et outils C#

| Fichier | Changement | Lot | Taille |
|---|---|---|---|
| **nouveau** `Froglet/Hosting/FletPlatform.cs` | les noms, l'arbre, les niveaux, `Covers(name, platform)`, `Parse`, les suggestions (distance d'édition + table `macOS`→`macos`, `mobile`→`phone`…) | P1 | 150 l. |
| `Froglet/Hosting/FletBuildTarget.cs:38-52` | `ResolveSourceFile(path, platform)` : la chaîne `ios` → `phone` → `native` → base ; elle signale un module sans fichier pour la plateforme | P1 | 40 l. |
| `Froglet/Hosting/FletHostBuilder.cs:115` | `ForPlatform(name)` ; `AddModuleInterface(path)` ; `AddCapability(name)` | P1, P2, P4 | 80 l. |
| `Froglet/ProjectSystem/FletProjectManifestLoader.cs:139` | la ligne `platforms` (FLET4101, 4102, 4111) ; les mots `platforms capability app windows macos linux android ios` réservés | P1, P4 | 120 l. |
| `Froglet/ProjectSystem/FletProjectManifest.cs` | `Platforms`, `Capabilities`, `AppSettings` | P1, P4 | 40 l. |
| `Froglet/Compilation/SourceModuleGraph.cs:1326` | `TryLocateModule` avec la plateforme ; FLET4121 ; liste des fichiers frères non visés (FLET4110) ; un graphe par plateforme | P1 | 150 l. |
| `Froglet/Compilation/FletCompilation.cs` | une boucle sur les plateformes visées, le dédoublonnage, la génération pour une seule ; FLET4103 | P1 | 150 l. |
| **nouveau** `Froglet/Compilation/FletModuleContract.cs` | la comparaison des exports de deux fichiers (FLET4120) | P1 | 250 l. |
| `Froglet/StandardLibrary/Platform/StandardPlatformModule.cs:100` | la clé du module générée avec la plateforme ; `name()` inchangé | P1 | 20 l. |
| `Tools/FrogCli/Cli.Build.cs:17-43`, `CliArguments.cs:14-24` | `--target <plateforme>` ; `frog check` vérifie toutes les plateformes | P1 | 80 l. |
| `Froglet/Parsing/Parser.cs:95` | `abstract fun` au niveau du module, et derrière `export` | P2 | 40 l. |
| `Froglet/Parsing/Parser.Extensions.cs:349` | `platform` prend des arguments positionnels | P2 | 10 l. |
| `Froglet/Extensions/FletExtensionLowerer.cs:434,465-531` | `platform` devient une annotation intégrée, attachée à fonction, extern, variable et type ; FLET4126 | P2 | 60 l. |
| `Froglet/Extensions/FletPackageLimits.cs:139,146` | `platform` réservé (FLET1744) | P2 | 5 l. |
| **nouveau** `Froglet/Compilation/FletPlatformSelector.cs` | les groupes, les niveaux, le choix (FLET4122, 4124, 4125, 4127) ; il garde la trace de ce qu'il retire pour FLET4123 | P2 | 400 l. |
| résolution des noms (`BytecodeCompiler.cs` et les messages « unknown function/variable/type ») | si le nom a été retiré par la sélection, FLET4123 avec ses plateformes, au lieu de l'erreur générique | P2 | 80 l. |
| `Froglet/Hosting/FletModuleInfo.cs`, `FletNativeFunctionInterface`, `FletNativeMemberInterface` | `Platforms` | P2 | 60 l. |
| `Froglet.Generators` (attributs `[FletModule]`…) | `Platforms = "phone"` → descripteurs et `.fleti` | P2 | 120 l. |
| `FletLibraryInterfaceGenerator`, `Tools/FrogletLanguageServer/Engine/InterfaceFileReader.cs` | `@platform` dans les `.fleti` | P2 | 80 l. |
| `Froglet/Parsing/Parser.cs` (expressions et instructions) + un nœud `WhenPlatformSyntax` | `when platform { … }` | P3 | 150 l. |
| `FletPlatformSelector.cs` | le choix du bras, FLET4140 à 4142, le type commun (FLET1299) | P3 | 120 l. |
| **nouveau** `Froglet/ProjectSystem/FletAppSettings.cs` + `platform-settings.json` (le schéma en données) | les lignes `app` et `<plateforme>`, FLET4210 à 4214 | P4 | 350 l. |
| **nouveau** `Froglet/ProjectSystem/FletDeviceCapabilities.cs` | la table des capacités, `capability`, FLET4201 à 4207 ; le lien avec `FletModuleInfo.Capability` (déjà là) | P4 | 300 l. |
| `Froglet/ProjectSystem/FletCapabilities.cs` | le vocabulaire des paquets étendu aux noms d'appareil | P4 | 30 l. |
| **nouveau** `Froglet/StandardLibrary/Permissions/` | `std.permissions` (contrat, VM : `"granted"` sur desktop ; le C et le JS suivent la même table, comme `std.dom`) | P4 | 250 l. |
| **nouveau** `Tools/FrogCli/NativeFiles/` (`InfoPlistWriter`, `AndroidManifestWriter`, `WindowsManifestWriter`, `AppxManifestWriter`, `DesktopEntryWriter`, `FlatpakWriter`, `FragmentMerger`) | la génération et la fusion (FLET4220 à 4223), `--print-native-files` | P5 | 1 500 l. |
| `Tools/FrogletLanguageServer/Analysis/FrogletAnalyzer.cs:57-65,233` | l'analyse par plateforme visée, le survol, les code lens, les trois correctifs | P6 | 500 l. |
| `Editors/Languages/froglet-<plateforme>/language.json` (×8) + `generate.mjs` | les variantes de fichier par plateforme | P6 | données |

### Rust (LilyFrame) : seulement des lecteurs

| Fichier | Changement | Lot |
|---|---|---|
| `lilyframe-host/src/grants.rs:174,371` | rien d'obligatoire : il ignore déjà les noms d'appareil. À ajouter : montrer la raison d'une capacité d'appareil dans l'écran d'approbation du premier lancement | P7 |
| `lilyframe-host/src/froglet.rs:97-113` | rien : `PLATFORM` est déjà juste. `FORM_FACTOR` viendra de l'hôte mobile | — |
| hôtes mobiles (à venir, `LILYFRAME_MOBILE_PLAN.md` §3-4) | `std.permissions` natif : JNI `requestPermissions`, `AVCaptureDevice.requestAccess`… | P7 |

### Estimation par lot

| Lot | Contenu | Jours d'agent | Classe de risque |
|---|---|---|---|
| **P1** | les noms, la ligne `platforms`, `--target <plateforme>`, les fichiers par plateforme avec leur contrat, la validité en N passes, FLET4101-4121 | 4 à 6 | **C** : outillage du compilateur, aucune ABI. Le contrat devient vérifié pour `.web.flet` et `.native.flet` existants, ce qui peut en casser : on lance le corpus et les exemples FrogWeb avant de fusionner |
| **P2** | `abstract fun` de module, `@platform`, les groupes, la disponibilité (FLET4122-4127), les modules et `.fleti` par plateforme, `AddModuleInterface` | 5 à 7 | **C**, mais **B** pour `.fleti` : le lecteur d'interfaces lit des fichiers de paquets, donc un fuzz à graine est requis |
| **P3** | `when platform` | 2 à 3 | **C** |
| **P4** | `capability` intégré, les capacités d'appareil, les lignes `app` et `<plateforme>`, le schéma, `std.permissions` (contrat et desktop), les capacités des paquets | 4 à 6 | **A** : modèle de confiance et chaîne d'approvisionnement. Tests de contournement (un paquet qui touche la caméra sans la déclarer, un fragment qui retire une permission) et audit indépendant avant fusion (règle 6b) |
| **P5** | la génération et la fusion des fichiers natifs pour les six formats | 6 à 9 | **A/B** : les entitlements et les permissions générés engagent la sécurité de l'appli, et les fragments sont des entrées à parser (plist, XML, YAML, desktop entry) qui demandent un fuzz à graine. À valider sur un vrai Mac, un vrai Android et Windows (`VERIF-WINDOWS.md`) |
| **P6** | le serveur de langage et les éditeurs | 3 à 5 | **C** |
| **P7** | `std.permissions` sur les hôtes (Android, iOS, macOS, Windows, portails Linux, web) et l'écran d'approbation LilyFrame | 10 à 20 | **A** : nouvelles exportations C (`lf_*`) et JNI. **Bloqué** tant que les hôtes mobiles n'existent pas (`LILYFRAME_MOBILE_PLAN.md` étapes 2 à 6b) |
| **P8** | frogpkg : `platforms` des paquets, l'index, les pastilles, `frog add` et `frog publish` | 2 à 3 | **A** : registre public. Dans la branche `feat/frogpkg` ou après sa fusion |

L'ordre : P1, puis P2 et P4 en parallèle (fichiers disjoints, sauf le chargeur de manifeste : P1 l'ouvre, P4
l'étend), puis P3, P5, P6, P8, et P7 quand les hôtes mobiles seront là. **Au total, 26 à 39 jours d'agent hors
P7.**

## 6. Table capacité → plateforme (vérifiée dans la doc officielle)

Ce qui suit dit ce que `frog` écrit pour chaque capacité. Les codes renvoient à la liste de sources en fin de
section. **NV** veut dire non vérifié : à confirmer avant le lot P5.

**Les cinq écarts avec ce qu'on croyait au départ :**

1. **La localisation sur macOS** passe par `NSLocationUsageDescription` (10.14+). `NSLocationWhenInUse…` et
   `NSLocationAlways…` ne valent que pour iOS, iPadOS et visionOS [A6, A7, A8].
2. **`NSPhotoLibraryAddUsageDescription` n'existe pas sur macOS** [A11].
3. **Le micro sur macOS a deux clés.** `com.apple.security.device.audio-input` est la clé du **runtime renforcé**
   [A26, A34]. `com.apple.security.device.microphone` est celle du **bac à sable** [A27, A35]. La spec génère la
   première toujours, et la seconde sous `macos sandbox on`. Que les deux soient nécessaires ensemble est **NV** :
   à vérifier sur un Mac.
4. **Android 17 (API 37) ajoute `ACCESS_LOCAL_NETWORK`**, une permission dangereuse. Avec `target-sdk 37`, le
   réseau local est bloqué par défaut [D13]. `NEARBY_WIFI_DEVICES` n'est pas la permission du réseau local.
5. **Bluetooth sous Flatpak** demande `--allow=bluetooth` **et** `--share=network` [F2]. `--system-talk-name=org.bluez`
   est NV.

| Capacité | iOS | Android | macOS | Windows MSIX | Windows .exe | Flatpak | Linux natif |
|---|---|---|---|---|---|---|---|
| `camera` | `NSCameraUsageDescription` ; sans elle, « the system terminates your app » [A4, A3] | `CAMERA` (dangereuse) ; `uses-feature android.hardware.camera.any` et `android.hardware.camera`, `required="false"`, sinon Play cache l'appli aux appareils sans caméra arrière [D2, D3] | `NSCameraUsageDescription` + `com.apple.security.device.camera` (bac à sable et runtime renforcé) [A4, A25] | `<DeviceCapability Name="webcam"/>`, après tous les `Capability` [M1, M3] | rien ; réglage global « Let desktop apps access your camera » [M12] | portail `org.freedesktop.portal.Camera` (PipeWire), sans finish-arg ; `--device=all` en repli, « not ideal » [F5, F1] | rien |
| `microphone` | `NSMicrophoneUsageDescription` [A5] | `RECORD_AUDIO` ; `uses-feature android.hardware.microphone` `required="false"` [D2, D3] | `NSMicrophoneUsageDescription` + `audio-input` (runtime renforcé) / `microphone` (bac à sable) [A5, A26, A27] | `<DeviceCapability Name="microphone"/>` [M1] | rien ; « Let desktop apps access your microphone » [M13] | `--socket=pulseaudio` (inclut l'entrée son) [F1] | rien |
| `location` | `NSLocationWhenInUseUsageDescription` ; sans elle, la demande échoue aussitôt [A6, A9] | `ACCESS_COARSE_LOCATION` toujours, `ACCESS_FINE_LOCATION` sauf `approximate` ; `uses-feature android.hardware.location.gps` `required="false"` [D2, D9, D3] | `NSLocationUsageDescription` + `com.apple.security.personal-information.location` [A8, A28] | `<DeviceCapability Name="location"/>` [M1] | rien ; pas de contrôle par appli sur Windows 11 [M14] | portail Location [F6] | rien (GeoClue : NV) |
| `location-background` | `NSLocationAlwaysAndWhenInUseUsageDescription` **et** `NSLocationWhenInUseUsageDescription` ; `UIBackgroundModes` `location` [A7, A9, A19] | `ACCESS_BACKGROUND_LOCATION` (API 29, « hard restricted », à demander en plus de COARSE/FINE ; sur Android 11+, l'utilisateur l'active dans les réglages) [D2, D10] | comme `location` ; pas de modes d'arrière-plan sur macOS [A19] | `location` | rien | Location + Background (combinaison NV) [F6, F8] | rien |
| `photos` | `NSPhotoLibraryUsageDescription` ; accès limité depuis iOS 14 (`.limited`) [A10, A12] | `READ_MEDIA_IMAGES`, `READ_MEDIA_VIDEO` (33), `READ_MEDIA_VISUAL_USER_SELECTED` (34), `READ_EXTERNAL_STORAGE` `maxSdkVersion="32"` [D2, D6] | `NSPhotoLibraryUsageDescription` + `com.apple.security.personal-information.photos-library` (documentée côté runtime renforcé seulement) [A10, A29] | `<uap:Capability Name="picturesLibrary"/>` [M1, M4] | rien | portail FileChooser, ou `--filesystem=xdg-pictures:ro` [F9, F1] | rien |
| `photos-add` | `NSPhotoLibraryAddUsageDescription` [A11] | rien depuis l'API 29 [D6] | comme `photos` (pas de clé d'ajout) | `picturesLibrary` [M2] | rien | FileChooser `SaveFile` [F9] | rien |
| `notifications` | rien dans le plist ; `requestAuthorization` à l'exécution [A24] | `POST_NOTIFICATIONS` (33, dangereuse ; désactivées par défaut sur une nouvelle installation) [D2, D5] | rien (autorisation locale sur macOS : NV) | rien ; activation par clic : extensions `desktop:ToastNotificationActivation` + `com:ExeServer` [M7] | rien (Windows App SDK) | portail Notification [F7] | rien |
| `push` | entitlement `aps-environment` (`development`/`production`) ; `UIBackgroundModes` `remote-notification` pour le silencieux [A22, A19] | entrées du service de push (FCM : NV) | `com.apple.developer.aps-environment` [A23] | WNS : NV | NV | aucun (FLET4207) | — |
| `bluetooth` | `NSBluetoothAlwaysUsageDescription` ; `UIBackgroundModes` `bluetooth-central` pour l'arrière-plan [A13, A19] | `BLUETOOTH_SCAN` (`neverForLocation`), `BLUETOOTH_CONNECT`, `BLUETOOTH_ADVERTISE` (31, une seule invite « Appareils à proximité ») ; `BLUETOOTH`, `BLUETOOTH_ADMIN` `maxSdkVersion="30"` ; `uses-feature android.hardware.bluetooth_le` `required="false"` [D4, D2, D3] | `NSBluetoothAlwaysUsageDescription` + `com.apple.security.device.bluetooth` (bac à sable) [A13, A31] | `<DeviceCapability Name="bluetooth"/>` [M6] | rien | `--allow=bluetooth` + `--share=network` [F2] | rien |
| `contacts` | `NSContactsUsageDescription` [A14] | `READ_CONTACTS` [D2] | `NSContactsUsageDescription` + `com.apple.security.personal-information.addressbook` [A14, A30] | `<uap:Capability Name="contacts"/>` [M1, M4] | rien | aucun portail (FLET4207) [F4] | rien |
| `background-audio` | `UIBackgroundModes` `audio` [A18] | `FOREGROUND_SERVICE` + `FOREGROUND_SERVICE_MEDIA_PLAYBACK` (34) ; `<service android:foregroundServiceType="mediaPlayback">` [D2, D8] | rien | `<uap3:Capability Name="backgroundMediaPlayback"/>` (`uap3` = `http://schemas.microsoft.com/appx/manifest/uap/windows10/3`) [M5] | rien | portail Background [F8] | rien |
| `background-tasks` | `UIBackgroundModes` `fetch`, `processing` ; `BGTaskSchedulerPermittedIdentifiers` (les mots de la ligne) [A18, A20] | rien (WorkManager) ; `FOREGROUND_SERVICE_DATA_SYNC` pour un service long [D14, D8] | rien | NV | rien | portail Background [F8] | rien |
| `local-network` | `NSLocalNetworkUsageDescription`, `NSBonjourServices` (les mots de la ligne) ; multicast : entitlement `com.apple.developer.networking.multicast` [A15, A16, A17] | `INTERNET`, `CHANGE_WIFI_MULTICAST_STATE` ; `ACCESS_LOCAL_NETWORK` à partir de `target-sdk 37` [D2, D12, D13] | `NSLocalNetworkUsageDescription`, `NSBonjourServices` (invite à partir de macOS 15) ; `com.apple.security.network.client` et `.server` sous bac à sable [A15, A32, A33] | `<Capability Name="privateNetworkClientServer"/>` + `internetClient` [M1, M2] | rien | `--share=network` [F1] | rien |

**Le manifeste d'un `.exe` Windows** est vérifié élément par élément [M8 à M11]. Réunir le tout dans un même bloc
est notre propre combinaison :

```xml
<assembly xmlns="urn:schemas-microsoft-com:asm.v1" manifestVersion="1.0" xmlns:asmv3="urn:schemas-microsoft-com:asm.v3">
  <trustInfo xmlns="urn:schemas-microsoft-com:asm.v3"><security><requestedPrivileges>
    <requestedExecutionLevel level="asInvoker" uiAccess="false"/>
  </requestedPrivileges></security></trustInfo>
  <dependency><dependentAssembly>
    <assemblyIdentity type="win32" name="Microsoft.Windows.Common-Controls" version="6.0.0.0"
                      processorArchitecture="*" publicKeyToken="6595b64144ccf1df" language="*"/>
  </dependentAssembly></dependency>
  <compatibility xmlns="urn:schemas-microsoft-com:compatibility.v1"><application>
    <supportedOS Id="{8e0f7a12-bfb3-4fe8-b9a5-48fd50a15a9a}"/>   <!-- Windows 10 et 11 : un seul GUID -->
  </application></compatibility>
  <asmv3:application><asmv3:windowsSettings>
    <dpiAwareness xmlns="http://schemas.microsoft.com/SMI/2016/WindowsSettings">PerMonitorV2, unaware</dpiAwareness>
    <longPathAware xmlns="http://schemas.microsoft.com/SMI/2016/WindowsSettings">true</longPathAware>
    <activeCodePage xmlns="http://schemas.microsoft.com/SMI/2019/WindowsSettings">UTF-8</activeCodePage>
  </asmv3:windowsSettings></asmv3:application>
</assembly>
```

- **`PerMonitorV2`** est reconnu à partir de Windows 10 1703, et la liste se lit de gauche à droite.
- **`longPathAware`** demande aussi la clé `LongPathsEnabled` du registre.
- **`activeCodePage`** demande Windows 10 1903 ou plus. GDI l'ignore. En MSIX, c'est
  `uap8:activeCodePage`.
- **Un MSIX en confiance totale** déclare `<rescap:Capability Name="runFullTrust"/>`.
- **`trustInfo`/`asInvoker`** sont tirés des pages de Microsoft sur les manifestes d'application : **NV dans cette
  passe**.

**Les métadonnées Linux :**

- **Desktop Entry 1.5** : `Type` et `Name` sont obligatoires, `Exec` aussi sauf si `DBusActivatable`. On a ensuite
  `Icon`, `Categories`, `StartupWMClass` et `MimeType` (`x-scheme-handler/<scheme>` pour `app scheme`) [F11].
- **Sous Wayland**, l'icône d'une fenêtre vient de `<app_id>.desktop` (`docs/froglight.md`). Le nom du fichier est
  donc toujours `app id`.
- **Pour Flatpak** : `/app/share/applications/$FLATPAK_ID.desktop`, des icônes carrées de 512 px au plus dans
  `hicolor`, et `/app/share/metainfo/$FLATPAK_ID.metainfo.xml` [F3].
- **AppStream 1.2** : `<component type="desktop-application">`. Les balises requises sont `id`, `name`, `summary`,
  `description`, `metadata_license` et `launchable` [F12, F13].

**Non vérifié (à confirmer avant le lot P5) :**

- les entrées FCM sur Android ;
- WNS et les notifications non empaquetées sur Windows, ainsi que les tâches d'arrière-plan MSIX ;
- `--system-talk-name=org.bluez` et Avahi sous Flatpak ;
- GeoClue et les groupes Unix comme `video` sur Linux natif ;
- l'autorisation des notifications locales sur macOS, et le besoin des deux clés micro sur macOS ;
- `WRITE_EXTERNAL_STORAGE` `maxSdkVersion="28"` ;
- l'effet de `backgroundMediaPlayback` pour une appli en confiance totale ;
- une page d'Apple qui dise qu'une raison manquante vaut un **rejet** (on n'a que « terminates » et « crash ») ;
- `trustInfo`.

**Sources :**

- **Apple** (lues par leur copie JSON officielle `developer.apple.com/tutorials/data/documentation/<chemin>.json`) :
  - A1 https://developer.apple.com/documentation/bundleresources/protected-resources
  - A2 https://developer.apple.com/documentation/uikit/requesting-access-to-protected-resources
  - A3 https://developer.apple.com/documentation/avfoundation/requesting-authorization-to-capture-and-save-media
  - A4–A16 https://developer.apple.com/documentation/bundleresources/information-property-list/, suivi de
    `nscamerausagedescription`, `nsmicrophoneusagedescription`, `nslocationwheninuseusagedescription`,
    `nslocationalwaysandwheninuseusagedescription`, `nslocationusagedescription`,
    `nsphotolibraryusagedescription`, `nsphotolibraryaddusagedescription`, `nsbluetoothalwaysusagedescription`,
    `nscontactsusagedescription`, `nslocalnetworkusagedescription` et `nsbonjourservices`
  - A9 https://developer.apple.com/documentation/corelocation/requesting-authorization-to-use-location-services
  - A12 https://developer.apple.com/documentation/photokit/delivering-an-enhanced-privacy-experience-in-your-photos-app
  - A17 https://developer.apple.com/documentation/technotes/tn3179-understanding-local-network-privacy
  - A18 …/information-property-list/uibackgroundmodes
  - A19 https://developer.apple.com/documentation/xcode/configuring-background-execution-modes
  - A20 …/information-property-list/bgtaskschedulerpermittedidentifiers
  - A22 https://developer.apple.com/documentation/bundleresources/entitlements/aps-environment
  - A23 …/entitlements/com.apple.developer.aps-environment
  - A24 https://developer.apple.com/documentation/usernotifications/asking-permission-to-use-notifications
  - A25–A33 https://developer.apple.com/documentation/bundleresources/entitlements/, suivi de
    `com.apple.security.device.camera`, `.device.audio-input`, `.device.microphone`,
    `.personal-information.location`, `.personal-information.photos-library`, `.personal-information.addressbook`,
    `.device.bluetooth`, `.network.client` et `.network.server`
  - A34 https://developer.apple.com/documentation/security/hardened-runtime
  - A35 https://developer.apple.com/documentation/security/app-sandbox
  - A36 https://developer.apple.com/app-store/review/guidelines/
- **Android** :
  - D1 https://developer.android.com/guide/topics/permissions/overview
  - D2 https://developer.android.com/reference/android/Manifest.permission
  - D3 https://developer.android.com/guide/topics/manifest/uses-feature-element
  - D4 https://developer.android.com/develop/connectivity/bluetooth/bt-permissions
  - D5 https://developer.android.com/develop/ui/views/notifications/notification-permission
  - D6 https://developer.android.com/about/versions/14/changes/partial-photo-video-access
  - D7 https://developer.android.com/training/data-storage/shared/photopicker
  - D8 https://developer.android.com/develop/background-work/services/fgs/service-types
  - D9 https://developer.android.com/develop/sensors-and-location/location/permissions
  - D10 …/location/permissions/background
  - D11 https://developer.android.com/develop/connectivity/wifi/wifi-permissions
  - D12 https://developer.android.com/reference/android/net/wifi/WifiManager.MulticastLock
  - D13 https://developer.android.com/privacy-and-security/local-network-permission
  - D14 https://developer.android.com/develop/background-work/background-tasks/persistent
- **Microsoft** :
  - M1 https://learn.microsoft.com/en-us/windows/apps/package-and-deploy/app-capability-declarations
  - M2 https://learn.microsoft.com/en-us/uwp/schemas/appxpackage/appxmanifestschema/element-capability
  - M3 …/appxmanifestschema/element-devicecapability
  - M4 …/uapmanifestschema/element-uap-capability
  - M5 …/uapmanifestschema/element-uap3-capability
  - M6 https://learn.microsoft.com/en-us/windows/apps/develop/devices-sensors/bluetooth
  - M7 https://learn.microsoft.com/en-us/windows/apps/develop/notifications/app-notifications/app-notifications-quickstart
  - M8 https://learn.microsoft.com/en-us/windows/win32/sbscs/application-manifests
  - M9 https://learn.microsoft.com/en-us/windows/win32/controls/cookbook-overview
  - M10 https://learn.microsoft.com/en-us/windows/apps/design/globalizing/use-utf8-code-page
  - M11 https://learn.microsoft.com/en-us/windows/win32/fileio/maximum-file-path-limitation
  - M12 https://support.microsoft.com/en-us/windows/privacy/manage-app-permissions-for-a-camera-in-windows
  - M13 https://support.microsoft.com/en-us/windows/privacy/windows-camera-microphone-and-privacy
  - M14 https://support.microsoft.com/en-us/windows/windows-location-service-and-privacy-3a8eee0a-5b0b-dc07-eede-2a5ca1c49088
- **Flatpak et freedesktop** :
  - F1 https://docs.flatpak.org/en/latest/sandbox-permissions.html
  - F2 https://docs.flatpak.org/en/latest/flatpak-command-reference.html
  - F3 https://docs.flatpak.org/en/latest/conventions.html
  - F4 https://flatpak.github.io/xdg-desktop-portal/docs/api-reference.html
  - F5 …/doc-org.freedesktop.portal.Camera.html
  - F6 …/doc-org.freedesktop.portal.Location.html
  - F7 …/doc-org.freedesktop.portal.Notification.html
  - F8 …/doc-org.freedesktop.portal.Background.html
  - F9 …/doc-org.freedesktop.portal.FileChooser.html
  - F10 …/doc-org.freedesktop.host.portal.Registry.html
  - F11 https://specifications.freedesktop.org/desktop-entry/latest/recognized-keys.html
  - F12 https://www.freedesktop.org/software/appstream/docs/
  - F13 https://www.freedesktop.org/software/appstream/docs/sect-Metadata-Application.html

## 7. Exemple complet

```text
# froglet.fletproj
name        notes
version     1.4.0
include     std
startup     main.flet function main

platforms   pc phone web

app id          com.example.notes
app title       "Notes"
app icon        assets/icon.svg
app scheme      notes
app link        https://notes.example.com/open

capability camera "Photograph the pages you want to keep."
capability microphone "Record voice notes."
capability notifications

ios     team        ABCDE12345
ios     encryption  exempt
android min-os      30
macos   category    public.app-category.productivity
windows package     msix
windows publisher   "CN=Example, O=Example, C=FR"
linux   package     flatpak
linux   categories  Office
```

`frog check` vérifie les sept plateformes. `frog build --target ios` écrit `.frog/build/ios/Info.plist` avec
`NSCameraUsageDescription`, `NSMicrophoneUsageDescription`, `CFBundleIdentifier com.example.notes`,
`CFBundleShortVersionString 1.4.0`, `CFBundleVersion 1004000` et `ITSAppUsesNonExemptEncryption false`.
`frog build --target android` écrit `CAMERA`, `RECORD_AUDIO`, `POST_NOTIFICATIONS`, les `uses-feature` en
`required="false"`, `minSdkVersion 30` et `versionCode 1004000`.

## 8. frogpkg

- **Le manifeste d'un paquet.** On ajoute une ligne `platforms`, absente par défaut (« partout », comme
  aujourd'hui). La ligne `capabilities` accepte les noms d'appareil (`capabilities camera`).
- **L'index.**
  - On ajoute `"platforms": ["android","ios"]`. Un champ absent veut dire « non précisé ».
  - On garde `"nativePlatforms"` (les RID), qui sert à autre chose.
  - Les noms d'appareil entrent dans `"capabilities"`.
- **`frog add`.**
  - Il **refuse** par défaut un paquet qui ne couvre pas toutes les plateformes du projet. Le message nomme celles
    qui manquent et propose `--partial`.
  - Avec `--partial`, il ajoute le paquet. Le compilateur garde alors la protection : un usage depuis du code commun
    donne FLET4123.
  - Il **annonce** les capacités demandées, réseau et appareil, comme aujourd'hui pour `net`.
- **`frog publish`.** Il avertit si la ligne `platforms` manque, et vérifie le paquet pour chacune de ses
  plateformes (`CompileAsPackage`).
- **Le registre.**
  - Une pastille par plateforme : couverte, non couverte ou « non précisé ».
  - Un filtre par plateforme dans la recherche.
  - Les capacités d'appareil affichées comme celles du réseau.
  - À coordonner avec la session `frogpkg` (`~/worktrees/frogpkg`, `DESIGN-FROGPKG.md`). Rien n'a été modifié de
    son côté.

## 9. Tests prévus

- **Le corpus de conformance** `Tests/Froglet.Conformance/platforms/` (52 cas : 49 de vérification et 3 de génération ; branchés au lot P1).
  - Chaque cas est vérifié **pour chaque plateforme visée prise comme plateforme de compilation**, et les
    diagnostics doivent être les mêmes à chaque fois. C'est la propriété « la vérification ne dépend pas de la
    machine ».
- **Les sorties différentielles.** Le programme sélectionné pour chaque plateforme tourne sur la VM, en IL et en C
  natif, et donne la même sortie.
- **Les générateurs.** Des fichiers attendus comparés en sémantique (plist et XML : ordre des clés indifférent). On
  valide aussi avec `plutil -lint` sur le Mac, `aapt2 link` avec le manifeste, `MakeAppx` sur Windows et
  `desktop-file-validate`.
- **Les lecteurs de fragments.** Un fuzz à graine (plist, XML, YAML, desktop entry), sous les mêmes limites que
  `FletPackageLimits`.
- **La sécurité (P4, P5, P8).**
  - Un paquet qui touche la caméra sans `capabilities camera`.
  - Un lock qui ne l'accorde pas.
  - Un fragment qui retire une permission requise (FLET4223).
  - Un fragment qui ajoute un entitlement que le manifeste ne demande pas : il est permis, mais `frog build` doit le
    lister.
  - Une raison de 64 Ko.
  - Un `app id` mal formé.
