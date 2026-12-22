// frog build --lib --for javascript scoring.flet && node javascript/main.mjs
import { Card, podium } from "../build/javascript/scoring/index.mjs";

const kim = new Card("Kim"), lou = new Card("Lou");
console.log(kim.add({ distance: 120, height: 30, clean: true }), "points for", kim.player, kim.medal());
lou.add({ distance: 80, height: 5, clean: false });
console.log("the best first:", podium([lou, kim]));
try {
    lou.add({ distance: -5, height: 0, clean: false });
} catch (foul) {
    console.log(`${foul.code}: ${foul.message}`);
}
