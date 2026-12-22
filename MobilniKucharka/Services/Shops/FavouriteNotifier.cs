using Android.App;
using Android.Content;
using AndroidX.Core.App;
using MobilniKucharka.Translation.UI;

namespace MobilniKucharka.Services.Shops
{
    public static class FavouriteNotifier
    {
        private const string ChannelId = "favourite_offers";

        public static void Show(string title, string text, int id)
        {
            try
            {
                var context = Android.App.Application.Context;

                if (OperatingSystem.IsAndroidVersionAtLeast(26))
                {
                    var channel = new NotificationChannel(ChannelId, UiTranslator.Tr("Oblíbené položky z letáků"), NotificationImportance.Default);
                    (context.GetSystemService(Context.NotificationService) as NotificationManager)?.CreateNotificationChannel(channel);
                }

                var launch = context.PackageManager?.GetLaunchIntentForPackage(context.PackageName ?? string.Empty);
                var pending = PendingIntent.GetActivity(context, 0, launch, PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent);

                var notification = new NotificationCompat.Builder(context, ChannelId)
                    .SetContentTitle(title)!
                    .SetContentText(text)!
                    .SetSmallIcon(Android.Resource.Drawable.IcDialogInfo)!
                    .SetContentIntent(pending)!
                    .SetAutoCancel(true)!
                    .Build();

                if (notification != null) NotificationManagerCompat.From(context)?.Notify(id, notification);
            }
            catch (Exception ex)
            {
                AppLog.WriteError(AppErrorCodes.FlyerProvider, "Flyers", "notification failed", ex);
            }
        }
    }
}