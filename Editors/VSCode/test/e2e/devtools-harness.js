"use strict";

// What the end-to-end suites share (debug-suite.js, navigation-suite.js): the report they write step by step, the
// renderer's DevTools port (screenshots, script evaluation, input events), and the wrapper that records a failure.
//
// Environment: FROGLET_E2E_OUT (folder for the report and the PNGs), FROGLET_E2E_CDP (DevTools port, else the
// suite's default).

const fs = require("node:fs");
const path = require("node:path");
const vscode = require("vscode");

function devtoolsHarness(defaultPort) {
  const out = process.env.FROGLET_E2E_OUT;
  const cdpPort = process.env.FROGLET_E2E_CDP || defaultPort;
  const report = { steps: [] };
  let send;

  function writeReport() {
    fs.writeFileSync(path.join(out, "report.json"), JSON.stringify(report, null, 2));
  }

  function log(step, details = {}) {
    report.steps.push({ step, ...details });
    writeReport();
  }

  const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));

  // One DevTools Protocol command to the workbench page, answered once connectCdp has opened its socket.
  const cdp = (method, params = {}) => send(method, params);

  async function connectCdp() {
    const targets = await (await fetch(`http://127.0.0.1:${cdpPort}/json/list`)).json();
    const page = targets.find((target) => target.type === "page" && target.url.includes("workbench"));
    const socket = new WebSocket(page.webSocketDebuggerUrl);
    await new Promise((resolve, reject) => {
      socket.onopen = resolve;
      socket.onerror = reject;
    });
    let id = 0;
    const pending = new Map();
    socket.onmessage = (event) => {
      const message = JSON.parse(event.data);
      if (message.id && pending.has(message.id)) {
        pending.get(message.id)(message);
        pending.delete(message.id);
      }
    };
    send = (method, params) => new Promise((resolve) => {
      const messageId = ++id;
      pending.set(messageId, resolve);
      socket.send(JSON.stringify({ id: messageId, method, params }));
    });
    await cdp("Emulation.setDeviceMetricsOverride", { width: 1440, height: 900, deviceScaleFactor: 2, mobile: false });
    await sleep(800);
  }

  async function screenshot(name) {
    await vscode.commands.executeCommand("notifications.clearAll");
    await sleep(700);
    const result = await cdp("Page.captureScreenshot", { format: "png" });
    fs.writeFileSync(path.join(out, `${name}.png`), Buffer.from(result.result.data, "base64"));
  }

  async function inRenderer(expression) {
    const result = await cdp("Runtime.evaluate", { expression, returnByValue: true, awaitPromise: true });
    return result.result?.result?.value;
  }

  // The suite's exports for --extensionTestsPath: a failure is written to the report, with a last screenshot when
  // there is still a window, before it fails the run.
  function suite(run) {
    return {
      async run() {
        try {
          await run();
        } catch (error) {
          report.passed = false;
          report.error = String(error && error.stack || error);
          writeReport();
          try {
            await screenshot("failure");
          } catch {
            // No window to capture.
          }
          throw error;
        }
      },
    };
  }

  return { out, report, log, sleep, cdp, connectCdp, screenshot, inRenderer, suite };
}

module.exports = { devtoolsHarness };
