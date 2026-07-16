"use strict";

const assert = require("node:assert/strict");
const path = require("node:path");
const test = require("node:test");
const {
  backendStatus,
  buildRunnerArguments,
  parseFunctionArguments,
  resolveCoreProject
} = require("../src/froglet-runner");

test("VM runner arguments preserve standalone runner options", () => {
  const root = path.resolve("/repo");
  assert.deepEqual(buildRunnerArguments({
    coreProject: path.join(root, "Core/Core.csproj"),
    entryFile: path.join(root, "Examples/Froglet/main.flet"),
    mode: "vm",
    maxInstructions: 5000,
    width: 1280,
    height: 720,
    title: "Froglet Game"
  }), [
    "run", "--project", path.join(root, "Core/Core.csproj"), "--",
    path.join(root, "Examples/Froglet/main.flet"), "--mode", "vm",
    "--max-instructions", "5000", "--width", "1280", "--height", "720", "--title", "Froglet Game"
  ]);
});

test("VM function mode emits scalar arguments and keeps its instruction budget", () => {
  const root = path.resolve("/repo");
  assert.deepEqual(buildRunnerArguments({
    coreProject: path.join(root, "Core/Core.csproj"),
    entryFile: path.join(root, "script.flet"),
    mode: "vm",
    functionName: "kernel",
    arguments: ["250000", "true", "null", "hello"],
    maxInstructions: 8000
  }), [
    "run", "--project", path.join(root, "Core/Core.csproj"), "--", path.join(root, "script.flet"),
    "--mode", "vm", "--function", "kernel", "--arg", "250000", "--arg", "true", "--arg", "null",
    "--arg", "hello", "--max-instructions", "8000"
  ]);
  const status = backendStatus("vm", "kernel");
  assert.equal(status.label, "VM (function)");
  assert.match(status.description, /preserves its globals/u);
  assert.match(status.description, /independent exact instruction budget/u);
  assert.match(status.description, /scalars only/u);
  assert.match(status.description, /Core window projects are unsupported/u);
});

test("IL-preferred whole-file execution omits strict function arguments", () => {
  const root = path.resolve("/repo");
  assert.deepEqual(buildRunnerArguments({
    coreProject: path.join(root, "Core/Core.csproj"),
    entryFile: path.join(root, "hello.flet"),
    mode: "il"
  }), [
    "run", "--project", path.join(root, "Core/Core.csproj"), "--", path.join(root, "hello.flet"),
    "--mode", "il"
  ]);
  assert.deepEqual(backendStatus("il"), {
    label: "IL preferred · backend reported by runner",
    description: "The runner uses one shared typed .NET IL module (initializer plus event handlers) for supported " +
      "non-Core and Core scripts, preserving globals, collections, and objects across callbacks. The console " +
      "reports the selected backend; unsupported mixed VM/IL cases remain explicit. " +
      "No IL instruction budget is generated, which is the recommended performance default."
  });
});

test("strict IL emits the selected function and one --arg per typed signature value", () => {
  const root = path.resolve("/repo");
  assert.deepEqual(buildRunnerArguments({
    coreProject: path.join(root, "Core/Core.csproj"),
    entryFile: path.join(root, "script.flet"),
    mode: "il",
    functionName: "kernel",
    arguments: ["42", "true", "hello world"]
  }), [
    "run", "--project", path.join(root, "Core/Core.csproj"), "--", path.join(root, "script.flet"),
    "--mode", "il", "--function", "kernel", "--arg", "42", "--arg", "true", "--arg", "hello world"
  ]);
  assert.match(backendStatus("il", "kernel").description, /All Froglet bytecode opcodes are IL-capable/u);
  assert.match(backendStatus("il", "kernel").description, /never falls back/u);
});

