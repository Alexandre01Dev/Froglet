"use strict";

// Every case of this folder through reference.js: `node --test Editors/PondEmbed/protocol-v2/`.

const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const { test } = require("node:test");

const protocol = require("./reference.js");

const load = (name) => JSON.parse(fs.readFileSync(path.join(__dirname, name), "utf8"));

function input(testCase) {
  if (Object.prototype.hasOwnProperty.call(testCase, "raw")) {
    const spaces = /^@(\d+)$/u.exec(testCase.raw);
    return spaces ? " ".repeat(Number(spaces[1])) : testCase.raw;
  }
  return JSON.stringify(testCase.message);
}

for (const direction of ["page-to-host", "host-to-page"]) {
  const suite = load(`${direction}.json`);
  test(`${direction}.json is protocol 2 and has cases`, () => {
    assert.equal(suite.protocol, 2);
    assert.equal(suite.direction, direction);
    assert.ok(suite.cases.length > 10);
  });
  for (const testCase of suite.cases) {
    test(`${direction}.json: ${testCase.name}`, () => {
      const result = protocol.check(direction, input(testCase));
      if (testCase.valid) {
        assert.equal(result.ok, true, `refused as ${result.reason}`);
      } else {
        assert.equal(result.ok, false, "accepted");
        assert.equal(result.reason, testCase.reason);
      }
    });
  }
}

// Version 2 keeps version 1: every case of version 1 has the same answer, but a version 2 hello.
for (const direction of ["page-to-host", "host-to-page"]) {
  const suite = JSON.parse(fs.readFileSync(path.join(__dirname, "..", "protocol-v1", `${direction}.json`), "utf8"));
  for (const testCase of suite.cases) {
    if (testCase.name === "hello for protocol 2") {
      continue;
    }
    test(`version 1's ${direction}.json: ${testCase.name}`, () => {
      const result = protocol.check(direction, input(testCase));
      if (testCase.valid) {
        assert.equal(result.ok, true, `refused as ${result.reason}`);
      } else {
        assert.equal(result.ok, false, "accepted");
        assert.equal(result.reason, testCase.reason);
      }
    });
  }
}
