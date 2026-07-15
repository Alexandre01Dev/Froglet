"use strict";

const language = require("./generated-language");
const { inferTypeAt, scanSymbols, tokenize } = require("./froglet-symbols");
const {
  isNumericType,
  isUnsignedIntegerType,
  listElementType,
  numericLiteralFits,
  numericRangeDescription,
  parseTypeReference,
  runtimeType
} = require("./froglet-types");

const NUMERIC_OPERATORS = new Set(["-", "*", "/", "%", "<", "<=", ">", ">="]);

function collectTypeDiagnostics(source, filePath, callables = new Map(), classDefinitions = []) {
  const tokens = tokenize(source).filter((token) => token.kind !== "comment");
  const diagnostics = collectNullableAndInitializerDiagnostics(tokens, filePath, classDefinitions, source);
  diagnostics.push(...collectNullCoalescingDiagnostics(tokens, filePath, source, callables));
  diagnostics.push(...collectUsingDiagnostics(tokens, filePath, classDefinitions));
  diagnostics.push(...collectErrorHandlingDiagnostics(tokens, filePath, classDefinitions));
  diagnostics.push(...collectIsDiagnostics(tokens, filePath, classDefinitions));
  diagnostics.push(...collectSafeMemberDiagnostics(tokens, filePath, source, callables));
  diagnostics.push(...collectDeferInTryDiagnostics(tokens, filePath));
  diagnostics.push(...collectAssignmentDiagnostics(tokens, filePath, source));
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
    if (leftType === "Any" || rightType === "Any") continue;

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
      continue;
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

function collectNullableAndInitializerDiagnostics(tokens, filePath, classDefinitions, source) {
  const diagnostics = [];
  for (let index = 0; index < tokens.length; index++) {
    const token = tokens[index];
    if (token.kind !== "identifier") continue;
    const type = parseTypeReference(tokens, index);
    if (!type || type.nextIndex <= index || (!type.name.includes("?") && !type.invalid)) continue;
    if (type.invalid) {
      const endToken = tokens[Math.max(index, type.nextIndex - 1)] ?? token;
      diagnostics.push(issue(filePath, "FLET1235", token.start, endToken.end,
        "This nullable type is invalid. Use one nullable suffix and do not make Null, Void, or var nullable.",
        "error"));
    }
    index = Math.max(index, type.nextIndex - 1);
  }
  for (let index = 1; index + 1 < tokens.length; index++) {
    if (tokens[index].text !== "??" || tokens[index - 1].kind !== "identifier" ||
        tokens[index + 1].kind !== "identifier") continue;
    const beforeType = tokens[index - 2]?.text;
    if (index !== 1 && ![";", "{", "}", "var", "const"].includes(beforeType)) continue;
    diagnostics.push(issue(filePath, "FLET1235", tokens[index - 1].start, tokens[index].end,
      "A type can have only one nullable suffix.", "error"));
  }

  for (let index = 0; index < tokens.length; index++) {
    const token = tokens[index];
    if (!["var", "const"].includes(token.text)) continue;
    const name = tokens[index + 1];
    if (name?.kind !== "identifier") continue;
    if (token.text === "const") {
      let probe = index + 1;
      let hasInitializer = false;
      while (probe < tokens.length && ![";", "}"].includes(tokens[probe].text)) {
        if (tokens[probe].text === "=") {
          hasInitializer = true;
          break;
        }
        probe++;
      }
      if (!hasInitializer) {
        diagnostics.push(issue(filePath, "FLET1234", token.start, name.end,
          "A const declaration requires an initializer.", "error"));
      }
      continue;
    }
    let cursor = index + 2;
    let typeName;
    if (tokens[cursor]?.text === ":") {
      const type = parseTypeReference(tokens, cursor + 1);
      typeName = type?.name;
      cursor = type?.nextIndex ?? cursor + 1;
    }
    const hasInitializer = tokens[cursor]?.text === "=";
    const boundary = !tokens[cursor] || [";", "}"].includes(tokens[cursor].text);
    if (!hasInitializer && boundary && !typeName) {
      diagnostics.push(issue(filePath, "FLET1234", token.start, name.end,
        "An untyped var declaration requires an initializer or an explicit type.",
        "error"));
    }
    if (!hasInitializer && boundary && typeName && requiresInitializer(typeName, classDefinitions, source) &&
        !isClassField(name.start, classDefinitions)) {
      diagnostics.push(issue(filePath, "FLET1234", name.start, name.end,
        `Type '${typeName}' requires an initializer.`, "error"));
    }
  }

  for (let index = 0; index < tokens.length; index++) {
    const type = parseTypeReference(tokens, index);
    if (!type || type.nextIndex <= index || tokens[type.nextIndex]?.kind !== "identifier") continue;
    const name = tokens[type.nextIndex];
    const following = tokens[type.nextIndex + 1];
    if (!following || ![";", "}"].includes(following.text)) continue;
    if (requiresInitializer(type.name, classDefinitions, source) && !isClassField(name.start, classDefinitions)) {
      diagnostics.push(issue(filePath, "FLET1234", name.start, name.end,
        `Type '${type.name}' requires an initializer.`, "error"));
    }
    index = type.nextIndex;
  }
  return diagnostics;
}

function requiresInitializer(typeName, classDefinitions, source) {
  if (!typeName || typeName.endsWith("?")) return false;
  const base = typeName.replace(/<.*>$/u, "");
  if (["String", "Any", "Sprite", "Null", "Void"].includes(base)) return true;
  const classDefinition = classDefinitions.find((candidate) => candidate.name === base);
  return classDefinition ? !isDefaultableClass(classDefinition, classDefinitions, source) : false;
}

function isClassField(offset, classDefinitions) {
  return classDefinitions.some((candidate) => candidate.bodyStart <= offset && offset <= candidate.bodyEnd);
}

function isDefaultableClass(classDefinition, classDefinitions, source, visiting = new Set()) {
  if (classDefinition.isInterface || classDefinition.isAbstract || visiting.has(classDefinition.name)) return false;
  const constructor = classDefinition.constructor;
  if (constructor?.parameters.length) return false;
  const next = new Set(visiting);
  next.add(classDefinition.name);
  return classDefinition.fields.every((field) => field.initializerStart !== undefined ||
    fieldAssignedByConstructor(field, constructor, source) ||
    isDefaultableFieldType(field.typeName, classDefinitions, source, next));
}

function isDefaultableFieldType(typeName, classDefinitions, source, visiting) {
  if (!typeName || typeName.endsWith("?")) return true;
  const base = typeName.replace(/<.*>$/u, "");
  if (["Bool", "List", "Map"].includes(base) || isNumericType(base)) return true;
  const classDefinition = classDefinitions.find((candidate) => candidate.name === base);
  return classDefinition ? isDefaultableClass(classDefinition, classDefinitions, source, visiting) : false;
}

function fieldAssignedByConstructor(field, constructor, source) {
  if (!constructor || !source) return false;
  const body = source.slice(constructor.bodyStart, constructor.bodyEnd);
  return new RegExp(`\\bthis\\s*\\.\\s*${escapeRegExp(field.name)}\\s*=`, "u").test(body);
}

function escapeRegExp(value) {
  return value.replace(/[.*+?^${}()|[\]\\]/gu, "\\$&");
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
    const compound = ["+=", "-=", "*=", "/=", "%=", "??="].includes(next?.text);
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

function collectNullCoalescingDiagnostics(tokens, filePath, source, callables) {
  const diagnostics = [];
  for (let index = 1; index + 1 < tokens.length; index++) {
    const operator = tokens[index];
    if (operator.text !== "??" && operator.text !== "??=") continue;
    const symbols = scanSymbols(source, operator.start, callables);
    const left = tokens[index - 1];
    const right = tokens[index + 1];
    const leftType = operandType(tokens, index - 1, symbols, source);
    const rightType = operandType(tokens, index + 1, symbols, source);
    const optional = leftType === "Any" || leftType?.endsWith("?");
    if (!optional) {
      diagnostics.push(issue(filePath, "FLET1215", left.start, left.end,
        `Operator '${operator.text}' requires an optional or Any value, but found '${leftType ?? "Any"}'.`, "error"));
      continue;
    }
    const expected = leftType === "Any" ? "Any" : leftType.slice(0, -1);
    if (rightType && !coalescingAssignable(rightType, expected)) {
      diagnostics.push(issue(filePath, "FLET1215", right.start, right.end,
        `Fallback for '${operator.text}' expects '${expected}', but found '${rightType}'.`, "error"));
    }
    if (operator.text === "??=" && (left.kind !== "identifier" || tokens[index - 2]?.text === "." ||
        symbols.visibleValues.get(left.text)?.reference || symbols.visibleValues.get(left.text)?.readOnly)) {
      diagnostics.push(issue(filePath, "FLET1107", left.start, left.end,
        "The ??= operator is supported only for ordinary optional variables.", "error"));
    }
  }
  return diagnostics;
}

function collectUsingDiagnostics(tokens, filePath, classDefinitions) {
  const diagnostics = [];
  for (let index = 0; index < tokens.length; index++) {
    if (tokens[index].text !== "using") continue;
    let cursor = index + 1;
    while (cursor < tokens.length && !["=", "{", ";", "}"].includes(tokens[cursor].text)) cursor++;
    if (tokens[cursor]?.text !== "=") {
      const target = tokens[index + 1] ?? tokens[index];
      diagnostics.push(issue(filePath, "FLET1234", target.start, target.end,
        "A using declaration requires an initializer.", "error"));
    }
    const declaration = parseTypeReference(tokens, index + 1);
    const typeName = declaration && tokens[declaration.nextIndex]?.kind === "identifier"
      ? declaration.name : undefined;
    const resource = classDefinitions.find((definition) => definition.name === typeName);
    if (typeName && resource && !implementsDisposable(resource, classDefinitions)) {
      diagnostics.push(issue(filePath, "FLET1243", tokens[index].start, tokens[cursor]?.start ?? tokens[index].end,
        "A using resource must implement Disposable.", "error"));
    }
  }
  return diagnostics;
}

function collectErrorHandlingDiagnostics(tokens, filePath, classDefinitions) {
  const diagnostics = [];
  const catchBlockOpens = findCatchBlockOpens(tokens);
  const scopes = [];
  for (let index = 0; index < tokens.length; index++) {
    if (tokens[index].text === "}" && scopes.length) scopes.pop();
    if (tokens[index].text === "{") scopes.push(catchBlockOpens.has(index));
    if (tokens[index].text === "throw") {
      const expression = tokens[index + 1];
      if ((!expression || [";", "}"].includes(expression.text)) && !scopes.includes(true)) {
        diagnostics.push(issue(filePath, "FLET1240", tokens[index].start, tokens[index].end,
          "Bare throw is allowed only inside a catch block.", "error"));
      }
    }
    if (tokens[index].text !== "catch") continue;
    const open = tokens[index + 1];
    const isReference = tokens[index + 2]?.text === "ref";
    const parameterIndex = isReference ? index + 3 : index + 2;
    const parameter = tokens[parameterIndex];
    const colon = tokens[parameterIndex + 1];
    const type = tokens[parameterIndex + 2];
    const close = tokens[parameterIndex + 3];
    if (isReference) {
      diagnostics.push(issue(filePath, "FLET1237", tokens[index + 2].start, tokens[index + 2].end,
        "A catch parameter cannot use ref.", "error"));
    }
    const valid = open?.text === "(" && parameter?.kind === "identifier" && colon?.text === ":" &&
      isErrorType(type?.text, classDefinitions) && close?.text === ")";
    if (!valid && !isReference) {
      diagnostics.push(issue(filePath, "FLET1238", tokens[index].start, close?.end ?? tokens[index].end,
        "A catch parameter must have type Error or an Error subclass.", "error"));
    }
  }
  return diagnostics;
}

function collectIsDiagnostics(tokens, filePath, classDefinitions) {
  const knownTypes = new Set([...language.types.map((type) => type.name), ...classDefinitions.map((type) => type.name)]);
  const diagnostics = [];
  for (let index = 0; index < tokens.length; index++) {
    if (tokens[index].text !== "is") continue;
    const type = tokens[index + 1];
    if (type?.kind !== "identifier" || !knownTypes.has(type.text)) {
      diagnostics.push(issue(filePath, "FLET1214", type?.start ?? tokens[index].start,
        type?.end ?? tokens[index].end, "Unknown annotation type.", "error"));
    }
    if (tokens[index + 2]?.kind === "identifier" && !isDirectConditionBinding(tokens, index)) {
      diagnostics.push(issue(filePath, "FLET1242", tokens[index + 2].start, tokens[index + 2].end,
        "An is binding is only available as a direct if or while condition.", "error"));
    }
  }
  return diagnostics;
}

function isDirectConditionBinding(tokens, isIndex) {
  for (let cursor = isIndex - 1; cursor >= 1; cursor--) {
    if (tokens[cursor].text !== "(") continue;
    return ["if", "while"].includes(tokens[cursor - 1]?.text);
  }
  return false;
}

function implementsDisposable(definition, definitions) {
  const visited = new Set();
  let current = definition;
  while (current && !visited.has(current.name)) {
    if (current.interfaceTypes?.includes("Disposable")) return true;
    visited.add(current.name);
    current = definitions.find((candidate) => candidate.name === current.baseType);
  }
  return false;
}

function collectSafeMemberDiagnostics(tokens, filePath, source, callables) {
  const diagnostics = [];
  for (let index = 0; index < tokens.length; index++) {
    if (tokens[index].text === "?.") {
      const end = tokens.findIndex((token, cursor) => cursor > index && [";", "}"].includes(token.text));
      if (tokens.slice(index + 1, end < 0 ? tokens.length : end).some((token) =>
        ["=", "+=", "-=", "*=", "/=", "%="].includes(token.text))) {
        diagnostics.push(issue(filePath, "FLET1244", tokens[index].start, tokens[index].end,
          "A safe member access cannot be assigned or used as a ref target.", "error"));
      }
      continue;
    }
    if (tokens[index].text !== "." || tokens[index - 1]?.kind !== "identifier") continue;
    const receiver = tokens[index - 1];
    const typeName = scanSymbols(source, receiver.start, callables).visibleValues.get(receiver.text)?.typeName;
    if (typeName?.endsWith("?") && !new RegExp(`\\b(?:if|while)\\s*\\(\\s*${receiver.text}\\s*!=\\s*null\\s*\\)\\s*\\{[^}]*$`, "u")
      .test(source.slice(0, receiver.start))) {
      diagnostics.push(issue(filePath, "FLET1245", receiver.start, tokens[index].end,
        "Optional member access requires ?. or a non-null flow check.", "error"));
    }
  }
  return diagnostics;
}

function isErrorType(typeName, classDefinitions) {
  if (typeName === "Error") return true;
  const classes = new Map(classDefinitions.map((definition) => [definition.name, definition]));
  let current = classes.get(typeName);
  const visited = new Set();
  while (current && !visited.has(current.name)) {
    if (current.baseType === "Error") return true;
    visited.add(current.name);
    current = classes.get(current.baseType);
  }
  return false;
}

function findCatchBlockOpens(tokens) {
  const opens = new Set();
  for (let index = 0; index < tokens.length; index++) {
    if (tokens[index].text !== "catch") continue;
    let depth = 0;
    for (let cursor = index + 1; cursor < tokens.length; cursor++) {
      const token = tokens[cursor].text;
      if (token === "(") depth++;
      else if (token === ")") depth--;
      else if (token === "{" && depth === 0) {
        opens.add(cursor);
        break;
      } else if ([";", "}"].includes(token) && depth === 0) break;
    }
  }
  return opens;
}

function collectDeferInTryDiagnostics(tokens, filePath) {
  const diagnostics = [];
  const tryBlockOpens = new Set();
  const scopes = [];
  for (let index = 0; index < tokens.length; index++) {
    if (tokens[index].text === "try" && tokens[index + 1]?.text === "{") {
      tryBlockOpens.add(index + 1);
    }
    if (tokens[index].text === "{") scopes.push(tryBlockOpens.has(index));
    if (tokens[index].text === "defer" && scopes.includes(true)) {
      diagnostics.push(issue(filePath, "FLET1239", tokens[index].start, tokens[index].end,
        "defer is not supported inside try until exception cleanup lowering is implemented.", "error"));
    }
    if (tokens[index].text === "}" && scopes.length) scopes.pop();
  }
  return diagnostics;
}

function coalescingAssignable(actual, expected) {
  if (actual === "Any" || expected === "Any" || actual === expected) return true;
  if (expected === "Number") return isNumericType(actual);
  return expected === "Float" && isNumericType(actual) && actual !== "Number";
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
  const type = "[\\p{L}_][\\p{L}\\p{Nd}_]*(?:<[^;={}]+>)?";
  return new RegExp(
    `\\bclass\\s+${escapedClass}\\s*\\{[\\s\\S]*?^[\\t ]*` +
      `(?:(?:private|readonly)\\s+)*(?:(?:var|const)\\s+)?(?:${type}\\s+)?${escapedField}` +
      `\\b(?:\\s*:\\s*${type})?\\s*=`,
    "mu"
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
