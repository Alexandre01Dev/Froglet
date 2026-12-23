int count = 0;

void bump(int n) {
    for (int i = 0; i < n; i++) count++;
}

void main() throws InterruptedException {
    var threads = new ArrayList<Thread>();
    for (int t = 0; t < 4; t++) threads.add(Thread.ofPlatform().start(() -> bump(200_000)));
    for (var thread : threads) thread.join();
    IO.println(count + " of 800000");
}
