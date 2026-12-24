// How the programs of the stage run, step by step, as frog ran them: a line that is printed, or the number of a mark (walk.js)
// with what a variable is worth. Site/tools/tadpole-check.mjs --frog <path> --write writes this file.
export const RUNS = {
    choice: [[0],[1,"Sleepy"],[2],[4],"Lily naps on a leaf"],
    loop: [[0],[1,"0"],[2],[3],[4,"1"],[5],"Hop! Leaf 1",[3],[4,"2"],[5],"Hop! Leaf 2",[3],[4,"3"],[5],"Hop! Leaf 3",[6],"Lily is across the pond"],
    calls: [[0],[1,"4"],[2],[5],[6,"4"],[7,"3"],[8],[3,"12"],[4],"Lily catches 12 flies"],
    files: [[0],[1,"2"],[2],[5],[6,"2"],[7],[3],"Lily lands on leaf 2"],
    mistake: [[0],[1,"Mint"],[2],[3,"2"],[4],[5],[6,"Mint"],[7,"2"],[8],"Mint eats 2 flies"],
};
