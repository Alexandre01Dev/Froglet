"use strict";

const language = require("./generated-language");
const { inferReceiverType, inferTypeAt, scanSymbols, tokenize } = require("./froglet-symbols");
const {
  genericTypeMembers,
  instantiateListMember,
  instantiateGenericMember,
  isIntegerType,
  isListType,
  isMapType,
  isNumericAssignable,
  isOptionalType,
  isTypeAssignable,
  listElementType,
  mapKeyType,
  mapValueType,
  optionalTypeIssue,
  parseTypeReference,
  runtimeType
} = require("./froglet-types");

const COLLECTION_TYPES = new Set(["List", "Map"]);
const MUTATING_MEMBERS = new Set(["add", "removeAt", "clear", "set", "remove"]);

function collectCollectionDiagnostics(source, filePath, options = {}) {
  const tokens = tokenize(source).filter((token) => token.kind !== "comment");
  const diagnostics = [];
  const callables = options.callables ?? new Map();
  const getMember = options.getMember ?? ((type, name) =>
    language.typeMembers.find((member) => member.type === type && member.name === name));

  collectGenericTypeDiagnostics(filePath, tokens, diagnostics, source, callables);
  collectGenericListConstructionDiagnostics(source, filePath, tokens, diagnostics, callables);
  collectLoopControlDiagnostics(filePath, tokens, diagnostics);

  for (let index = 0; index < tokens.length; index++) {
    const token = tokens[index];
    if (token.text === "for" && tokens[index + 1]?.text === "(") {
      collectForDiagnostics(source, filePath, tokens, index, diagnostics, callables, getMember);
    }
    if ((token.text === "[" && isExpressionStart(tokens[index - 1]?.text)) ||
        (token.text === "{" && isExpressionStart(tokens[index - 1]?.text))) {
      const symbols = scanSymbols(source, token.end, callables);
      if (symbols.realTimeContext) {
        diagnostics.push(diagnostic(
          filePath,
          "FLET5004",
          token.start,
          token.end,
          `${token.text === "[" ? "List" : "Map"} literals allocate and are not allowed in a real-time callback.`
        ));
      }
      continue;
    }
    if (token.text === "." && tokens[index + 1]?.kind === "identifier" && tokens[index + 2]?.text === "(") {
      collectMemberCallDiagnostics(
        source,
        filePath,
        tokens,
        index + 1,
        diagnostics,
        callables,
        getMember
      );
      continue;
    }
    if (token.text === "[" && !isExpressionStart(tokens[index - 1]?.text)) {
      collectIndexDiagnostics(source, filePath, tokens, index, diagnostics, callables);
    }
  }
  return deduplicate(diagnostics);
}

function collectLoopControlDiagnostics(filePath, tokens, diagnostics) {
  const loopBodies = [];
  for (let index = 0; index < tokens.length; index++) {
    if (!["while", "for"].includes(tokens[index].text) || tokens[index + 1]?.text !== "(") {
      continue;
    }
    const closeParenthesis = matchingClose(tokens, index + 1, "(", ")");
    const bodyOpen = closeParenthesis >= 0 && tokens[closeParenthesis + 1]?.text === "{"
      ? closeParenthesis + 1
      : -1;
    const bodyClose = bodyOpen >= 0 ? matchingClose(tokens, bodyOpen, "{", "}") : -1;
    if (bodyClose >= 0) {
      loopBodies.push({ start: tokens[bodyOpen].end, end: tokens[bodyClose].start });
    }
  }
  for (const token of tokens) {
    if (token.text !== "break" && token.text !== "continue") {
      continue;
    }
    const insideLoop = loopBodies.some((body) => body.start <= token.start && token.end <= body.end);
    if (!insideLoop) {
      const isBreak = token.text === "break";
      diagnostics.push(diagnostic(
        filePath,
        isBreak ? "FLET1222" : "FLET1223",
        token.start,
        token.end,
        `A ${token.text} statement can only be used inside a loop.`
      ));
    }
  }
}

