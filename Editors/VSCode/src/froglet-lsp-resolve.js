"use strict";

// Localisation du serveur et comparaison de versions, sans dépendance à `vscode`.
//
// Séparé du client pour deux raisons : c'est testable hors de VS Code (ce qui est le seul
// moyen de vérifier cette logique automatiquement), et c'est la traduction littérale de
// `Editors/Neovim/lua/froglet/server.lua`. Une divergence entre les deux, ce serait le même
// problème rapporté deux fois de deux façons.

const fs = require("fs");
const path = require("path");

/** Version minimale du serveur attendue par cette extension. */
const MINIMUM_SERVER_VERSION = "0.1.0";

/**
 * Construit la commande à partir d'un chemin fourni par l'utilisateur.
 *
 * `dotnet build` ne produit pas de lanceur natif ici : ce que l'utilisateur a en main après
 * avoir suivi le README est un `.dll`. Accepter les deux écritures coûte une branche et évite
 * le « il dit que le serveur est introuvable alors qu'il est juste là ».
 * @param {string} target
 */
function commandFor(target) {
  return target.endsWith(".dll")
    ? { command: "dotnet", args: [target, "--stdio"] }
    : { command: target, args: ["--stdio"] };
}

/**
 * Cherche une compilation du serveur dans le dépôt, en remontant depuis un chemin.
 * @param {string} startPath
 * @returns {string|null}
 */
function findRepositoryBuild(startPath) {
  let directory = startPath;

  while (directory && directory !== path.dirname(directory)) {
    if (fs.existsSync(path.join(directory, "FrogEngine.sln"))) {
      for (const configuration of ["Debug", "Release"]) {
        const candidate = path.join(
          directory, "Tools", "FrogletLanguageServer", "bin",
          configuration, "net10.0", "FrogletLanguageServer.dll");

        if (fs.existsSync(candidate)) {
          return candidate;
        }
      }
      return null;
    }
    directory = path.dirname(directory);
  }

  return null;
}

/**
 * Localise le serveur. Ordre identique à celui du greffon Neovim : réglage explicite, variable
 * d'environnement, PATH, puis — en dernier — une compilation du dépôt, pour qu'elle ne puisse
 * jamais masquer silencieusement un serveur installé.
 * @param {string} workspacePath
 * @param {string} configuredPath Réglage `froglet.lsp.path`, vide si absent.
 * @param {Record<string, string|undefined>} environment
 * @param {string} loginPath PATH du shell de connexion, vide si inconnu ou non applicable.
 */
function resolveServer(workspacePath, configuredPath, environment, loginPath = "") {
  if (configuredPath) {
    return { ...commandFor(configuredPath), origin: "réglage froglet.lsp.path" };
  }

  if (environment.FROGLET_LSP) {
    return { ...commandFor(environment.FROGLET_LSP), origin: "$FROGLET_LSP" };
  }

  // PATH AVANT la compilation du dépôt, comme le dit le commentaire ci-dessus et comme le fait
  // le greffon Neovim. Les deux étaient inversés ici : sur une machine où « froglet-lsp » est
  // installé ET où le dépôt est compilé, VS Code lançait la compilation de développement là où
  // Neovim et le Studio lançaient l'installée — exactement le contraire de « le même fichier
  // donne les mêmes réponses dans les trois ».
  //
  // Il n'y a pas d'`executable()` ici comme dans Vim, donc le PATH est parcouru à la main.
  if (findOnPath("froglet-lsp", environment)) {
    return { command: "froglet-lsp", args: ["--stdio"], origin: "$PATH" };
  }

  // Lancé depuis le Dock ou le Finder, VS Code n'hérite pas du PATH du shell de connexion : un
  // serveur parfaitement installé y est alors invisible, et la résolution tombait sur la
  // compilation du dépôt, voire sur rien. On retente donc avec le PATH du shell, et on renvoie le
  // chemin ABSOLU trouvé : le processus fils hérite du PATH tronqué de VS Code, donc un nom nu
  // échouerait encore au lancement.
  const fromLoginShell = loginPath
    ? findOnPath("froglet-lsp", { PATH: loginPath })
    : null;
  if (fromLoginShell) {
    return { command: fromLoginShell, args: ["--stdio"], origin: "PATH du shell de connexion" };
  }

  const built = findRepositoryBuild(workspacePath);
  if (built) {
    return { command: "dotnet", args: [built, "--stdio"], origin: "dépôt (développement)" };
  }

  // Rien de trouvé. On renvoie quand même la commande nue plutôt que null : le démarrage échoue
  // alors avec un message qui NOMME ce qui a été tenté, ce qui vaut mieux qu'un silence.
  return { command: "froglet-lsp", args: ["--stdio"], origin: "$PATH" };
}

/**
 * Cherche un exécutable sur le PATH.
 * @param {string} name
 * @param {Record<string, string|undefined>} environment
 * @returns {string|null}
 */
function findOnPath(name, environment) {
  const separator = process.platform === "win32" ? ";" : ":";
  const suffixes = process.platform === "win32" ? [".exe", ".cmd", ""] : [""];

  for (const directory of (environment.PATH || "").split(separator)) {
    if (!directory) {
      continue;
    }

    for (const suffix of suffixes) {
      try {
        if (fs.existsSync(path.join(directory, name + suffix))) {
          return path.join(directory, name + suffix);
        }
      } catch {
        // Un dossier du PATH illisible, c'est un dossier — pas la recherche.
      }
    }
  }

  return null;
}

/** Compare deux versions pointées. Vrai si `actual` vaut au moins `wanted`. */
function atLeast(actual, wanted) {
  if (!actual) {
    return false;
  }

  const left = String(actual).match(/\d+/g)?.map(Number) ?? [];
  const right = String(wanted).match(/\d+/g)?.map(Number) ?? [];

  for (let index = 0; index < Math.max(left.length, right.length); index++) {
    const a = left[index] ?? 0;
    const b = right[index] ?? 0;
    if (a !== b) {
      return a > b;
    }
  }

  return true;
}

module.exports = { commandFor, findRepositoryBuild, findOnPath, resolveServer, atLeast, MINIMUM_SERVER_VERSION };
