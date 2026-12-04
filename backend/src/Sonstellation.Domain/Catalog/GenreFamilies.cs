namespace Sonstellation.Domain.Catalog;

/// <summary>
/// FR-012: node colour = primary genre family. Classifies a MusicBrainz genre name into a family by ordered keyword rules; the first matching
/// rule wins, so the more specific families come first ("pop punk" → Punk, "rap metal" → Metal). Versioned: a change of rules or order is a
/// new <see cref="Version"/> and re-colours the graph on the next import.
/// </summary>
public static class GenreFamilies
{
    public const string Version = "genre-family-v1";

    private static readonly (GenreFamily Family, string[] Keywords)[] Rules =
    [
        (GenreFamily.Metal, ["metal", "grindcore", "djent", "metalcore", "deathcore"]),
        (GenreFamily.Punk, ["punk", "hardcore", "emo", "oi!", "riot grrrl"]),
        (GenreFamily.HipHop, ["hip hop", "hip-hop", "rap", "trap", "grime", "drill", "boom bap"]),
        (GenreFamily.Jazz, ["jazz", "bebop", "swing", "big band", "bossa nova"]),
        (GenreFamily.Blues, ["blues", "boogie-woogie"]),
        (GenreFamily.SoulRnB, ["soul", "r&b", "rhythm and blues", "funk", "motown", "gospel", "disco", "new jack swing"]),
        (GenreFamily.Reggae, ["reggae", "dub", "ska", "rocksteady", "dancehall"]),
        (GenreFamily.Latin, ["latin", "salsa", "samba", "cumbia", "reggaeton", "bachata", "merengue", "tango", "mpb", "forró", "corrido"]),
        (GenreFamily.Classical, ["classical", "baroque", "opera", "symphon", "romantic era", "chamber music", "choral", "renaissance", "contemporary classical", "minimalism"]),
        (GenreFamily.Electronic, ["electronic", "techno", "house", "trance", "ambient", "edm", "drum and bass", "dubstep", "jungle", "idm", "synth", "electro", "breakbeat", "garage", "downtempo", "trip hop", "industrial", "chiptune", "vaporwave"]),
        (GenreFamily.Country, ["country", "bluegrass", "americana", "honky tonk", "western swing"]),
        (GenreFamily.Folk, ["folk", "singer-songwriter", "celtic", "sea shanty"]),
        (GenreFamily.World, ["afrobeat", "highlife", "k-pop", "j-pop", "bhangra", "flamenco", "fado", "klezmer", "qawwali", "soukous", "mbalax", "gamelan", "rai", "world"]),
        (GenreFamily.Pop, ["pop", "schlager", "chanson", "easy listening", "adult contemporary", "yacht rock"]),
        (GenreFamily.Rock, ["rock", "grunge", "shoegaze", "post-punk", "new wave", "britpop", "psychedelic", "progressive", "krautrock", "surf", "garage rock", "rockabilly", "indie", "alternative", "noise", "math", "stoner", "desert", "space rock"]),
    ];

    /// <summary>Family of a genre name; <see cref="GenreFamily.Other"/> when no rule matches. Case-insensitive, culture-invariant.</summary>
    public static GenreFamily Classify(string genre)
    {
        ArgumentNullException.ThrowIfNull(genre);
        var name = genre.Trim().ToLowerInvariant();
        foreach (var (family, keywords) in Rules)
        {
            if (keywords.Any(k => ContainsWord(name, k))) return family;
        }

        return GenreFamily.Other;
    }

    // Whole-word match, so "rap" does not match "trap"-free words like "grape" and "emo" does not match "demo".
    private static bool ContainsWord(string text, string keyword)
    {
        var start = 0;
        while ((start = text.IndexOf(keyword, start, StringComparison.Ordinal)) >= 0)
        {
            var end = start + keyword.Length;
            var leftOk = start == 0 || !char.IsLetter(text[start - 1]);
            var rightOk = end == text.Length || !char.IsLetter(text[end]);
            if (leftOk && rightOk) return true;
            start++;
        }

        return false;
    }
}
