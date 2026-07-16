"use strict";

const language = require("./generated-language");
const {
  commonListElementType,
  instantiateGenericMember,
  isListType,
  isMapType,
  isOptionalType,
  listElementType,
  mapKeyType,
  mapValueType,
  optionalValueType,
  parseTypeReference,
  promoteNumericTypes,
  runtimeType
} = require("./froglet-types");

const ANY = "Any";

function scanSymbols(source, caretOffset, importedFunctions = new Map(), eventContracts = new Map()) {
  const tokens = tokenize(source);
  const functions = collectFunctions(tokens);
  for (const [name, importedFunction] of importedFunctions) {
    if (!functions.has(name)) {
      functions.set(name, importedFunction);
    }
  }
  const visibleValues = collectVisibleValues(tokens, functions, caretOffset, eventContracts);
  const realTimeContext = isRealTimeContext(tokens, caretOffset);
  return { functions, visibleValues, realTimeContext };
}

function getCompletionContext(source, caretOffset) {
  const tokens = tokenize(source);
  for (const token of tokens) {
    if (token.start >= caretOffset || token.end < caretOffset) {
      continue;
    }
    if (token.kind === "comment") {
      return "comment";
    }
    if (token.kind === "string" && (caretOffset < token.end || !token.closed)) {
      return "string";
    }
  }
  return "code";
}

function inferReceiverType(source, caretOffset, symbols) {
  const tokens = tokenize(source.slice(0, caretOffset));
  const dotIndex = tokens.findLastIndex((token) => token.text === "." || token.text === "?.");
  return dotIndex <= 0 ? ANY : inferExpressionType(tokens, dotIndex - 1, symbols);
}

function inferTypeAt(source, endOffset, symbols) {
  const tokens = tokenize(source.slice(0, Math.max(0, endOffset)));
  return inferExpressionType(tokens, tokens.length - 1, symbols);
}

function inferUnambiguousAnnotation(source, caretOffset) {
  const lineStart = source.lastIndexOf("\n", Math.max(0, caretOffset - 1)) + 1;
  const nextLine = source.indexOf("\n", caretOffset);
  const lineEnd = nextLine < 0 ? source.length : nextLine;
  const line = source.slice(lineStart, lineEnd);
  const match = /\b(?:var|const)\s+([\p{L}_][\p{L}\p{Nd}_]*)\s*=\s*(.*)$/u.exec(line);
  if (!match) {
    return undefined;
  }
  const typeName = unambiguousInitializerType(match[2].trimStart());
  if (!typeName) {
    return undefined;
  }
  return {
    insertOffset: lineStart + match.index + match[0].indexOf(match[1]) + match[1].length,
    typeName
  };
}

function collectFunctions(tokens) {
  const functions = new Map();
  let braceDepth = 0;
  for (let index = 0; index + 2 < tokens.length; index++) {
    const token = tokens[index];
    if (token.text === "{") {
      braceDepth++;
      continue;
    }
    if (token.text === "}") {
      braceDepth = Math.max(0, braceDepth - 1);
      continue;
    }
    if (braceDepth !== 0 || token.text !== "fun" || !isIdentifier(tokens[index + 1]) ||
        tokens[index + 2].text !== "(") {
      continue;
    }
    const parameters = parseParameters(tokens, index + 2);
    let returnType = ANY;
    let cursor = parameters.closeParenthesisIndex + 1;
    if (tokens[cursor]?.text === ":") {
      returnType = parseTypeReference(tokens, cursor + 1)?.name ?? ANY;
    }
    const name = tokens[index + 1].text;
    const formattedParameters = parameters.values
      .map((parameter) => `${parameter.reference ? "ref " : ""}${parameter.name}: ${parameter.typeName}`)
      .join(", ");
    if (!functions.has(name)) {
      functions.set(name, {
        name,
        parameters: parameters.values,
        returnType,
        signature: `${name}(${formattedParameters}): ${returnType}`
      });
    }
  }
  return functions;
}

