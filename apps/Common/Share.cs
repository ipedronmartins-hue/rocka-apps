using System;
using Windows.ApplicationModel.DataTransfer;
using Windows.Foundation;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace Rocka
{
    /// <summary>
    /// "Partilhar" the same in every app (docs/melhorias.md, item 12): the phone's own share panel, which lists the Zap, Messaging,
    /// the Cortana's read-later and every other app that takes a link, next to "copiar a ligação". Nothing is sent from here: the
    /// person picks where it goes.
    /// </summary>
    public static class Share
    {
        /// <summary>The system share panel for one link.</summary>
        private static DataTransferManager _manager;
        private static TypedEventHandler<DataTransferManager, DataRequestedEventArgs> _pending;

        public static void Link(string title, string url)
        {
            Uri uri;
            if (string.IsNullOrEmpty(url) || !Uri.TryCreate(url, UriKind.Absolute, out uri)) return;
            DataTransferManager manager = DataTransferManager.GetForCurrentView();
            // one handler at a time: a panel that never asked leaves nothing behind for the next share
            if (_pending != null && _manager != null) { try { _manager.DataRequested -= _pending; } catch (Exception) { } }
            TypedEventHandler<DataTransferManager, DataRequestedEventArgs> once = null;
            once = (s, e) =>
            {
                manager.DataRequested -= once;
                if (object.ReferenceEquals(_pending, once)) _pending = null;
                e.Request.Data.Properties.Title = string.IsNullOrEmpty(title) ? url : title;
                e.Request.Data.SetWebLink(uri);
            };
            _manager = manager;
            _pending = once;
            manager.DataRequested += once;
            try { DataTransferManager.ShowShareUI(); }
            catch (Exception) { manager.DataRequested -= once; _pending = null; }
        }

        /// <summary>A small menu at the button: share through the panel, or copy the link.</summary>
        public static void Menu(FrameworkElement at, string title, string url, Action<string> say)
        {
            if (at == null || string.IsNullOrEmpty(url)) return;
            MenuFlyout menu = new MenuFlyout();
            MenuFlyoutItem share = new MenuFlyoutItem { Text = "partilhar..." };
            share.Click += (s, e) => Link(title, url);
            menu.Items.Add(share);
            MenuFlyoutItem copy = new MenuFlyoutItem { Text = "copiar a ligação" };
            copy.Click += (s, e) =>
            {
                DataPackage package = new DataPackage();
                package.SetText(url);
                Clipboard.SetContent(package);
                if (say != null) say("Ligação copiada.");
            };
            menu.Items.Add(copy);
            menu.ShowAt(at);
        }
    }
}
