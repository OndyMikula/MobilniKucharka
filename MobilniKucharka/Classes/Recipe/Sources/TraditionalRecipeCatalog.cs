namespace MobilniKucharka.Classes.Recipe.Sources
{
    public enum WikiSite { CsWikibooks, EnWikibooks, CsWikipedia }

    public record TraditionalRecipeEntry(string Id, string CzechName, WikiSite Site, string PageTitle, string? EnglishName = null, string? Section = null, bool Searchable = true, string[]? Aliases = null)
    {
        public string Host => Site switch
        {
            WikiSite.CsWikibooks => "cs.wikibooks.org",
            WikiSite.EnWikibooks => "en.wikibooks.org",
            _ => "cs.wikipedia.org"
        };

        public string Language => Site == WikiSite.EnWikibooks ? "en" : "cs";

        public string SourceName => Site switch
        {
            WikiSite.CsWikibooks => "Wikikuchařka (Wikibooks)",
            WikiSite.EnWikibooks => "Wikibooks Cookbook",
            _ => "Wikipedie"
        };

        public string PageUrl =>
            $"https://{Host}/wiki/{string.Join("/", PageTitle.Replace(' ', '_').Split('/').Select(s => Uri.EscapeDataString(s).Replace("%3A", ":").Replace("%28", "(").Replace("%29", ")")))}";
    }

    public static class TraditionalRecipeCatalog
    {
        public static readonly IReadOnlyList<TraditionalRecipeEntry> All =
        [
            // Wikikuchařka (cs.wikibooks)
            new("polevka-z-brambor-a-porku", "Polévka z brambor a pórku", WikiSite.CsWikibooks, "Wikikuchařka/Polévka z brambor a pórku"),
            new("cesnecka", "Česnečka", WikiSite.CsWikibooks, "Wikikuchařka/Česnečka"),
            new("houskove-knedliky", "Houskové knedlíky", WikiSite.CsWikibooks, "Wikikuchařka/Houskové knedlíky"),
            new("jidase", "Jidáše", WikiSite.CsWikibooks, "Wikikuchařka/Jidáše"),
            new("ovocne-knedliky-tvarohove", "Ovocné knedlíky z tvarohového těsta", WikiSite.CsWikibooks, "Wikikuchařka/Ovocné knedlíky z tvarohového těsta"),
            new("ovocne-knedliky-kynute", "Ovocné knedlíky z kynutého těsta", WikiSite.CsWikibooks, "Wikikuchařka/Ovocné knedlíky z kynutého těsta"),
            new("smazeny-syr", "Smažený sýr", WikiSite.CsWikibooks, "Wikikuchařka/Smažený sýr"),
            new("svickova", "Svíčková na smetaně", WikiSite.CsWikibooks, "Wikikuchařka/Svíčková na smetaně"),
            new("sipkova-omacka", "Šípková omáčka", WikiSite.CsWikibooks, "Wikikuchařka/Šípková omáčka"),

            // Cookbook (en.wikibooks)
            new("palacinky", "Palačinky", WikiSite.EnWikibooks, "Cookbook:Palatschinken (Czech/Austrian Crepes)", "Palatschinken (Czech/Austrian Crepes)"),
            new("kyselo", "Kyselo", WikiSite.EnWikibooks, "Cookbook:Kyselo (Czech Sourdough Mushroom Soup)", "Kyselo (Czech Sourdough Mushroom Soup)", Aliases: ["houbová omáčka"]),

            // Wikipedie: články, ne recepty. 
            new("sekana", "Sekaná", WikiSite.CsWikipedia, "Sekaná"),
            new("vepro-knedlo-zelo", "Vepřo knedlo zelo", WikiSite.CsWikipedia, "Vepřo knedlo zelo"),
            new("koprova-omacka", "Koprová omáčka", WikiSite.CsWikipedia, "Koprová omáčka"),
            new("rajska-omacka", "Rajská omáčka", WikiSite.CsWikipedia, "Rajská omáčka"),
            new("nakladany-hermelin", "Nakládaný hermelín", WikiSite.CsWikipedia, "Nakládaný hermelín"),
            new("leco", "Lečo", WikiSite.CsWikipedia, "Lečo", Section: "České lečo"),
            new("moucnik", "Moučník", WikiSite.CsWikipedia, "Moučník"),
            new("vanocni-kapr", "Vánoční kapr", WikiSite.CsWikipedia, "Vánoční kapr"),
            new("rizek", "Řízek", WikiSite.CsWikipedia, "Řízek"),
            new("vanocni-cukrovi", "Vánoční cukroví", WikiSite.CsWikipedia, "Vánoční cukroví"),
            new("vanocka", "Vánočka", WikiSite.CsWikipedia, "Vánočka"),
            new("bramborovy-salat", "Bramborový salát", WikiSite.CsWikipedia, "Bramborový salát", Section: "Typický český bramborový salát"),
            new("bublanina", "Bublanina", WikiSite.CsWikipedia, "Bublanina"),
        ];
    }
}