interface Named { name: string }
class User {
  name: string;
  constructor(name: string) { this.name = name; }
}
function hello(one: Named): string { return "hello " + one.name; }
console.log(hello(new User("Ada")));