function collectGenericTypeDiagnostics(filePath, tokens, diagnostics, source, callables) {
  for (let index = 0; index + 2 < tokens.length; index++) {
    const base = tokens[index];
    if (base.kind !== "identifier" || tokens[index + 1].text !== "<" || !isTypeReferenceContext(tokens, index)) {
      continue;
    }
    const close = matchingAngleClose(tokens, index + 1);
    if (close < 0) continue;
    const argumentsList = genericArgumentRanges(tokens, index + 2, close);
    const parsed = parseTypeReference(tokens, index);
    if (!parsed || !validGenericType(parsed.name)) {
      diagnostics.push(diagnostic(
        filePath,
        "FLET1225",
        base.start,
        tokens[close].end,
        `Type '${base.text}' does not accept ${argumentsList.length} type argument(s).`
      ));
    }
  }
}

function validGenericType(typeName) {
  if (!typeName.includes("<")) return true;
  const base = typeName.replace(/\?$/u, "").split("<", 1)[0];
  const open = typeName.indexOf("<");
  if (open < 0 || !typeName.endsWith(">") || !["List", "Map", "Optional"].includes(base)) return false;
  const inner = typeName.slice(open + 1, -1);
  const args = [];
  let depth = 0;
  let start = 0;
  for (let index = 0; index < inner.length; index++) {
    if (inner[index] === "<") depth++;
    else if (inner[index] === ">") depth--;
    else if (inner[index] === "," && depth === 0) {
      args.push(inner.slice(start, index).trim());
      start = index + 1;
    }
  }
  if (inner.trim()) args.push(inner.slice(start).trim());
  const expected = base === "List" || base === "Optional" ? 1 : 2;
  if (args.length !== expected || args.some((arg) => !validGenericType(arg))) return false;
  return base !== "Optional" || optionalTypeIssue(typeName) === undefined;
}

function isTypeReferenceContext(tokens, baseIndex) {
  const previous = tokens[baseIndex - 1]?.text;
  if (previous === ":" || previous === "var" || previous === "const") return true;
  const close = matchingAngleClose(tokens, baseIndex + 1);
  return close >= 0 && (
    tokens[close + 1]?.kind === "identifier" && ["=", ";", undefined].includes(tokens[close + 2]?.text) ||
    tokens[close + 1]?.text === "("
  );
}

function collectGenericListConstructionDiagnostics(source, filePath, tokens, diagnostics, callables) {
  for (let index = 0; index < tokens.length; index++) {
    const type = parseTypeReference(tokens, index);
    if (!type || type.nextIndex <= index || tokens[type.nextIndex]?.text !== "(") continue;
    const close = matchingClose(tokens, type.nextIndex, "(", ")");
    if (close < 0) continue;
    const base = type.name.replace(/\?$/u, "").split("<", 1)[0];
    if (["List", "Map", "Optional"].includes(base) && !type.name.includes("<")) {
      diagnostics.push(diagnostic(filePath, "FLET1225", tokens[index].start, tokens[close].end,
        `${base} construction requires its generic type arguments.`));
    } else if (isListType(type.name) || isMapType(type.name) || isOptionalType(type.name)) {
      const optional = isOptionalType(type.name);
      const argumentCount = close - type.nextIndex - 1;
      if ((!optional && close !== type.nextIndex + 1) || (optional && argumentCount > 1)) {
        diagnostics.push(diagnostic(filePath, "FLET1205", tokens[index].start, tokens[close].end,
          `${type.name}() accepts only its documented constructor arguments.`));
      }
      if (!optional && scanSymbols(source, tokens[index].start, callables).realTimeContext) {
        diagnostics.push(diagnostic(filePath, "FLET5004", tokens[index].start, tokens[close].end,
          `${base}<...>() allocates and is not allowed in a real-time callback.`));
      }
    }
    index = close;
  }
  for (let index = 0; index < tokens.length; index++) {
    const type = parseTypeReference(tokens, index);
    if (!type || type.nextIndex <= index || !type.name.includes("<")) continue;
    let nameIndex = type.nextIndex;
    if (tokens[nameIndex]?.kind !== "identifier" || tokens[nameIndex + 1]?.text !== "=") {
      continue;
    }
    const valueStart = nameIndex + 2;
    const valueEnd = statementExpressionEnd(tokens, valueStart);
    if (valueEnd <= valueStart) continue;
    const actual = inferTypeAt(source, tokens[valueEnd - 1].end, scanSymbols(source, tokens[index].start, callables));
    if (actual === "Any" || isTypeAssignable(actual, type.name)) continue;
    const code = type.name.startsWith("List<") ? "FLET1226" : "FLET1216";
    diagnostics.push(diagnostic(filePath, code, tokens[index].start, tokens[valueEnd - 1].end,
      `Value of type '${actual}' is not assignable to '${type.name}'.`));
    index = type.nextIndex;
  }
}

