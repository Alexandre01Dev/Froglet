"use strict";

const assert = require("node:assert/strict");
const fs = require("node:fs");
const os = require("node:os");
const path = require("node:path");
const { test } = require("node:test");

const {
  atLeast,
  commandFor,
  findRepositoryBuild,
  resolveServer,
} = require("../src/froglet-lsp-resolve");

// Ces tests décrivent le contrat partagé par les trois greffons. Il est écrit deux fois — ici
// et dans Editors/Neovim/lua/froglet/server.lua — parce que les deux éditeurs n'ont pas de
// langage commun ; ils doivent donc se comporter pareil, et c'est ce qui est vérifié.

test("un chemin .dll est lancé avec dotnet", () => {
  assert.deepEqual(commandFor("/x/FrogletLanguageServer.dll"), {
    command: "dotnet",
    args: ["/x/FrogletLanguageServer.dll", "--stdio"],
  });
});

test("un exécutable est lancé tel quel", () => {
  assert.deepEqual(commandFor("/usr/local/bin/froglet-lsp"), {
    command: "/usr/local/bin/froglet-lsp",
    args: ["--stdio"],
  });
});

test("le réglage explicite l'emporte sur tout le reste", () => {
  const resolved = resolveServer("/tmp", "/reglage/froglet-lsp", { FROGLET_LSP: "/env/froglet-lsp" });
  assert.equal(resolved.command, "/reglage/froglet-lsp");
  assert.equal(resolved.origin, "réglage froglet.lsp.path");
});

test("la variable d'environnement passe avant la détection", () => {
  const resolved = resolveServer("/tmp", "", { FROGLET_LSP: "/env/S.dll" });
  assert.equal(resolved.command, "dotnet");
  assert.equal(resolved.origin, "$FROGLET_LSP");
});

test("sans rien de configuré, le PATH est le dernier recours", () => {
  const empty = fs.mkdtempSync(path.join(os.tmpdir(), "froglet-vide-"));
  try {
    const resolved = resolveServer(empty, "", {});
    assert.equal(resolved.command, "froglet-lsp");
    assert.equal(resolved.origin, "$PATH");
  } finally {
    fs.rmSync(empty, { recursive: true, force: true });
  }
});

test("une compilation du dépôt est trouvée en remontant", () => {
  const root = fs.mkdtempSync(path.join(os.tmpdir(), "froglet-depot-"));
  try {
    fs.writeFileSync(path.join(root, "FrogEngine.sln"), "");
    const binary = path.join(root, "Tools", "FrogletLanguageServer", "bin", "Debug", "net10.0");
    fs.mkdirSync(binary, { recursive: true });
    fs.writeFileSync(path.join(binary, "FrogletLanguageServer.dll"), "");

    const nested = path.join(root, "Examples", "Projet", "Scripts");
    fs.mkdirSync(nested, { recursive: true });

    assert.equal(
      findRepositoryBuild(nested),
      path.join(binary, "FrogletLanguageServer.dll"));
  } finally {
    fs.rmSync(root, { recursive: true, force: true });
  }
});

test("les versions se comparent par nombre, pas par texte", () => {
  assert.equal(atLeast("0.1.0", "0.1.0"), true);
  assert.equal(atLeast("0.0.9", "0.1.0"), false);
  assert.equal(atLeast("1.2", "0.1.0"), true);
  // 10 est plus récent que 9, ce qu'une comparaison de chaînes se tromperait à dire.
  assert.equal(atLeast("0.10.0", "0.9.0"), true);
  assert.equal(atLeast(undefined, "0.1.0"), false);
});

test("un serveur installé sur le PATH passe avant une compilation du dépôt", () => {
  // La règle transversale : une compilation de développement ne doit jamais masquer
  // silencieusement un serveur installé. C'est ce que dit le greffon Neovim, et ce que ce
  // résolveur faisait à l'envers — VS Code lançait le binaire de développement là où les
  // deux autres éditeurs lançaient l'installé.
  const root = fs.mkdtempSync(path.join(os.tmpdir(), "froglet-ordre-"));
  try {
    fs.writeFileSync(path.join(root, "FrogEngine.sln"), "");
    const binary = path.join(root, "Tools", "FrogletLanguageServer", "bin", "Debug", "net10.0");
    fs.mkdirSync(binary, { recursive: true });
    fs.writeFileSync(path.join(binary, "FrogletLanguageServer.dll"), "");

    // Un « froglet-lsp » installé, sur un PATH fabriqué pour le test.
    const installed = fs.mkdtempSync(path.join(os.tmpdir(), "froglet-path-"));
    try {
      fs.writeFileSync(path.join(installed, "froglet-lsp"), "");

      const resolved = resolveServer(root, "", { PATH: installed });

      assert.equal(resolved.command, "froglet-lsp");
      assert.equal(resolved.origin, "$PATH");
    } finally {
      fs.rmSync(installed, { recursive: true, force: true });
    }
  } finally {
    fs.rmSync(root, { recursive: true, force: true });
  }
});

