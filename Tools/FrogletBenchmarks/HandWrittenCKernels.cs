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
        // The allocation kernel builds a list, which the native runtime has no representation for, so a
        // hand-written counterpart would have to invent one and would no longer be the same program.
        _ => []
    };
}
