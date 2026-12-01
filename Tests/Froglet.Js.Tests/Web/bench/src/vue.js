import { createApp, h, ref, onMounted } from "vue";
createApp({
  setup() {
    const count = ref(0), clock = ref(0);
    const increment = () => { count.value++; if (count.value % 5 === 0) console.log("message milestone " + count.value); };
    const reset = () => { count.value = 0; console.log("reset from reset"); };
    onMounted(() => { setInterval(() => clock.value++, 1000); console.log("the counter page started"); });
    return () => [
      h("h1", "Froglet counter"),
      h("div", { id: "count" }, "Count: " + count.value),
      h("div", { class: "row" }, [
        h("button", { id: "increment", onClick: increment }, "Add one"),
        h("button", { id: "reset", onClick: reset, disabled: count.value === 0 }, "Reset")
      ]),
      h("div", { class: "meta" }, [h("span", { id: "status" }, "Vue logic running"), h("span", { id: "clock" }, clock.value + " s")])
    ];
  }
}).mount("#app");
