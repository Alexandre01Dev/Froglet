namespace Froglet.Packages;

/// <summary>The frog drawings shared by the CLI and the registry server's home page (plain ASCII).</summary>
public static class FrogArt
{
    /// <summary>The registry server home page header.</summary>
    public const string RegistryBannerPlain =
        """
             .-.   .-.
            ( o )-( o )
          .-'         '-.
         (   '._____.'   )
          '-..._______..-'
        """;
}

/// <summary>Text helpers that behave the same with or without ICU (the standalone frog runs invariant).</summary>
public static class FrogText
{
    /// <summary>
    /// Lowercases and strips the accents of Latin letters (« Ça Météo » → « ca meteo »). A table rather
    /// than Unicode normalization, so the result never depends on the globalization mode.
    /// </summary>
    public static string Fold(string text)
    {
        System.Text.StringBuilder builder = new(text.Length);
        foreach (char character in text)
        {
            char lower = char.ToLowerInvariant(character);
            switch (lower)
            {
                case 'à' or 'â' or 'ä' or 'á' or 'ã' or 'å': builder.Append('a'); break;
                case 'ç': builder.Append('c'); break;
                case 'é' or 'è' or 'ê' or 'ë': builder.Append('e'); break;
                case 'î' or 'ï' or 'í' or 'ì': builder.Append('i'); break;
                case 'ô' or 'ö' or 'ó' or 'ò' or 'õ' or 'ø': builder.Append('o'); break;
                case 'ù' or 'û' or 'ü' or 'ú': builder.Append('u'); break;
                case 'ÿ' or 'ý': builder.Append('y'); break;
                case 'ñ': builder.Append('n'); break;
                case 'œ': builder.Append("oe"); break;
                case 'æ': builder.Append("ae"); break;
                default: builder.Append(lower); break;
            }
        }
        return builder.ToString();
    }
}
