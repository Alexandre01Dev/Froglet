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

function listElementType(typeName) {
  const base = withoutNullable(typeName);
  return /^List<(.+)>$/u.exec(base)?.[1].trim() ?? ANY;
}

function runtimeType(typeName) {
  const base = withoutNullable(typeName);
  return isListType(base) ? "List" : base;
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

module.exports = {
  commonListElementType,
  instantiateListMember,
  isIntegerType,
  isListType,
  isNumericAssignable,
  isNumericType,
  isUnsignedIntegerType,
  listElementType,
  numericLiteralFits,
  numericRangeDescription,
  parseTypeReference,
  promoteNumericTypes,
  runtimeType,
  withoutNullable
};
