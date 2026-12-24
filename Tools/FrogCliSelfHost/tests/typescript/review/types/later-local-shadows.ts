const label = "global";
function run() {
  const show = () => { console.log(label); };
  const label = "local";
  show();
}
run();
console.log(label);
