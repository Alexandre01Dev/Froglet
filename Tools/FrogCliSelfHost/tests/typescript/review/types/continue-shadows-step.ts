for (let i = 0; i < 3; i++) {
  if (i === 1) {
    const i = "inner";
    console.log(i);
    continue;
  }
  console.log(i);
}
