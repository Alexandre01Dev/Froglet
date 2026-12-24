import { Animal } from "./pet.ts";
import { describe } from "./describe.ts";
export class Dog extends Animal { speak() { return "Wuff"; } twice() { return describe(this) + describe(this); } }
