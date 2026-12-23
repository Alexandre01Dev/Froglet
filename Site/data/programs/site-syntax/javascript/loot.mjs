// Lets a program import a .loot file: node --import ./loot.mjs main.mjs
import { registerHooks } from "node:module";
import { readFileSync } from "node:fs";
import { fileURLToPath } from "node:url";

registerHooks({
    load(url, context, next) {
        if (!url.endsWith(".loot")) return next(url, context);
        const source = readFileSync(fileURLToPath(url), "utf8").trim().split("\n").map((line, i) => {
            const rule = /^drop (\w+) at level (\d+) chance (\d+)%$/.exec(line);
            if (!rule) throw new SyntaxError(`${url}:${i + 1}: not a reward: ${line}`);
            const [, name, level, chance] = rule;
            return `export const ${name} = (level, roll) => level >= ${level} && roll >= 0 && roll < 100 && roll < ${chance};`;
        }).join("\n");
        return { format: "module", source, shortCircuit: true };
    },
});
