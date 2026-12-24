function show(x?: number) {
  if (x) console.log("true"); else console.log("false");
}
const nothing = 0;
show(nothing / nothing);
show(2);
show(0);
show();
