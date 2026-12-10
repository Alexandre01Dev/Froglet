"use strict";

// A reference checker of the pond embed protocol, version 2 (README.md): version 1's rules (the VS Code extension's
// Editors/VSCode/src/pond-protocol.js) with version 2's messages and sizes. reference.test.js runs every case of this
// folder through it, so the cases agree with the README and with each other; a host of version 2 (Kassina, FrogLight's
// LilyFrame host) checks the same way. Plain Node, no dependency.

const v1 = require("../../VSCode/src/pond-protocol.js");

const MAX_FROM_PAGE = 16384;
const MAX_FROM_HOST = 65536;
const MAX_SHOW_FLOW = 2097152;
const HOSTS = ["vscode", "jetbrains", "kassina", "lilyframe"];
const SKINS = ["cards", "wires", "cartes", "schema"];
const ID = /^[A-Za-z0-9_-]{1,64}$/u;
const COLOR = /^#(?:[0-9a-fA-F]{3}|[0-9a-fA-F]{4}|[0-9a-fA-F]{6}|[0-9a-fA-F]{8})$/u;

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
const whole = (value, min, max) => typeof value === "number" && Number.isInteger(value) && value >= min && value <= max;

function checkSkin(message) {
  if (has(message, "skin") && !SKINS.includes(message.skin)) {
    refuse("bad-field:skin");
  }
}

/** Version 2's own types; any other type is version 1's, checked by version 1's rules. */
const FIELDS = {
  "page-to-host": {
    ready(message) {
      const asV1 = { ...message };
      delete asV1.protocols;
      v1Fields("page-to-host", asV1);
      if (has(message, "protocols")) {
        const list = message.protocols;
        if (!Array.isArray(list) || list.length === 0 || list.length > 8 || !list.every((p) => whole(p, 1, 16))
            || !list.includes(1)) {
          refuse("bad-field:protocols");
        }
      }
    },
    "flow-ready"(message) {
      if (!whole(message.nodes, 1, 200)) {
        refuse("bad-field:nodes");
      }
      if (!whole(message.edges, 0, 1800)) {
        refuse("bad-field:edges");
      }
    },
    "flow-select"(message) {
      if (typeof message.node !== "string" || (message.node !== "" && !ID.test(message.node))) {
        refuse("bad-field:node");
      }
    },
    "flow-error"(message) {
      const error = message.error;
      if (typeof error !== "string" || error.length === 0 || error.length > 1024 || /[\u0000-\u001f\u007f]/u.test(error)) {
        refuse("bad-field:error");
      }
    },
  },
  "host-to-page": {
    hello(message) {
      if (message.protocol !== 1 && message.protocol !== 2) {
        refuse("bad-field:protocol");
      }
      if (!HOSTS.includes(message.host)) {
        refuse("bad-field:host");
      }
    },
    "show-flow"(message) {
      const flow = message.flow;
      if (!(typeof flow === "string" || (flow !== null && typeof flow === "object" && !Array.isArray(flow)))) {
        refuse("bad-field:flow");
      }
      checkSkin(message);
      if (has(message, "select") && (typeof message.select !== "string"
          || (message.select !== "" && !ID.test(message.select)))) {
        refuse("bad-field:select");
      }
    },
    theme(message) {
      const asV1 = { ...message };
      delete asV1.skin;
      if (asV1.colors !== null && typeof asV1.colors === "object" && !Array.isArray(asV1.colors)) {
        asV1.colors = { ...asV1.colors };
        const surface = asV1.colors.surface;
        delete asV1.colors.surface;
        v1Fields("host-to-page", asV1);
        if (surface !== undefined && (typeof surface !== "string" || !COLOR.test(surface))) {
          refuse("bad-field:colors");
        }
      } else {
        v1Fields("host-to-page", asV1);
      }
      checkSkin(message);
    },
  },
};

/** Version 1's check of a parsed message's fields (its reasons), for the types version 2 keeps. */
function v1Fields(direction, message) {
  const result = v1.check(direction, message);
  if (!result.ok) {
    refuse(result.reason);
  }
}

/**
 * Checks a message of version 2, its text (the `payload` string) or a value already parsed.
 * @param {"page-to-host"|"host-to-page"} direction
 * @returns {{ok: true, message: object}|{ok: false, reason: string}}
 */
function check(direction, input) {
  try {
    let message = input;
    if (typeof input === "string") {
      const max = direction === "page-to-host" ? MAX_FROM_PAGE : MAX_SHOW_FLOW;
      if (input.length > max) {
        refuse("too-large");
      }
      try {
        message = JSON.parse(input);
      } catch {
        refuse("not-json");
      }
      if (direction === "host-to-page" && input.length > MAX_FROM_HOST
          && !(message !== null && typeof message === "object" && message.type === "show-flow")) {
        refuse("too-large");
      }
    }
    if (message === null || typeof message !== "object" || Array.isArray(message)) {
      refuse("not-an-object");
    }
    if (message.pond !== 1 || typeof message.type !== "string") {
      refuse("bad-envelope");
    }
    const own = FIELDS[direction];
    if (has(own, message.type)) {
      own[message.type](message);
    } else {
      v1Fields(direction, message);
    }
    return { ok: true, message };
  } catch (error) {
    if (error instanceof Refused) {
      return { ok: false, reason: error.reason };
    }
    throw error;
  }
}

module.exports = { check, HOSTS, SKINS };
