using System.Globalization;
using Froglet.Compilation.C;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// <c>now()</c> built by <c>frog build --lib</c> (froglet_clock_now): the seconds of the platform's monotonic clock
/// since the first reading, as the virtual machine's FletClock.System counts them, held against the host's own
/// monotonic clock read by the caller around a real sleep. And <c>List.sort</c> called through the library ABI.
/// </summary>
public sealed partial class CLibraryTests
{
    [Fact]
    public void NowReadsTheMonotonicClockInSecondsFromItsFirstReading()
    {
        if (Need(CCompiler(), "C compiler") is not { } compiler)
            return;
        FletCLibraryResult library = Build("""
            /// The seconds since the clock's first reading.
            export fun stamp(): Duration { return now(); }
            /// Two readings in a row never go backwards.
            export fun forward(): Bool {
                var first = now();
                var second = now();
                return second >= first && first >= 0s;
            }
            /// The median of five, after sorting them in place.
            export fun median(): Int {
                List<Int> values = [9, 1, 8, 2, 7];
                values.sort();
                return values[values.length / 2];
            }
            """, "ticks");
        string output = BuildAndRun(compiler, library, """
            #define _POSIX_C_SOURCE 200809L
            #include "ticks.h"
            #include <stdio.h>
            #ifdef _WIN32
            #define WIN32_LEAN_AND_MEAN
            #include <windows.h>
            static double host(void) {
                LARGE_INTEGER ticks, frequency;
                if (!QueryPerformanceFrequency(&frequency) || !QueryPerformanceCounter(&ticks))
                    return -1.0;
                return (double)ticks.QuadPart / (double)frequency.QuadPart;
            }
            #else
            #include <time.h>
            static double host(void) {
                struct timespec now;
                clock_gettime(CLOCK_MONOTONIC, &now);
                return (double)now.tv_sec + (double)now.tv_nsec / 1e9;
            }
            #endif
            int main(void) {
                ticks_runtime *rt = NULL;
                if (ticks_runtime_create(&rt) != 0)
                    return 1;
                double first = -1, second = -1;
                bool forward = false;
                double before = host();
                int a = ticks_stamp(rt, &first);
                #ifdef _WIN32
                Sleep(300);
                #else
                struct timespec pause = { 0, 300000000 };
                nanosleep(&pause, NULL);
                #endif
                int b = ticks_stamp(rt, &second);
                double after = host();
                int c = ticks_forward(rt, &forward);
                int64_t middle = 0;
                int d = ticks_median(rt, &middle);
                printf("%d %d %d %d %d %lld\n", a, b, c, d, forward ? 1 : 0, (long long)middle);
                printf("%.9f %.9f %.9f\n", first, second - first, after - before);
                ticks_runtime_destroy(rt);
                printf("live %llu\n", (unsigned long long)ticks_debug_live_cells());
                return 0;
            }
            """);
        string[] lines = output.Split('\n');
        Assert.Equal(3, lines.Length);
        Assert.Equal("0 0 0 0 1 7", lines[0]);
        Assert.Equal("live 0", lines[2]);
        double[] seconds = lines[1].Split(' ').Select(part => double.Parse(part, CultureInfo.InvariantCulture)).ToArray();
        (double first, double elapsed, double hostElapsed) = (seconds[0], seconds[1], seconds[2]);
        // The first reading is the clock's origin, or just after it; the library's elapsed time is the host's, which
        // contains it, within the few milliseconds the calls and a loaded machine add.
        Assert.InRange(first, 0.0, 2.0);
        Assert.InRange(elapsed, 0.29, hostElapsed + 0.001);
        Assert.InRange(hostElapsed - elapsed, 0.0, 2.0);
    }
}
