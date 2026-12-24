class Token {
  #type: string;
  constructor(text: string) { this.#type = text; }
  get type(): string { return this.#type; }
}
console.log(new Token("word").type);
