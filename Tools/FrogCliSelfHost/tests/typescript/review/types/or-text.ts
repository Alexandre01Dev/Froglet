function hello(name: string) {
  const shown = name || "anonymous";
  console.log("hello " + shown);
}
hello("");
hello("Ada");