function collectVisibleValues(tokens, functions, caretOffset, eventContracts = new Map()) {
  const scopes = [new Map()];
  const scopeKinds = ["module"];
  let pendingParameters = [];

  for (let index = 0; index < tokens.length; index++) {
    const token = tokens[index];
    if (token.start >= caretOffset) {
      break;
    }

    if (token.text === "fun" || token.text === "on" || token.text === "init" || token.text === "catch") {
      const openParenthesis = findNext(tokens, index + 1, "(");
      if (openParenthesis >= 0) {
        pendingParameters = parseParameters(tokens, openParenthesis).values;
        if (token.text === "on") {
          const eventName = qualifiedNameBeforeParenthesis(tokens, index + 1, openParenthesis);
          const contract = eventContracts.get(eventName) ?? eventContracts.get(eventName.split(".").at(-1));
          if (contract) {
            pendingParameters = pendingParameters.map((parameter, parameterIndex) => ({
              ...parameter,
              typeName: parameter.declaredType ? parameter.typeName :
                contract.parameters?.[parameterIndex]?.typeName ?? contract.parameters?.[parameterIndex]?.type ?? ANY,
              declaredType: parameter.declaredType || Boolean(contract.parameters?.[parameterIndex])
            }));
          }
        }
      }
    }

    if (token.text === "for" && tokens[index + 1]?.text === "(" && isIdentifier(tokens[index + 2]) &&
        tokens[index + 3]?.text === "in") {
      const closeParenthesis = findMatchingClose(tokens, index + 1, "(", ")");
      const isRange = closeParenthesis > index && tokens
        .slice(index + 4, closeParenthesis)
        .some((candidate) => candidate.text === "..");
      const collectionType = isRange
        ? "Int"
        : inferCollectionExpressionType(tokens, index + 4, closeParenthesis, scopes, functions);
      pendingParameters = [{
        name: tokens[index + 2].text,
        typeName: isRange ? "Int" : isListType(collectionType) ? listElementType(collectionType) :
          isMapType(collectionType) ? mapKeyType(collectionType) : ANY,
        declaredType: isRange || isListType(collectionType) || isMapType(collectionType),
        iterationVariable: true
      }];
    }

    if (["if", "while"].includes(token.text) && tokens[index + 1]?.text === "(") {
      const close = findMatchingClose(tokens, index + 1, "(", ")");
      const openBlock = close >= 0 && tokens[close + 1]?.text === "{" ? close + 1 : -1;
      const isIndex = close >= 0 ? tokens.findIndex((candidate, candidateIndex) =>
        candidateIndex > index + 1 && candidateIndex < close && candidate.text === "is") : -1;
      if (openBlock >= 0 && isIndex >= 0 && isIdentifier(tokens[isIndex + 1]) && isIdentifier(tokens[isIndex + 2])) {
        pendingParameters = [...pendingParameters, {
          name: tokens[isIndex + 2].text,
          typeName: tokens[isIndex + 1].text,
          declaredType: true,
          narrowedBinding: true
        }];
      } else if (openBlock >= 0 && isIdentifier(tokens[index + 2]) && tokens[index + 3]?.text === "!=" &&
          tokens[index + 4]?.text === "null") {
        const original = mergeScopes(scopes).get(tokens[index + 2].text);
        if (original?.typeName?.endsWith("?")) {
          pendingParameters = [...pendingParameters, { ...original, typeName: original.typeName.slice(0, -1) }];
        }
      }
    }

    if (token.text === "using") {
      const declaration = parseVariable(tokens, index + 1);
      const blockIndex = declaration ? findNext(tokens, declaration.nameIndex + 1, "{") : -1;
      if (declaration && blockIndex >= 0) {
        let typeName = declaration.typeName;
        if ((!declaration.declaredType || declaration.typeName === "List") &&
            tokens[declaration.initializerIndex]) {
          typeName = inferInitializerType(tokens, declaration.initializerIndex, scopes, functions);
        }
        const name = tokens[declaration.nameIndex].text;
        pendingParameters = [{
          name,
          typeName,
          declaredType: declaration.declaredType,
          readOnly: declaration.readOnly,
          reference: declaration.reference,
          usingResource: true
        }];
        index = blockIndex - 1;
        continue;
      }
    }

    if (token.text === "{") {
      if (isMapLiteralOpen(tokens, index)) {
        continue;
      }
      scopes.push(new Map(pendingParameters.map((parameter) => [parameter.name, parameter])));
      const isClassBody = tokens[index - 2]?.text === "class" && isIdentifier(tokens[index - 1]);
      scopeKinds.push(isClassBody ? "class" : "block");
      pendingParameters = [];
      continue;
    }
    if (token.text === "}") {
      if (isMapLiteralClose(tokens, index)) {
        continue;
      }
      if (scopes.length > 1) {
        scopes.pop();
        scopeKinds.pop();
      }
      continue;
    }
    const declaration = parseVariable(tokens, index);
    if (declaration) {
      // Class fields require an explicit `this.` receiver and must not leak into bare-name completion.
      if (scopeKinds.at(-1) === "class") {
        continue;
      }
      let typeName = declaration.typeName;
      if ((!declaration.declaredType || declaration.typeName === "List") &&
          tokens[declaration.initializerIndex]) {
        const inferred = inferInitializerType(tokens, declaration.initializerIndex, scopes, functions);
        typeName = declaration.typeName === "List" && !isListType(inferred) ? "List<Any>" : inferred;
      }
      const name = tokens[declaration.nameIndex].text;
      scopes.at(-1).set(name, {
        name,
        typeName,
        declaredType: declaration.declaredType,
        readOnly: declaration.readOnly,
        reference: declaration.reference,
        declarationLayout: declaration.layout
      });
      index = declaration.nameIndex;
    }
  }

  const visibleValues = new Map();
  for (const scope of scopes) {
    for (const [name, symbol] of scope) {
      visibleValues.set(name, symbol);
    }
  }
  return visibleValues;
}

