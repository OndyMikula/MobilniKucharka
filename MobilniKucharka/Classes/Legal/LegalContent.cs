namespace MobilniKucharka.Classes.Legal
{
    public static class LegalContent
    {
        public const string LicenseFileUrl = "https://github.com/OndyMikula/MobilniKucharka/blob/main/LICENSE";
        public const string SourceCodeUrl = "https://github.com/OndyMikula/MobilniKucharka";

        public static string GetTitle(LegalDocumentType type) => type switch
        {
            LegalDocumentType.TermsOfService => "Terms of Service",
            LegalDocumentType.PrivacyPolicy => "Privacy Policy",
            LegalDocumentType.ThirdPartyNotices => "Third-Party Sources & Licenses",
            _ => string.Empty
        };

        public static List<LegalSection> GetSections(LegalDocumentType type) => type switch
        {
            LegalDocumentType.TermsOfService => TermsOfService(),
            LegalDocumentType.PrivacyPolicy => PrivacyPolicy(),
            LegalDocumentType.ThirdPartyNotices => ThirdPartyNotices(),
            _ => []
        };

        private static List<LegalSection> TermsOfService() =>
        [
            new() { Heading = "About the app", Body = "Mobilní Kuchařka (\"Mobile Cookbook\") is a personal, non-commercial project built by a single developer. The app is distributed via Google Play (currently as a closed alpha test for invited testers) and via GitHub Releases. By using the app, you agree to these terms." },
            new() { Heading = "Provided \"as is\"", Body = "The app is provided without any warranty, \"as is\". In particular, grocery cost estimates (based on Czech Statistical Office open data, dataset CEN02) and nutrition estimates are approximate and may not match real prices or the exact nutritional content of specific products. Any value marked \"Estimate\" is always approximate only." },
            new() { Heading = "Recipes and third-party content", Body = "Recipes imported from external sources (TheMealDB, Spoonacular) and recipes shared by other users of the app come from third parties. The developer does not guarantee their accuracy, completeness, or that they don't infringe on anyone's rights. The user who created or shared a recipe is solely responsible for its content." },
            new() { Heading = "Availability and changes", Body = "As a one-person hobby project, the app may be changed, paused, or discontinued at any time, without prior notice. Features that depend on external APIs (DeepL, TheMealDB, Spoonacular, Nutritionix, Open Food Facts, the Czech Statistical Office) may stop working if those services change or shut down." },
            new() { Heading = "Limitation of liability", Body = "To the maximum extent permitted by law, the developer is not liable for any damages arising from use of the app, including (but not limited to) damages caused by inaccurate price or nutrition estimates." },
            new() { Heading = "Governing law", Body = "These terms are governed by the laws of the Czech Republic." },
            new() { Heading = "Contact", Body = "Questions about these terms can be sent to: devzoufaly@gmail.com" }
        ];

        private static List<LegalSection> PrivacyPolicy() =>
        [
            new() { Heading = "Overview", Body = "Mobilní Kuchařka has no server of its own and no account/login system. All your data (recipes, bookmarks, settings, photos) is stored ONLY locally on your device, in an SQLite database inside the app's own folder. The developer has no access to it. When you export your data you choose exactly which files to export, including the diagnostic log (timestamps, error codes and an anonymous installation ID); an exported log contains the same kind of lines a bug report includes, and what happens to an exported file afterwards is up to you." },
            new() { Heading = "Data sent to third parties", Body = "Some features send specific data to external services, always only what's needed for that feature:\n• Recipe search and import (TheMealDB, Spoonacular) - sends the search text/recipe name.\n• Traditional Czech recipes (Wikimedia) - the app requests the recipe page by its title; no personal data is sent.\n• Nutrition lookup (Nutritionix) - sends the ingredient text.\n• Barcode food lookup (Open Food Facts) - sends the barcode.\n• Interface and recipe translation (DeepL) - sends the text being translated.\n• Sharing a recipe via link - the recipe (including any photo) is encrypted on your device before upload, and only the encrypted data is stored in a public GitHub repository (for up to 24 hours, or until the link is opened), then deleted. The decryption key is part of the link itself and is never sent to GitHub, so anyone who has the complete link can open the recipe - share it only with people you trust.\n• Reporting a bug or suggesting an idea from within the app - the text you write, along with the app version, language, technical device details (device model, Android version, screen size, WebView version, network type, and similar - no unique device identifiers), and an email address if you choose to provide one, is sent to the developer's email address through a small automated process hosted on GitHub (GitHub Actions). No public GitHub post is created. Providing your email is entirely optional and is only used so the developer can reply to you.\n• Update checks (GitHub installs only) - contact the public GitHub API without sending any personal data.\n• Store flyers - opening a flyer loads the store's official website inside the app. The store processes that visit under its own privacy policy. Your selected stores are kept only on your device.\n• Google Play - if you install the app from Google Play, Google may collect installation, crash and performance data under its own privacy policy. The developer sees only aggregated reports.\nThese services process data under their own privacy policies, which the developer has no control over." },            
            new() { Heading = "Tracking and ads", Body = "The app contains no ads, no tracking tools, and no user behavior analytics." },
            new() { Heading = "Children", Body = "The app isn't specifically targeted at children, but it doesn't contain inappropriate content. Parents should supervise use by minors, particularly regarding the recipe link-sharing feature." },
            new() { Heading = "Deleting your data", Body = "You can delete all local data by uninstalling the app, or by deleting individual recipes/bookmarks directly within the app." },
            new() { Heading = "Contact", Body = "Questions about data handling: devzoufaly@gmail.com" }
        ];

        private static List<LegalSection> ThirdPartyNotices() =>
        [
            new() { Heading = "Wikibooks & Wikipedia", Body = "Traditional Czech recipes come from Czech Wikibooks (Wikikuchařka), English Wikibooks (Cookbook) and Czech Wikipedia. Their text is available under the Creative Commons Attribution-ShareAlike license (CC BY-SA); authors are listed in each page's history. Every such recipe shows its source and license, and keeps them when shared. Photos come from Wikimedia projects (including Wikimedia Commons) under free licenses (CC BY, CC BY-SA or public domain); the author and license of each photo are shown with its recipe. If you modify one and share it, your changes stay under CC BY-SA. The app is not affiliated with the Wikimedia Foundation." },
            new() { Heading = "Czech Statistical Office (ČSÚ)", Body = "Average grocery prices are based on the CEN02 open dataset published by the Czech Statistical Office under an open-data license. The app is not an official ČSÚ product." },
            new() { Heading = "TheMealDB", Body = "Recipes and recipe images come from the public TheMealDB API (themealdb.com). The app is not affiliated with TheMealDB." },
            new() { Heading = "Spoonacular", Body = "Recipes, nutrition data, and preparation times come from the Spoonacular API (spoonacular.com), used in accordance with their developer terms." },
            new() { Heading = "Nutritionix", Body = "Natural-language ingredient parsing for nutrition estimates uses the Nutritionix API (nutritionix.com)." },
            new() { Heading = "Open Food Facts", Body = "Barcode-based food lookup uses the open Open Food Facts database (openfoodfacts.org), licensed under the Open Database License (ODbL)." },
            new() { Heading = "DeepL", Body = "Interface and recipe content translation is provided by the DeepL SE API (deepl.com)." },
            new() { Heading = "GitHub", Body = "Update checks, temporary recipe link-sharing, and delivering in-app bug reports and ideas to the developer's email use the public GitHub API and GitHub Actions (github.com), operated by GitHub, Inc." },
            new() { Heading = "Retail chains", Body = "Store flyers are the official pages of the respective chains (Kaufland, Lidl, Penny, Globus, Billa, Tesco, Albert) opened in an in-app browser. The app is not affiliated with these companies. Their names and logos belong to their owners." },
            new() { Heading = "Notice", Body = "The app is not officially affiliated with, sponsored by, or endorsed by any of the companies or organizations listed above. All trademarks belong to their respective owners." }
        ];
    }
}