namespace MobilniKucharka.Classes.Recipe.Sources
{
    public class BakedRecipe
    {
        public string Id { get; set; } = string.Empty;
        public string CzechName { get; set; } = string.Empty;
        public string? EnglishName { get; set; }
        public List<string> Aliases { get; set; } = [];
        public string Language { get; set; } = "cs";
        public string Description { get; set; } = string.Empty;
        public string IngredientsRaw { get; set; } = string.Empty;
        public List<string> Steps { get; set; } = [];
        public string SourceUrl { get; set; } = string.Empty;
        public string Attribution { get; set; } = string.Empty;

        // null = výchozí štítek Traditional Czech, prázdný seznam = bez štítku
        public List<string>? Tags { get; set; }

        public string ImageFile { get; set; } = string.Empty;
        public string ImageAttribution { get; set; } = string.Empty;
    }

    // Jeden řádek traditional_images_cs.json
    public class BakedImage
    {
        public string Id { get; set; } = string.Empty;
        public string File { get; set; } = string.Empty;
        public string Attribution { get; set; } = string.Empty;
        public string Origin { get; set; } = string.Empty;
    }
}