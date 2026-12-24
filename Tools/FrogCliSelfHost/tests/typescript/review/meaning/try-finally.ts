function run(): void {
  try {
    throw new Error("no");
  } catch (e) {
    console.log("caught");
  } finally {
    console.log("last");
  }
}
run();