function matchingAngleClose(tokens, openIndex) {
  let depth = 0;
  for (let index = openIndex; index < tokens.length; index++) {
    if (tokens[index].text === "<") depth++;
    else if (tokens[index].text === ">" && --depth === 0) return index;
  }
  return -1;
}

function genericArgumentRanges(tokens, start, end) {
  const result = [];
  let depth = 0;
  let rangeStart = start;
  for (let index = start; index < end; index++) {
    if (tokens[index].text === "<") depth++;
    else if (tokens[index].text === ">") depth--;
    else if (tokens[index].text === "," && depth === 0) {
      result.push({ start: rangeStart, end: index });
      rangeStart = index + 1;
    }
  }
  result.push({ start: rangeStart, end });
  return result;
}

function collectForDiagnostics(source, filePath, tokens, forIndex, diagnostics, callables, getMember) {
  if (tokens[forIndex + 2]?.kind !== "identifier" || tokens[forIndex + 3]?.text !== "in") {
    return;
  }
  const closeParenthesis = matchingClose(tokens, forIndex + 1, "(", ")");
  if (closeParenthesis < 0 || closeParenthesis <= forIndex + 4) {
    return;
  }
  const rangeOperator = findTopLevel(tokens, forIndex + 4, closeParenthesis, "..");
  if (rangeOperator >= 0) {
    collectRangeDiagnostics(source, filePath, tokens, forIndex, closeParenthesis, rangeOperator, diagnostics, callables);
    return;
  }
  const expressionEnd = tokens[closeParenthesis - 1];
  const symbols = scanSymbols(source, expressionEnd.end, callables);
  const collectionType = inferTypeAt(source, expressionEnd.end, symbols);
  const runtimeCollectionType = runtimeType(collectionType);
  if (collectionType !== "Any" && !COLLECTION_TYPES.has(runtimeCollectionType)) {
    diagnostics.push(diagnostic(
      filePath,
      "FLET1219",
      tokens[forIndex + 4].start,
      expressionEnd.end,
      `Cannot iterate over '${collectionType}'. A for-in collection must be a List or Map.`
    ));
    return;
  }

  const collectionToken = closeParenthesis === forIndex + 5 && tokens[forIndex + 4]?.kind === "identifier"
    ? tokens[forIndex + 4]
    : undefined;
  const bodyOpen = tokens[closeParenthesis + 1]?.text === "{" ? closeParenthesis + 1 : -1;
  const bodyClose = bodyOpen >= 0 ? matchingClose(tokens, bodyOpen, "{", "}") : -1;
  if (!collectionToken || bodyClose < 0) {
    return;
  }
  for (let index = bodyOpen + 1; index < bodyClose; index++) {
    if (tokens[index].text !== collectionToken.text) {
      continue;
    }
    if (tokens[index + 1]?.text === "." && MUTATING_MEMBERS.has(tokens[index + 2]?.text) &&
        tokens[index + 3]?.text === "(") {
      const member = getMember(runtimeCollectionType, tokens[index + 2].text);
      if (!member || member.kind === "method") {
        diagnostics.push(diagnostic(
          filePath,
          "FLET2504",
          tokens[index + 2].start,
          tokens[index + 2].end,
          `Mutating '${collectionToken.text}' while iterating it can fail at runtime.`,
          "warning"
        ));
      }
    }
    if (tokens[index + 1]?.text === "[") {
      const closeBracket = matchingClose(tokens, index + 1, "[", "]");
      if (closeBracket >= 0 && tokens[closeBracket + 1]?.text === "=") {
        diagnostics.push(diagnostic(
          filePath,
          "FLET2504",
          tokens[index].start,
          tokens[closeBracket].end,
          `Mutating '${collectionToken.text}' while iterating it can fail at runtime.`,
          "warning"
        ));
      }
    }
  }
}

