function land(score: number, points = 3): number {
    return score + points;
}

const total = land(7);
console.log(total);
