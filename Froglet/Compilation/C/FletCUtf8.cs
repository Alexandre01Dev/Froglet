using Froglet.Compilation.Il;
using Froglet.Runtime;

namespace Froglet.Compilation.C;

/// <summary>
/// std's UTF-8 natively: <c>text.utf8Length</c>, <c>toUtf8(text)</c> and <c>fromUtf8(bytes)</c>, which give what
/// .NET's Encoding.UTF8 gives the virtual machine — a lone surrogate encoded as U+FFFD (EF BF BD), ill-formed bytes
/// decoded as one U+FFFD per maximal subpart (froglet_text_from_utf8, the decoder a String result of a native
/// function goes through). The encoding is the one a String argument of a native function is copied into
/// (froglet_text_to_cstr), so <c>text.utf8Length</c> is the length a C function receiving <c>text</c> measures.
/// </summary>
internal static class FletCUtf8
{
    /// <summary>The list a byte array is natively: List&lt;UInt8&gt;'s definition in every unit, flet_list_uint8.</summary>
    internal static readonly IlValueType Bytes = IlValueType.FromDynamic(FletTypeFacts.MakeListType(FletTypeFacts.UInt8));

    internal static void Register()
    {
        CNativeFunctions.Register("std.toUtf8", 1,
            new CNativeFunctions.Native([IlValueType.String], Bytes, "froglet_std_to_utf8", TakesStatus: true,
                Definition: Runtime));
        CNativeFunctions.Register("std.fromUtf8", 1,
            new CNativeFunctions.Native([Bytes], IlValueType.String, "froglet_std_from_utf8", TakesStatus: true,
                Definition: Runtime));
    }

    /// <summary>
    /// What <c>text.utf8Length</c> needs, without the List functions: a unit that only measures defines no
    /// flet_list_uint8. Its guard makes the copy <see cref="Runtime"/> carries harmless.
    /// </summary>
    internal const string Measure = """
        #ifndef FROGLET_UTF8_MEASURE
        #define FROGLET_UTF8_MEASURE 1
        /* The code point at *index, which it advances past a surrogate pair; a lone surrogate is U+FFFD. */
        static inline uint32_t froglet_utf8_point(const FrogletString *text, int64_t *index) {
            uint32_t point = froglet_text_unit(text, *index);
            if (point >= 0xD800u && point <= 0xDBFFu && *index + 1 < text->length) {
                uint32_t low = froglet_text_unit(text, *index + 1);
                if (low >= 0xDC00u && low <= 0xDFFFu) {
                    point = 0x10000u + ((point - 0xD800u) << 10) + (low - 0xDC00u);
                    (*index)++;
                }
            }
            (*index)++;
            return point >= 0xD800u && point <= 0xDFFFu ? 0xFFFDu : point;
        }

        /* text.utf8Length: what Encoding.UTF8.GetByteCount counts. */
        FROGLET_MAYBE_UNUSED static int64_t froglet_text_utf8_length(FrogletValue value) {
            const FrogletString *text = froglet_as_text(value);
            /* A narrow String is Latin-1: one byte per unit, two above 0x7F. */
            if (!text->wide) {
                const uint8_t *units = froglet_text_bytes(text);
                int64_t high = 0;
                for (int64_t index = 0; index < text->length; index++)
                    high += units[index] >> 7;
                return text->length + high;
            }
            int64_t bytes = 0;
            for (int64_t index = 0; index < text->length;) {
                uint32_t point = froglet_utf8_point(text, &index);
                bytes += point < 0x80u ? 1 : point < 0x800u ? 2 : point < 0x10000u ? 3 : 4;
            }
            return bytes;
        }
        #endif
        """;

    /// <summary>toUtf8 and fromUtf8, after <see cref="Measure"/>; the unit defines flet_list_uint8 before both.</summary>
    internal const string Runtime = Measure + "\n" + """
        #ifndef FROGLET_UTF8_RT
        #define FROGLET_UTF8_RT 1
        /* toUtf8(text): a new List<UInt8> of what Encoding.UTF8.GetBytes writes, U+0000 included. */
        FROGLET_MAYBE_UNUSED static FrogletValue froglet_std_to_utf8(FrogletValue value, FrogletStatus *status) {
            const FrogletString *text = froglet_as_text(value);
            int64_t length = froglet_text_utf8_length(value);
            if (length > INT64_C(2147483591)) {
                froglet_fail(status, FROGLET_OUT_OF_MEMORY, "toUtf8: the String's UTF-8 is longer than a List can hold.");
                return froglet_null();
            }
            FrogletValue result = froglet_list_new(&flet_list_uint8, length, status);
            if (result.kind != FROGLET_LIST)
                return froglet_null();
            FrogletList *list = (FrogletList *)result.payload.reference;
            uint8_t *out = (uint8_t *)list->items;
            int64_t at = 0;
            /* A narrow String: one copy when it is ASCII, else each unit above 0x7F as two bytes. Writing a
             * 5 MB dump went through the general loop below one unit at a time. */
            if (!text->wide) {
                const uint8_t *units = froglet_text_bytes(text);
                if (length == text->length) {
                    if (length > 0)
                        memcpy(out, units, (size_t)length);
                    at = length;
                } else {
                    for (int64_t index = 0; index < text->length; index++) {
                        uint8_t unit = units[index];
                        if (unit < 0x80u) {
                            out[at++] = unit;
                        } else {
                            out[at++] = (uint8_t)(0xC0u | (unit >> 6));
                            out[at++] = (uint8_t)(0x80u | (unit & 0x3Fu));
                        }
                    }
                }
                list->count = at;
                return result;
            }
            for (int64_t index = 0; index < text->length;) {
                uint32_t point = froglet_utf8_point(text, &index);
                if (point < 0x80u) {
                    out[at++] = (uint8_t)point;
                } else if (point < 0x800u) {
                    out[at++] = (uint8_t)(0xC0u | (point >> 6));
                    out[at++] = (uint8_t)(0x80u | (point & 0x3Fu));
                } else if (point < 0x10000u) {
                    out[at++] = (uint8_t)(0xE0u | (point >> 12));
                    out[at++] = (uint8_t)(0x80u | ((point >> 6) & 0x3Fu));
                    out[at++] = (uint8_t)(0x80u | (point & 0x3Fu));
                } else {
                    out[at++] = (uint8_t)(0xF0u | (point >> 18));
                    out[at++] = (uint8_t)(0x80u | ((point >> 12) & 0x3Fu));
                    out[at++] = (uint8_t)(0x80u | ((point >> 6) & 0x3Fu));
                    out[at++] = (uint8_t)(0x80u | (point & 0x3Fu));
                }
            }
            list->count = at;
            return result;
        }

        /* fromUtf8(bytes): Encoding.UTF8.GetString's String, through the decoder native results use. */
        FROGLET_MAYBE_UNUSED static FrogletValue froglet_std_from_utf8(FrogletValue value, FrogletStatus *status) {
            const FrogletList *list = froglet_as_list(value);
            return froglet_text_from_utf8((const uint8_t *)list->items, (size_t)list->count, status);
        }
        #endif
        """;
}
