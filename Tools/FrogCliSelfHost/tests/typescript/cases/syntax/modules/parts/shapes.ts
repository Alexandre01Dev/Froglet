console.log("shapes");
export interface Square { side: number }
export const unit = 1;
function area(square: Square): number { return square.side * square.side; }
export { area };
