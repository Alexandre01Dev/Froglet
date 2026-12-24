// The inn, in the stage at the top of the page: a program among the others, on their wire, once somebody opened one of its
// functions from the pond. Nothing of the stage is written again here.
import { calm, h } from "../dom.js";
import { RUNS } from "../runs.js";

/** Answers open(files, id): puts the inn in the stage, open on that function, and goes up to it. */
export function opener(stage, { say, prints }) {
    const id = "inn", { list, choices, fish, paper, showMe } = stage;
    const bring = (files) => {
        // The tests of the project have nothing to do in the program.
        list.push({ id, entry: "main.flet", files: Object.fromEntries(Object.entries(files).filter(([file]) => !file.endsWith("_test.flet"))), prints });
        Object.assign(stage.say, { [id]: say.inn, wishInn: say.wishInn });
        RUNS[id] = []; // its way is drawn when the compiler has run it
        const choice = h("button", { type: "button", class: "choice-name", "data-example": id, onclick: () => stage.open(id) }, h("i", { class: "choice-pin" }), h("span", {}, say.inn));
        choices.push(choice);
        fish.before(choice);
        // Nobody has to show anything here: the button that does it is for the five others.
        const { open } = stage;
        stage.open = function (which, how) { open.call(this, which, how); showMe.hidden = which === id; if (which === id) { stage.steps = null; stage.unhint(); stage.render({ animate: false }); } };
        // Its files are many: the one that is open comes in sight among them.
        const turn = paper.open;
        paper.open = function (file) { turn.call(this, file); const tab = this.tabs.querySelector('[aria-selected="true"]'); if (tab) this.tabs.scrollTo({ left: tab.offsetLeft - this.tabs.offsetLeft - 60, behavior: calm.matches ? "auto" : "smooth" }); };
    };
    return (files, of) => {
        const [file, name] = of.split("#");
        if (!list.some((one) => one.id === id)) bring(files);
        stage.touch();
        if (stage.example.id !== id) stage.open(id);
        stage.see(file, name);
        scrollTo({ top: stage.element.getBoundingClientRect().top + scrollY - 84, behavior: calm.matches ? "auto" : "smooth" });
        stage.board.items.get(stage.graphs.fun.begin.id)?.focus({ preventScroll: true });
    };
}
