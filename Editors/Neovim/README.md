# Froglet pour Neovim

Client léger pour **froglet-lsp**, le serveur de langage Froglet. Le greffon ne connaît rien du
langage : diagnostics, complétion, survol, aller-à-la-définition, symboles, coloration
sémantique, références et renommage viennent tous du serveur.

Prérequis : **Neovim 0.11 ou plus récent**, et le **SDK .NET 10** si vous lancez le serveur
depuis une compilation du dépôt.

---

## MOSS (`.moss`)

Chargez le greffon au **démarrage**, avant la détection des types de fichiers (installation sans gestionnaire
ci-dessous, ou configuration non différée). Dans l'exemple lazy.nvim ci-dessous, remplacer `ft = { "froglet" }` par
`lazy = false`. Aucun de ces modes n'attache `froglet-lsp`.

Le choix explicite de la coloration précède la détection : `vim.g.moss_mode = 'typed'` (valeur par défaut) utilise le
type `moss` et sa coloration typée, tandis que `vim.g.moss_mode = 'css'` utilise directement le type et la coloration
CSS natifs, sans charger les règles MOSS. Définissez la variable globale dans `init.lua` **avant d'ouvrir les fichiers**.
Pour choisir par fichier existant, une variable de buffer définie avant la détection prime sur la variable globale :

```lua
vim.g.moss_mode = 'typed'
vim.api.nvim_create_autocmd('BufReadPre', {
  pattern = '*.css.moss',
  callback = function(event) vim.b[event.buf].moss_mode = 'css' end,
})
```

Pour un buffer déjà ouvert, passez immédiatement à CSS avec
`:lua vim.b.moss_mode = 'css'; vim.bo.filetype = 'css'`, ou revenez au typé avec
`:lua vim.b.moss_mode = 'typed'; vim.bo.filetype = 'moss'`. Modifier seulement la variable après détection ne recharge pas
la coloration. Pour un nouveau fichier, choisissez le mode global avant ouverture ou changez le buffer ensuite comme
ci-dessus ; `BufReadPre` ne concerne que les fichiers existants. Seules les valeurs `typed` et `css` sont acceptées ; une
valeur invalide avertit et utilise `typed`.

La coloration typée est approximative : la déclaration et son `{` doivent être sur la même ligne ; des sélecteurs CSS
comme `style card { color:red }`, `tokens {}` et `breakpoints {}` peuvent être pris pour des déclarations. Elle peut
également traiter `//` dans une valeur ou URL CSS comme un commentaire ; utilisez le type `css` pur pour du CSS.
Les commentaires `//` typés sont reconnus en début de ligne ou après un espace ; les commentaires `/* ... */` et la
coloration CSS dépendent du runtime Vim. Le choix de l'éditeur ne sélectionne pas le mode sémantique : LilyFrame choisit
explicitement MOSS typé ou CSS web standard dans l'hôte/build. froglet-lsp s'attache aux tampons `moss` (diagnostics,
survol, complétion et jetons du compilateur MOSS de LilyFrame) ; aucun formateur ni fournisseur de module `.moss` vers
Froglet n'est fourni.

Les types de fichiers servis (`froglet`, `fletx`, `moss`) viennent du registre `Editors/Languages`, généré dans
`ftdetect/froglet.lua` et `lua/froglet/registry.lua`. Un paquet de langage de l'espace de travail
(`.froglet/languages/<id>/`) est adopté au démarrage du serveur : `lua/froglet/languages.lua` lit `froglet/languages`,
ajoute ses noms de fichiers à `vim.filetype`, y attache le client et relie ses types de jetons (`@lsp.type.<id>`) à leur
`superType`. `.fletx` se colore comme Froglet (`syntax/fletx.vim`) en attendant son balisage.

Tests sans greffon externe depuis la racine du dépôt :

```bash
nvim --headless --clean -l Editors/Neovim/test/moss.lua
nvim --headless --clean -l Editors/Neovim/test/languages.lua
```

