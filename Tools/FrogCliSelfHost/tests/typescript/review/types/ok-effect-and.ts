const debug = true;
function count(n?: number): void {
  debug && console.log("asked");
  n && console.log("some", n);
  !n && console.log("none");
}
count(2);
count();
count(0);