function collectRangeDiagnostics(
  source,
  filePath,
  tokens,
  forIndex,
  closeParenthesis,
  rangeOperator,
  diagnostics,
  callables
) {
  const stepKeyword = findContextualStep(tokens, rangeOperator + 1, closeParenthesis);
  const parts = [
    { role: "start", start: forIndex + 4, end: rangeOperator },
    { role: "end", start: rangeOperator + 1, end: stepKeyword >= 0 ? stepKeyword : closeParenthesis }
  ];
  if (stepKeyword >= 0) {
    parts.push({ role: "step", start: stepKeyword + 1, end: closeParenthesis });
  }
  for (const part of parts) {
    if (part.start >= part.end) {
      continue;
    }
    const endToken = tokens[part.end - 1];
    const symbols = scanSymbols(source, endToken.end, callables);
    const typeName = inferTypeAt(source, endToken.end, symbols);
    if (typeName !== "Any" && !isIntegerType(typeName)) {
      diagnostics.push(diagnostic(
        filePath,
        "FLET1220",
        tokens[part.start].start,
        endToken.end,
        `A range ${part.role} must be an integer, but this expression is '${typeName}'.`
      ));
    }
  }
  if (stepKeyword >= 0 && stepKeyword + 2 === closeParenthesis && tokens[stepKeyword + 1]?.text === "0") {
    diagnostics.push(diagnostic(
      filePath,
      "FLET1221",
      tokens[stepKeyword + 1].start,
      tokens[stepKeyword + 1].end,
      "A range step cannot be zero."
    ));
  }
}

function collectMemberCallDiagnostics(source, filePath, tokens, memberIndex, diagnostics, callables, getMember) {
  const memberToken = tokens[memberIndex];
  const symbols = scanSymbols(source, memberToken.end, callables);
  const receiverType = inferReceiverType(source, memberToken.start, symbols);
  const runtimeReceiverType = runtimeType(receiverType);
  if (!COLLECTION_TYPES.has(runtimeReceiverType) && runtimeReceiverType !== "Optional") {
    return;
  }
  const canonical = genericTypeMembers(receiverType).find((entry) => entry.name === memberToken.text) ??
    (isListType(receiverType)
      ? language.typeMembers.find((entry) => entry.type === "List" && entry.name === memberToken.text)
      : undefined);
  const rawMember = canonical ?? getMember(runtimeReceiverType, memberToken.text);
  const member = rawMember && instantiateGenericMember(rawMember, receiverType);
  if (!member) {
    return;
  }
  if (symbols.realTimeContext && member.realTimeSafe === false) {
    diagnostics.push(diagnostic(
      filePath,
      "FLET5004",
      memberToken.start,
      memberToken.end,
      `Member '${receiverType}.${memberToken.text}' is not allowed in a real-time callback.`
    ));
  }

  const openParenthesis = memberIndex + 1;
  const closeParenthesis = matchingClose(tokens, openParenthesis, "(", ")");
  if (closeParenthesis < 0) {
    return;
  }
  const argumentsList = expressionRanges(tokens, openParenthesis + 1, closeParenthesis);
  for (let index = 0; index < Math.min(argumentsList.length, member.parameters?.length ?? 0); index++) {
    const range = argumentsList[index];
    if (range.start >= range.end) {
      continue;
    }
    const argumentEnd = tokens[range.end - 1];
    const argumentType = inferTypeAt(source, argumentEnd.end, symbols);
    const parameter = member.parameters[index];
    const parameterType = parameter.type ?? parameter.typeName ?? "Any";
    if (!isAssignable(argumentType, parameterType)) {
      diagnostics.push(diagnostic(
        filePath,
        isListType(receiverType) && memberToken.text === "add" ? "FLET1226" : "FLET1216",
        tokens[range.start].start,
        argumentEnd.end,
        isListType(receiverType) && memberToken.text === "add"
          ? `List element expects '${parameterType}', but this argument is '${argumentType}'.`
          : `Member parameter '${parameter.name}' expects '${parameterType}', but this argument is '${argumentType}'.`
      ));
    }
  }
}

