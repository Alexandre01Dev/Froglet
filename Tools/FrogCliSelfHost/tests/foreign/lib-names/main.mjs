import { isDeepStrictEqual as same } from "node:util";
import * as names from "./out/javascript/names/index.mjs";
import { Action, Box, Given, Kind, Native, Object, Reader } from "./out/javascript/names/index.mjs";

const held = new Object();
held.handle = 4;
console.log(names.call(1, 2, 3), Object.make(9), held.object(), `${new Box(held)}`);
console.log(names.bytes([1, 2], { a: 1 }, { type: "x", self: 5, class: 1 }, Buffer.from("abc")), names.bytes([], new Map(), null, new Uint8Array()));
console.log(names.each((count, text) => count * 10 + text.length, { value: [1, 2, 3], from: { type: "ab", self: 0, class: 0 } }, { out: 7, own: true }));
console.log(names.keep(() => null, held).object(), names.keep(() => new Object(), held).object());
console.log(same(names.go(Action.Go(Kind.Some)), Action.Then(Action.Go(Kind.Some))), same(names.go(Action.Stop), Action.Then(Action.Stop)), same(names.go(Action.None), Action.Then(Action.None)));
const option = { some: 3, box: [] };
console.log(names.options(option).length, names.options(option)[1].box[0].some, names.options({ some: null, box: [] })[0].some === null);
console.log(names.name("x", Kind.Default), names.self(new Reader(), true, 0.5), new Given().constructor.name, new Native().constructor.name);
