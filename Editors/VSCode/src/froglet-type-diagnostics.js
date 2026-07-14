"use strict";

const language = require("./generated-language");
const { inferTypeAt, scanSymbols, tokenize } = require("./froglet-symbols");
const {
  isNumericType,
  isUnsignedIntegerType,
  listElementType,
  numericLiteralFits,
  numericRangeDescription,
  runtimeType
} = require("./froglet-types");

const NUMERIC_OPERATORS = new Set(["-", "*", "/", "%", "<", "<=", ">", ">="]);

function collectTypeDiagnostics(source, filePath, callables = new Map()) {
  const tokens = tokenize(source).filter((token) => token.kind !== "comment");
  const diagnostics = collectAssignmentDiagnostics(tokens, filePath, source);
  diagnostics.push(...collectNumericLiteralRangeDiagnostics(tokens, filePath));
  diagnostics.push(...collectReferenceDiagnostics(tokens, filePath, source, callables));
  for (let index = 1; index + 1 < tokens.length; index++) {
    const operator = tokens[index];
    if (!NUMERIC_OPERATORS.has(operator.text) && operator.text !== "+") continue;
    if (["<", ">"].includes(operator.text) && isListTypeAngle(tokens, index)) continue;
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
    } else if (isUnsignedIntegerType(operandTypeName)) {
      diagnostics.push(issue(
        filePath,
        "FLET1224",
        operand.start,
        operand.end,
        `Unary '-' cannot be applied to unsigned type '${operandTypeName}'.`,
        "error"
      ));
    } else if (!isNumericType(operandTypeName)) {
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

function collectNumericLiteralRangeDiagnostics(tokens, filePath) {
  const diagnostics = [];
  for (let equalsIndex = 1; equalsIndex + 1 < tokens.length; equalsIndex++) {
    if (tokens[equalsIndex].text !== "=") continue;
    const targetType = declarationTypeBeforeEquals(tokens, equalsIndex);
    if (!targetType || !isNumericType(targetType)) continue;
    let literalIndex = equalsIndex + 1;
    let sign = "";
    if (["+", "-"].includes(tokens[literalIndex]?.text)) sign = tokens[literalIndex++].text;
    if (tokens[literalIndex]?.kind !== "number") continue;
    if (tokens[literalIndex + 1] && ![";", "}", ","].includes(tokens[literalIndex + 1].text)) continue;
    const literal = sign + tokens[literalIndex].text;
    if (numericLiteralFits(literal, targetType)) continue;
    diagnostics.push(issue(
      filePath,
      "FLET1234",
      sign ? tokens[literalIndex - 1].start : tokens[literalIndex].start,
      tokens[literalIndex].end,
      `Numeric literal '${literal}' is outside the range of type '${targetType}' (` +
        `${numericRangeDescription(targetType)}).`,
      "error"
    ));
  }
  return diagnostics;
}

function declarationTypeBeforeEquals(tokens, equalsIndex) {
  if (tokens[equalsIndex - 2]?.text === ":") return tokens[equalsIndex - 1]?.text;
  if (tokens[equalsIndex - 1]?.kind === "identifier" && tokens[equalsIndex - 2]?.kind === "identifier") {
    return tokens[equalsIndex - 2].text;
  }
  return undefined;
}

function collectAssignmentDiagnostics(tokens, filePath, source) {
  const diagnostics = [];
  const declarationOffsets = constantDeclarationOffsets(tokens);
  for (let index = 1; index < tokens.length; index++) {
    const next = tokens[index];
    const name = tokens[index - 1];
    const compound = ["+=", "-=", "*=", "/=", "%="].includes(next?.text);
    const direct = next?.text === "=";
    if (!compound && !direct) continue;

    if (name.kind !== "identifier" || declarationOffsets.has(name.start)) continue;

    const symbol = scanSymbols(source, name.start).visibleValues.get(name.text);
    if (symbol?.readOnly) {
      diagnostics.push(issue(
        filePath,
        "FLET1206",
        name.start,
        next.end,
        `Cannot assign to constant '${name.text}'.`,
        "error"
      ));
    }
  }
  return diagnostics;
}

function collectReferenceDiagnostics(tokens, filePath, source, callables) {
  const diagnostics = [];
  for (let index = 0; index < tokens.length; index++) {
    if (tokens[index].text !== "ref") continue;
    let cursor = index + 1;
    const modifier = ["var", "const"].includes(tokens[cursor]?.text) ? tokens[cursor++].text : undefined;
    const name = tokens[cursor];
    if (name?.kind !== "identifier") continue;
    while (cursor < tokens.length && !["=", ",", ")", ";", "{"].includes(tokens[cursor].text)) cursor++;
    if (tokens[cursor]?.text !== "=") continue;
    if (modifier === "const") {
      diagnostics.push(issue(filePath, "FLET1228", tokens[index].start, name.end,
        "A ref alias cannot be const.", "error"));
    }
    if (!insideCallable(tokens, index)) {
      diagnostics.push(issue(filePath, "FLET1228", tokens[index].start, name.end,
        "A ref alias is allowed only inside a function, constructor, or event.", "error"));
    }
    const targetIndex = cursor + 1;
    if (!isWritableReferenceTarget(tokens, targetIndex, source)) {
      const target = tokens[targetIndex] ?? name;
      diagnostics.push(issue(filePath, "FLET1231", target.start, target.end,
        "A ref alias requires a mutable variable, mutable field, or writable native property.", "error"));
    }
  }

  const eventPattern = /\bon\s+[\p{L}_][\p{L}\p{Nd}_.]*\s*\([^)]*\bref\b/gu;
  for (const match of source.matchAll(eventPattern)) {
    const start = match.index + match[0].lastIndexOf("ref");
    diagnostics.push(issue(filePath, "FLET1229", start, start + 3,
      "Event parameters cannot be ref.", "error"));
  }
  diagnostics.push(...collectRefCallDiagnostics(tokens, filePath, source, callables));
  return diagnostics;
}

function collectRefCallDiagnostics(tokens, filePath, source, callables) {
  const diagnostics = [];
  const symbols = scanSymbols(source, source.length, callables);
  for (let index = 0; index + 1 < tokens.length; index++) {
    const name = tokens[index];
    const callable = symbols.functions.get(name.text);
    if (name.kind !== "identifier" || !callable || tokens[index + 1].text !== "(" ||
        tokens[index - 1]?.text === "fun") continue;
    const argumentsList = splitArguments(tokens, index + 1);
    for (let parameterIndex = 0; parameterIndex < Math.min(
      callable.parameters?.length ?? 0, argumentsList.length
    ); parameterIndex++) {
      const parameter = callable.parameters[parameterIndex];
      const argument = argumentsList[parameterIndex];
      const actualRef = tokens[argument.start]?.text === "ref";
      const expectedRef = parameter.reference ?? parameter.isReference ?? false;
      if (actualRef !== expectedRef) {
        const token = tokens[argument.start];
        diagnostics.push(issue(filePath, "FLET1233", token.start, token.end,
          expectedRef ? "This argument requires the ref modifier." :
            "This argument does not accept the ref modifier.", "error"));
      }
      if (actualRef && expectedRef) {
        const target = tokens[argument.start + 1];
        const actualType = target?.kind === "identifier"
          ? scanSymbols(source, name.start, callables).visibleValues.get(target.text)?.typeName
          : undefined;
        const expectedType = parameter.typeName ?? parameter.type ?? "Any";
        if (actualType && expectedType !== "Any" && actualType !== expectedType) {
          diagnostics.push(issue(filePath, "FLET1230", target.start, target.end,
            `Ref argument type '${actualType}' must exactly match '${expectedType}'.`, "error"));
        }
      }
    }
  }
  return diagnostics;
}

function splitArguments(tokens, openIndex) {
  const result = [];
  let start = openIndex + 1;
  const stack = [];
  for (let index = start; index < tokens.length; index++) {
    const text = tokens[index].text;
    if (["(", "[", "{"].includes(text)) stack.push(text);
    else if ([")", "]", "}"].includes(text)) {
      if (text === ")" && stack.length === 0) {
        if (start < index) result.push({ start, end: index });
        break;
      }
      stack.pop();
    } else if (text === "," && stack.length === 0) {
      result.push({ start, end: index });
      start = index + 1;
    }
  }
  return result;
}

function insideCallable(tokens, tokenIndex) {
  const scopes = [false];
  let pending;
  for (let index = 0; index < tokenIndex; index++) {
    if (["fun", "on", "init"].includes(tokens[index].text)) pending = true;
    if (tokens[index].text === "{") {
      scopes.push(pending ?? scopes.at(-1));
      pending = undefined;
    } else if (tokens[index].text === "}" && scopes.length > 1) scopes.pop();
  }
  return scopes.at(-1);
}

function isWritableReferenceTarget(tokens, index, source) {
  const target = tokens[index];
  if (target?.kind !== "identifier") return false;
  const symbols = scanSymbols(source, target.start);
  if (tokens[index + 1]?.text === "[") {
    const receiverType = runtimeType(symbols.visibleValues.get(target.text)?.typeName);
    return ["List", "Map"].includes(receiverType) && !indexContainsSlice(tokens, index + 1);
  }
  if (tokens[index + 1]?.text !== ".") {
    const symbol = symbols.visibleValues.get(target.text);
    return Boolean(symbol && !symbol.readOnly);
  }
  const member = tokens[index + 2];
  if (member?.kind !== "identifier") return false;
  if (target.text === "this") {
    const enclosingClass = enclosingClassName(source, target.start);
    return Boolean(enclosingClass && isMutableClassField(source, enclosingClass, member.text));
  }
  const receiverType = symbols.visibleValues.get(target.text)?.typeName;
  return isMutableClassField(source, receiverType, member.text) || language.typeMembers.some((candidate) =>
    candidate.type === runtimeType(receiverType) && candidate.name === member.text && candidate.isWritable);
}

function indexContainsSlice(tokens, openIndex) {
  let depth = 0;
  for (let index = openIndex; index < tokens.length; index++) {
    if (tokens[index].text === "[") depth++;
    else if (tokens[index].text === "]" && --depth === 0) return false;
    else if (depth === 1 && tokens[index].text === ":") return true;
  }
  return true;
}

function isMutableClassField(source, className, fieldName) {
  if (!className) return false;
  const escapedClass = runtimeType(className).replace(/[.*+?^${}()|[\]\\]/gu, "\\$&");
  const escapedField = fieldName.replace(/[.*+?^${}()|[\]\\]/gu, "\\$&");
  return new RegExp(
    `\\bclass\\s+${escapedClass}\\s*\\{[\\s\\S]*?(?:\\bvar\\s+` +
      `(?:(?:[\\p{L}_][\\p{L}\\p{Nd}_]*(?:<[^;={}]+>)?)\\s+)?${escapedField}\\b|` +
      `\\b[\\p{L}_][\\p{L}\\p{Nd}_]*(?:<[^;={}]+>)?\\s+${escapedField}\\s*=)`,
    "u"
  ).test(source);
}

function enclosingClassName(source, offset) {
  let result;
  for (const match of source.slice(0, offset).matchAll(
    /\bclass\s+([\p{L}_][\p{L}\p{Nd}_]*)\s*\{/gu
  )) result = match[1];
  return result;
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

function isListTypeAngle(tokens, index) {
  let openIndex = index;
  if (tokens[index].text === ">") {
    let depth = 0;
    openIndex = -1;
    for (let cursor = index; cursor >= 0; cursor--) {
      if (tokens[cursor].text === ">") depth++;
      else if (tokens[cursor].text === "<" && --depth === 0) {
        openIndex = cursor;
        break;
      }
    }
  }
  return openIndex > 0 && tokens[openIndex].text === "<" && tokens[openIndex - 1].text === "List";
}

function bothNumeric(left, right) {
  return isNumericType(left) && isNumericType(right);
}

function issue(path, code, start, end, message, severity) {
  return { path, code, start, end, message, severity };
}

module.exports = { collectTypeDiagnostics };
