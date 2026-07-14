"use strict";

const assert = require("node:assert/strict");
const path = require("node:path");
const test = require("node:test");
const {
  buildRunnerArguments,
  parseIlArguments,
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
});

test("IL arguments require an explicit strict function", () => {
  assert.throws(() => buildRunnerArguments({
    coreProject: "/repo/Core/Core.csproj",
    entryFile: "/repo/script.flet",
    mode: "il",
    arguments: ["42"]
  }), /require a strict --function/u);
});

test("IL argument input is a scalar JSON array", () => {
  assert.deepEqual(parseIlArguments('[42, true, "hello world"]'), ["42", "true", "hello world"]);
  assert.throws(() => parseIlArguments('{"value": 1}'), /JSON array/u);
  assert.throws(() => parseIlArguments('[null]'), /String, Bool, or numeric/u);
});

test("Core project discovery walks entry and workspace parents", () => {
  const core = path.resolve("/repo/Core/Core.csproj");
  assert.equal(resolveCoreProject(
    path.resolve("/repo/Examples/Froglet/main.flet"),
    path.resolve("/repo"),
    (candidate) => candidate === core
  ), core);
});