function qualifiedNameBeforeParenthesis(tokens, startIndex, openParenthesis) {
  const names = [];
  for (let index = startIndex; index < openParenthesis; index++) {
    if (isIdentifier(tokens[index])) names.push(tokens[index].text);
  }
  return names.join(".");
}

function collectQualifiedName(tokens, tokenIndex) {
  const parts = [tokens[tokenIndex]?.text];
  let cursor = tokenIndex - 1;
  while (cursor >= 0 && tokens[cursor].text === "." && tokens[cursor - 1]?.kind === "identifier") {
    parts.unshift(tokens[cursor - 1].text);
    cursor -= 2;
  }
  return parts.filter(Boolean).join(".");
}

function parseVariable(tokens, index) {
  let cursor = index;
  const reference = tokens[cursor]?.text === "ref";
  if (reference) cursor++;
  const modifier = ["var", "const"].includes(tokens[cursor]?.text) ? tokens[cursor++].text : undefined;
  if (!isIdentifier(tokens[cursor])) {
    return undefined;
  }

  const firstType = parseTypeReference(tokens, cursor);
  if (firstType && isIdentifier(tokens[firstType.nextIndex]) &&
      declarationBoundary(tokens[firstType.nextIndex + 1])) {
    const equalsIndex = tokens[firstType.nextIndex + 1]?.text === "="
      ? firstType.nextIndex + 1
      : -1;
    return {
      nameIndex: firstType.nextIndex,
      typeName: firstType.name,
      declaredType: true,
      initializerIndex: equalsIndex >= 0 ? equalsIndex + 1 : tokens.length,
      readOnly: modifier === "const",
      reference,
      layout: modifier ? `${modifier}-type-first` : "type-first"
    };
  }
  if (!modifier && !reference) {
    return undefined;
  }

  const nameIndex = cursor++;
  if (tokens[cursor]?.text === ":") {
    const type = parseTypeReference(tokens, cursor + 1);
    if (!type) return undefined;
    return {
      nameIndex,
      typeName: type.name,
      declaredType: true,
      initializerIndex: tokens[type.nextIndex]?.text === "=" ? type.nextIndex + 1 : tokens.length,
      readOnly: modifier === "const",
      reference,
      layout: "name-first-annotated"
    };
  }
  return {
    nameIndex,
    typeName: ANY,
    declaredType: false,
    initializerIndex: tokens[cursor]?.text === "=" ? cursor + 1 : tokens.length,
    readOnly: modifier === "const",
    reference,
    layout: "name-first"
  };
}

function declarationBoundary(token) {
  return !token || token.text === "=" || token.text === ";" || token.text === "}" ||
    token.kind === "newline" || token.kind === "newLine" ||
    token.kind === "identifier" && (/^[A-Z]/u.test(token.text) ||
      ["fun", "on", "var", "const", "class", "abstract", "interface", "export", "import", "include", "use", "exclude"]
        .includes(token.text));
}

function inferInitializerType(tokens, index, scopes, functions) {
  const end = initializerExpressionEnd(tokens, index);
  return inferExpressionRange(tokens, index, end, {
    functions,
    visibleValues: mergeScopes(scopes)
  });
}

