using System.Text;
using System.Text.RegularExpressions;

namespace Commsphere;

/// <summary>
/// Turns Party Finder "fancy" text into plain text our fonts can show. Posters use the game's own glyphs
/// (boxed letters, boxed and outlined numbers, arrows) and Unicode styled letters; those come out as "????"
/// anywhere but the game's font. Boxed A-Z become A-Z, numbers become digits, decorations become simple marks.
/// </summary>
public static class PlainText
{
    private static readonly Regex Spaces = new(@"[ \t]{2,}", RegexOptions.Compiled);

    public static string Clean(string? s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var sb = new StringBuilder(s.Length);
        foreach (var ch in s)
        {
            int c = ch;
            if (c >= 0xE071 && c <= 0xE08A) sb.Append((char)('A' + (c - 0xE071)));        // boxed letters A-Z
            else if (c >= 0xE060 && c <= 0xE069) sb.Append((char)('0' + (c - 0xE060)));   // numbers 0-9
            else if (c >= 0xE08F && c <= 0xE0AE) sb.Append(c - 0xE08F);                   // boxed numbers 0-31
            else if (c >= 0xE0E0 && c <= 0xE0E9) sb.Append((char)('0' + (c - 0xE0E0)));   // outlined numbers 0-9
            else if (c >= 0xE0B1 && c <= 0xE0B9) sb.Append((char)('0' + (c - 0xE0B0)));   // instance 1-9
            else if (c >= 0xE0C1 && c <= 0xE0C6) sb.Append(new[] { "I", "II", "III", "IV", "V", "VI" }[c - 0xE0C1]);
            else if (c >= 0xE000 && c <= 0xF8FF)
            {
                sb.Append(c switch
                {
                    0xE070 => "?",  0xE0AF => "+", 0xE0C0 => "*", 0xE06F => ">", 0xE035 => "v",
                    0xE06D => "AM", 0xE06E => "PM", 0xE049 => " gil", 0xE03E => "*",
                    0xE04A => "o",  0xE04B => "[]", 0xE04C => "x", 0xE04D => "^",
                    _ => "",        // other game icons (HQ, cross-world, link markers...) are dropped
                });
            }
            else sb.Append(ch switch
            {
                '\u2665' or '\u2764' or '\u2661' => "<3",
                '\u2605' or '\u2606' or '\u2726' or '\u2727' or '\u272A' or '\u2728' => "*",
                '\u25C6' or '\u25C7' or '\u2666' or '\u2662' or '\u2756' => "\u00B7",
                '\u27A4' or '\u27A5' or '\u279C' or '\u2192' or '\u25B6' or '\u25BA' => ">",
                '\u266A' or '\u266B' or '\u266C' => "~",
                // CJK-style brackets and arrows: the menu fonts have no glyph for them ("?")
                '\u300C' or '\u300E' or '\u3010' or '\u3016' or '\uFF62' => " [",
                '\u300D' or '\u300F' or '\u3011' or '\u3017' or '\uFF63' => "] ",
                '\u300A' or '\u3008' or '\u00AB' => " <<",
                '\u300B' or '\u3009' or '\u00BB' => ">> ",
                '\u21D4' or '\u2194' or '\u27F7' => "<->",
                '\u21D2' or '\u27F9' or '\u2B95' or '\u279D' or '\u2794' => ">",
                '\u2022' or '\u30FB' or '\u2219' => "\u00B7",
                '\u3000' => " ",
                _ => ch.ToString(),
            });
        }
        // styled Unicode letters (bold, script, fullwidth, circled...) back to plain ones
        var plain = sb.ToString().Normalize(NormalizationForm.FormKC);
        return Spaces.Replace(plain, " ").Trim();
    }
}
