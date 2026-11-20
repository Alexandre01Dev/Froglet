namespace FrogletBenchmarks;

/// <summary>
/// The same kernels written by hand in C, as a floor to read the other columns against.
/// </summary>
/// <remarks>
/// <para>
/// A ratio against C# says how Froglet compares with a managed language. A ratio against hand-written C says
/// how much of the distance is the language's representation and how much is simply the work the program
/// does — which is the number that tells you whether an optimisation is worth attempting at all.
/// </para>
/// <para>
/// These are written the way the native backend works, not the way a C programmer would if left alone: the
/// record is a heap cell with a reference count, taken from the same pool, and the arithmetic is checked, so
/// overflow is reported rather than wrapped. A version with plain <c>int64_t</c> locals and no record would
/// be faster and would measure a different program. The one honest difference left is the representation of
/// a field — a typed <c>int64_t</c> here against a 16-byte uniform value in the backend — which is exactly
/// the gap worth knowing.
/// </para>
/// </remarks>
internal static class HandWrittenCKernels
{
    /// <summary>The record kernel, with typed fields on the same reference-counted pooled heap.</summary>
    internal const string Record = """
        #include "froglet-rt.h"

        /* The record a typed layout would produce: its fields are int64_t, not uniform values. The
           reference count and the pool are the backend's own, so the only difference being measured is
           the field representation. */
        typedef struct HandBox {
            int32_t references;
            int32_t field_count;
            const FrogletRecordDef *definition;
            int64_t value;
            int64_t tag;
        } HandBox;

        static const FrogletFieldCheck hand_box_fields[] = {
            { FROGLET_CHECK_EXACT_KIND, FROGLET_INTEGER, false, NULL },
            { FROGLET_CHECK_EXACT_KIND, FROGLET_INTEGER, false, NULL },
        };
        static const FrogletRecordDef hand_box = { "Box", 2, hand_box_fields };

        static HandBox *hand_pool = NULL;

        static inline HandBox *hand_take(void) {
            if (hand_pool != NULL) {
                HandBox *cell = hand_pool;
                hand_pool = (HandBox *)(void *)cell->definition;
                return cell;
            }
            return (HandBox *)malloc(sizeof(HandBox));
        }

        static inline void hand_give(HandBox *cell) {
            cell->definition = (const FrogletRecordDef *)(void *)hand_pool;
            hand_pool = cell;
        }

        int64_t hand_written_kernel(int64_t iterations, FrogletStatus *status) {
            int64_t checksum = 0;
            for (int64_t index = 0; index < iterations; index++) {
                HandBox *box = hand_take();
                box->references = 1;
                box->field_count = 2;
                box->definition = &hand_box;
                box->value = froglet_rem_i64(index, 97, status);
                box->tag = froglet_rem_i64(index, 7, status);
                if (froglet_failed(status)) return 0;

                HandBox *moved = hand_take();
                moved->references = 1;
                moved->field_count = 2;
                moved->definition = &hand_box;
                moved->value = froglet_add_i64(box->value, 1, status);
                moved->tag = box->tag;
                if (froglet_failed(status)) return 0;

                checksum = froglet_add_i64(checksum, box->value, status);
                checksum = froglet_add_i64(checksum, moved->value, status);
                checksum = froglet_add_i64(checksum, moved->tag, status);
                if (froglet_failed(status)) return 0;

                if (--box->references == 0) hand_give(box);
                if (--moved->references == 0) hand_give(moved);
            }
            return checksum;
        }
        """;

    /// <summary>
    /// The record kernel as a C programmer would write it after optimising it by hand: the two records are
    /// gone, their fields kept in locals. This is the honest floor — a ratio against the version above says
    /// Froglet beats C that keeps its records on the heap, and a ratio against this one says whether it has
    /// caught up with C written by someone who noticed the records never escape.
    /// </summary>
    internal const string RecordOptimised = """
        #include "froglet-rt.h"

        int64_t hand_written_kernel(int64_t iterations, FrogletStatus *status) {
            int64_t checksum = 0;
            for (int64_t index = 0; index < iterations; index++) {
                int64_t box_value = froglet_rem_i64(index, 97, status);
                int64_t box_tag = froglet_rem_i64(index, 7, status);
                int64_t moved_value = froglet_add_i64(box_value, 1, status);
                int64_t moved_tag = box_tag;
                checksum = froglet_add_i64(checksum, box_value, status);
                checksum = froglet_add_i64(checksum, moved_value, status);
                checksum = froglet_add_i64(checksum, moved_tag, status);
                if (froglet_failed(status)) return 0;
            }
            return checksum;
        }
        """;

    /// <summary>The state kernel as a C programmer would write it: three locals, the same checked updates.</summary>
    internal const string State = """
        #include "froglet-rt.h"

        int64_t hand_written_kernel(int64_t iterations, FrogletStatus *status) {
            int64_t position = 0, velocity = 1, steps = 0;
            for (int64_t index = 0; index < iterations; index++) {
                position = froglet_add_i64(position, velocity, status);
                steps = froglet_add_i64(steps, 1, status);
                if (position > 1000) velocity = -1;
                if (position < 0) velocity = 1;
                if (froglet_failed(status)) return 0;
            }
            return froglet_add_i64(froglet_mul_i64(position, 1000000, status), steps, status);
        }
        """;