function inferExpressionType(tokens, endIndex, symbols) {
  if (endIndex < 0 || endIndex >= tokens.length) {
    return ANY;
  }
  return inferExpressionRange(tokens, expressionStart(tokens, endIndex), endIndex + 1, symbols);
}

function inferExpressionRange(tokens, start, end, symbols) {
  if (start >= end) return ANY;
  while (tokens[start]?.text === "(" && matchingClose(tokens, start, "(", ")") === end - 1) {
    start++;
    end--;
  }
  const coalescing = findTopLevelCoalescingOperator(tokens, start, end);
  if (coalescing >= 0) {
    const left = inferExpressionRange(tokens, start, coalescing, symbols);
    const right = inferExpressionRange(tokens, coalescing + 1, end, symbols);
    if (left === "Any") return right === "Never" || right === "Any" ? ANY : right;
    if (right === "Never") return left.endsWith("?") ? left.slice(0, -1) : left;
    return left.endsWith("?") ? left.slice(0, -1) : ANY;
  }
  if (findTopLevelIsOperator(tokens, start, end) >= 0) {
    return "Bool";
  }
  if (tokens[start]?.text === "throw") {
    return "Never";
  }
  const binary = findTopLevelArithmeticOperator(tokens, start, end);
  if (binary >= 0) {
    const left = inferExpressionRange(tokens, start, binary, symbols);
    const right = inferExpressionRange(tokens, binary + 1, end, symbols);
    if (tokens[binary].text === "+" && left === "String" && right === "String") return "String";
    return promoteNumericTypes(left, right) ?? ANY;
  }
  const endIndex = end - 1;
  const token = tokens[endIndex];
  if (token.kind === "string") {
    return "String";
  }
  if (token.kind === "number") {
    return token.text.includes(".") ? "Float" : "Int";
  }
  if (token.text === "null") {
    return "Null";
  }
  if (token.text === "true" || token.text === "false") {
    return "Bool";
  }
  if (token.text === "]") {
    const openIndex = matchingOpen(tokens, endIndex, "[", "]");
    if (openIndex >= 0 && isListLiteralOpen(tokens, openIndex)) {
      return inferListLiteralType(tokens, openIndex, endIndex, symbols);
    }
    if (openIndex > 0) {
      const receiverType = inferExpressionRange(tokens, start, openIndex, symbols);
      return hasTopLevelToken(tokens, openIndex + 1, endIndex, ":")
        ? isListType(receiverType) ? receiverType : ANY
        : isListType(receiverType) ? listElementType(receiverType)
          : isMapType(receiverType) ? mapValueType(receiverType) : ANY;
    }
    return ANY;
  }
  if (token.text === "}") {
    const openIndex = matchingOpen(tokens, endIndex, "{", "}");
    return openIndex >= 0 && isMapLiteralOpen(tokens, openIndex) ? "Map" : ANY;
  }
  if (token.text === ")") {
    const openIndex = matchingOpenParenthesis(tokens, endIndex);
    const constructedType = openIndex >= 0 ? parseTypeReference(tokens, start) : undefined;
    if (constructedType && constructedType.nextIndex === openIndex &&
        (isListType(constructedType.name) || isMapType(constructedType.name) || isOptionalType(constructedType.name))) {
      return constructedType.name;
    }
    if (openIndex > 0 && isIdentifier(tokens[openIndex - 1])) {
      const targetName = tokens[openIndex - 1].text;
      if ([".", "?."].includes(tokens[openIndex - 2]?.text)) {
        const qualifiedName = collectQualifiedName(tokens, openIndex - 1);
        const qualifiedReturn = callableReturnType(qualifiedName, symbols.functions);
        if (qualifiedReturn !== ANY) return qualifiedReturn;
        const receiverType = inferExpressionRange(tokens, start, openIndex - 2, symbols);
        const memberType = memberReturnType(receiverType, targetName);
        return tokens[openIndex - 2].text === "?." ? nullableMemberType(memberType) : memberType;
      }
      return callableReturnType(targetName, symbols.functions);
    }
  }
  if (isIdentifier(token)) {
    if ([".", "?."].includes(tokens[endIndex - 1]?.text)) {
      const receiverType = inferExpressionRange(tokens, start, endIndex - 1, symbols);
      const memberType = memberReturnType(receiverType, token.text);
      return tokens[endIndex - 1].text === "?." ? nullableMemberType(memberType) : memberType;
    }
    return symbols.visibleValues.get(token.text)?.typeName ?? ANY;
  }
  return ANY;
}

