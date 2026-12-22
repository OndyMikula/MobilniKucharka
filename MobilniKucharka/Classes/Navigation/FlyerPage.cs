using MobilniKucharka.Classes.Shops;

namespace MobilniKucharka.Classes.Navigation
{
    // Nativní stránka s letákem obchodu
    public class FlyerPage : ContentPage
    {
        public FlyerPage(Shop shop)
        {
            Title = shop.Name;
            Content = new WebView { Source = new UrlWebViewSource { Url = shop.FlyerUrl } };
        }
    }
}