"use strict";

const ANY = "Any";

function parseTypeReference(tokens, index) {
  if (tokens[index]?.kind !== "identifier") return undefined;
  let name = tokens[index].text;
  let cursor = index + 1;
  if (tokens[cursor]?.text !== "<") return { name, nextIndex: cursor };
  name += "<";
  cursor++;
  let first = true;
  while (cursor < tokens.length && tokens[cursor].text !== ">") {
    const argument = parseTypeReference(tokens, cursor);
    if (!argument) return undefined;
    if (!first) name += ", ";
    name += argument.name;
    cursor = argument.nextIndex;
    first = false;
    if (tokens[cursor]?.text === ",") cursor++;
    else break;
  }
  if (tokens[cursor]?.text !== ">") return undefined;
  return { name: `${name}>`, nextIndex: cursor + 1 };
}

function isListType(typeName) {
  return typeName === "List" || /^List<.+>$/u.test(typeName);
}

function listElementType(typeName) {
  return /^List<(.+)>$/u.exec(typeName)?.[1].trim() ?? ANY;
}

function runtimeType(typeName) {
  return isListType(typeName) ? "List" : typeName;
}

function commonListElementType(left, right) {
  if (left === right) return left;
  if (left === ANY || right === ANY) return ANY;
  if (["Int", "Float"].includes(left) && ["Int", "Float"].includes(right)) return "Float";
  if (["Int", "Float", "Number"].includes(left) && ["Int", "Float", "Number"].includes(right)) {
    return "Number";
  }
  return ANY;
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
  isListType,
  listElementType,
  parseTypeReference,
  runtimeType
};