function collectQualifiedName(tokens, tokenIndex) {
  const parts = [tokens[tokenIndex]?.text];
  let cursor = tokenIndex - 1;
  while (cursor >= 0 && [".", "?\."].includes(tokens[cursor]?.text) &&
      isIdentifier(tokens[cursor - 1])) {
    parts.unshift(tokens[cursor - 1].text);
    cursor -= 2;
  }
  return parts.filter(Boolean).join(".");
}

function initializerExpressionEnd(tokens, start) {
  const stack = [];
  let index = start;
  for (; index < tokens.length; index++) {
    const text = tokens[index].text;
    if (["(", "[", "{"].includes(text)) stack.push(text);
    else if ([")", "]", "}"].includes(text)) {
      if (stack.length === 0) break;
      stack.pop();
    } else if (text === ";" && stack.length === 0) break;
  }
  return index;
}

function expressionStart(tokens, endIndex) {
  const stack = [];
  for (let index = endIndex; index >= 0; index--) {
    const text = tokens[index].text;
    if ([")", "]", "}"].includes(text)) stack.push(text);
    else if (["(", "[", "{"].includes(text)) {
      if (stack.length > 0) stack.pop();
      else return index + 1;
    } else if (stack.length === 0 && [";", "=", ",", "return", "in"].includes(text)) {
      return index + 1;
    }
  }
  return 0;
}

function findTopLevelArithmeticOperator(tokens, start, end) {
  for (const operators of [["+", "-"], ["*", "/", "%"]]) {
    const stack = [];
    let candidate = -1;
    for (let index = start; index < end; index++) {
      const text = tokens[index].text;
      if (["(", "[", "{"].includes(text)) stack.push(text);
      else if ([")", "]", "}"].includes(text)) stack.pop();
      else if (stack.length === 0 && operators.includes(text) && !isUnaryInRange(tokens, index, start)) {
        candidate = index;
      }
    }
    if (candidate >= 0) return candidate;
  }
  return -1;
}

function findTopLevelCoalescingOperator(tokens, start, end) {
  let depth = 0;
  for (let index = start; index < end; index++) {
    const text = tokens[index].text;
    if (["(", "[", "{"].includes(text)) depth++;
    else if ([")", "]", "}"].includes(text)) depth--;
    else if (depth === 0 && text === "??") return index;
  }
  return -1;
}

function findTopLevelIsOperator(tokens, start, end) {
  let depth = 0;
  for (let index = start; index < end; index++) {
    const text = tokens[index].text;
    if (["(", "[", "{"].includes(text)) depth++;
    else if ([")", "]", "}"].includes(text)) depth--;
    else if (depth === 0 && text === "is") return index;
  }
  return -1;
}

function isUnaryInRange(tokens, index, start) {
  if (index === start) return true;
  return ["(", "[", "{", "=", ",", ":", "return", "in", "+", "-", "*", "/", "%"]
    .includes(tokens[index - 1]?.text);
}

function inferCollectionExpressionType(tokens, start, end, scopes, functions) {
  const visibleValues = mergeScopes(scopes);
  if (end - start === 1 && isIdentifier(tokens[start])) {
    return visibleValues.get(tokens[start].text)?.typeName ?? ANY;
  }
  if (tokens[start]?.text === "[") {
    return inferListLiteralType(tokens, start, end - 1, { functions, visibleValues });
  }
  return ANY;
}

function mergeScopes(scopes) {
  const values = new Map();
  for (const scope of scopes) {
    for (const [name, symbol] of scope) values.set(name, symbol);
  }
  return values;
}

function inferListLiteralType(tokens, openIndex, closeIndex, symbols) {
  let elementType;
  let rangeStart = openIndex + 1;
  const stack = [];
  for (let index = rangeStart; index <= closeIndex; index++) {
    const token = tokens[index];
    const separator = index === closeIndex || token?.text === "," && stack.length === 0;
    if (separator) {
      if (rangeStart < index) {
        const current = inferExpressionRange(tokens, rangeStart, index, symbols);
        elementType = elementType === undefined ? current : commonListElementType(elementType, current);
      }
      rangeStart = index + 1;
      continue;
    }
    if (["(", "[", "{"].includes(token?.text)) stack.push(token.text);
    else if ([")", "]", "}"].includes(token?.text)) stack.pop();
  }
  return `List<${elementType ?? ANY}>`;
}

