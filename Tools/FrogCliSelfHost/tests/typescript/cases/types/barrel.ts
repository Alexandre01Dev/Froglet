import { Dog, Cat, names, type Pet } from "./lib/pets.ts";
import { describe } from "./lib/describe.ts";
const pets: Pet[] = [new Dog("Rex"), new Cat("Tom")];
for (const pet of pets) console.log(describe(pet));
console.log(names.length, names.join());
