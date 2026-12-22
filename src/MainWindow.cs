using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Reflection;
using System.Security;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace Sesame
{
    public sealed class Row
    {
        public string Host { get; set; }
        public string App { get; set; }
        public string What { get; set; }
        public string Size { get; set; }
        public Brush Color { get; set; }
        public string Name { get; set; }
        public string Time { get; set; }
    }

    public sealed class MainWindow
    {
        private static readonly Brush Good = Brush("#8FD6A0"), Bad = Brush("#F09488"), Plain = Brush("#AEA6B8"), Gold = Brush("#F2B84B");
        private readonly Settings settings;
        private readonly SystemProxy system;
        private readonly bool pictures;
        private readonly ObservableCollection<Row> rows = new ObservableCollection<Row>();
        private readonly LinkedList<Connection> recent = new LinkedList<Connection>();
        private readonly HashSet<Connection> known = new HashSet<Connection>();
        private readonly ConcurrentQueue<Connection> news = new ConcurrentQueue<Connection>();
        private readonly DispatcherTimer timer;
        private readonly Forms.NotifyIcon tray;
        private Window window;
        private Proxy proxy;
        private int helped, blocked;
        private bool filling, told, quitting;

        private static Brush Brush(string color)
        {
            var b = (Brush)new BrushConverter().ConvertFromString(color);
            b.Freeze();
            return b;
        }

        public MainWindow(Settings settings, bool pictures)
        {
            this.settings = settings;
            this.pictures = pictures;
            system = new SystemProxy(settings.Folder);
            Texts.Language = settings.Language == "tr" || settings.Language == "en" ? settings.Language : Texts.Default;
            Build();
            timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            timer.Tick += (s, e) => Refresh();
            if (pictures) return;
            tray = new Forms.NotifyIcon { Text = "SesameDPI", Visible = true };
            tray.MouseClick += (s, e) => { if (e.Button == Forms.MouseButtons.Left) Show(); };
            Tray();
        }

        private T Find<T>(string name) where T : class
        {
            var found = window.FindName(name) as T;
            if (found == null) throw new InvalidOperationException("Missing in window.xaml: " + name);
            return found;
        }

        private void Build()
        {
            string xaml;
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("window.xaml"))
            using (var reader = new StreamReader(stream)) xaml = reader.ReadToEnd();
            xaml = Regex.Replace(xaml, @"\{\{(\w+)\}\}", m => SecurityElement.Escape(Texts.Get(m.Groups[1].Value)));
            window = (Window)XamlReader.Parse(xaml);
            window.Icon = Picture(false);
            Find<TextBlock>("Version").Text = Assembly.GetExecutingAssembly().GetName().Version.ToString(3);
            Find<ListBox>("Rows").ItemsSource = rows;

            Page("NavHome", "Home");
            Page("NavChoose", "Choose");
            Page("NavTest", "Test");
            Page("NavSettings", "SettingsPage");
            Find<Button>("Gate").Click += (s, e) => Switch(proxy == null);

            Find<RadioButton>("ModeAll").Checked += (s, e) => Change(() => settings.OnlyListed = false);
            Find<RadioButton>("ModeChosen").Checked += (s, e) =>
            {
                bool empty = settings.Sites.Count + settings.Apps.Count == 0;
                Change(() => settings.OnlyListed = true);
                // A mode without anything chosen would do nothing
                if (!filling && empty) Find<RadioButton>("NavChoose").IsChecked = true;
            };

            Find<RadioButton>("ListChosen").Checked += (s, e) => Lists();
            Find<RadioButton>("ListExceptions").Checked += (s, e) => Lists();
            Enter("SiteBox", "AddSite", AddSite);
            Enter("AppBox", "AddAppButton", AddApp);
            Find<Button>("Browse").Click += (s, e) => { string path = Choose(); if (path != null) { Find<TextBox>("AppBox").Text = path; AddApp(); } };
            Find<Button>("StartApp").Click += (s, e) => StartApp();
            foreach (var pack in Packs.All)
            {
                var p = pack;
                Chip("PackChips", p.Key, () => { foreach (string site in p.Value) if (!Sites.Contains(site)) Sites.Add(site); Change(Lists); });
            }
            Find<ListBox>("SiteList").AddHandler(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, new RoutedEventHandler((s, e) => { Sites.Remove((string)((Button)e.OriginalSource).Tag); Change(Lists); }));
            Find<ListBox>("AppList").AddHandler(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, new RoutedEventHandler((s, e) => { Programs.Remove((string)((Button)e.OriginalSource).Tag); Change(Lists); }));

            Enter("TestBox", "TestButton", Test);

            Option("MethodOptions", "method", Texts.Get("automatic"), settings.Always == null, () => settings.Always = null);
            foreach (var method in Methods.Order)
            {
                var m = method;
                Option("MethodOptions", "method", Texts.Get(m.ToString()), settings.Always == m, () => settings.Always = m);
            }
            Find<Button>("Forget").Click += (s, e) => { settings.Learned.Clear(); Change(Fill); };
            string[] names = { "Cloudflare", "Google", "DNS.SB" };
            for (int i = 0; i < names.Length; i++)
            {
                string server = Resolver.Servers[i];
                Option("DnsOptions", "dns", names[i], settings.Dns == server, () => { settings.Dns = server; Restart(); });
            }
            Option("DnsOptions", "dns", Texts.Get("dnsOff"), settings.Dns == "system", () => { settings.Dns = "system"; Restart(); });
            Check("DnsFallback", on => { settings.SystemDnsIfNeeded = on; Restart(); });
            Check("SetProxy", on => { settings.SetSystemProxy = on; Restart(); });
            Check("AutostartBox", on => Autostart.On = on);
            var port = Find<TextBox>("PortBox");
            port.LostKeyboardFocus += (s, e) =>
            {
                int n;
                if (!int.TryParse(port.Text, out n) || n < 1024 || n > 65535) port.Text = settings.Port.ToString();
                else if (n != settings.Port) Change(() => { settings.Port = n; Restart(); });
            };
            Find<RadioButton>("English").Checked += (s, e) => Speak("en");
            Find<RadioButton>("Turkish").Checked += (s, e) => Speak("tr");

            window.Closing += (s, e) =>
            {
                if (pictures || quitting) return;
                if (proxy == null) { Quit(); return; }
                e.Cancel = true;
                window.Hide();
                if (!told) tray.ShowBalloonTip(3000, "SesameDPI", Texts.Get("stillHere"), Forms.ToolTipIcon.None);
                told = true;
            };
            Fill();
        }

        private void Page(string nav, string page)
        {
            Find<RadioButton>(nav).Checked += (s, e) =>
            {
                foreach (string name in new[] { "Home", "Choose", "Test", "SettingsPage" })
                    Find<FrameworkElement>(name).Visibility = name == page ? Visibility.Visible : Visibility.Collapsed;
                Fill();
            };
        }

        private void Enter(string box, string button, Action action)
        {
            Find<TextBox>(box).KeyDown += (s, e) => { if (e.Key == Key.Enter) action(); };
            Find<Button>(button).Click += (s, e) => action();
        }

        private void Chip(string panel, string text, Action action)
        {
            var b = new Button { Content = text, Style = (Style)window.FindResource("Chip") };
            b.Click += (s, e) => action();
            Find<Panel>(panel).Children.Add(b);
        }

        private void Option(string panel, string group, string text, bool on, Action action)
        {
            var r = new RadioButton { Content = text, GroupName = group, IsChecked = on, Style = (Style)window.FindResource("Option") };
            r.Checked += (s, e) => Change(action);
            Find<Panel>(panel).Children.Add(r);
        }

        private void Check(string name, Action<bool> action)
        {
            var box = Find<CheckBox>(name);
            RoutedEventHandler changed = (s, e) => Change(() => action(box.IsChecked == true));
            box.Checked += changed;
            box.Unchecked += changed;
        }

        private void Change(Action action)
        {
            if (filling) return;
            action();
            Keep();
            Status();
        }

        private void Keep()
        {
            if (pictures) return;
            try { settings.Save(); }
            catch (IOException e) { MessageBox.Show(e.Message, "SesameDPI"); }
            catch (UnauthorizedAccessException e) { MessageBox.Show(e.Message, "SesameDPI"); }
        }

        /// <summary>Puts the settings into the window.</summary>
        private void Fill()
        {
            filling = true;
            Find<RadioButton>(settings.OnlyListed ? "ModeChosen" : "ModeAll").IsChecked = true;
            Find<CheckBox>("DnsFallback").IsChecked = settings.SystemDnsIfNeeded;
            Find<CheckBox>("SetProxy").IsChecked = settings.SetSystemProxy;
            Find<CheckBox>("AutostartBox").IsChecked = !pictures && Autostart.On;
            Find<TextBox>("PortBox").Text = settings.Port.ToString();
            Find<RadioButton>(Texts.Language == "tr" ? "Turkish" : "English").IsChecked = true;
            Find<Button>("Forget").Content = Texts.Get("forget", settings.Learned.Count);
            Find<Button>("Forget").IsEnabled = settings.Learned.Count > 0;
            filling = false;
            Lists();
            Status();
        }

        private void Speak(string language)
        {
            if (filling || Texts.Language == language) return;
            settings.Language = Texts.Language = language;
            Keep();
            var old = window;
            // The texts are part of the window, so a new one is made in the same place
            window.Dispatcher.BeginInvoke(new Action(() =>
            {
                Build();
                window.WindowStartupLocation = WindowStartupLocation.Manual;
                window.Left = old.Left; window.Top = old.Top; window.Width = old.Width; window.Height = old.Height;
                Find<RadioButton>("NavSettings").IsChecked = true;
                Doors(false);
                window.Show();
                quitting = true;
                old.Close();
                quitting = false;
                Tray();
            }));
        }

        private bool Exceptions { get { return Find<RadioButton>("ListExceptions").IsChecked == true; } }
        private List<string> Sites { get { return Exceptions ? settings.Excluded : settings.Sites; } }
        private List<string> Programs { get { return Exceptions ? settings.ExcludedApps : settings.Apps; } }

        private void Lists()
        {
            Find<TextBlock>("ListHint").Text = Texts.Get(Exceptions ? "exceptionsHint" : "chosenHint");
            Find<ListBox>("SiteList").ItemsSource = Sites.OrderBy(x => x).ToList();
            Find<ListBox>("AppList").ItemsSource = Programs.OrderBy(x => x).ToList();
            foreach (string name in new[] { "PacksTitle", "PackChips" }) Find<FrameworkElement>(name).Visibility = Exceptions ? Visibility.Collapsed : Visibility.Visible;
            var chips = Find<Panel>("AppChips");
            chips.Children.Clear();
            foreach (string app in pictures ? new List<string> { "chrome", "discord", "firefox", "steam" } : Apps.Running())
            {
                string a = app;
                if (!Programs.Contains(a)) Chip("AppChips", a, () => { Programs.Add(a); Change(Lists); });
            }
        }

        private void AddSite()
        {
            var box = Find<TextBox>("SiteBox");
            string site = Settings.Clean(box.Text);
            Error("SiteError", site == null ? "notASite" : null);
            if (site == null) return;
            if (!Sites.Contains(site)) Sites.Add(site);
            box.Clear();
            Change(Lists);
        }

        private void AddApp()
        {
            var box = Find<TextBox>("AppBox");
            string app = Apps.Clean(box.Text);
            Error("AppError", app == null ? "notAnApp" : null);
            if (app == null) return;
            if (!Programs.Contains(app)) Programs.Add(app);
            box.Clear();
            Change(Lists);
        }

        private void Error(string name, string key)
        {
            var text = Find<TextBlock>(name);
            text.Visibility = key == null ? Visibility.Collapsed : Visibility.Visible;
            if (key != null) text.Text = Texts.Get(key);
        }

        private string Choose()
        {
            var dialog = new Microsoft.Win32.OpenFileDialog { Filter = Texts.Get("programs") + "|*.exe", DereferenceLinks = true };
            return dialog.ShowDialog(window) == true ? dialog.FileName : null;
        }

        private void StartApp()
        {
            string path = Choose();
            if (path == null) return;
            if (proxy == null) Switch(true);
            if (proxy == null) return;
            try { Apps.Start(path, proxy.Port); }
            catch (System.ComponentModel.Win32Exception e) { MessageBox.Show(window, e.Message, "SesameDPI"); }
        }

        private async void Test()
        {
            var box = Find<TextBox>("TestBox");
            var button = Find<Button>("TestButton");
            var summary = Find<TextBlock>("Summary");
            if (!button.IsEnabled) return;
            string text = box.Text.Trim(), host = Settings.Clean(text);
            if (host == null) { summary.Text = Texts.Get("notASite"); return; }
            // Here "www." matters: it may be another server
            if (Regex.IsMatch(text, @"^(https?://)?www\.", RegexOptions.IgnoreCase)) host = "www." + host;
            button.IsEnabled = false;
            summary.Text = Texts.Get("testing");
            var list = new ObservableCollection<Row>();
            Find<ListBox>("Findings").ItemsSource = list;
            try
            {
                var found = await Probe.Run(host, new Resolver(settings.Dns, settings.SystemDnsIfNeeded), 5000, f => window.Dispatcher.BeginInvoke(new Action(() => list.Add(Show(f)))));
                summary.Text = Judge(found);
            }
            finally { button.IsEnabled = true; }
        }

        private static Row Show(Finding f)
        {
            return new Row
            {
                Name = Texts.Get(f.SystemDns ? "asItIs" : f.Method == Method.None ? "onlyDns" : f.Method.ToString()),
                What = Texts.Get(f.Verdict.ToString()),
                Color = f.Verdict == Verdict.Works ? Good : Bad,
                Time = f.Verdict == Verdict.Works ? f.Milliseconds + " ms" : ""
            };
        }

        public static string Judge(List<Finding> found)
        {
            var works = found.Where(f => f.Verdict == Verdict.Works).ToList();
            if (works.Any(f => f.SystemDns)) return Texts.Get("sumFree");
            if (works.Any(f => f.Method == Method.None)) return Texts.Get("sumDns");
            return works.Count > 0 ? Texts.Get("sumHelp", string.Join(", ", works.Select(f => Texts.Get(f.Method.ToString())))) : Texts.Get("sumNone");
        }

        public void Switch(bool on)
        {
            if (on == (proxy != null)) return;
            if (on)
            {
                var p = new Proxy(settings, new Resolver(settings.Dns, settings.SystemDnsIfNeeded)) { Changed = news.Enqueue };
                try { p.Start(settings.Port); }
                catch (SocketException) { MessageBox.Show(Texts.Get("portUsed", settings.Port), "SesameDPI"); return; }
                proxy = p;
                helped = blocked = 0;
                if (settings.SetSystemProxy)
                {
                    system.Set(p.Port);
                    SystemProxy.StartGuard();
                }
                timer.Start();
            }
            else
            {
                system.Restore();
                proxy.Stop();
                proxy = null;
                timer.Stop();
                Refresh();
                Keep();
            }
            Doors(true);
            Status();
            Tray();
        }

        private void Restart()
        {
            if (proxy == null) return;
            Switch(false);
            Switch(true);
        }

        private void Doors(bool move)
        {
            double to = proxy != null ? 0.2 : 1;
            foreach (string name in new[] { "Left", "Right" })
            {
                var scale = new ScaleTransform(Find<Canvas>(name).RenderTransform.Value.M11, 1);
                Find<Canvas>(name).RenderTransform = scale;
                if (move && SystemParameters.ClientAreaAnimation && !pictures)
                    scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(to, TimeSpan.FromMilliseconds(650)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
                else scale.ScaleX = to;
            }
        }

        private void Status()
        {
            bool on = proxy != null;
            Find<TextBlock>("State").Text = Texts.Get(on ? "opened" : "closed");
            Find<TextBlock>("State").Foreground = on ? Gold : window.Foreground;
            Find<TextBlock>("StateHint").Text = !on ? Texts.Get("closedHint")
                : !settings.SetSystemProxy ? Texts.Get("openedManual", proxy.Port)
                : settings.OnlyListed ? Texts.Get("openedChosen", settings.Sites.Count, settings.Apps.Count) : Texts.Get("openedAll");
            AutomationProperties.SetName(Find<Button>("Gate"), Texts.Get(on ? "close" : "open"));
            Find<TextBlock>("Numbers").Text = !on ? "" : string.Join("   ", new[]
            {
                Texts.Size(proxy.Down) + " " + Texts.Get("down"), Texts.Size(proxy.Up) + " " + Texts.Get("up"),
                helped + " " + Texts.Get("helped"), blocked + " " + Texts.Get("blockedCount")
            });
        }

        private void Refresh()
        {
            Connection c;
            while (news.TryDequeue(out c))
            {
                if (known.Add(c)) recent.AddFirst(c);
                if (c.State == Outcome.Done && !c.Direct && c.Down > 0) helped++;
                if (c.State == Outcome.Blocked) blocked++;
                if (recent.Count > 100) { known.Remove(recent.Last.Value); recent.RemoveLast(); }
            }
            // The list is only drawn when somebody can see it
            if (!window.IsVisible && !pictures) return;
            int i = 0;
            foreach (var r in recent.Select(Show))
            {
                if (i < rows.Count) { if (rows[i].Host != r.Host || rows[i].What != r.What || rows[i].Size != r.Size || rows[i].App != r.App) rows[i] = r; }
                else rows.Add(r);
                i++;
            }
            Find<TextBlock>("Empty").Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            Status();
        }

        private static Row Show(Connection c)
        {
            string method = c.Method == Method.None ? "" : Texts.Get(c.Method.ToString());
            string what = c.State == Outcome.Blocked ? Texts.Get("stateBlocked") : c.State == Outcome.Failed ? Texts.Get("stateFailed")
                : c.Direct ? Texts.Get("direct") : c.Tries > 1 ? method + ", " + Texts.Get("tryNumber", c.Tries) : method;
            return new Row
            {
                Host = c.Host, App = c.App, What = what, Size = c.Up + c.Down == 0 ? "" : Texts.Size(c.Up + c.Down),
                Color = c.State == Outcome.Blocked || c.State == Outcome.Failed ? Bad : c.Direct || c.Method == Method.None ? Plain : Good
            };
        }

        public void Show()
        {
            window.Show();
            if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
            window.Activate();
            Refresh();
        }

        public void Quit()
        {
            quitting = true;
            if (proxy != null) Switch(false);
            if (tray != null) { tray.Visible = false; tray.Dispose(); }
            Application.Current.Shutdown();
        }

        private void Tray()
        {
            if (tray == null) return;
            var old = tray.Icon;
            tray.Icon = Icon(proxy != null);
            if (old != null) old.Dispose();
            var menu = new Forms.ContextMenuStrip();
            menu.Items.Add(Texts.Get("show"), null, (s, e) => Show());
            menu.Items.Add(Texts.Get(proxy != null ? "close" : "open"), null, (s, e) => Switch(proxy == null));
            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add(Texts.Get("quit"), null, (s, e) => Quit());
            tray.ContextMenuStrip = menu;
        }

        /// <summary>The gate as a small picture, so that no picture file is needed.</summary>
        private static BitmapSource Picture(bool open, int size = 32)
        {
            var visual = new DrawingVisual();
            using (var d = visual.RenderOpen())
            {
                d.PushTransform(new ScaleTransform(size / 32.0, size / 32.0));
                d.DrawGeometry(Brush("#4A414F"), null, Geometry.Parse("M3,31 L3,14 C3,5 9,1 16,1 C23,1 29,5 29,14 L29,31 Z"));
                d.DrawGeometry(open ? Gold : Brush("#7B6E85"), null, Geometry.Parse("M7,31 L7,15 C7,8 11,5 16,5 C21,5 25,8 25,15 L25,31 Z"));
                if (!open) d.DrawLine(new Pen(Brush("#4A414F"), 2), new Point(16, 5), new Point(16, 31));
            }
            var bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            bitmap.Freeze();
            return bitmap;
        }

        private static System.Drawing.Icon Icon(bool open)
        {
            using (var memory = new MemoryStream())
            {
                Save(Picture(open), memory);
                var png = memory.ToArray();
                var ico = new MemoryStream();
                var w = new BinaryWriter(ico);
                w.Write(new byte[] { 0, 0, 1, 0, 1, 0, 32, 32, 0, 0, 1, 0, 32, 0 });
                w.Write(png.Length);
                w.Write(22);
                w.Write(png);
                ico.Position = 0;
                return new System.Drawing.Icon(ico);
            }
        }

        private static void Save(BitmapSource picture, Stream to)
        {
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(picture));
            encoder.Save(to);
        }

        /// <summary>Draws every page into a file, for the README and to look at them in tests.</summary>
        public static int Pictures(string folder)
        {
            // Also on a server without a graphics card
            RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;
            Directory.CreateDirectory(folder);
            foreach (string language in new[] { "en", "tr" })
            {
                var s = new Settings(folder) { Language = language, Port = 8881, OnlyListed = true };
                s.Sites.AddRange(Packs.All[0].Value);
                s.Apps.AddRange(new[] { "discord", "firefox" });
                s.Learned["example.org"] = Method.Record;
                var main = new MainWindow(s, true);
                main.Snap(Path.Combine(folder, language + "-closed.png"));
                main.proxy = new Proxy(s, new Resolver("system", false)) { Up = 1840000, Down = 73200000 };
                main.helped = 41;
                foreach (var c in new[]
                {
                    new Connection { Host = "cdn.example.net", App = "firefox", Method = Method.Split, Tries = 1, Down = 5210000 },
                    new Connection { Host = "discord.com", App = "discord", Method = Method.Record, Tries = 2, Down = 482000 },
                    new Connection { Host = "gateway.discord.gg", App = "discord", Method = Method.Record, Tries = 1, Down = 96400 },
                    new Connection { Host = "bank.example", App = "msedge", Direct = true, Down = 1300000 },
                    new Connection { Host = "gone.example", App = "firefox", Method = Method.RecordChunks, Tries = 6, State = Outcome.Blocked, Up = 9000 }
                }.Reverse()) main.news.Enqueue(c);
                main.Refresh();
                main.Doors(false);
                main.Snap(Path.Combine(folder, language + "-open.png"));
                main.Find<RadioButton>("NavChoose").IsChecked = true;
                main.Snap(Path.Combine(folder, language + "-choose.png"));
                main.Find<RadioButton>("NavTest").IsChecked = true;
                var found = new List<Finding>
                {
                    new Finding { SystemDns = true, Verdict = Verdict.WrongCertificate }, new Finding { Verdict = Verdict.CutOff },
                    new Finding { Method = Method.Split, Verdict = Verdict.CutOff }, new Finding { Method = Method.Record, Verdict = Verdict.Works, Milliseconds = 118 },
                    new Finding { Method = Method.Disorder, Verdict = Verdict.Silent }, new Finding { Method = Method.RecordDisorder, Verdict = Verdict.Works, Milliseconds = 431 },
                    new Finding { Method = Method.Chunks, Verdict = Verdict.CutOff }, new Finding { Method = Method.RecordChunks, Verdict = Verdict.Works, Milliseconds = 164 }
                };
                main.Find<ListBox>("Findings").ItemsSource = found.Select(Show).ToList();
                main.Find<TextBlock>("Summary").Text = Judge(found);
                main.Snap(Path.Combine(folder, language + "-test.png"));
                main.Find<RadioButton>("NavSettings").IsChecked = true;
                main.Snap(Path.Combine(folder, language + "-settings.png"));
            }
            using (var f = File.Create(Path.Combine(folder, "icon.png"))) Save(Picture(true, 256), f);
            return 0;
        }

        private void Snap(string path)
        {
            var content = Find<Grid>("Root");
            var root = content.Parent as Border;
            if (root == null)
            {
                // What is in a window that was never shown is not drawn
                window.Content = null;
                root = new Border { Resources = window.Resources, UseLayoutRounding = true, Child = content };
                System.Windows.Documents.TextElement.SetForeground(root, window.Foreground);
                System.Windows.Documents.TextElement.SetFontFamily(root, window.FontFamily);
                System.Windows.Documents.TextElement.SetFontSize(root, window.FontSize);
            }
            var size = new Size(980, 680);
            root.Measure(size);
            root.Arrange(new Rect(size));
            root.UpdateLayout();
            // Lists make their rows a little later
            root.Dispatcher.Invoke(new Action(() => { }), DispatcherPriority.ContextIdle);
            root.UpdateLayout();
            var bitmap = new RenderTargetBitmap(1960, 1360, 192, 192, PixelFormats.Pbgra32);
            bitmap.Render(root);
            using (var f = File.Create(path)) Save(bitmap, f);
        }
    }
}
