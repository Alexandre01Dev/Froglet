"use strict";

const ANY = "Any";
const NUMERIC_TYPES = new Map([
  ["Int", { canonical: "Int64", bits: 64, integer: true, signed: true }],
  ["Int8", { canonical: "Int8", bits: 8, integer: true, signed: true }],
  ["Int16", { canonical: "Int16", bits: 16, integer: true, signed: true }],
  ["Int32", { canonical: "Int32", bits: 32, integer: true, signed: true }],
  ["Int64", { canonical: "Int64", bits: 64, integer: true, signed: true }],
  ["Byte", { canonical: "UInt8", bits: 8, integer: true, signed: false }],
  ["UInt8", { canonical: "UInt8", bits: 8, integer: true, signed: false }],
  ["UInt16", { canonical: "UInt16", bits: 16, integer: true, signed: false }],
  ["UInt32", { canonical: "UInt32", bits: 32, integer: true, signed: false }],
  ["UInt64", { canonical: "UInt64", bits: 64, integer: true, signed: false }],
  ["Float", { canonical: "Float64", bits: 64, integer: false, signed: true }],
  ["Float32", { canonical: "Float32", bits: 32, integer: false, signed: true }],
  ["Float64", { canonical: "Float64", bits: 64, integer: false, signed: true }]
]);

function parseTypeReference(tokens, index) {
  if (tokens[index]?.kind !== "identifier") return undefined;
  let name = tokens[index].text;
  let cursor = index + 1;
  while (tokens[cursor]?.text === "." && tokens[cursor + 1]?.kind === "identifier") {
    name += `.${tokens[cursor + 1].text}`;
    cursor += 2;
  }
  let nestedInvalid = false;
  if (tokens[cursor]?.text === "<") {
    name += "<";
    cursor++;
    let first = true;
    while (cursor < tokens.length && tokens[cursor].text !== ">") {
      const argument = parseTypeReference(tokens, cursor);
      if (!argument) return undefined;
      nestedInvalid ||= argument.invalid === true;
      if (!first) name += ", ";
      name += argument.name;
      cursor = argument.nextIndex;
      first = false;
      if (tokens[cursor]?.text === ",") cursor++;
      else break;
    }
    if (tokens[cursor]?.text !== ">") return undefined;
    name += ">";
    cursor++;
  }
  let invalid = false;
  if (tokens[cursor]?.text === "?") {
    name += "?";
    cursor++;
    invalid = true;
    if (tokens[cursor]?.text === "?") {
      name += "?";
      cursor++;
    }
  }
  return {
    name,
    nextIndex: cursor,
    invalid: nestedInvalid || (invalid &&
      (name.endsWith("??") || name === "Null?" || name === "Void?" || name === "var?"))
  };
}

function withoutNullable(typeName) {
  return typeof typeName === "string" && typeName.endsWith("?") ? typeName.slice(0, -1) : typeName;
}

function isListType(typeName) {
  const base = withoutNullable(typeName);
  return base === "List" || /^List<.+>$/u.test(base);
}

function typeArguments(typeName) {
  const base = withoutNullable(typeName);
  const open = base.indexOf("<");
  if (open < 0 || !base.endsWith(">")) return [];
  const inner = base.slice(open + 1, -1);
  const result = [];
  let depth = 0;
  let start = 0;
  for (let index = 0; index < inner.length; index++) {
    if (inner[index] === "<") depth++;
    else if (inner[index] === ">") depth--;
    else if (inner[index] === "," && depth === 0) {
      result.push(inner.slice(start, index).trim());
      start = index + 1;
    }
  }
  if (inner.trim()) result.push(inner.slice(start).trim());
  return result;
}

// The collections beside List and Map. The mutable ones are invariant; the persistent ones are immutable values,
// so their elements (a map's values) may widen, while a map's keys stay exact.
const PERSISTENT_COLLECTIONS = ["PersistentList", "PersistentMap"];
const ELEMENT_COLLECTIONS =
  ["Set", "Deque", "PriorityQueue", "SortedSet", "SortedMap", "SlotMap", ...PERSISTENT_COLLECTIONS];
const MUTABLE_COLLECTIONS = ["List", "Map", ...ELEMENT_COLLECTIONS];

function genericBase(typeName) {
  return withoutNullable(typeName)?.split("<", 1)[0] ?? typeName;
}

