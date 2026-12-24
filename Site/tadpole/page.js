// The page /tadpole. Its words are in the page (data-tadpole-words); its stage comes at once, and what is further down comes
// when one gets near it.
import { Stage } from "./editor.js";
import { forgetWidths, wait } from "./dom.js";

/** French holds a sign to the word before it. The build does it in the text of the page (tools/french.mjs), not in these
 *  words; and the ones that go into a program stay as they are. */
const held = (name, text) => (document.documentElement.lang === "fr" && !/^(inn|fliesCaught|leafReach|feedFrog)/.test(name) ? text.replace(/ (?=[:;!?])/g, "\u00a0") : text);
/** data-say-other-functions is say.otherFunctions. */
const say = Object.fromEntries(Object.entries(document.querySelector("[data-tadpole-words]").dataset).filter(([key]) => key.startsWith("say")).map(([key, text]) => [key[3].toLowerCase() + key.slice(4), text]).map(([name, text]) => [name, held(name, text)]));
const place = (id) => document.getElementById(id);
/** Calls f once, when an element is about to be seen. */
function near(element, f) {
    if (!element) return;
    const watch = new IntersectionObserver(([one]) => { if (one.isIntersecting) { watch.disconnect(); f(element); } }, { rootMargin: "500px" });
    watch.observe(element);
}

// The nodes are as wide as their words: the letters first. On a slow line they come after the nodes, which then take their
// width; when they never come, the ones of the computer serve.
const letters = Promise.allSettled(["800 14px Nunito", "600 13px Nunito", '500 12.5px "JetBrains Mono"', '500 11px "JetBrains Mono"'].map((font) => document.fonts.load(font)));
const late = await Promise.race([letters.then(() => false), wait(1500).then(() => true)]);
const stage = new Stage(place("stage"), say);
if (late) letters.then(() => { forgetWidths(); stage.render({ animate: false }); });
const later = (id, file, f) => near(place(id)?.closest("section"), () => import(`./${file}.js`).then((module) => f(module, place(id))).catch((problem) => console.error(problem)));
later("pond", "project/project", ({ Project }, element) => new Project(element.closest("section"), { stage }));
later("letters", "letters", ({ Letters }, element) => new Letters(element, say));
later("proposal", "trial", ({ Trial }, element) => new Trial(element, say));
// The frog stands on the wire of the examples, and leads each run.
const { conductor } = await import("./frog.js");
stage.lead(place("leader"), await conductor(place("leader")));
if (location.hostname === "localhost") window.tadpoleStage = stage; // for whoever tests the page from outside
