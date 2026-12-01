import { h, render } from "preact";
import { useState, useEffect } from "preact/hooks";
function App() {
  const [count, setCount] = useState(0), [clock, setClock] = useState(0);
  useEffect(() => { const t = setInterval(() => setClock(c => c + 1), 1000); console.log("the counter page started"); return () => clearInterval(t); }, []);
  const increment = () => setCount(c => { const n = c + 1; if (n % 5 === 0) console.log("message milestone " + n); return n; });
  const reset = () => { setCount(0); console.log("reset from reset"); };
  return [
    h("h1", null, "Froglet counter"),
    h("div", { id: "count" }, "Count: " + count),
    h("div", { class: "row" },
      h("button", { id: "increment", onClick: increment }, "Add one"),
      h("button", { id: "reset", onClick: reset, disabled: count === 0 }, "Reset")),
    h("div", { class: "meta" }, h("span", { id: "status" }, "Preact logic running"), h("span", { id: "clock" }, clock + " s"))
  ];
}
render(h(App), document.getElementById("app"));