function isMapType(typeName) {
  const base = withoutNullable(typeName);
  return base === "Map" || /^Map<.+>$/u.test(base);
}

function mapKeyType(typeName) {
  return typeArguments(typeName)[0] ?? ANY;
}

function mapValueType(typeName) {
  return typeArguments(typeName)[1] ?? ANY;
}

function isOptionalType(typeName) {
  return /^Optional<.+>\??$/u.test(typeName ?? "");
}

function optionalValueType(typeName) {
  return typeArguments(typeName)[0] ?? ANY;
}

function optionalTypeIssue(typeName) {
  if (!isOptionalType(typeName)) return undefined;
  const base = withoutNullable(typeName);
  const args = typeArguments(base);
  if (typeName.endsWith("?")) return "Optional<T> cannot be nullable; use Optional<T> or T?.";
  if (args.length !== 1) return "Optional requires exactly one value type argument.";
  const value = args[0];
  if (value.endsWith("?") || /^Optional</u.test(value) || ["Null", "Void", "Never"].includes(value)) {
    return "Optional<T> cannot contain a nullable, Optional, Null, Void, or Never value type.";
  }
  return undefined;
}

function isTypeAssignable(source, target) {
  if (source === target || source === ANY || target === ANY) return true;
  if (isNumericAssignable(source, target)) return true;
  if (source === "Null" && (target?.endsWith("?") || isOptionalType(target))) return true;
  if (isOptionalType(source)) {
    const value = optionalValueType(source);
    if (target === `${value}?`) return true;
    if (isOptionalType(target)) return value === optionalValueType(target);
  }
  if (isOptionalType(target)) {
    const value = optionalValueType(target);
    if (source === `${value}?` || source === value) return true;
  }
  const sourceBase = genericBase(source);
  const targetBase = genericBase(target);
  if (MUTABLE_COLLECTIONS.includes(sourceBase) && MUTABLE_COLLECTIONS.includes(targetBase)) {
    if (sourceBase !== targetBase) return false;
    const sourceArgs = typeArguments(source);
    const targetArgs = typeArguments(target);
    if (!sourceArgs.length || !targetArgs.length) return true;
    if (sourceArgs.length !== targetArgs.length) return false;
    const covariantFrom = PERSISTENT_COLLECTIONS.includes(sourceBase) ? sourceArgs.length - 1 : sourceArgs.length;
    return sourceArgs.every((value, index) => value === targetArgs[index] ||
      index >= covariantFrom && !(NUMERIC_TYPES.has(value) && NUMERIC_TYPES.has(targetArgs[index])) &&
      isTypeAssignable(value, targetArgs[index]));
  }
  return false;
}

function listElementType(typeName) {
  const base = withoutNullable(typeName);
  return /^List<(.+)>$/u.exec(base)?.[1].trim() ?? ANY;
}

function runtimeType(typeName) {
  const base = withoutNullable(typeName);
  if (ELEMENT_COLLECTIONS.includes(genericBase(base))) return genericBase(base);
  return isListType(base) ? "List" : isMapType(base) ? "Map" : isOptionalType(base) ? "Optional" : base;
}

function commonListElementType(left, right) {
  if (left === right) return left;
  if (left === ANY || right === ANY) return ANY;
  const promoted = promoteNumericTypes(left, right);
  if (promoted) return promoted;
  return ANY;
}

function isNumericType(typeName) {
  return typeName === "Number" || NUMERIC_TYPES.has(typeName);
}

function isIntegerType(typeName) {
  return NUMERIC_TYPES.get(typeName)?.integer === true;
}

function isUnsignedIntegerType(typeName) {
  const type = NUMERIC_TYPES.get(typeName);
  return type?.integer === true && type.signed === false;
}

function isNumericAssignable(source, target) {
  if (source === ANY || target === ANY || source === target) return true;
  if (target === "Number") return isNumericType(source);
  const sourceType = NUMERIC_TYPES.get(source);
  const targetType = NUMERIC_TYPES.get(target);
  if (sourceType && targetType) return !targetType.integer || sourceType.integer;
  return target === "Void" && source === "Null";
}

