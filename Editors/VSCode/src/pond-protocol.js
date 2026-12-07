"use strict";

// The pond embed protocol, version 1: what the editor and Tadpole's page say to each other, and the line
// `pond view --serve --json` prints. The rules and the cases are Editors/PondEmbed/protocol-v1 (README.md and the JSON
// files), shared with the JetBrains plugin, pond and Tadpole; test/pond-protocol.test.js runs every case here, and the
// JetBrains plugin runs the same ones. Without `vscode`, so that it is testable.
//
// Everything that comes from the page is checked here before the editor acts on it: the page is served by a local
// program, but what it shows comes from the project's files.

const PROTOCOL = 1;
const MAX_MESSAGE = 16384;
const MAX_SERVE_LINE = 65536;
const MAX_LINE = 10000000;
const MAX_COLUMN = 100000;
const VIEW = /^[a-z][A-Za-z0-9-]{0,31}$/u;
const COLOR = /^#(?:[0-9a-fA-F]{3}|[0-9a-fA-F]{4}|[0-9a-fA-F]{6}|[0-9a-fA-F]{8})$/u;
const TOKEN = /^[A-Za-z0-9_-]{22,}$/u;
const ERROR_CODE = /^[a-z][a-z0-9-]{0,63}$/u;
const THEME_KINDS = ["dark", "light", "hc-dark", "hc-light"];
const HOSTS = ["vscode", "jetbrains"];
const COLOR_NAMES = ["background", "foreground", "accent", "border", "muted"];

/**
 * The views Tadpole offers, and the default one: the function under the cursor (that function, who calls it and what
 * it calls; its inside when the cursor is in its body). `symbol` is kept for a workspace that remembers it.
 */
const VIEWS = ["function", "file", "module", "map", "symbol"];
const DEFAULT_VIEW = "function";

class Refused extends Error {
  constructor(reason) {
    super(reason);
    this.reason = reason;
  }
}

const refuse = (reason) => {
  throw new Refused(reason);
};

const has = (object, key) => Object.prototype.hasOwnProperty.call(object, key);

function wholeNumber(value, min, max) {
  return typeof value === "number" && Number.isInteger(value) && value >= min && value <= max;
}

/**
 * Whether a project-relative path keeps to the rules: 1 to 1024 characters, `/` between folders, no control
 * character, backslash or colon (which also rules out drive letters, URLs and Windows streams), not absolute, and no
 * empty, `.` or `..` segment.
 * @param {string} file
 */
function isProjectPath(file) {
  if (typeof file !== "string" || file.length === 0 || file.length > 1024) {
    return false;
  }
  for (let index = 0; index < file.length; index++) {
    const code = file.charCodeAt(index);
    if (code < 0x20 || code === 0x7f || code === 0x5c /* \ */ || code === 0x3a /* : */) {
      return false;
    }
  }
  return file.split("/").every((segment) => segment !== "" && segment !== "." && segment !== "..");
}

/** A field that must be a project path: refused as bad-path, or as bad-field when it is not text at all. */
function checkPath(message, field) {
  const value = message[field];
  if (typeof value !== "string") {
    refuse(`bad-field:${field}`);
  }
  if (!isProjectPath(value)) {
    refuse("bad-path");
  }
}

function checkWhole(message, field, min, max, optional = false) {
  if (optional && !has(message, field)) {
    return;
  }
  if (!wholeNumber(message[field], min, max)) {
    refuse(`bad-field:${field}`);
  }
}

function checkView(message, field = "view") {
  if (typeof message[field] !== "string" || !VIEW.test(message[field])) {
    refuse(`bad-field:${field}`);
  }
}

function isFont(font) {
  return typeof font === "string" && font.length >= 1 && font.length <= 200
    && !/[\u0000-\u001f\u007f;{}<>\\]/u.test(font);
}

/** The fields of each type, by direction, checked in the order of the README's table. */
const FIELDS = {
  "page-to-host": {
    ready(message) {
      if (!wholeNumber(message.protocol, 1, Number.MAX_SAFE_INTEGER)) {
        refuse("bad-field:protocol");
      }
      if (message.protocol !== PROTOCOL) {
        refuse("unsupported-protocol");
      }
      const views = message.views;
      if (!Array.isArray(views) || views.length === 0 || views.length > 16
          || !views.every((view) => typeof view === "string" && VIEW.test(view))) {
        refuse("bad-field:views");
      }
    },
    open(message) {
      checkPath(message, "file");
      checkWhole(message, "line", 1, MAX_LINE);
      checkWhole(message, "column", 1, MAX_COLUMN, true);
    },
    viewChanged(message) {
      checkView(message);
    },
  },
  "host-to-page": {
    hello(message) {
      if (message.protocol !== PROTOCOL) {
        refuse("bad-field:protocol");
      }
      if (!HOSTS.includes(message.host)) {
        refuse("bad-field:host");
      }
    },
    view(message) {
      checkView(message);
    },
    theme(message) {
      if (!THEME_KINDS.includes(message.kind)) {
        refuse("bad-field:kind");
      }
      const colors = message.colors;
      if (colors === null || typeof colors !== "object" || Array.isArray(colors)
          || !COLOR_NAMES.every((name) => typeof colors[name] === "string" && COLOR.test(colors[name]))) {
        refuse("bad-field:colors");
      }
      if (has(message, "font") && !isFont(message.font)) {
        refuse("bad-field:font");
      }
      if (has(message, "fontSize")
          && !(typeof message.fontSize === "number" && message.fontSize >= 6 && message.fontSize <= 72)) {
        refuse("bad-field:fontSize");
      }
    },
    follow(message) {
      if (has(message, "file")) {
        checkPath(message, "file");
      }
      checkWhole(message, "line", 1, MAX_LINE);
      checkWhole(message, "column", 1, MAX_COLUMN);
    },
  },
};

