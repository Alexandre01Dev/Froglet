function area(shape) {
    switch (shape.kind) {
        case "circle": return 3 * shape.r * shape.r;
    }
}

console.log(area({ kind: "square", side: 2 }));