function promoteNumericTypes(leftName, rightName) {
  if (!isNumericType(leftName) || !isNumericType(rightName)) return undefined;
  if (leftName === "Number" || rightName === "Number") return "Number";
  const left = NUMERIC_TYPES.get(leftName);
  const right = NUMERIC_TYPES.get(rightName);
  let canonical;
  if (!left.integer || !right.integer) {
    const floatWidth = Math.max(left.integer ? 0 : left.bits, right.integer ? 0 : right.bits);
    const integerWidth = Math.max(left.integer ? left.bits : 0, right.integer ? right.bits : 0);
    canonical = floatWidth === 64 || integerWidth > 32 ? "Float64" : "Float32";
  } else {
    const width = Math.max(32, left.bits, right.bits);
    if (left.signed === right.signed) {
      canonical = integerTypeName(width, left.signed);
    } else {
      const signed = left.signed ? left : right;
      const unsigned = left.signed ? right : left;
      let signedWidth = Math.max(32, signed.bits);
      if (signedWidth <= unsigned.bits) signedWidth = unsigned.bits < 64 ? 64 : 0;
      canonical = integerTypeName(signedWidth, true);
    }
  }
  if (!canonical) return "Number";
  if (canonical === "Int64" && [leftName, rightName].includes("Int")) return "Int";
  if (canonical === "Float64" && [leftName, rightName].includes("Float")) return "Float";
  return canonical;
}

function numericLiteralFits(literalText, targetType) {
  const type = NUMERIC_TYPES.get(targetType);
  if (!type) return true;
  try {
    if (type.integer) {
      const value = BigInt(literalText);
      const minimum = type.signed ? -(1n << BigInt(type.bits - 1)) : 0n;
      const maximum = type.signed
        ? (1n << BigInt(type.bits - 1)) - 1n
        : (1n << BigInt(type.bits)) - 1n;
      return value >= minimum && value <= maximum;
    }
    const value = Number(literalText);
    return type.bits === 64 || Number.isFinite(value) && Math.abs(value) <= 3.4028234663852886e38;
  } catch {
    return true;
  }
}

function numericRangeDescription(typeName) {
  const type = NUMERIC_TYPES.get(typeName);
  if (!type) return "the supported numeric range";
  if (!type.integer) return `the finite ${type.bits}-bit floating-point range`;
  const minimum = type.signed ? -(1n << BigInt(type.bits - 1)) : 0n;
  const maximum = type.signed
    ? (1n << BigInt(type.bits - 1)) - 1n
    : (1n << BigInt(type.bits)) - 1n;
  return `${minimum} to ${maximum}`;
}

function integerTypeName(bits, signed) {
  if (bits === 32) return signed ? "Int32" : "UInt32";
  if (bits === 64) return signed ? "Int64" : "UInt64";
  return undefined;
}

function instantiateListMember(member, receiverType) {
  if (!isListType(receiverType)) return member;
  const elementType = listElementType(receiverType);
  return {
    ...member,
    signature: member.signature.replace(/\bT\b/gu, elementType),
    returnType: member.returnType === "T" ? elementType : member.returnType,
    parameters: member.parameters?.map((parameter) => ({
      ...parameter,
      type: parameter.type === "T" ? elementType : parameter.type,
      typeName: parameter.typeName === "T" ? elementType : parameter.typeName
    }))
  };
}

function instantiateGenericMember(member, receiverType) {
  if (!member) return member;
  const substitutions = isListType(receiverType)
    ? new Map([["T", listElementType(receiverType)]])
    : isMapType(receiverType)
      ? new Map([["K", mapKeyType(receiverType)], ["V", mapValueType(receiverType)]])
      : isOptionalType(receiverType)
        ? new Map([["T", optionalValueType(receiverType)]])
        : new Map();
  const replace = (value) => {
    if (!value) return value;
    let result = value;
    for (const [key, replacement] of substitutions) {
      result = result.replace(new RegExp(`\\b${key}\\b`, "gu"), replacement);
    }
    return result;
  };
  return {
    ...member,
    signature: replace(member.signature),
    returnType: replace(member.returnType),
    parameters: member.parameters?.map((parameter) => ({
      ...parameter,
      type: replace(parameter.type),
      typeName: replace(parameter.typeName)
    }))
  };
}

