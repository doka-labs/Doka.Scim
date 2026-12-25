using System.Collections.Generic;
using System.Linq;

namespace Doka.Scim.Tests.Credentials;

internal static class ScimPasswordVectors
{
    internal static IEnumerable<(string Id, string Input, string? Prepared, bool LengthAccepted)> All()
    {
        yield return ("ascii_length_0", "", null, false);
        yield return ("supplementary_length_0", "", null, false);
        yield return ("ascii_length_14", "qqqqqqqqqqqqqq", "qqqqqqqqqqqqqq", false);
        yield return ("supplementary_length_14", string.Concat(Enumerable.Repeat("\ud83d\ude00", 14)),
            string.Concat(Enumerable.Repeat("\ud83d\ude00", 14)), false);

        yield return ("ascii_length_15", "qqqqqqqqqqqqqqq", "qqqqqqqqqqqqqqq", true);
        yield return ("supplementary_length_15", string.Concat(Enumerable.Repeat("\ud83d\ude00", 15)),
            string.Concat(Enumerable.Repeat("\ud83d\ude00", 15)), true);

        yield return ("ascii_length_1023", new string((char)113, 1023), new string((char)113, 1023), true);
        yield return ("ascii_length_1024", new string((char)113, 1024), new string((char)113, 1024), true);
        yield return ("supplementary_length_1024", string.Concat(Enumerable.Repeat("\ud83d\ude00", 1024)),
            string.Concat(Enumerable.Repeat("\ud83d\ude00", 1024)), true);

        yield return ("ascii_length_1025", new string((char)113, 1025), new string((char)113, 1025), false);
        yield return ("supplementary_length_1025", string.Concat(Enumerable.Repeat("\ud83d\ude00", 1025)),
            string.Concat(Enumerable.Repeat("\ud83d\ude00", 1025)), false);

        yield return ("preserve_case", "PassWORD", "PassWORD", false);
        yield return ("preserve_width", "\uff21", "\uff21", false);
        yield return ("preserve_edges", " qqqqqqqqqqqqq ", " qqqqqqqqqqqqq ", true);
        yield return ("spaces", $"{(char)0x00A0}{(char)0x1680}{(char)0x3000}", "   ", false);
        yield return ("nfc", $"A{(char)0x030A}", "\u00c5", false);
        yield return ("hangul", "\u1100\u1161", "\uac00", false);
        yield return ("middle_dot", "l\u00b7l", "l\u00b7l", false);
        yield return ("middle_dot_upper", "L\u00b7L", null, false);
        yield return ("greek_context", "\u0375\u03b1", "\u0375\u03b1", false);
        yield return ("greek_bad", "\u0375a", null, false);
        yield return ("hebrew_context", "\u05d0\u05f3", "\u05d0\u05f3", false);
        yield return ("hebrew_bad", "a\u05f4", null, false);
        yield return ("katakana_context", "a\u30fb\u30ab", "a\u30fb\u30ab", false);
        yield return ("katakana_bad", "a\u30fb", null, false);
        yield return ("arabic_digits", "\u0661\u0662", "\u0661\u0662", false);
        yield return ("extended_digits", "\u06f1\u06f2", "\u06f1\u06f2", false);
        yield return ("mixed_digits", "\u0661\u06f2", null, false);
        yield return ("virama_zwj", $"\u0915{(char)0x094D}{(char)0x200D}\u0937",
            $"\u0915{(char)0x094D}{(char)0x200D}\u0937", false);

        yield return ("transparent_zwnj", $"\u0628{(char)0x064E}{(char)0x200C}{(char)0x064E}\u0628",
            $"\u0628{(char)0x064E}{(char)0x200C}{(char)0x064E}\u0628", false);

        yield return ("zwnj_bad_left", $"\u0627{(char)0x200C}\u0628", null, false);
        yield return ("zwj_bad", $"a{(char)0x200D}b", null, false);
        yield return ("emoji_zwj", $"\ud83d\udc69{(char)0x200D}\ud83d\udc67", null, false);
        yield return ("no_extra_bidi", "A\u05d0", "A\u05d0", false);
        yield return ("length_after_nfc", string.Concat(Enumerable.Repeat($"e{(char)0x0301}", 15)),
            "\u00e9\u00e9\u00e9\u00e9\u00e9\u00e9\u00e9\u00e9\u00e9\u00e9\u00e9\u00e9\u00e9\u00e9\u00e9", true);

        yield return ("not_graphemes", $"qqqqqqqqqqqqqq{(char)0x0301}", $"qqqqqqqqqqqqqq{(char)0x0301}", true);
        yield return ("short_source", "aaaaaaaaaaaaa\u00df", "aaaaaaaaaaaaa\u00df", false);
        yield return ("long_candidate", "aaaaaaaaaaaaass", "aaaaaaaaaaaaass", true);
        yield return ("fold_does_not_fix_context", "L\u00b7L", null, false);
        yield return ("old_jamo", "\ua960", null, false);
        yield return ("sharp_s", "Stra\u00dfe", "Stra\u00dfe", false);
        yield return ("sigma", "\u03a3\u03c3\u03c2", "\u03a3\u03c3\u03c2", false);
        yield return ("fold_pre_nfd", $"\u03b1{(char)0x0345}{(char)0x0300}", "\u1fb2", false);
        yield return ("turkish", "I\u0130\u0131", "I\u0130\u0131", false);
        yield return ("ligature", "\ufb03", "\ufb03", false);
        yield return ("reject_0x0", $"a{(char)0x0000}b", null, false);
        yield return ("reject_0x9", $"a{(char)0x0009}b", null, false);
        yield return ("reject_0xa", $"a{(char)0x000A}b", null, false);
        yield return ("reject_0xd", $"a{(char)0x000D}b", null, false);
        yield return ("reject_0x85", $"a{(char)0x0085}b", null, false);
        yield return ("reject_0x2028", $"a{(char)0x2028}b", null, false);
        yield return ("reject_0x2029", $"a{(char)0x2029}b", null, false);
        yield return ("reject_0xad", $"a{(char)0x00AD}b", null, false);
        yield return ("reject_0x200b", $"a{(char)0x200B}b", null, false);
        yield return ("reject_0x2060", $"a{(char)0x2060}b", null, false);
        yield return ("reject_0xfeff", $"a{(char)0xFEFF}b", null, false);
        yield return ("reject_0xe000", $"a{(char)0xE000}b", null, false);
        yield return ("reject_0xfdd0", $"a{(char)0xFDD0}b", null, false);
        yield return ("reject_0xfffe", $"a{(char)0xFFFE}b", null, false);
        yield return ("reject_0x10ffff", $"a{(char)0xDBFF}{(char)0xDFFF}b", null, false);
        yield return ("reject_0x378", $"a{(char)0x0378}b", null, false);
        yield return ("reject_0x640", "a\u0640b", null, false);
        yield return ("invalid_utf16_high", $"{(char)0xD800}", null, false);
        yield return ("invalid_utf16_low", $"{(char)0xDC00}", null, false);
        yield return ("invalid_utf16_reversed", $"{(char)0xDC00}{(char)0xD800}", null, false);
        yield return ("invalid_utf16_high_ascii", $"{(char)0xD800}a", null, false);
        yield return ("newer_scalar_0x1e030", "\ud838\udc30", "\ud838\udc30", false);
        yield return ("newer_scalar_0x11380", "\ud804\udf80", "\ud804\udf80", false);
        yield return ("newer_scalar_0x1611e", $"{(char)0xD818}{(char)0xDD1E}", $"{(char)0xD818}{(char)0xDD1E}", false);
        yield return ("newer_scalar_0x1e4ec", $"{(char)0xD839}{(char)0xDCEC}", $"{(char)0xD839}{(char)0xDCEC}", false);
        yield return ("newer_scalar_0x1c89", "\u1c89", "\u1c89", false);
    }
}