/**
 * Checks a message, given as the text it travels as (the `payload` string) or as a value already parsed.
 * @param {"page-to-host"|"host-to-page"} direction
 * @param {string|{raw: string}|unknown} input a string is the payload; anything else is the parsed message
 * @returns {{ok: true, message: object}|{ok: false, reason: string}}
 */
function check(direction, input) {
  try {
    let message = input;
    if (typeof input === "string") {
      if (input.length > MAX_MESSAGE) {
        refuse("too-large");
      }
      try {
        message = JSON.parse(input);
      } catch {
        refuse("not-json");
      }
    }
    if (message === null || typeof message !== "object" || Array.isArray(message)) {
      refuse("not-an-object");
    }
    if (message.pond !== 1 || typeof message.type !== "string") {
      refuse("bad-envelope");
    }
    const fields = FIELDS[direction];
    if (!has(fields, message.type)) {
      refuse("unknown-type");
    }
    fields[message.type](message);
    return { ok: true, message };
  } catch (error) {
    if (error instanceof Refused) {
      return { ok: false, reason: error.reason };
    }
    throw error;
  }
}

/**
 * Checks the first line `pond view --serve --json` prints.
 * @param {string|unknown} input the line, or a value already parsed
 * @returns {{ok: true, kind: "server", url: string, port: number, token: string, project: string}
 *   |{ok: true, kind: "error", error: string, message: string, command?: string}
 *   |{ok: false, reason: string}}
 */
function checkServeLine(input) {
  try {
    let line = input;
    if (typeof input === "string") {
      if (input.length > MAX_SERVE_LINE) {
        refuse("too-large");
      }
      try {
        line = JSON.parse(input);
      } catch {
        refuse("not-json");
      }
    }
    if (line === null || typeof line !== "object" || Array.isArray(line)) {
      refuse("not-an-object");
    }
    if (line.pond !== 1) {
      refuse("bad-envelope");
    }
    if (has(line, "error")) {
      if (typeof line.error !== "string" || !ERROR_CODE.test(line.error)) {
        refuse("bad-field:error");
      }
      if (typeof line.message !== "string" || line.message.length === 0 || line.message.length > 4096) {
        refuse("bad-field:message");
      }
      if (has(line, "command") && (typeof line.command !== "string" || line.command.length > 4096)) {
        refuse("bad-field:command");
      }
      const result = { ok: true, kind: "error", error: line.error, message: line.message };
      if (has(line, "command")) {
        result.command = line.command;
      }
      return result;
    }
    if (!wholeNumber(line.port, 1, 65535)) {
      refuse("bad-field:port");
    }
    if (typeof line.url !== "string" || !line.url.startsWith(`http://127.0.0.1:${line.port}/`)) {
      refuse("bad-field:url");
    }
    if (typeof line.token !== "string" || !TOKEN.test(line.token)) {
      refuse("bad-field:token");
    }
    if (typeof line.project !== "string"
        || !(/^\//u.test(line.project) || /^[A-Za-z]:[\\/]/u.test(line.project) || line.project.startsWith("\\\\"))) {
      refuse("bad-field:project");
    }
    return { ok: true, kind: "server", url: line.url, port: line.port, token: line.token, project: line.project };
  } catch (error) {
    if (error instanceof Refused) {
      return { ok: false, reason: error.reason };
    }
    throw error;
  }
}

// What the editor sends. Each builder checks its own message, so a bug here never reaches the page.

function built(message) {
  const result = check("host-to-page", message);
  if (!result.ok) {
    throw new Error(`pond: the editor built a message the protocol refuses (${result.reason})`);
  }
  return message;
}

/** @param {"vscode"|"jetbrains"} host */
function hello(host) {
  return built({ pond: 1, type: "hello", protocol: PROTOCOL, host });
}

/** @param {string} view */
function view(view) {
  return built({ pond: 1, type: "view", view: VIEW.test(view) ? view : DEFAULT_VIEW });
}

/**
 * @param {string} kind
 * @param {{background: string, foreground: string, accent: string, border: string, muted: string}} colors
 * @param {string} [font]
 * @param {number} [fontSize]
 */
function theme(kind, colors, font, fontSize) {
  const message = { pond: 1, type: "theme", kind, colors };
  if (isFont(font)) {
    message.font = font;
  }
  if (typeof fontSize === "number" && fontSize >= 6 && fontSize <= 72) {
    message.fontSize = fontSize;
  }
  return built(message);
}

/**
 * The active editor's file and cursor; `file` null or not a project path when the file is outside the project.
 * @param {string|null} file
 * @param {number} line 1-based
 * @param {number} column 1-based
 */
function follow(file, line, column) {
  const clamp = (value, max) => Math.min(Math.max(1, Math.trunc(value) || 1), max);
  const message = { pond: 1, type: "follow" };
  if (file && isProjectPath(file)) {
    message.file = file;
  }
  message.line = clamp(line, MAX_LINE);
  message.column = clamp(column, MAX_COLUMN);
  return built(message);
}

module.exports = {
  DEFAULT_VIEW,
  MAX_MESSAGE,
  PROTOCOL,
  VIEWS,
  check,
  checkServeLine,
  follow,
  hello,
  isProjectPath,
  theme,
  view,
};