test("function arguments require an explicit function in either backend", () => {
  assert.throws(() => buildRunnerArguments({
    coreProject: "/repo/Core/Core.csproj",
    entryFile: "/repo/script.flet",
    mode: "vm",
    arguments: ["42"]
  }), /require a --function/u);
});

test("project startup overrides emit mutually exclusive root, function, and event options", () => {
  const common = {
    coreProject: "/repo/Core/Core.csproj",
    entryFile: "/repo/froglet.fletproj",
    mode: "vm"
  };
  assert.deepEqual(buildRunnerArguments({ ...common, rootFile: "Scripts/Game.flet" }).slice(-2),
    ["--root", "Scripts/Game.flet"]);
  assert.deepEqual(buildRunnerArguments({ ...common, eventName: "game.start", arguments: ["1"] }).slice(-4),
    ["--event", "game.start", "--arg", "1"]);
  assert.throws(() => buildRunnerArguments({ ...common, rootFile: "Scripts/Game.flet", functionName: "main" }),
    /mutually exclusive/u);
  assert.throws(() => buildRunnerArguments({ ...common, arguments: ["1"] }),
    /--function or --event/u);
});

test("VM and IL function input accepts CLI scalars and rejects structured values", () => {
  assert.deepEqual(
    parseFunctionArguments('[42, true, "hello world", null]'),
    ["42", "true", "hello world", "null"]
  );
  assert.throws(() => parseFunctionArguments('{"value": 1}'), /JSON array/u);
  assert.throws(() => parseFunctionArguments('[{"value": 1}]'), /not objects, Lists, Maps, or ref values/u);
  assert.throws(() => parseFunctionArguments('[[1, 2]]'), /not objects, Lists, Maps, or ref values/u);
});

test("an IL maximum instruction count enables safe budgeting by default", () => {
  const argumentsList = buildRunnerArguments({
    coreProject: "/repo/Core/Core.csproj",
    entryFile: "/repo/script.flet",
    mode: "il",
    maxInstructions: 5000
  });

  assert.deepEqual(argumentsList.slice(-2), ["--max-instructions", "5000"]);
  assert.equal(argumentsList.includes("--budget-mode"), false);
  assert.match(backendStatus("il", "", "off", 5000).description, /safe budgeting by default/u);
});

test("safe and exact IL budgets emit the selected strategy", () => {
  const common = {
    coreProject: "/repo/Core/Core.csproj",
    entryFile: "/repo/script.flet",
    mode: "il",
    maxInstructions: 10000000
  };
  const safe = buildRunnerArguments({ ...common, budgetMode: "safe" });
  const exact = buildRunnerArguments({ ...common, budgetMode: "exact" });

  assert.deepEqual(safe.slice(-4), ["--max-instructions", "10000000", "--budget-mode", "safe"]);
  assert.deepEqual(exact.slice(-4), ["--max-instructions", "10000000", "--budget-mode", "exact"]);
  assert.match(backendStatus("il", "", "safe", 10000000).description, /count is approximate/u);
  assert.match(backendStatus("il", "", "exact", 10000000).description, /deterministically counts/u);
});

test("budget strategy validation requires IL and a positive limit", () => {
  assert.throws(() => buildRunnerArguments({
    coreProject: "/repo/Core/Core.csproj",
    entryFile: "/repo/script.flet",
    mode: "vm",
    maxInstructions: 5000,
    budgetMode: "safe"
  }), /available only in IL mode/u);
  assert.throws(() => buildRunnerArguments({
    coreProject: "/repo/Core/Core.csproj",
    entryFile: "/repo/script.flet",
    mode: "il",
    budgetMode: "exact"
  }), /requires maximum instructions/u);
});

test("Core project discovery walks entry and workspace parents", () => {
  const core = path.resolve("/repo/Core/Core.csproj");
  assert.equal(resolveCoreProject(
    path.resolve("/repo/Examples/Froglet/main.flet"),
    path.resolve("/repo"),
    (candidate) => candidate === core
  ), core);
});
