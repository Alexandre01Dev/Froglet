// node page_values.mjs <bundle.js>: runs a `frog build --target web` bundle (tests/PageValues.sh) with the little of a page
// its start-up touches, and the DOM's types as classes: what a page tells a program's own types from.
class Node {
    setAttribute() {}
    getAttribute() { return null; }
    addEventListener() {}
}
class Element extends Node { tagName = "BODY"; }
class Text extends Node { constructor(data) { super(); this.data = data; } }
class DocumentFragment extends Node {}
class Event {}
class Document extends Node {
    documentElement = new Element();
    body = this.documentElement;
    createTextNode(data) { return new Text(data); }
}
Object.assign(globalThis, { Node, Element, Text, DocumentFragment, Event, Document, document: new Document(), window: globalThis,
    addEventListener() {}, matchMedia: () => ({ matches: false, addEventListener() {} }) });
const { pathToFileURL } = await import("node:url");
await import(pathToFileURL(process.argv[2]).href);
