namespace MobilniKucharka.Services
{
    // Každý řádek chyby/přeskočení v logu má jeden z těchto kódů
    public static class AppErrorCodes
    {
        // Síť (sdílené)
        public const string NetTimeout = "MK-NET-TO";
        public const string NetUnreachable = "MK-NET-UN";
        public const string NetException = "MK-NET-EX";
        public const string NetCancelled = "MK-NET-CANCEL";
        public const string Http429 = "MK-HTTP-429";
        public const string Http4xx = "MK-HTTP-4XX";
        public const string Http5xx = "MK-HTTP-5XX";
        public const string HttpEmptyBody = "MK-HTTP-0";

        // Služby
        public const string DeepLKey = "MK-DEEPL-KEY";
        public const string DeepLQuota = "MK-DEEPL-QTA";
        public const string DeepLHttp = "MK-DEEPL-HTTP";
        public const string DeepLEcho = "MK-DEEPL-ECHO";
        public const string SpoonacularQuota = "MK-SPN-QTA";
        public const string SpoonacularHttp = "MK-SPN-HTTP";
        public const string SpoonacularJson = "MK-SPN-JSON";
        public const string MealDbHttp = "MK-MEAL-HTTP";
        public const string MealDbJson = "MK-MEAL-JSON";
        public const string NutritionixKey = "MK-NIX-KEY";
        public const string NutritionixHttp = "MK-NIX-HTTP";
        public const string NutritionixJson = "MK-NIX-JSON";
        public const string OffHttp = "MK-OFF-HTTP";
        public const string OffJson = "MK-OFF-JSON";
        public const string CsuHttp = "MK-CSU-HTTP";
        public const string CsuParse = "MK-CSU-PARSE";
        public const string UpdateHttp = "MK-UPD-HTTP";
        public const string UpdateJson = "MK-UPD-JSON";
        public const string ShareHttp = "MK-SHARE-HTTP";
        public const string ShareJson = "MK-SHARE-JSON";
        public const string ShareIo = "MK-SHARE-IO";
        public const string ShareCrypto = "MK-SHARE-CRY";
        public const string FeedbackConfig = "MK-FB-CFG";
        public const string FeedbackHttp = "MK-FB-HTTP";
        public const string WikiHttp = "MK-WIKI-HTTP";
        public const string WikiParse = "MK-WIKI-PARSE";
        public const string FlyerProvider = "MK-FLY-PROV";
        public const string UiShops = "MK-UI-SHOPS";

        // Lokální data
        public const string DbInit = "MK-DB-INIT";
        public const string DbCrud = "MK-DB-CRUD";
        public const string DbSearch = "MK-DB-SEARCH";
        public const string DbCache = "MK-DB-CACHE";
        public const string DbCleanup = "MK-DB-CLEAN";
        public const string DbShopping = "MK-DB-SHOP";
        public const string DbTranslation = "MK-DB-TRANS";

        // Obrázky a soubory
        public const string ImgPick = "MK-IMG-PICK";
        public const string ImgPermission = "MK-IMG-PERM";
        public const string ImgResize = "MK-IMG-RESIZE";
        public const string ImgThumbnail = "MK-IMG-THUMB";
        public const string ImgRead = "MK-IMG-READ";

        // Záloha, import, recepty
        public const string BackupExport = "MK-BKP-EXPORT";
        public const string BackupImport = "MK-BKP-IMPORT";
        public const string OnboardingImport = "MK-ONB-IMPORT";
        public const string RecipeJson = "MK-RCP-JSON";

        // UI a platforma
        public const string UiSearch = "MK-UI-SEARCH";
        public const string UiDetail = "MK-UI-DETAIL";
        public const string UiCreate = "MK-UI-CREATE";
        public const string UiSettings = "MK-UI-SETTINGS";
        public const string UiBookmark = "MK-UI-BOOKMARK";
        public const string UiShopping = "MK-UI-SHOP";
        public const string UiTheme = "MK-UI-THEME";
        public const string UiJs = "MK-UI-JS";
        public const string MailNotSupported = "MK-MAIL-NOSUP";
        public const string MailSend = "MK-MAIL-SEND";
        public const string LicenseRead = "MK-LIC-READ";
        public const string TranslatorLoad = "MK-TR-UI";
        public const string EquipmentJson = "MK-EQ-JSON";

        // Celá aplikace
        public const string Unhandled = "MK-UNHANDLED";
        public const string TaskUnobserved = "MK-TASK-UNOBS";
        public const string AlertErrors = "MK-ALERT-ERR";
        public const string AlertLatency = "MK-ALERT-LAT";
        public const string LogIo = "MK-LOG-IO";
        public const string DeviceInfo = "MK-DEV-INFO";
    }
}