function genericTypeMembers(receiverType) {
  const base = runtimeType(receiverType);
  if (base === "Optional") {
    const value = optionalValueType(receiverType);
    return [
      { name: "hasValue", kind: "property", signature: "hasValue: Bool", returnType: "Bool", realTimeSafe: true, mayAllocate: false,
        documentation: "Returns whether this Optional contains a value." },
      { name: "value", kind: "property", signature: `value: ${value}`, returnType: value, realTimeSafe: true, mayAllocate: false,
        documentation: "Returns the contained value; accessing an empty Optional raises a runtime error." },
      { name: "orElse", kind: "method", signature: `orElse(fallback: ${value}): ${value}`, returnType: value,
        parameters: [{ name: "fallback", type: value, typeName: value }], realTimeSafe: true, mayAllocate: false,
        documentation: "Returns the contained value or the supplied fallback." }
    ];
  }
  if (base === "Map" && receiverType !== "Map") {
    const key = mapKeyType(receiverType);
    const value = mapValueType(receiverType);
    return [
      { name: "length", kind: "property", signature: "length: Int", returnType: "Int", realTimeSafe: true, mayAllocate: false,
        documentation: "Returns the number of entries in this Map." },
      { name: "containsKey", kind: "method", signature: `containsKey(key: ${key}): Bool`, returnType: "Bool",
        parameters: [{ name: "key", type: key, typeName: key }], realTimeSafe: true, mayAllocate: false,
        documentation: "Returns whether this Map contains key." },
      { name: "get", kind: "method", signature: `get(key: ${key}, fallback?: ${value}): ${value}?`, returnType: `${value}?`,
        parameters: [{ name: "key", type: key, typeName: key }, { name: "fallback", type: value, typeName: value, optional: true }],
        realTimeSafe: true, mayAllocate: false, documentation: "Returns the value for key, fallback, or null." },
      { name: "set", kind: "method", signature: `set(key: ${key}, value: ${value}): ${value}`, returnType: value,
        parameters: [{ name: "key", type: key, typeName: key }, { name: "value", type: value, typeName: value }],
        realTimeSafe: false, mayAllocate: true, documentation: "Stores a value for key and returns it." },
      { name: "remove", kind: "method", signature: `remove(key: ${key}): Bool`, returnType: "Bool",
        parameters: [{ name: "key", type: key, typeName: key }], realTimeSafe: false, mayAllocate: false,
        documentation: "Removes key and returns whether it existed." },
      { name: "clear", kind: "method", signature: "clear(): Void", returnType: "Void", realTimeSafe: false, mayAllocate: false,
        documentation: "Removes every entry from this Map." }
    ];
  }
  if (base === "List" && receiverType !== "List") {
    const value = listElementType(receiverType);
    return [
      { name: "length", kind: "property", signature: "length: Int", returnType: "Int", realTimeSafe: true, mayAllocate: false },
      { name: "add", kind: "method", signature: `add(value: ${value}): Void`, returnType: "Void",
        parameters: [{ name: "value", type: value, typeName: value }], realTimeSafe: false, mayAllocate: true },
      { name: "removeAt", kind: "method", signature: `removeAt(index: Int): ${value}`, returnType: value,
        parameters: [{ name: "index", type: "Int", typeName: "Int" }], realTimeSafe: false, mayAllocate: false },
      { name: "contains", kind: "method", signature: `contains(value: ${value}): Bool`, returnType: "Bool",
        parameters: [{ name: "value", type: value, typeName: value }], realTimeSafe: false, mayAllocate: false },
      { name: "indexOf", kind: "method", signature: `indexOf(value: ${value}): Int`, returnType: "Int",
        parameters: [{ name: "value", type: value, typeName: value }], realTimeSafe: false, mayAllocate: false },
      { name: "clear", kind: "method", signature: "clear(): Void", returnType: "Void", realTimeSafe: false, mayAllocate: false }
    ];
  }
  return [];
}

module.exports = {
  commonListElementType,
  genericBase,
  genericTypeMembers,
  instantiateGenericMember,
  instantiateListMember,
  isIntegerType,
  isListType,
  isMapType,
  isNumericAssignable,
  isNumericType,
  isOptionalType,
  isUnsignedIntegerType,
  listElementType,
  mapKeyType,
  mapValueType,
  numericLiteralFits,
  numericRangeDescription,
  optionalTypeIssue,
  optionalValueType,
  parseTypeReference,
  promoteNumericTypes,
  runtimeType,
  typeArguments,
  isTypeAssignable,
  withoutNullable
};
