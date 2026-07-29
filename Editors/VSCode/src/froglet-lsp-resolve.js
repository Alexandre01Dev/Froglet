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
 */
function resolveServer(workspacePath, configuredPath, environment) {
  if (configuredPath) {
    return { ...commandFor(configuredPath), origin: "réglage froglet.lsp.path" };
  }

  if (environment.FROGLET_LSP) {
    return { ...commandFor(environment.FROGLET_LSP), origin: "$FROGLET_LSP" };
  }

  const built = findRepositoryBuild(workspacePath);
  if (built) {
    return { command: "dotnet", args: [built, "--stdio"], origin: "dépôt (développement)" };
  }

  // Laissé au PATH : si « froglet-lsp » n'y est pas, le démarrage échoue avec un message que
  // l'utilisateur peut lire, ce qui vaut mieux qu'un silence.
  return { command: "froglet-lsp", args: ["--stdio"], origin: "$PATH" };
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

module.exports = { commandFor, findRepositoryBuild, resolveServer, atLeast, MINIMUM_SERVER_VERSION };