    /// <summary>
    /// The step kernel as a C programmer would write it: the state is a struct passed and returned by value,
    /// which the compiler keeps in registers once the function is inlined.
    /// </summary>
    internal const string Step = """
        #include "froglet-rt.h"

        typedef struct HandState { int64_t position, velocity, steps; } HandState;

        static HandState hand_step(HandState state, FrogletStatus *status) {
            HandState next = state;
            next.position = froglet_add_i64(state.position, state.velocity, status);
            next.steps = froglet_add_i64(state.steps, 1, status);
            if (next.position > 1000) { next.velocity = -1; return next; }
            if (next.position < 0) { next.velocity = 1; return next; }
            return next;
        }

        int64_t hand_written_kernel(int64_t iterations, FrogletStatus *status) {
            HandState state = { 0, 1, 0 };
            for (int64_t index = 0; index < iterations; index++) {
                state = hand_step(state, status);
                if (froglet_failed(status)) return 0;
            }
            return froglet_add_i64(froglet_mul_i64(state.position, 1000000, status), state.steps, status);
        }
        """;

    /// <summary>
    /// The allocation kernel as a C programmer would write it: the records are gone and the list of three is
    /// an array on the stack.
    /// </summary>
    internal const string Allocation = """
        #include "froglet-rt.h"

        int64_t hand_written_kernel(int64_t iterations, FrogletStatus *status) {
            int64_t checksum = 0;
            for (int64_t index = 0; index < iterations; index++) {
                int64_t box_value = froglet_rem_i64(index, 97, status);
                int64_t box_tag = froglet_rem_i64(index, 7, status);
                int64_t moved_value = froglet_add_i64(box_value, 1, status);
                int64_t items[3] = { box_value, moved_value, box_tag };
                int64_t sum = froglet_add_i64(froglet_add_i64(items[0], items[1], status), items[2], status);
                checksum = froglet_add_i64(checksum, sum, status);
                if (froglet_failed(status)) return 0;
            }
            return checksum;
        }
        """;

    /// <summary>The list kernel by hand: a growable int64_t array, doubled as it fills.</summary>
    internal const string List = """
        #include "froglet-rt.h"

        int64_t hand_written_kernel(int64_t iterations, FrogletStatus *status) {
            int64_t capacity = 4, count = 0;
            int64_t *values = (int64_t *)malloc((size_t)capacity * sizeof(int64_t));
            for (int64_t index = 0; index < iterations; index++) {
                if (count == capacity) {
                    capacity *= 2;
                    values = (int64_t *)realloc(values, (size_t)capacity * sizeof(int64_t));
                }
                values[count++] = froglet_rem_i64(index, 97, status);
            }
            for (int64_t position = 0; position < count; position++)
                values[position] = froglet_mul_i64(values[position], 3, status);
            int64_t checksum = 0;
            for (int64_t position = 0; position < count; position++)
                checksum = froglet_add_i64(checksum, values[position], status);
            free(values);
            return froglet_failed(status) ? 0 : checksum;
        }
        """;

    /// <summary>The particles kernel by hand: a struct array updated in place.</summary>
    internal const string Particles = """
        #include "froglet-rt.h"

        typedef struct HandParticle { int64_t x, velocity; } HandParticle;

        int64_t hand_written_kernel(int64_t iterations, FrogletStatus *status) {
            HandParticle *particles = (HandParticle *)malloc(1000 * sizeof(HandParticle));
            for (int64_t index = 0; index < 1000; index++) {
                particles[index].x = index;
                particles[index].velocity = froglet_sub_i64(froglet_rem_i64(index, 7, status), 3, status);
            }
            int64_t steps = iterations / 1000;
            for (int64_t step = 0; step < steps; step++)
                for (int64_t i = 0; i < 1000; i++)
                    particles[i].x = froglet_add_i64(particles[i].x, particles[i].velocity, status);
            int64_t checksum = 0;
            for (int64_t i = 0; i < 1000; i++)
                checksum = froglet_add_i64(checksum, particles[i].x, status);
            free(particles);
            return froglet_failed(status) ? 0 : checksum;
        }
        """;

    /// <summary>The integer kernel: checked arithmetic in a loop, no record and nothing allocated.</summary>
    internal const string Integer = """
        #include "froglet-rt.h"

        int64_t hand_written_kernel(int64_t iterations, FrogletStatus *status) {
            int64_t checksum = 0;
            for (int64_t index = 0; index < iterations; index++) {
                int64_t remainder = froglet_rem_i64(index, 97, status);
                int64_t scaled = froglet_mul_i64(remainder, 3, status);
                checksum = froglet_add_i64(checksum, scaled, status);
                if (froglet_failed(status)) return 0;
            }
            return checksum;
        }
        """;

    /// <summary>The hand-written counterparts of a kernel, each with the label it is reported under.</summary>
    internal static IReadOnlyList<(string Label, string Source)> GetSources(BenchmarkKernel kernel) => kernel switch
    {
        BenchmarkKernel.Record => [("C by hand, heap records", Record), ("C by hand, optimised", RecordOptimised)],
        BenchmarkKernel.Integer => [("C by hand", Integer)],
        BenchmarkKernel.State => [("C by hand, optimised", State)],
        BenchmarkKernel.Step => [("C by hand, optimised", Step)],
        BenchmarkKernel.Allocation => [("C by hand, optimised", Allocation)],
        BenchmarkKernel.List => [("C by hand", List)],
        BenchmarkKernel.Particles => [("C by hand, struct array", Particles)],
        _ => []
    };
}
