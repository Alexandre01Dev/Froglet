import { program, run, runAsync } from "jump-count";

console.log(run(["a b", "é", 3]).stdout.trim());
const lost = await runAsync(["--fail"], { input: "x".repeat(1000000) });
console.log(lost.status, lost.signal, lost.stdout === "", lost.stderr.split("\n")[0]);
console.log(program.endsWith("jump-count"), (await Promise.all([1, 2, 3].map((count) => runAsync([count])))).map((ended) => ended.stdout.trim()));
for (const wrong of [() => run("a b"), () => run([], { cwd: "/no such folder" })]) {
    try {
        wrong();
    } catch (error) {
        console.log(error.name, error.code ?? error.message);
    }
}
