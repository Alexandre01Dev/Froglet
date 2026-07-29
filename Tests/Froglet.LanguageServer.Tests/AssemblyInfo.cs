using Xunit;

// Most tests here spawn a real language server process and talk to it over a pipe. Left
// unbounded, xUnit starts as many of those .NET processes as it has cores, they contend for
// CPU, and a request that normally answers in milliseconds hits the harness's 30 s timeout —
// a failure that says nothing about the server and does not reproduce when run alone.
//
// Four at a time keeps the suite quick without turning the machine into the thing under test.
[assembly: CollectionBehavior(MaxParallelThreads = 4)]
