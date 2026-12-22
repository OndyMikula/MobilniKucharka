namespace MobilniKucharka.Classes.Navigation
{
    public static class TabEvents
    {
        public static event Action<AppTab>? Activated;

        public static void Raise(AppTab tab) => Activated?.Invoke(tab);
    }
}