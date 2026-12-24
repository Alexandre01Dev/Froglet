// The frog of the page. It stands on the wire of the examples and leads the run like a conductor: one beat of its baton for
// each box the tadpole reaches, then a bow. The frog itself is the one of the home page (home/pantin.js).
import { fromHome } from "./compiler.js";
import { calm } from "./dom.js";

const REST = { hh: 238, lean: 3, tete: 6, px: 8, py: 12, ir: 1, m1x: 74, m1y: 150, h1: .1, m2x: -58, m2y: 168, h2: -.1, cb: 0, hx: 0 };
const READY = { hh: 244, lean: -3, tete: 2, px: 10, py: 8, m1x: 196, m1y: 4, h1: .12, m2x: -150, m2y: -18, h2: -.12, cb: -6 };
const DOWN = { hh: 224, lean: 6, tete: 8, m1x: 208, m1y: 92, m2x: -168, m2y: 58 }, UP = { hh: 249, lean: -5, tete: -2, m1x: 178, m1y: -30, m2x: -136, m2y: -74 };
const BOW = { hh: 226, lean: 34, tete: 26, px: 4, py: 16, ferme: 1, m1x: 96, m1y: 150, m2x: -104, m2y: 92, h2: -.16 };
const AWAY = { hh: 222, lean: -9, tete: -9, ir: 1.14, px: -4, py: 4, m1x: 98, m1y: -40, h1: .2, m2x: 70, m2y: -20, h2: .2 };

/** Draws it in an SVG. Answers what it can do: leads(true or false), beat(), oops(). */
export async function conductor(svg) {
    const { pantin, el, met, DEBOUT } = await fromHome("pantin.js");
    svg.setAttribute("viewBox", "-520 30 790 800");
    const frog = pantin(svg, { sol: 800 }), baton = el("g", frog.objet);
    el("path", baton, { d: "M0,0L118,-60", stroke: "#15261D", "stroke-width": 11, "stroke-linecap": "round" });
    el("circle", baton, { cx: 0, cy: 0, r: 15, fill: "#FF6F61" });
    // It looks to the left, where the boxes are.
    Object.assign(frog.P, DEBOUT, REST, { sx: -1 });
    let mood = "rest", pulse = 0, side = 1, until = 0, seen = false, runs = false, last = 0, clock = 0;
    const hand = () => { const [x, y] = frog.mains[0]; met(baton, "transform", `translate(${x.toFixed(1)} ${y.toFixed(1)}) rotate(${(mood === "leads" ? -18 + pulse * 46 : 24).toFixed(1)})`); };
    const draw = (dt) => {
        clock += dt;
        pulse *= Math.exp(-dt * 7);
        if (until && clock > until) { until = 0; mood = "rest"; }
        const breath = Math.sin(clock * 1.7) * 2.4, base = { ...REST, ferme: 0, hh: REST.hh + breath };
        let pose = base;
        if (mood === "leads") {
            const ready = { ...base, ...READY };
            pose = Object.fromEntries(Object.entries({ ...ready, ...DOWN }).map(([key, down]) => [key, (UP[key] ?? ready[key]) + (down - (UP[key] ?? ready[key])) * pulse]));
            pose.cb = side * 7;
        } else if (mood === "bows") pose = { ...base, ...BOW };
        else if (mood === "away") pose = { ...base, ...AWAY };
        frog.vers(pose, dt, mood === "leads" ? 19 : 9);
        frog.pas(dt);
        hand();
    };
    frog.dessine();
    hand();
    if (calm.matches) return { leads() {}, beat() {}, oops() {} };
    const loop = (now) => {
        if (!seen) { runs = false; return; }
        draw(Math.min(.034, (now - last) / 1000 || .016));
        last = now;
        requestAnimationFrame(loop);
    };
    new IntersectionObserver(([one]) => { seen = one.isIntersecting; if (seen && !runs) { runs = true; last = performance.now(); requestAnimationFrame(loop); } }, { rootMargin: "40px" }).observe(svg);
    return {
        leads(yes) { if (yes) { mood = "leads"; until = 0; } else if (mood === "leads") { mood = "bows"; until = clock + 1.1; } },
        beat() { pulse = 1; side = -side; },
        oops() { mood = "away"; until = clock + 1.5; },
    };
}
