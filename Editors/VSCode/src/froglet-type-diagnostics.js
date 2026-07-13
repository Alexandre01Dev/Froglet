"use strict";

const language = require("./generated-language");
const { inferTypeAt, scanSymbols, tokenize } = require("./froglet-symbols");
const { listElementType, runtimeType } = require("./froglet-types");

const NUMERIC_TYPES = new Set(["Int", "Float", "Number"]);
const NUMERIC_OPERATORS = new Set(["-", "*", "/", "%", "<", "<=", ">", ">="]);

function collectTypeDiagnostics(source, filePath, callables = new Map()) {
  const tokens = tokenize(source).filter((token) => token.kind !== "comment");
  const diagnostics = collectAssignmentDiagnostics(tokens, filePath, source);
  for (let index = 1; index + 1 < tokens.length; index++) {
    const operator = tokens[index];
    if (!NUMERIC_OPERATORS.has(operator.text) && operator.text !== "+") continue;
    const left = tokens[index - 1];
    const right = tokens[index + 1];
    if (isUnary(tokens, index)) continue;

    const symbols = scanSymbols(source, operator.start, callables);
    const leftType = operandType(tokens, index - 1, symbols, source);
    const rightType = operandType(tokens, index + 1, symbols, source);
    if (!leftType || !rightType) continue;
    if (leftType === "Any" || rightType === "Any") {
      const dynamic = leftType === "Any" ? left : right;
      diagnostics.push(issue(
        filePath,
        "FLET-ANY001",
        dynamic.start,
        dynamic.end,
        `Operand '${dynamic.text}' has type Any; operator '${operator.text}' is checked only at runtime.`,
        "warning"
      ));
      continue;
    }

    const valid = operator.text === "+"
      ? bothNumeric(leftType, rightType) || leftType === "String" && rightType === "String"
      : bothNumeric(leftType, rightType);
    if (!valid) {
      diagnostics.push(issue(
        filePath,
        "FLET1224",
        left.start,
        right.end,
        operator.text === "+"
          ? `Operator '+' requires two numbers or two Strings, but found '${leftType}' and '${rightType}'.`
          : `Operator '${operator.text}' requires numeric operands, but found '${leftType}' and '${rightType}'.`,
        "error"
      ));
    }
  }
  for (let index = 0; index + 1 < tokens.length; index++) {
    const operator = tokens[index];
    if (operator.text !== "-" || !isUnary(tokens, index)) continue;

    const operand = tokens[index + 1];
    const symbols = scanSymbols(source, operator.start, callables);
    const operandTypeName = operandType(tokens, index + 1, symbols, source);
    if (!operandTypeName) continue;
    if (operandTypeName === "Any") {
      diagnostics.push(issue(
        filePath,
        "FLET-ANY001",
        operand.start,
        operand.end,
        `Operand '${operand.text}' has type Any; operator '-' is checked only at runtime.`,
        "warning"
      ));
    } else if (!NUMERIC_TYPES.has(operandTypeName)) {
      diagnostics.push(issue(
        filePath,
        "FLET1224",
        operand.start,
        operand.end,
        `Unary '-' requires a numeric operand, but found '${operandTypeName}'.`,
        "error"
      ));
    }
  }
  return diagnostics;
}

function collectAssignmentDiagnostics(tokens, filePath, source) {
  const diagnostics = [];
  const declarationOffsets = constantDeclarationOffsets(tokens);
  for (let index = 0; index < tokens.length; index++) {
    const name = tokens[index];
    if (name.kind !== "identifier" || declarationOffsets.has(name.start)) continue;
    const next = tokens[index + 1];
    const equals = tokens[index + 2];
    const compound = ["+", "-", "*", "/", "%"].includes(next?.text) &&
      equals?.text === "=" && next.end === equals.start;
    const direct = next?.text === "=";
    if (!compound && !direct) continue;

    const symbol = scanSymbols(source, name.start).visibleValues.get(name.text);
    if (symbol?.readOnly) {
      diagnostics.push(issue(
        filePath,
        "FLET1206",
        name.start,
        compound ? equals.end : next.end,
        `Cannot assign to constant '${name.text}'.`,
        "error"
      ));
    } else if (compound) {
      diagnostics.push(issue(
        filePath,
        "FLET1102",
        next.start,
        equals.end,
        `Compound assignment '${next.text}=' is not implemented; use an explicit '=' assignment.`,
        "error"
      ));
    }
  }
  return diagnostics;
}

function constantDeclarationOffsets(tokens) {
  const offsets = new Set();
  for (let index = 0; index < tokens.length; index++) {
    if (tokens[index].text !== "const") continue;
    for (let cursor = index + 1; cursor < tokens.length; cursor++) {
      if ([";", "{", "}"].includes(tokens[cursor].text)) break;
      if (tokens[cursor].text === "=" && tokens[cursor - 1]?.kind === "identifier") {
        offsets.add(tokens[cursor - 1].start);
        break;
      }
    }
  }
  return offsets;
}

function operandType(tokens, index, symbols, source) {
  const token = tokens[index];
  if (token.kind === "number") return token.text.includes(".") ? "Float" : "Int";
  if (token.kind === "string") return "String";
  if (token.text === "true" || token.text === "false") return "Bool";
  if (token.text === "null") return "Null";
  if (token.text === "]" || token.text === ")") return inferTypeAt(source, token.end, symbols);
  if (token.kind === "identifier") {
    if (tokens[index + 1]?.text === "(") {
      return symbols.functions.get(token.text)?.returnType ??
        language.nativeSymbols.find((symbol) => symbol.name === token.text)?.returnType ?? "Any";
    }
    if (tokens[index - 1]?.text === ".") {
      if (tokens[index - 2]?.text === "this") {
        return declaredFieldType(source, token.text) ?? "Any";
      }
      const receiverType = operandType(tokens, index - 2, symbols, source);
      const member = language.typeMembers.find(
        (member) => member.type === runtimeType(receiverType) && member.name === token.text
      );
      return member?.returnType === "T" ? listElementType(receiverType) : member?.returnType ?? "Any";
    }
    return symbols.visibleValues.get(token.text)?.typeName ?? "Any";
  }
  return undefined;
}

function declaredFieldType(source, name) {
  const escaped = name.replace(/[.*+?^${}()|[\]\\]/gu, "\\$&");
  const nameFirst = new RegExp(
    `\\b(?:var|const)\\s+${escaped}\\s*:\\s*([\\p{L}_][\\p{L}\\p{Nd}_]*)`,
    "u"
  ).exec(source);
  if (nameFirst) return nameFirst[1];
  const typeFirst = new RegExp(
    `\\b(?:var|const\\s+)?([\\p{L}_][\\p{L}\\p{Nd}_]*)\\s+${escaped}\\s*=`,
    "u"
  ).exec(source);
  return typeFirst?.[1];
}

function isUnary(tokens, index) {
  if (!['-', '+'].includes(tokens[index].text)) return false;
  const previous = tokens[index - 1]?.text;
  return previous === undefined || ["(", "[", "{", "=", ",", ":", "return", "in"].includes(previous);
}

function bothNumeric(left, right) {
  return NUMERIC_TYPES.has(left) && NUMERIC_TYPES.has(right);
}

function issue(path, code, start, end, message, severity) {
  return { path, code, start, end, message, severity };
}

module.exports = { collectTypeDiagnostics };
