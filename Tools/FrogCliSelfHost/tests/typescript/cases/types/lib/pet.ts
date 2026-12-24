export interface Pet { name: string; speak(): string; }
export const names: string[] = [];
export abstract class Animal implements Pet { name: string; constructor(name: string) { this.name = name; names.push(name); } abstract speak(): string; }
