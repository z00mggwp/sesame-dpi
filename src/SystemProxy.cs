using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Sesame
{
    /// <summary>
    /// Switches the proxy setting of Windows on and later puts back what was there before.
    /// What was there is written down first, so it can be put back even after a crash.
    /// </summary>
    public sealed class SystemProxy
    {
        public const string WindowsKey = @"Software\Microsoft\Windows\CurrentVersion\Internet Settings";
        private static readonly string[] Names = { "ProxyEnable", "ProxyServer", "ProxyOverride", "AutoConfigURL" };
        private readonly string key, file;

        [DllImport("wininet.dll")]
        private static extern bool InternetSetOption(IntPtr handle, int option, IntPtr buffer, int length);

        public SystemProxy(string folder, string key = WindowsKey)
        {
            this.key = key;
            file = Path.Combine(folder, "proxy-before.txt");
        }

        public bool IsSet { get { return File.Exists(file); } }

        public void Set(int port)
        {
            using (var k = Registry.CurrentUser.CreateSubKey(key))
            {
                if (!IsSet)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(file));
                    var lines = Names.Where(n => k.GetValue(n) != null).Select(n => n + "=" + k.GetValue(n));
                    File.WriteAllLines(file + ".part", lines);
                    File.Move(file + ".part", file);
                }
                k.SetValue("ProxyServer", "127.0.0.1:" + port);
                k.SetValue("ProxyOverride", "localhost;127.*;10.*;192.168.*;172.16.*;172.17.*;172.18.*;172.19.*;172.20.*;172.21.*;172.22.*;172.23.*;172.24.*;172.25.*;172.26.*;172.27.*;172.28.*;172.29.*;172.30.*;172.31.*;*.local;<local>");
                k.DeleteValue("AutoConfigURL", false);
                k.SetValue("ProxyEnable", 1, RegistryValueKind.DWord);
            }
            Tell();
        }

        /// <summary>True if there was something to put back.</summary>
        public bool Restore()
        {
            if (!IsSet) return false;
            var before = new Dictionary<string, string>();
            foreach (string line in File.ReadAllLines(file))
            {
                int at = line.IndexOf('=');
                if (at > 0) before[line.Substring(0, at)] = line.Substring(at + 1);
            }
            using (var k = Registry.CurrentUser.CreateSubKey(key))
            {
                object now = k.GetValue("ProxyServer");
                // If somebody has set another proxy in the meantime, that one stays
                if (now != null && now.ToString().StartsWith("127.0.0.1:"))
                    foreach (string name in Names)
                    {
                        string value;
                        int number;
                        if (!before.TryGetValue(name, out value)) k.DeleteValue(name, false);
                        else if (name == "ProxyEnable") k.SetValue(name, int.TryParse(value, out number) ? number : 0, RegistryValueKind.DWord);
                        else k.SetValue(name, value);
                    }
                if (k.GetValue("ProxyEnable") == null) k.SetValue("ProxyEnable", 0, RegistryValueKind.DWord);
            }
            File.Delete(file);
            Tell();
            return true;
        }

        private void Tell()
        {
            if (key != WindowsKey) return;
            InternetSetOption(IntPtr.Zero, 39, IntPtr.Zero, 0);
            InternetSetOption(IntPtr.Zero, 37, IntPtr.Zero, 0);
        }

        /// <summary>A second, small process that puts the setting back if this one is killed.</summary>
        public static void StartGuard()
        {
            var me = Process.GetCurrentProcess().Id;
            using (Process.Start(new ProcessStartInfo(Assembly.GetEntryAssembly().Location, "--guard " + me) { UseShellExecute = false, CreateNoWindow = true })) { }
        }

        public void Guard(int process)
        {
            try { using (var p = Process.GetProcessById(process)) p.WaitForExit(); }
            catch (ArgumentException) { }
            Restore();
        }
    }

    public static class Autostart
    {
        private const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run";

        public static bool On
        {
            get { using (var k = Registry.CurrentUser.OpenSubKey(Key)) return k != null && k.GetValue("SesameDPI") != null; }
            set
            {
                using (var k = Registry.CurrentUser.CreateSubKey(Key))
                    if (value) k.SetValue("SesameDPI", "\"" + Assembly.GetEntryAssembly().Location + "\" --tray");
                    else k.DeleteValue("SesameDPI", false);
            }
        }
    }
}
