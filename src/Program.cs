using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;

namespace Sesame
{
    public static class Program
    {
        [DllImport("kernel32.dll")]
        private static extern bool AttachConsole(int process);

        [STAThread]
        public static int Main(string[] args)
        {
            // Otherwise nothing is drawn while no screen is connected
            AppContext.SetSwitch("Switch.System.Windows.Media.ShouldRenderEvenWhenNoDisplayDevicesAreAvailable", true);
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            ServicePointManager.DefaultConnectionLimit = 32;
            string folder = Settings.DefaultFolder;
            string first = args.Length > 0 ? args[0] : "";
            if (first == "--guard")
            {
                new SystemProxy(folder).Guard(int.Parse(args[1]));
                return 0;
            }
            if (first == "--pictures") return MainWindow.Pictures(args[1]);
            if (first.Length > 0 && first != "--tray")
            {
                AttachConsole(-1);
                return Command(args, folder);
            }

            bool only;
            using (var mutex = new Mutex(true, "SesameDPI-" + Environment.UserName, out only))
            using (var show = new EventWaitHandle(false, EventResetMode.AutoReset, "SesameDPI-show-" + Environment.UserName))
            {
                if (!only)
                {
                    show.Set();
                    return 0;
                }
                // Left over if the computer was switched off without a warning
                new SystemProxy(folder).Restore();
                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                var main = new MainWindow(Settings.Load(folder), false);
                app.SessionEnding += (s, e) => main.Quit();
                ThreadPool.RegisterWaitForSingleObject(show, (s, t) => app.Dispatcher.BeginInvoke(new Action(main.Show)), null, -1, false);
                if (first == "--tray") main.Switch(true);
                else main.Show();
                app.Run();
                GC.KeepAlive(mutex);
                return 0;
            }
        }

        private static int Command(string[] args, string folder)
        {
            var settings = Settings.Load(folder);
            var resolver = new Resolver(settings.Dns, settings.SystemDnsIfNeeded);
            switch (args[0])
            {
                case "--repair":
                    Console.WriteLine(new SystemProxy(folder).Restore() ? "The proxy setting of Windows is as it was before." : "There was nothing to repair.");
                    return 0;
                case "--test":
                    string host = args.Length > 1 ? Settings.Clean(args[1]) : null;
                    if (host == null) goto default;
                    var found = Probe.Run(host, resolver, 5000, f => Console.WriteLine("{0,-22}{1,-18}{2}", f.SystemDns ? "as it is" : f.Method == Method.None ? "only encrypted DNS" : f.Method.ToString(), f.Verdict, f.Verdict == Verdict.Works ? f.Milliseconds + " ms" : "")).Result;
                    return found.Any(f => f.Verdict == Verdict.Works) ? 0 : 1;
                case "--proxy":
                    int port;
                    if (args.Length < 2 || !int.TryParse(args[1], out port)) port = settings.Port;
                    var proxy = new Proxy(settings, resolver) { Log = Console.WriteLine };
                    proxy.Start(port);
                    Console.WriteLine("HTTP and SOCKS5 proxy on 127.0.0.1:" + proxy.Port + ". The setting of Windows is not changed. Ctrl+C ends it.");
                    Thread.Sleep(-1);
                    return 0;
                default:
                    Console.WriteLine("SesameDPI                  open the window\nSesameDPI --tray           start in the corner, with the gate open\nSesameDPI --proxy [PORT]   only the proxy, without a window\nSesameDPI --test SITE      try all methods with a site\nSesameDPI --repair         put the proxy setting of Windows back");
                    return args[0] == "--help" ? 0 : 2;
            }
        }
    }
}
