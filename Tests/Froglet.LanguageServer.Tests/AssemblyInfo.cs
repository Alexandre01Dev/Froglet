using Xunit;

// Most tests here spawn a real language server process and talk to it over a pipe. Left
// unbounded, xUnit starts as many of those .NET processes as it has cores, they contend for
// CPU, and a request that normally answers in milliseconds hits the harness's timeout — a
// failure that says nothing about the server and does not reproduce when run alone.
//
// Four was still too many on a busy machine: roughly one run in two failed, on a different
// test each time, always on the slow runs. Two keeps the suite quick and keeps the machine out
// of the experiment.
[assembly: CollectionBehavior(MaxParallelThreads = 2)]