test("sans rien sur le PATH, la compilation du dépôt prend le relais", () => {
  const root = fs.mkdtempSync(path.join(os.tmpdir(), "froglet-repli-"));
  try {
    fs.writeFileSync(path.join(root, "FrogEngine.sln"), "");
    const binary = path.join(root, "Tools", "FrogletLanguageServer", "bin", "Debug", "net10.0");
    fs.mkdirSync(binary, { recursive: true });
    fs.writeFileSync(path.join(binary, "FrogletLanguageServer.dll"), "");

    const resolved = resolveServer(root, "", { PATH: "/chemin/vide/qui/n/existe/pas" });

    assert.equal(resolved.command, "dotnet");
    assert.equal(resolved.origin, "dépôt (développement)");
  } finally {
    fs.rmSync(root, { recursive: true, force: true });
  }
});

test("le PATH du shell de connexion rattrape un VS Code lancé depuis le Dock", () => {
  // Lancée depuis le Dock, l'application reçoit un PATH minimal : le serveur installé par
  // Homebrew y est invisible. Le chemin rendu doit être ABSOLU, parce que le processus fils
  // hérite du PATH tronqué de VS Code et qu'un nom nu y échouerait encore.
  const installed = fs.mkdtempSync(path.join(os.tmpdir(), "froglet-login-"));
  const empty = fs.mkdtempSync(path.join(os.tmpdir(), "froglet-vide-"));
  try {
    const binary = path.join(installed, "froglet-lsp");
    fs.writeFileSync(binary, "");

    const resolved = resolveServer(empty, "", { PATH: "/usr/bin" }, installed);

    assert.equal(resolved.command, binary);
    assert.deepEqual(resolved.args, ["--stdio"]);
    assert.equal(resolved.origin, "PATH du shell de connexion");
  } finally {
    fs.rmSync(installed, { recursive: true, force: true });
    fs.rmSync(empty, { recursive: true, force: true });
  }
});

test("le PATH du processus garde la priorité sur celui du shell de connexion", () => {
  const visible = fs.mkdtempSync(path.join(os.tmpdir(), "froglet-visible-"));
  const login = fs.mkdtempSync(path.join(os.tmpdir(), "froglet-login-"));
  const empty = fs.mkdtempSync(path.join(os.tmpdir(), "froglet-vide-"));
  try {
    fs.writeFileSync(path.join(visible, "froglet-lsp"), "");
    fs.writeFileSync(path.join(login, "froglet-lsp"), "");

    const resolved = resolveServer(empty, "", { PATH: visible }, login);

    assert.equal(resolved.command, "froglet-lsp");
    assert.equal(resolved.origin, "$PATH");
  } finally {
    fs.rmSync(visible, { recursive: true, force: true });
    fs.rmSync(login, { recursive: true, force: true });
    fs.rmSync(empty, { recursive: true, force: true });
  }
});

test("un serveur vu par le shell de connexion passe avant la compilation du dépôt", () => {
  // Même règle que pour le PATH du processus : une compilation de développement ne masque
  // jamais un serveur installé.
  const root = fs.mkdtempSync(path.join(os.tmpdir(), "froglet-depot-"));
  const login = fs.mkdtempSync(path.join(os.tmpdir(), "froglet-login-"));
  try {
    fs.writeFileSync(path.join(root, "FrogEngine.sln"), "");
    const binary = path.join(root, "Tools", "FrogletLanguageServer", "bin", "Debug", "net10.0");
    fs.mkdirSync(binary, { recursive: true });
    fs.writeFileSync(path.join(binary, "FrogletLanguageServer.dll"), "");
    fs.writeFileSync(path.join(login, "froglet-lsp"), "");

    const resolved = resolveServer(root, "", {}, login);

    assert.equal(resolved.command, path.join(login, "froglet-lsp"));
    assert.equal(resolved.origin, "PATH du shell de connexion");
  } finally {
    fs.rmSync(root, { recursive: true, force: true });
    fs.rmSync(login, { recursive: true, force: true });
  }
});

test("un PATH de shell vide ne change rien au comportement d'avant", () => {
  const empty = fs.mkdtempSync(path.join(os.tmpdir(), "froglet-vide-"));
  try {
    const resolved = resolveServer(empty, "", {}, "");
    assert.equal(resolved.command, "froglet-lsp");
    assert.equal(resolved.origin, "$PATH");
  } finally {
    fs.rmSync(empty, { recursive: true, force: true });
  }
});
