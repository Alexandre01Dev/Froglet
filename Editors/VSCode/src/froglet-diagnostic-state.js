"use strict";

const path = require("node:path");

function createDiagnosticRefreshState() {
  return {
    generationsByRoot: new Map(),
    pathsByRoot: new Map()
  };
}

function beginDiagnosticRefresh(state, rootPath) {
  const root = path.resolve(rootPath);
  const generation = (state.generationsByRoot.get(root) ?? 0) + 1;
  state.generationsByRoot.set(root, generation);
  return { root, generation };
}

function finishDiagnosticRefresh(state, ticket, currentPaths) {
  if (state.generationsByRoot.get(ticket.root) !== ticket.generation) {
    return undefined;
  }
  const normalizedPaths = new Set([...currentPaths].map((filePath) => path.resolve(filePath)));
  const previousPaths = state.pathsByRoot.get(ticket.root) ?? new Set();
  const stalePaths = [...previousPaths].filter((filePath) => !normalizedPaths.has(filePath));
  state.pathsByRoot.set(ticket.root, normalizedPaths);
  return { currentPaths: normalizedPaths, stalePaths };
}

module.exports = {
  beginDiagnosticRefresh,
  createDiagnosticRefreshState,
  finishDiagnosticRefresh
};
