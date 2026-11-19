import { run } from "./demo.mjs";

const button = document.querySelector("#run-demo");
const output = document.querySelector("#output");

button.addEventListener("click", () => {
    output.textContent = "";
    try {
        run((chunk) => {
            output.textContent += chunk;
        });
    } catch (error) {
        output.textContent += `Erreur JavaScript : ${String(error?.message ?? error)}`;
    }
});
