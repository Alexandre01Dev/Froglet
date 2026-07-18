"use strict";

const { inferReceiverType, tokenize } = require("./froglet-symbols");

function getHoverInfo(source, offset, callables, visibleValues = new Map(), options = {}) {
  const tokens = tokenize(source);
  const tokenIndex = tokens.findIndex((token) =>
    token.kind === "identifier" && token.start <= offset && offset <= token.end
  );
  if (tokenIndex < 0) {
    return undefined;
  }
  const token = tokens[tokenIndex];
  if (tokens[tokenIndex - 1]?.text === ".") {
    const qualifiedName = collectQualifiedName(tokens, tokenIndex);
    const qualified = options.getQualifiedMember?.(qualifiedName);
    if (qualified) {
      return hoverDescriptor(qualified, token);
    }
    const receiverType = options.symbols
      ? inferReceiverType(source, token.start, options.symbols)
      : "Any";
    const member = options.getMember?.(receiverType, token.text);
    return member ? hoverDescriptor(member, token) : undefined;
  }
  const callable = callables.get(token.text);
  if (callable) {
    return hoverDescriptor(callable, token);
  }
  const value = visibleValues.get(token.text);
  if (value) {
    return {
    kind: "value",
    name: token.text,
    start: token.start,
    end: token.end,
    signature: `${token.text}: ${value.typeName}`,
    documentation: value.declaredType ? "Declared Froglet type contract." : "Type inferred by the editor."
    };
  }
  const type = options.getType?.(token.text);
  return type ? {
    kind: "type",
    name: token.text,
    start: token.start,
    end: token.end,
    signature: ["class", "interface"].includes(type.kind)
      ? `${type.kind} ${token.text}`
      : `native type ${token.text}`,
    documentation: type.documentation
  } : undefined;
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

function getSignatureContext(source, caretOffset, callables, options = {}) {
  const tokens = tokenize(source.slice(0, Math.min(caretOffset, source.length)))
    .filter((token) => token.kind !== "comment");
  let nestedParentheses = 0;
  for (let index = tokens.length - 1; index >= 0; index--) {
    if (tokens[index].text === ")") {
      nestedParentheses++;
      continue;
    }
    if (tokens[index].text !== "(") {
      continue;
    }
    if (nestedParentheses > 0) {
      nestedParentheses--;
      continue;
    }
    const nameToken = tokens[index - 1];
    if (nameToken?.kind !== "identifier") {
      return undefined;
    }
    let symbol;
    if (tokens[index - 2]?.text === ".") {
      const qualifiedEventName = `${tokens[index - 3]?.text ?? ""}.${nameToken.text}`;
      if (callables.has(qualifiedEventName) &&
          (tokens[index - 4]?.text === "on" || tokens[index - 4]?.text === "emit" ||
            tokens[index - 4]?.kind === "identifier")) {
        symbol = callables.get(qualifiedEventName);
      }
      if (symbol) {
        return {
          name: qualifiedEventName,
          openParenthesis: tokens[index].start,
          activeParameter: countActiveParameter(tokens, index + 1),
          symbol
        };
      }
      const receiverType = options.symbols
        ? inferReceiverType(source, nameToken.start, options.symbols)
        : "Any";
      symbol = options.getMember?.(receiverType, nameToken.text);
    } else {
      symbol = callables.get(nameToken.text);
    }
    if (!symbol?.signature) {
      return undefined;
    }
    return {
      name: nameToken.text,
      openParenthesis: tokens[index].start,
      activeParameter: countActiveParameter(tokens, index + 1),
      symbol
    };
  }
  return undefined;
}

function countActiveParameter(tokens, startIndex) {
  const stack = [];
  let activeParameter = 0;
  for (let index = startIndex; index < tokens.length; index++) {
    if (["(", "[", "{"].includes(tokens[index].text)) {
      stack.push(tokens[index].text);
    } else if ([")", "]", "}"].includes(tokens[index].text) && stack.length > 0) {
      stack.pop();
    } else if (tokens[index].text === "," && stack.length === 0) {
      activeParameter++;
    }
  }
  return activeParameter;
}

function hoverDescriptor(descriptor, token) {
  return {
    kind: descriptor.kind === "property" || descriptor.kind === "method" ? descriptor.kind : "callable",
    name: token.text,
    start: token.start,
    end: token.end,
    signature: descriptor.signature,
    documentation: descriptor.documentation,
    parameters: descriptor.parameters ?? [],
    isVariadic: descriptor.isVariadic,
    realTimeSafe: descriptor.realTimeSafe,
    mayAllocate: descriptor.mayAllocate
  };
}

function parameterLabel(parameter, symbol, index) {
  const reference = parameter.reference ?? parameter.isReference ?? false;
  const optional = parameter.optional ? "?" : "";
  const variadic = symbol.isVariadic && index === (symbol.parameters?.length ?? 0) - 1 ? "..." : "";
  const type = parameter.type ?? parameter.typeName ?? "Any";
  return `${reference ? "ref " : ""}${parameter.name}${optional}: ${type}${variadic}`;
}

function isTypeCompletionPosition(prefix) {
  if (isDefiniteTypeCompletionPosition(prefix)) return true;
  if (/(?:^|[\n;{}])\s*(?:(?:var|const)\s+)?[\p{L}_][\p{L}\p{Nd}_]*$/u.test(prefix)) return true;
  const qualified = /(?:^|[\n;{}])\s*(?:(?:var|const)\s+)?([\p{L}_][\p{L}\p{Nd}_]*(?:\.[\p{L}_][\p{L}\p{Nd}_]*)*)$/u.exec(prefix);
  if (!qualified) return false;
  const leaf = qualified[1].split(".").at(-1) ?? "";
  return /^[\p{Lu}_]/u.test(leaf);
}

function isDefiniteTypeCompletionPosition(prefix) {
  const qualifiedType = "[\\p{L}_][\\p{L}\\p{Nd}_]*(?:\\.[\\p{L}_][\\p{L}\\p{Nd}_]*)*";
  const qualifiedTypePrefix = `${qualifiedType}(?:\\.)?`;
  return new RegExp(`:\\s*${qualifiedTypePrefix}$`, "u").test(prefix) || /:\s*$/u.test(prefix) ||
    new RegExp(`\\bis\\s*${qualifiedTypePrefix}$`, "u").test(prefix) || /\bis\s*$/u.test(prefix) ||
    new RegExp(`\\b(?:abstract\\s+)?class\\s+${qualifiedType}\\s+extends\\s*(?:${qualifiedTypePrefix})?$`, "u").test(prefix) ||
    new RegExp(`\\b(?:abstract\\s+class|class|interface)\\s+${qualifiedType}(?:\\s+extends\\s+${qualifiedType})?\\s*:\\s*(?:${qualifiedType}\\s*,\\s*)*(?:${qualifiedTypePrefix})?$`, "u").test(prefix) ||
    insideListTypeArgument(prefix);
}

function insideListTypeArgument(prefix) {
  const tokens = prefix.match(/[\p{L}_][\p{L}\p{Nd}_]*|[<>]/gu) ?? [];
  const stack = [];
  for (let index = 0; index < tokens.length; index++) {
    const token = tokens[index];
    if (token === "<") stack.push(tokens[index - 1]);
    else if (token === ">") stack.pop();
  }
  return stack.includes("List");
}

module.exports = {
  getHoverInfo,
  getSignatureContext,
  isDefiniteTypeCompletionPosition,
  isTypeCompletionPosition,
  parameterLabel
};