function collectIndexDiagnostics(source, filePath, tokens, openIndex, diagnostics, callables) {
  const open = tokens[openIndex];
  const symbols = scanSymbols(source, open.start, callables);
  const receiverType = inferTypeAt(source, open.start, symbols);
  const runtimeReceiverType = runtimeType(receiverType);
  const closeIndex = matchingClose(tokens, openIndex, "[", "]");
  if (receiverType !== "Any" && !COLLECTION_TYPES.has(runtimeReceiverType)) {
    diagnostics.push(diagnostic(
      filePath,
      "FLET2503",
      open.start,
      closeIndex >= 0 ? tokens[closeIndex].end : open.end,
      `Type '${receiverType}' does not support indexing.`,
      "warning"
    ));
    return;
  }
  if (isListType(receiverType) && closeIndex >= 0) {
    const colons = topLevelTokenIndexes(tokens, openIndex + 1, closeIndex, ":");
    if (colons.length > 0) {
      collectSliceDiagnostics(source, filePath, tokens, openIndex, closeIndex, colons, diagnostics, symbols);
      return;
    }
    collectListIndexTypeDiagnostic(
      source, filePath, tokens, openIndex + 1, closeIndex, diagnostics, symbols, "List index"
    );
    if (tokens[closeIndex + 1]?.text === "=" && listElementType(receiverType) !== "Any") {
      const valueEnd = statementExpressionEnd(tokens, closeIndex + 2);
      if (valueEnd > closeIndex + 2) {
        const valueType = inferTypeAt(source, tokens[valueEnd - 1].end, symbols);
        const elementType = listElementType(receiverType);
        if (!isAssignable(valueType, elementType)) {
          diagnostics.push(diagnostic(
            filePath,
            "FLET1226",
            tokens[closeIndex + 2].start,
            tokens[valueEnd - 1].end,
            `List element expects '${elementType}', but this value is '${valueType}'.`
          ));
        }
      }
    }
  }
  if (isMapType(receiverType) && closeIndex >= 0) {
    const keyType = mapKeyType(receiverType);
    if (keyType !== "Any") {
      const keyEnd = closeIndex;
      const keyStart = openIndex + 1;
      if (keyStart < keyEnd) {
        const actual = inferTypeAt(source, tokens[keyEnd - 1].end, symbols);
        if (!isAssignable(actual, keyType)) {
          diagnostics.push(diagnostic(filePath, "FLET1216", tokens[keyStart].start, tokens[keyEnd - 1].end,
            `Map key expects '${keyType}', but this key is '${actual}'.`));
        }
      }
    }
    if (tokens[closeIndex + 1]?.text === "=" && mapValueType(receiverType) !== "Any") {
      const valueEnd = statementExpressionEnd(tokens, closeIndex + 2);
      if (valueEnd > closeIndex + 2) {
        const valueType = inferTypeAt(source, tokens[valueEnd - 1].end, symbols);
        const expected = mapValueType(receiverType);
        if (!isAssignable(valueType, expected)) {
          diagnostics.push(diagnostic(filePath, "FLET1216", tokens[closeIndex + 2].start,
            tokens[valueEnd - 1].end, `Map value expects '${expected}', but this value is '${valueType}'.`));
        }
      }
    }
  }
  if (runtimeReceiverType === "Map" && closeIndex >= 0 && tokens[closeIndex + 1]?.text === "=" &&
      symbols.realTimeContext) {
    diagnostics.push(diagnostic(
      filePath,
      "FLET5004",
      open.start,
      tokens[closeIndex].end,
      "Map indexed assignment may allocate and is not allowed in a real-time callback."
    ));
  }
}

function expressionRanges(tokens, start, end) {
  if (start >= end) {
    return [];
  }
  const result = [];
  const stack = [];
  let rangeStart = start;
  for (let index = start; index < end; index++) {
    if (["(", "[", "{"].includes(tokens[index].text)) {
      stack.push(tokens[index].text);
    } else if ([")", "]", "}"].includes(tokens[index].text)) {
      stack.pop();
    } else if (tokens[index].text === "," && stack.length === 0) {
      result.push({ start: rangeStart, end: index });
      rangeStart = index + 1;
    }
  }
  result.push({ start: rangeStart, end });
  return result;
}