function hasTopLevelToken(tokens, start, end, text) {
  const stack = [];
  for (let index = start; index < end; index++) {
    const token = tokens[index];
    if (["(", "[", "{"].includes(token.text)) stack.push(token.text);
    else if ([")", "]", "}"].includes(token.text)) stack.pop();
    else if (token.text === text && stack.length === 0) return true;
  }
  return false;
}

function isRealTimeContext(tokens, caretOffset) {
  const scopes = [false];
  let pendingEventContext;
  for (let index = 0; index < tokens.length && tokens[index].start < caretOffset; index++) {
    const token = tokens[index];
    if (token.text === "on" && tokens[index + 1]?.text === "game" && tokens[index + 2]?.text === ".") {
      pendingEventContext = ["update", "fixedUpdate"].includes(tokens[index + 3]?.text);
    } else if (token.text === "fun") {
      pendingEventContext = false;
    }
    if (token.text === "{") {
      scopes.push(pendingEventContext ?? scopes.at(-1));
      pendingEventContext = undefined;
    } else if (token.text === "}" && scopes.length > 1) {
      scopes.pop();
    }
  }
  return scopes.at(-1);
}

function parseParameters(tokens, openParenthesisIndex) {
  const values = [];
  let cursor = openParenthesisIndex + 1;
  while (cursor < tokens.length && tokens[cursor].text !== ")") {
    const reference = tokens[cursor]?.text === "ref";
    if (reference) cursor++;
    const token = tokens[cursor];
    if (!isIdentifier(token)) {
      cursor++;
      continue;
    }
    let typeName = ANY;
    let declaredType = false;
    if (tokens[cursor + 1]?.text === ":") {
      const type = parseTypeReference(tokens, cursor + 2);
      if (type) {
        typeName = type.name;
        declaredType = true;
        cursor = type.nextIndex - 1;
      }
    }
    values.push({ name: token.text, typeName, declaredType, reference });
    cursor++;
    while (cursor < tokens.length && tokens[cursor].text !== "," && tokens[cursor].text !== ")") {
      cursor++;
    }
    if (tokens[cursor]?.text === ",") {
      cursor++;
    }
  }
  return { values, closeParenthesisIndex: cursor };
}

function callableReturnType(name, functions) {
  if (functions.get(name)) {
    return functions.get(name).returnType;
  }
  return language.nativeSymbols.find((symbol) => symbol.name === name)?.returnType ?? ANY;
}

function memberReturnType(receiverType, memberName) {
  const member = language.typeMembers.find(
    (member) => member.type === runtimeType(receiverType) && member.name === memberName
  );
  if (member) return instantiateGenericMember(member, receiverType).returnType ?? ANY;
  if (isOptionalType(receiverType)) {
    const valueType = optionalValueType(receiverType);
    if (memberName === "hasValue") return "Bool";
    if (memberName === "value" || memberName === "orElse") return valueType;
  }
  if (isMapType(receiverType)) {
    if (memberName === "length") return "Int";
    if (memberName === "containsKey") return "Bool";
    if (memberName === "get") return `${mapValueType(receiverType)}?`;
    if (memberName === "set") return mapValueType(receiverType);
    if (memberName === "remove") return "Bool";
    if (memberName === "clear") return "Void";
  }
  return ANY;
}

function nullableMemberType(typeName) {
  return typeName === "Any" || typeName === "Void" || typeName.endsWith("?") ? typeName : `${typeName}?`;
}

function matchingOpenParenthesis(tokens, closeIndex) {
  return matchingOpen(tokens, closeIndex, "(", ")");
}

function matchingOpen(tokens, closeIndex, open, close) {
  let depth = 0;
  for (let index = closeIndex; index >= 0; index--) {
    if (tokens[index].text === close) {
      depth++;
    } else if (tokens[index].text === open && --depth === 0) {
      return index;
    }
  }
  return -1;
}

function isListLiteralOpen(tokens, index) {
  return isExpressionStart(tokens[index - 1]?.text);
}

function isMapLiteralOpen(tokens, index) {
  return isExpressionStart(tokens[index - 1]?.text);
}

function isMapLiteralClose(tokens, index) {
  const openIndex = matchingOpen(tokens, index, "{", "}");
  return openIndex >= 0 && isMapLiteralOpen(tokens, openIndex);
}

function isExpressionStart(previous) {
  return previous === undefined || ["=", "(", "[", "{", ",", ":", "return", "in"].includes(previous);
}