## 1. Construire le serveur

Depuis la racine du dépôt :

```bash
dotnet build Tools/FrogletLanguageServer/FrogletLanguageServer.csproj -c Release
```

Vérifiez qu'il répond :

```bash
dotnet Tools/FrogletLanguageServer/bin/Release/net10.0/FrogletLanguageServer.dll --version
```

→ `froglet-lsp 0.1.0`

## 2. Installer le greffon

### lazy.nvim

```lua
{
  dir = "/chemin/vers/FrogEngine-Csharp/Editors/Neovim",
  name = "froglet",
  ft = { "froglet" },
  config = function()
    require("froglet").setup()
  end,
}
```

### packer.nvim

```lua
use({
  "/chemin/vers/FrogEngine-Csharp/Editors/Neovim",
  config = function()
    require("froglet").setup()
  end,
})
```

### Sans gestionnaire de greffons

```bash
mkdir -p ~/.config/nvim/pack/froglet/start
ln -s /chemin/vers/FrogEngine-Csharp/Editors/Neovim \
      ~/.config/nvim/pack/froglet/start/froglet
```

Puis dans `init.lua` :

```lua
require("froglet").setup()
```

### Avec `vim.lsp.enable` (Neovim 0.11) ou nvim-lspconfig

Le greffon fournit aussi `lsp/froglet_lsp.lua`. Une fois le dépôt sur le `runtimepath` :

```lua
vim.lsp.enable("froglet_lsp")
```

C'est tout — pas besoin d'appeler `setup()`.

## 3. Comment le greffon trouve le serveur

In this order, the first that answers wins:

| Order | Source | Use |
|---|---|---|
| 1 | `vim.g.froglet_lsp_path` (or `cmd` given to `setup`) | You said so explicitly |
| 2 | `$FROGLET_LSP` | Your environment |
| 3 | `froglet-lsp` on the `PATH` (absolute entries only, started by its absolute path) | An installed release |
| 4 | A build inside the repository, **only** with `vim.g.froglet_lsp_allow_repository_build = true` | **Development only** |

The repository comes **last** on purpose: a local build must never silently hide an installed server. And it needs
your opt-in, in your own configuration: a folder you cloned can plant
`Tools/FrogletLanguageServer/bin/…/FrogletLanguageServer.dll` beside a `FrogEngine.sln`, and opening a file there must
not run it ([`Docs/froglet/security.md`](../../Docs/froglet/security.md)). Without the opt-in, a notification says
which build was skipped. A project's `.nvim.lua` could set the variable only if you enabled `exrc` and trusted that
file with Neovim's own `:trust`. The server is started from your home folder (`cmd_cwd`), never from the opened one.

```lua
-- In your own init.lua, if you develop Froglet in this repository:
vim.g.froglet_lsp_allow_repository_build = true
```

`nvim --headless --clean -l Editors/Neovim/test/trust.lua` checks these rules.

```lua
-- Un exécutable…
vim.g.froglet_lsp_path = "/usr/local/bin/froglet-lsp"

-- …ou directement la DLL construite à l'étape 1 : `dotnet` est ajouté pour vous.
vim.g.froglet_lsp_path =
  "/chemin/vers/FrogEngine-Csharp/Tools/FrogletLanguageServer/bin/Release/net10.0/FrogletLanguageServer.dll"
```

Idem pour `$FROGLET_LSP` :

```bash
export FROGLET_LSP=/chemin/.../bin/Release/net10.0/FrogletLanguageServer.dll
```

Pour savoir ce qui a été retenu :

```lua
:lua print(require("froglet").status())
```

## 4. Versions incompatibles

Le serveur annonce sa version dans `serverInfo`. Si elle est plus ancienne que celle attendue
par le greffon, un **avertissement** s'affiche et la session continue. Un greffon qui refuse de
démarrer est bien plus pénible qu'une fonction qui se comporte étrangement, et l'utilisateur
sait au moins quoi mettre à jour.

## 5. Réglages

