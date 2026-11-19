# Froglet pour Neovim

Client léger pour **froglet-lsp**, le serveur de langage Froglet. Le greffon ne connaît rien du
langage : diagnostics, complétion, survol, aller-à-la-définition, symboles, coloration
sémantique, références et renommage viennent tous du serveur.

Prérequis : **Neovim 0.11 ou plus récent**, et le **SDK .NET 10** si vous lancez le serveur
depuis une compilation du dépôt.

---

## MOSS (`.moss`)

Le greffon reconnaît `moss` comme un type de fichier distinct : aucune connexion à `froglet-lsp` pour ces fichiers.
La coloration Vim réutilise `syntax/css.vim` comme base et colore les blocs typés `tokens`, `breakpoints` et
`style nom extends parent`, leurs états, `@compact`, unités, références et commentaires. Chargez le greffon au
**démarrage**, avant la détection des types de fichiers (installation sans gestionnaire ci-dessous, ou configuration
non différée dans le gestionnaire). Dans l'exemple lazy.nvim ci-dessous, remplacer `ft = { "froglet" }` par
`lazy = false` pour que la détection `.moss` soit disponible dès l'ouverture. `:set filetype=moss` permet aussi de
l'activer manuellement lorsque le greffon est déjà sur le `runtimepath`.

La coloration est approximative : la déclaration typée et son `{` doivent être sur la même ligne ; certains sélecteurs
CSS peuvent leur ressembler. Les commentaires `//` sont reconnus en début de ligne ou après un espace dans les blocs
typés ; les commentaires `/* ... */` et la coloration CSS dépendent aussi du runtime Vim. Les modes MOSS typé et CSS
web standard sont choisis explicitement par l'hôte LillyFrame, pas par l'éditeur. Aucun serveur sémantique MOSS,
formateur d'éditeur, diagnostic ou fournisseur de module `.moss` vers Froglet n'est fourni. Pour la coloration CSS
native seule : `:set filetype=css` (cela ne prend pas en charge les formes typées).

Test sans greffon externe depuis la racine du dépôt :

```bash
nvim --headless --clean -l Editors/Neovim/test/moss.lua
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

Dans cet ordre, le premier qui répond gagne :

| Ordre | Source | Usage |
|---|---|---|
| 1 | `vim.g.froglet_lsp_path` (ou `cmd` passé à `setup`) | Vous l'avez dit explicitement |
| 2 | `$FROGLET_LSP` | Épingler une version pour toute une équipe |
| 3 | `froglet-lsp` dans le `PATH` | Une version installée |
| 4 | Une compilation dans le dépôt | **Développement seulement** |

Le dépôt vient en **dernier** exprès : une compilation locale ne doit jamais masquer
silencieusement un serveur installé.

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
