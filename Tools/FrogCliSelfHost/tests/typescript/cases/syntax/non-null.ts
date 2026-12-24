interface Box { inner?: Box; n: number }
const box: Box = { n: 1, inner: { n: 2 } };
const xs: number[] = [5, 6];
console.log(box.inner!.n, xs[0]! + xs[1]!, (box.inner)!.n * 2);
