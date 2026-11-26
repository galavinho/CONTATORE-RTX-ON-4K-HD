using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Ripetitore;

/// <summary>Riconosce insulti razzisti, anche scritti con spazi, punti o numeri al posto delle lettere.</summary>
public static class SlurFilter
{
    // Cercati ovunque nel testo compattato (senza spazi/simboli).
    private static readonly string[] Anywhere =
    {
        "nigger", "nigga", "niga", "nigr", "negro", "negri", "negra", "negre",
        "musogiallo", "musigialli", "wetback", "kike", "beaner", "sandnigger",
    };

    // Cercati solo come parola intera (troppo corti, darebbero falsi positivi).
    private static readonly string[] WholeWord =
    {
        "chink", "chinks", "gook", "gooks", "spic", "spics", "coon", "coons",
        "zingaro", "zingari", "zingara", "zingare", "marocchino di merda",
    };

    // Parole innocue che contengono un termine della lista.
    private static readonly string[] Allowed = { "negroni", "negromante", "negrita" };

    public static bool Contains(string input)
    {
        var norm = Normalize(input);
        foreach (var ok in Allowed) norm = norm.Replace(ok, " ");

        // Parole: simboli interni tolti ("n.e.g.r.o" -> "negro"), lettere singole spaziate riunite ("n e g r o").
        var tokens = Regex.Split(norm, "\\s+").Select(t => Regex.Replace(t, "[^a-z]", "")).Where(t => t.Length > 0).ToList();
        var merged = new List<string>();
        var run = new StringBuilder();
        foreach (var t in tokens)
        {
            if (t.Length == 1) { run.Append(t); continue; }
            if (run.Length > 0) { merged.Add(run.ToString()); run.Clear(); }
            merged.Add(t);
        }
        if (run.Length > 0) merged.Add(run.ToString());

        if (merged.Select(Collapse).Any(w => Anywhere.Any(w.Contains))) return true;

        var words = " " + string.Join(' ', merged) + " ";
        return WholeWord.Any(w => words.Contains(" " + w + " "));
    }

    private static string Normalize(string s)
    {
        var sb = new StringBuilder();
        foreach (var ch in s.ToLowerInvariant().Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark) continue;
            sb.Append(ch switch
            {
                '0' => 'o', '1' or '!' or '|' => 'i', '3' => 'e', '4' or '@' => 'a',
                '5' or '$' => 's', '6' or '9' => 'g', '7' => 't', '8' => 'b',
                _ => ch,
            });
        }
        return sb.ToString();
    }

    // "niiiiggggger" -> "niger" ... ma "nigger" serve doppio: comprimi a max 2 ripetizioni.
    private static string Collapse(string s) => Regex.Replace(s, "(.)\\1{2,}", "$1$1");
}