```lua
require("froglet").setup({
  -- Commande explicite, court-circuite la détection.
  cmd = { "dotnet", "/chemin/FrogletLanguageServer.dll", "--stdio" },

  -- Racine de projet. Par défaut : le .frogproj le plus proche, sinon froglet.fletproj,
  -- sinon le dossier du fichier.
  root_dir = function(path) return vim.fn.fnamemodify(path, ":h") end,

  -- Capacités du client, par exemple celles de nvim-cmp.
  capabilities = require("cmp_nvim_lsp").default_capabilities(),

  on_attach = function(client, bufnr)
    vim.keymap.set("n", "gd", vim.lsp.buf.definition, { buffer = bufnr })
    vim.keymap.set("n", "K", vim.lsp.buf.hover, { buffer = bufnr })
    vim.keymap.set("n", "grn", vim.lsp.buf.rename, { buffer = bufnr })
  end,

  -- Ne pas attacher automatiquement ; appelez require("froglet").attach(bufnr) vous-même.
  auto_start = true,
})
```

Pour journaliser côté serveur :

```lua
vim.g.froglet_lsp_path = nil
require("froglet").setup({
  cmd = { "dotnet", "…/FrogletLanguageServer.dll", "--stdio",
          "--log-level", "debug", "--log-file", "/tmp/froglet-lsp.log" },
})
```

## 6. Ce que vous obtenez

| Fonction | Raccourci Neovim par défaut |
|---|---|
| Diagnostics dans la marge | automatique |
| Complétion | `<C-x><C-o>` (ou nvim-cmp) |
| Survol | `K` |
| Aller à la définition | `gd` |
| Symboles du document | `gO` |
| Références | `grr` |
| Renommage | `grn` |
| Aide à la signature | `<C-s>` en mode insertion |
| Coloration sémantique | automatique |

**Natives open their contract.** `gd` on a native — `print`, `numbers.add`, `HttpServer`, an engine function —
opens its declaration in the `.fleti` contract that declares it; on a name imported from a package installed with
`frog`, it opens the package's real source. `:lua vim.lsp.buf.type_definition()` opens the native type of a
variable or a call, and `grr` inside a contract lists the uses in your project: the contract joins the server of the
buffer you came from rather than starting a second one. A contract you do not own — bundled with the server,
generated under `obj/Froglet`, or shipped by a package — opens `readonly` and `nomodifiable` (the server decides;
the reason is in `b:froglet_contract_reason`); a `.fleti` your project writes itself stays editable. Check it with
`nvim --headless --clean -l Editors/Neovim/test/navigation.lua` from the repository root.

Dans un projet Studio (`*.frogproj`), la complétion propose en plus **les entités de vos
scènes**, **les composants du projet**, **leurs propriétés** et **les chemins de vos assets** ;
un asset absent est signalé (`FROG2001`).

## 7. Coloration

`syntax/froglet.vim` fournit une coloration classique volontairement sommaire : elle couvre le
moment où aucun serveur n'est encore attaché. Dès que le serveur répond, sa **coloration
sémantique** prend le relais et distingue ce qu'une expression régulière ne peut pas voir — un
paramètre d'un champ, une classe d'une variable.

## 8. Limite connue

Dans un projet **Studio**, les fonctions du moteur (`createSprite`, `find`, `keyDown`…) sont
aujourd'hui signalées comme des **noms indéfinis**. L'hôte d'analyse du serveur ne charge que
la bibliothèque standard. Ce n'est pas un défaut du greffon ; voir la section correspondante de
`LSP_SERVER_HANDOFF.md`.

## 9. Vérifier l'installation

```bash
nvim --headless --clean -l Tests/Froglet.LanguageServer.Tests/Proofs/nvim-features.lua \
  Tools/FrogletLanguageServer/bin/Release/net10.0/FrogletLanguageServer.dll mon-fichier.flet
```

Ce script n'utilise pas le greffon : il parle au serveur directement, ce qui permet de savoir
de quel côté est le problème.
