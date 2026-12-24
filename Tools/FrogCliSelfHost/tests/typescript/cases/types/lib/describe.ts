import { type Pet, names } from "./pets.ts";
export function describe(pet: Pet): string { return pet.name + " says " + pet.speak() + " " + names.length; }