function findNext(tokens, start, text) {
  for (let index = start; index < tokens.length; index++) {
    if (tokens[index].text === text) {
      return index;
    }
    if (tokens[index].text === "{") {
      return -1;
    }
  }
  return -1;
}

function findMatchingClose(tokens, openIndex, open, close) {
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

function unambiguousInitializerType(initializer) {
  if (/^"(?:\\.|[^"\\])*"\s*[;}]?$/u.test(initializer)) {
    return "String";
  }
  if (/^(?:true|false)\s*[;}]?$/u.test(initializer)) {
    return "Bool";
  }
  if (/^null\s*[;}]?$/u.test(initializer)) {
    return "Null";
  }
  if (/^\p{Nd}+\.\p{Nd}+\s*[;}]?$/u.test(initializer)) {
    return "Float";
  }
  if (/^\p{Nd}+\s*[;}]?$/u.test(initializer)) {
    return "Int";
  }
  if (/^createSprite\s*\(.*\)\s*[;}]?$/u.test(initializer)) {
    return "Sprite";
  }
  if (/^\[[\s\S]*\]\s*[;}]?$/u.test(initializer)) {
    const tokens = tokenize(initializer);
    const close = tokens.findLastIndex((token) => token.text === "]");
    return close > 0 ? inferListLiteralType(tokens, 0, close, {
      functions: new Map(),
      visibleValues: new Map()
    }) : "List<Any>";
  }
  if (/^\{[\s\S]*\}\s*[;}]?$/u.test(initializer)) {
    return "Map";
  }
  return undefined;
}

function isIdentifier(token) {
  return token?.kind === "identifier";
}

function tokenize(source) {
  const tokens = [];
  let position = 0;
  while (position < source.length) {
    const start = position;
    const current = source[position];
    if (/\s/u.test(current)) {
      position++;
      continue;
    }
    if (current === "/" && source[position + 1] === "/") {
      position += 2;
      while (position < source.length && source[position] !== "\r" && source[position] !== "\n") {
        position++;
      }
      tokens.push({ kind: "comment", text: source.slice(start, position), start, end: position, closed: true });
      continue;
    }
    if (current === "/" && source[position + 1] === "*") {
      position += 2;
      let closed = false;
      while (position < source.length) {
        if (source[position] === "*" && source[position + 1] === "/") {
          position += 2;
          closed = true;
          break;
        }
        position++;
      }
      tokens.push({ kind: "comment", text: source.slice(start, position), start, end: position, closed });
      continue;
    }
    if (current === "\"") {
      position++;
      let closed = false;
      while (position < source.length && source[position] !== "\r" && source[position] !== "\n") {
        if (source[position] === "\\") {
          position += Math.min(2, source.length - position);
          continue;
        }
        if (source[position] === "\"") {
          position++;
          closed = true;
          break;
        }
        position++;
      }
      tokens.push({ kind: "string", text: source.slice(start, position), start, end: position, closed });
      continue;
    }
    if (/[\p{L}_]/u.test(current)) {
      position++;
      while (position < source.length && /[\p{L}\p{Nd}_]/u.test(source[position])) {
        position++;
      }
      tokens.push({ kind: "identifier", text: source.slice(start, position), start, end: position, closed: true });
      continue;
    }
    if (/\p{Nd}/u.test(current)) {
      position++;
      while (position < source.length && /\p{Nd}/u.test(source[position])) {
        position++;
      }
      if (source[position] === "." && /\p{Nd}/u.test(source[position + 1] ?? "")) {
        position++;
        while (position < source.length && /\p{Nd}/u.test(source[position])) {
          position++;
        }
      }
      tokens.push({ kind: "number", text: source.slice(start, position), start, end: position, closed: true });
      continue;
    }
    const threeCharacters = source.slice(position, position + 3);
    const twoCharacters = source.slice(position, position + 2);
    position += threeCharacters === "??=" ? 3 : ["==", "!=", "<=", ">=", "&&", "||", "??", "?.", "..", "+=", "-=", "*=", "/=", "%="].includes(
      twoCharacters
    ) ? 2 : 1;
    tokens.push({ kind: "punctuation", text: source.slice(start, position), start, end: position, closed: true });
  }
  return tokens;
}

module.exports = {
  getCompletionContext,
  inferReceiverType,
  inferTypeAt,
  inferUnambiguousAnnotation,
  scanSymbols,
  tokenize
};
