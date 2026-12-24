function hello(): void {
  console.log("hello");
}
const on = [1].length === 1;
on ? hello() : undefined;
console.log("end");
