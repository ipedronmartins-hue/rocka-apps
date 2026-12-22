using System;
using System.Collections.Generic;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading.Tasks;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Streams;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media.Imaging;

namespace Mastodon
{
    // Development aid: with demo.flag in LocalState the app runs inside a 360 x 640 sandbox, runs a tour of its pages and saves a PNG of
    // each one (720 x 1280) to LocalState\shots. It lets the interface be checked on the PC without the phone.
    internal static class Shots
    {
        public static bool On;

        public static bool Requested()
        {
            try { return System.IO.File.Exists(System.IO.Path.Combine(ApplicationData.Current.LocalFolder.Path, "demo.flag")); }
            catch (Exception) { return false; }
        }

        // puts the frame in a 360 x 640 black sandbox; returns false when no demo was asked for
        public static bool Wrap(Frame root)
        {
            if (!Requested()) return false;
            On = true;
            Windows.UI.ViewManagement.ApplicationView.GetForCurrentView().SetPreferredMinSize(new Windows.Foundation.Size(320, 500));
            Windows.UI.ViewManagement.ApplicationView.PreferredLaunchWindowingMode = Windows.UI.ViewManagement.ApplicationViewWindowingMode.PreferredLaunchViewSize;
            Windows.UI.ViewManagement.ApplicationView.PreferredLaunchViewSize = new Windows.Foundation.Size(360, 640);
            Window.Current.Content = null;
            Grid sandbox = new Grid
            {
                Width = 360, Height = 640,
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
                Background = new Windows.UI.Xaml.Media.SolidColorBrush(Windows.UI.Colors.Black)
            };
            sandbox.Children.Add(root);
            Window.Current.Content = sandbox;
            return true;
        }

        public static async Task ShotAsync(string name)
        {
            try
            {
                UIElement root = Window.Current.Content;
                RenderTargetBitmap rtb = new RenderTargetBitmap();
                await rtb.RenderAsync(root, 720, 1280);
                IBuffer pixels = await rtb.GetPixelsAsync();
                StorageFolder dir = await ApplicationData.Current.LocalFolder.CreateFolderAsync("shots", CreationCollisionOption.OpenIfExists);
                StorageFile file = await dir.CreateFileAsync(name + ".png", CreationCollisionOption.ReplaceExisting);
                using (IRandomAccessStream stream = await file.OpenAsync(FileAccessMode.ReadWrite))
                {
                    BitmapEncoder enc = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream);
                    enc.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, (uint)rtb.PixelWidth, (uint)rtb.PixelHeight, 96, 96, pixels.ToArray());
                    await enc.FlushAsync();
                }
            }
            catch (Exception ex)
            {
                try { await FileIO.AppendTextAsync(await ApplicationData.Current.LocalFolder.CreateFileAsync("shots-error.txt", CreationCollisionOption.OpenIfExists), name + ": " + ex + "\r\n"); } catch (Exception) { }
            }
        }

        public static async Task DoneAsync()
        {
            await FileIO.WriteTextAsync(await ApplicationData.Current.LocalFolder.CreateFileAsync("shots-done.txt", CreationCollisionOption.ReplaceExisting), "ok");
        }
    }
}
