console.log("clock runs");
let at = 0;
export function stamp(): string { at += 1; return `#${at}`; }