function collectSliceDiagnostics(
  source,
  filePath,
  tokens,
  openIndex,
  closeIndex,
  colons,
  diagnostics,
  symbols
) {
  const boundaries = [openIndex, ...colons, closeIndex];
  for (let index = 0; index + 1 < boundaries.length; index++) {
    collectListIndexTypeDiagnostic(
      source,
      filePath,
      tokens,
      boundaries[index] + 1,
      boundaries[index + 1],
      diagnostics,
      symbols,
      "List slice bound"
    );
  }
  if (colons.length > 1) {
    const step = tokens.slice(colons[1] + 1, closeIndex).filter((token) => !["(", ")", "+", "-"].includes(token.text));
    if (step.length === 1 && step[0].kind === "number" && /^0(?:\.0+)?$/u.test(step[0].text)) {
      diagnostics.push(diagnostic(
        filePath,
        "FLET2506",
        step[0].start,
        step[0].end,
        "A List slice step cannot be zero."
      ));
    }
  }
  if (symbols.realTimeContext) {
    diagnostics.push(diagnostic(
      filePath,
      "FLET5004",
      tokens[openIndex].start,
      tokens[closeIndex].end,
      "List slicing allocates and is not allowed in a real-time callback."
    ));
  }
}

function collectListIndexTypeDiagnostic(
  source,
  filePath,
  tokens,
  start,
  end,
  diagnostics,
  symbols,
  role
) {
  if (start >= end) return;
  const typeName = inferTypeAt(source, tokens[end - 1].end, symbols);
  if (typeName === "Any" || isIntegerType(typeName)) return;
  diagnostics.push(diagnostic(
    filePath,
    "FLET1227",
    tokens[start].start,
    tokens[end - 1].end,
    `${role} expects an integer, but this expression is '${typeName}'.`
  ));
}

function topLevelTokenIndexes(tokens, start, end, text) {
  const result = [];
  const stack = [];
  for (let index = start; index < end; index++) {
    if (["(", "[", "{"].includes(tokens[index].text)) stack.push(tokens[index].text);
    else if ([")", "]", "}"].includes(tokens[index].text)) stack.pop();
    else if (tokens[index].text === text && stack.length === 0) result.push(index);
  }
  return result;
}

function statementExpressionEnd(tokens, start) {
  const stack = [];
  let index = start;
  for (; index < tokens.length; index++) {
    if (["(", "[", "{"].includes(tokens[index].text)) stack.push(tokens[index].text);
    else if ([")", "]", "}"].includes(tokens[index].text)) {
      if (stack.length === 0) break;
      stack.pop();
    } else if (tokens[index].text === ";" && stack.length === 0) break;
  }
  return index;
}

function findTopLevel(tokens, start, end, text) {
  const stack = [];
  for (let index = start; index < end; index++) {
    if (["(", "[", "{"].includes(tokens[index].text)) {
      stack.push(tokens[index].text);
    } else if ([")", "]", "}"].includes(tokens[index].text)) {
      stack.pop();
    } else if (tokens[index].text === text && stack.length === 0) {
      return index;
    }
  }
  return -1;
}

function findContextualStep(tokens, start, end) {
  let candidate = -1;
  const stack = [];
  for (let index = start; index < end; index++) {
    if (["(", "[", "{"].includes(tokens[index].text)) {
      stack.push(tokens[index].text);
    } else if ([")", "]", "}"].includes(tokens[index].text)) {
      stack.pop();
    } else if (tokens[index].text === "step" && stack.length === 0 && index > start && index + 1 < end &&
        isExpressionEndingToken(tokens[index - 1])) {
      candidate = index;
    }
  }
  return candidate;
}

function isExpressionEndingToken(token) {
  return token && ![
    "+", "-", "*", "/", "%", "==", "!=", "<", "<=", ">", ">=", "&&", "||",
    "=", ".", "..", "(", "[", "{", ",", ":"
  ].includes(token.text);
}

function matchingClose(tokens, openIndex, open, close) {
  let depth = 0;
  for (let index = openIndex; index < tokens.length; index++) {
    if (tokens[index].text === open) {
      depth++;
    } else if (tokens[index].text === close && --depth === 0) {
      return index;
    }
  }
  return -1;
}

function isAssignable(sourceType, targetType) {
  return require("./froglet-types").isTypeAssignable(sourceType, targetType);
}

function isExpressionStart(previous) {
  return previous === undefined || ["=", "(", "[", "{", ",", ":", ";", "return", "in"].includes(previous);
}

function diagnostic(filePath, code, start, end, message, severity = "error") {
  return { path: filePath, code, start, end, message, severity };
}

function deduplicate(diagnostics) {
  const seen = new Set();
  return diagnostics.filter((entry) => {
    const key = `${entry.code}:${entry.start}:${entry.end}`;
    if (seen.has(key)) {
      return false;
    }
    seen.add(key);
    return true;
  });
}

module.exports = { collectCollectionDiagnostics };
