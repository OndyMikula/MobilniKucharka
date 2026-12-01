namespace MobilniKucharka.Services
{
    public static class DevMode
    {
        private const string Key = "IsDeveloperMode";

        public static event Action? Changed;

        public static bool IsEnabled => Preferences.Default.Get(Key, false);

        public static void Set(bool enabled)
        {
            Preferences.Default.Set(Key, enabled);
            Changed?.Invoke();
        }
    }
}