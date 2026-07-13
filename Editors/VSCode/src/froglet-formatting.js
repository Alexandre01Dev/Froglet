"use strict";

const { tokenize } = require("./froglet-symbols");

function indentationEdits(source, indentUnit = "    ") {
  const lines = lineRanges(source);
  const tokens = tokenize(source).filter((token) => token.kind !== "comment" && token.kind !== "string");
  const tokensByLine = lines.map((line) => tokens.filter((token) =>
    token.start >= line.start && token.start < line.contentEnd
  ));
  const edits = [];
  let depth = 0;

  for (let index = 0; index < lines.length; index++) {
    const line = lines[index];
    const text = source.slice(line.start, line.contentEnd);
    if (!text.trim()) {
      continue;
    }
    const structural = tokensByLine[index].filter((token) => ["{", "}", "[", "]"].includes(token.text));
    const leadingClosers = leadingCloserCount(text, structural, line.start);
    const lineDepth = Math.max(0, depth - leadingClosers);
    const existingIndent = /^\s*/u.exec(text)?.[0] ?? "";
    const desiredIndent = indentUnit.repeat(lineDepth);
    if (existingIndent !== desiredIndent) {
      edits.push({ start: line.start, end: line.start + existingIndent.length, newText: desiredIndent });
    }
    const alternateRef = /^(\s*)ref\s+var\s+(?=[\p{L}_][\p{L}\p{Nd}_]*(?:\s*:\s*[^=]+)?\s*=)/u.exec(text);
    if (alternateRef) {
      const modifierStart = line.start + alternateRef[1].length;
      edits.push({
        start: modifierStart,
        end: modifierStart + alternateRef[0].length - alternateRef[1].length,
        newText: "ref "
      });
    }
    const openings = structural.filter((token) => token.text === "{" || token.text === "[").length;
    const closings = structural.filter((token) => token.text === "}" || token.text === "]").length;
    depth = Math.max(0, depth + openings - closings);
  }
  return edits;
}

function leadingCloserCount(lineText, structural, lineStart) {
  const firstContent = lineText.search(/\S/u);
  if (firstContent < 0) {
    return 0;
  }
  let count = 0;
  let expectedOffset = firstContent;
  for (const token of structural) {
    const column = token.start - lineStart;
    if ((token.text === "}" || token.text === "]") && column === expectedOffset) {
      count++;
      expectedOffset++;
    } else if (column >= firstContent) {
      break;
    }
  }
  return count;
}

function lineRanges(source) {
  const result = [];
  let start = 0;
  for (let index = 0; index <= source.length; index++) {
    if (index === source.length || source[index] === "\n") {
      const contentEnd = index > start && source[index - 1] === "\r" ? index - 1 : index;
      result.push({ start, contentEnd, end: index < source.length ? index + 1 : index });
      start = index + 1;
    }
  }
  return result;
}

module.exports = { indentationEdits };
