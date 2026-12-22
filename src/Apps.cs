using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Sesame
{
    /// <summary>Finds out which program has opened a connection to the proxy.</summary>
    public static class Apps
    {
        [DllImport("iphlpapi.dll")]
        private static extern uint GetExtendedTcpTable(IntPtr table, ref int size, bool order, int family, int kind, int reserved);

        /// <summary>The name of the program without ".exe", in small letters. Empty if it is not known.</summary>
        public static string Of(IPEndPoint client, int proxyPort)
        {
            int size = 0;
            GetExtendedTcpTable(IntPtr.Zero, ref size, false, 2, 4, 0);
            for (int i = 0; i < 4; i++)
            {
                // It may have grown in between
                size += 4096;
                IntPtr table = Marshal.AllocHGlobal(size);
                try
                {
                    uint result = GetExtendedTcpTable(table, ref size, false, 2, 4, 0);
                    if (result == 122) continue;
                    if (result != 0) return "";
                    int rows = Marshal.ReadInt32(table);
                    for (int k = 0; k < rows; k++)
                    {
                        // state, local address, local port, remote address, remote port, process
                        int at = 4 + k * 24;
                        if (Port(Marshal.ReadInt32(table, at + 8)) != client.Port || Port(Marshal.ReadInt32(table, at + 16)) != proxyPort) continue;
                        using (var process = Process.GetProcessById(Marshal.ReadInt32(table, at + 20))) return process.ProcessName.ToLowerInvariant();
                    }
                    return "";
                }
                catch (ArgumentException) { return ""; }
                catch (InvalidOperationException) { return ""; }
                catch (Win32Exception) { return ""; }
                finally { Marshal.FreeHGlobal(table); }
            }
            return "";
        }

        private static int Port(int raw) { return (raw & 0xFF) << 8 | raw >> 8 & 0xFF; }

        /// <summary>Programs with a window that are open now.</summary>
        public static List<string> Running()
        {
            var names = new SortedSet<string>();
            foreach (var p in Process.GetProcesses())
                using (p)
                    try { if (p.MainWindowHandle != IntPtr.Zero && p.Id != Process.GetCurrentProcess().Id) names.Add(p.ProcessName.ToLowerInvariant()); }
                    catch (InvalidOperationException) { }
                    catch (Win32Exception) { }
            return names.ToList();
        }

        /// <summary>"C:\Program Files\Some App.EXE" becomes "some app".</summary>
        public static string Clean(string text)
        {
            text = text.Trim().Trim('"').ToLowerInvariant();
            int at = text.LastIndexOfAny(new[] { '\\', '/' });
            if (at >= 0) text = text.Substring(at + 1);
            if (text.EndsWith(".exe")) text = text.Substring(0, text.Length - 4);
            return text.Length == 0 || text.Length > 200 || text.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ? null : text;
        }

        /// <summary>
        /// Starts a program so that it uses the proxy even if it does not look at the setting of Windows.
        /// Programs made with Chromium know the option, most others know the variables.
        /// </summary>
        public static void Start(string path, int port)
        {
            string proxy = "http://127.0.0.1:" + port;
            var info = new ProcessStartInfo(path) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(path) };
            foreach (string name in new[] { "HTTP_PROXY", "HTTPS_PROXY", "ALL_PROXY" }) info.EnvironmentVariables[name] = proxy;
            info.EnvironmentVariables["NO_PROXY"] = "localhost,127.0.0.1";
            if (IsChromium(path)) info.Arguments = "--proxy-server=" + proxy;
            using (Process.Start(info)) { }
        }

        public static bool IsChromium(string path)
        {
            string folder = Path.GetDirectoryName(path);
            return new[] { "chrome_100_percent.pak", "resources.pak", "icudtl.dat" }.Any(x => File.Exists(Path.Combine(folder, x)))
                || Directory.Exists(Path.Combine(folder, "locales"))
                || new[] { "chrome", "msedge", "brave", "opera", "vivaldi" }.Contains(Clean(path));
        }
    }

    /// <summary>Sites that belong together, so that nobody has to know all their names.</summary>
    public static class Packs
    {
        public static readonly KeyValuePair<string, string[]>[] All =
        {
            Pack("Discord", "discord.com", "discord.gg", "discordapp.com", "discordapp.net", "discord.media", "discordcdn.com"),
            Pack("YouTube", "youtube.com", "youtu.be", "googlevideo.com", "ytimg.com", "ggpht.com", "youtubei.googleapis.com"),
            Pack("Roblox", "roblox.com", "rbxcdn.com", "rbx.com"),
            Pack("Wattpad", "wattpad.com", "wattpad.net"),
            Pack("X", "x.com", "twitter.com", "twimg.com", "t.co"),
            Pack("Instagram", "instagram.com", "cdninstagram.com"),
            Pack("Reddit", "reddit.com", "redd.it", "redditmedia.com", "redditstatic.com"),
            Pack("Imgur", "imgur.com"),
            Pack("Wikipedia", "wikipedia.org", "wikimedia.org")
        };

        private static KeyValuePair<string, string[]> Pack(string name, params string[] sites) { return new KeyValuePair<string, string[]>(name, sites); }
    }
}
