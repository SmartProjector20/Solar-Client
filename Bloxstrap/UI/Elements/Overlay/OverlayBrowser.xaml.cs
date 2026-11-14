using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace Bloxstrap.UI.Elements.Overlay
{
    /// <summary>
    /// A web browser for the overlay's Browser window, built on the WebView2 runtime that comes with Windows.
    /// </summary>
    /// <remarks>
    /// The overlay is a transparent (layered) window, which can't show other windows inside it, so the usual WebView2
    /// control, which is one, would never appear. <see cref="WebView2CompositionControl"/> renders the page into WPF instead.
    ///
    /// Nothing is started until the window is first opened, as the browser runs as a handful of processes of its own.
    /// </remarks>
    public partial class OverlayBrowser : IDisposable
    {
        public const string HomePage = "https://www.roblox.com/home";

        private const string SearchUrl = "https://www.google.com/search?q=";

        private static readonly (string Name, string Url)[] BookmarkList =
        {
            ("Roblox", "https://www.roblox.com/home"),
            ("Rolimons", "https://www.rolimons.com/"),
            ("YouTube", "https://www.youtube.com/"),
            ("Google", "https://www.google.com/")
        };

        private WebView2CompositionControl? _webView;
        private bool _isStarting;
        private bool _isDisposed;

        /// <summary>
        /// The page being shown, or null before the browser has started
        /// </summary>
        public Uri? CurrentUri => _webView?.Source;

        /// <summary>
        /// Whether the browser is up and can be navigated
        /// </summary>
        public bool IsReady => _webView?.CoreWebView2 is not null;

        public OverlayBrowser()
        {
            InitializeComponent();

            foreach ((string name, string url) in BookmarkList)
            {
                var button = new Button
                {
                    Content = name,
                    Tag = url,
                    Padding = new Thickness(12, 5, 12, 5),
                    Margin = new Thickness(0, 0, 6, 0),
                    FontSize = 12
                };

                button.SetResourceReference(StyleProperty, "SolarQuietButton");
                button.Click += (_, _) => Navigate(url);
                Bookmarks.Children.Add(button);
            }
        }

        /// <summary>
        /// Turns what was typed into the address bar into somewhere to go: an address as it is, a bare domain over
        /// https, and anything else as a Google search.
        /// </summary>
        public static Uri ToUri(string input)
        {
            string text = input.Trim();

            // only the web: no file://, javascript: and the like
            if (Uri.TryCreate(text, UriKind.Absolute, out Uri? uri) && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp))
                return uri;

            // something like "roblox.com" or "roblox.com/games", which has a dot in its host and no spaces
            if (text.Length > 0 && !text.Contains(' ') && !text.Contains(':') && Uri.TryCreate("https://" + text, UriKind.Absolute, out uri))
            {
                string host = uri.Host;

                if (host.Contains('.') && !host.StartsWith('.') && !host.EndsWith('.'))
                    return uri;
            }

            return new Uri(SearchUrl + Uri.EscapeDataString(text));
        }

        /// <summary>
        /// Starts the browser if it hasn't been yet. Safe to call as often as liked.
        /// </summary>
        public async void EnsureStarted()
        {
            const string LOG_IDENT = "OverlayBrowser::EnsureStarted";

            if (_webView is not null || _isStarting || _isDisposed)
                return;

            _isStarting = true;
            SetStatus("Starting the browser…");

            try
            {
                // its cookies and cache live next to the launcher's own data
                string baseDirectory = string.IsNullOrEmpty(Paths.Base) ? Paths.Temp : Paths.Base;
                string userDataFolder = Path.Combine(baseDirectory, "Overlay", "WebView2");

                CoreWebView2Environment environment = await CoreWebView2Environment.CreateAsync(null, userDataFolder);

                var webView = new WebView2CompositionControl
                {
                    DefaultBackgroundColor = System.Drawing.Color.FromArgb(255, 0x14, 0x14, 0x18)
                };

                PageHost.Child = webView;

                await webView.EnsureCoreWebView2Async(environment);

                if (_isDisposed)
                {
                    webView.Dispose();
                    return;
                }

                CoreWebView2 core = webView.CoreWebView2;

                core.HistoryChanged += (_, _) => UpdateButtons();
                core.SourceChanged += (_, _) => ShowAddress();
                core.NavigationStarting += (_, _) => SetStatus(string.Empty);

                core.NavigationCompleted += (_, e) =>
                {
                    UpdateButtons();

                    if (!e.IsSuccess && e.WebErrorStatus != CoreWebView2WebErrorStatus.OperationCanceled)
                        App.Logger.WriteLine(LOG_IDENT, $"Navigation failed ({e.WebErrorStatus})");
                };

                // there are no tabs, so links that want a new window open here instead
                core.NewWindowRequested += (_, e) =>
                {
                    e.Handled = true;
                    core.Navigate(e.Uri);
                };

                _webView = webView;

                RefreshButton.IsEnabled = true;
                SetStatus(string.Empty);

                Navigate(HomePage);
            }
            catch (WebView2RuntimeNotFoundException ex)
            {
                App.Logger.WriteException(LOG_IDENT, ex);
                SetStatus("The browser needs the Microsoft Edge WebView2 Runtime, which isn't installed. It can be downloaded from Microsoft.");
            }
            catch (Exception ex)
            {
                App.Logger.WriteLine(LOG_IDENT, "Failed to start the browser");
                App.Logger.WriteException(LOG_IDENT, ex);
                SetStatus("The browser couldn't start.");
            }
            finally
            {
                _isStarting = false;
            }
        }

        /// <summary>
        /// Goes to an address, or searches for whatever else it's given
        /// </summary>
        public void Navigate(string input)
        {
            if (_webView?.CoreWebView2 is not CoreWebView2 core || string.IsNullOrWhiteSpace(input))
                return;

            Uri uri = ToUri(input);

            // AbsoluteUri keeps the escaping (spaces as %20 and so on) that ToString undoes
            AddressBox.Text = uri.AbsoluteUri;
            core.Navigate(uri.AbsoluteUri);
        }

        private void SetStatus(string text)
        {
            StatusText.Text = text;
            StatusText.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
        }

        private void ShowAddress()
        {
            // don't snatch the text out from under someone typing
            if (!AddressBox.IsKeyboardFocusWithin && _webView?.Source is Uri source)
                AddressBox.Text = source.AbsoluteUri;
        }

        private void UpdateButtons()
        {
            BackButton.IsEnabled = _webView?.CanGoBack == true;
            ForwardButton.IsEnabled = _webView?.CanGoForward == true;
        }

        private void AddressBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                Navigate(AddressBox.Text);

                // hand the keyboard to the page, as a browser does
                _webView?.Focus();
                e.Handled = true;
            }
            else if (e.Key == Key.Escape && _webView?.Source is Uri source)
            {
                // undo the typing, rather than closing the overlay
                AddressBox.Text = source.AbsoluteUri;
                e.Handled = true;
            }
        }

        private void AddressBox_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e) => AddressBox.SelectAll();

        private void BackButton_Click(object sender, RoutedEventArgs e) => _webView?.GoBack();

        private void ForwardButton_Click(object sender, RoutedEventArgs e) => _webView?.GoForward();

        private void RefreshButton_Click(object sender, RoutedEventArgs e) => _webView?.Reload();

        private void PageHost_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            PageHost.Clip = new RectangleGeometry(new Rect(e.NewSize), 10, 10);
        }

        public void Dispose()
        {
            _isDisposed = true;

            _webView?.Dispose();
            _webView = null;

            GC.SuppressFinalize(this);
        }
    }
}
