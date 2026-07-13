"use strict";

const assert = require("node:assert/strict");
const path = require("node:path");
const test = require("node:test");
const {
  beginDiagnosticRefresh,
  createDiagnosticRefreshState,
  finishDiagnosticRefresh
} = require("../src/froglet-diagnostic-state");

test("diagnostic refreshes replace only files from the same Froglet root", () => {
  const state = createDiagnosticRefreshState();
  const firstRoot = path.resolve("/workspace/first");
  const secondRoot = path.resolve("/workspace/second");

  const first = finishDiagnosticRefresh(
    state,
    beginDiagnosticRefresh(state, firstRoot),
    [path.join(firstRoot, "main.flet"), path.join(firstRoot, "game/math.flet")]
  );
  const second = finishDiagnosticRefresh(
    state,
    beginDiagnosticRefresh(state, secondRoot),
    [path.join(secondRoot, "main.flet")]
  );
  const updatedFirst = finishDiagnosticRefresh(
    state,
    beginDiagnosticRefresh(state, firstRoot),
    [path.join(firstRoot, "main.flet")]
  );

  assert.deepEqual(first.stalePaths, []);
  assert.deepEqual(second.stalePaths, []);
  assert.deepEqual(updatedFirst.stalePaths, [path.join(firstRoot, "game/math.flet")]);
  assert.ok(state.pathsByRoot.get(secondRoot).has(path.join(secondRoot, "main.flet")));
});

test("an older asynchronous diagnostic result cannot overwrite a newer refresh", () => {
  const state = createDiagnosticRefreshState();
  const root = path.resolve("/workspace/project");
  const older = beginDiagnosticRefresh(state, root);
  const newer = beginDiagnosticRefresh(state, root);

  assert.equal(finishDiagnosticRefresh(state, older, [path.join(root, "old.flet")]), undefined);
  assert.ok(finishDiagnosticRefresh(state, newer, [path.join(root, "main.flet")])
    .currentPaths.has(path.join(root, "main.flet")));
});
