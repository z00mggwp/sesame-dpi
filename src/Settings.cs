using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Sesame
{
    /// <summary>Everything that is kept: two small text files in the folder of the user.</summary>
    public sealed class Settings
    {
        public int Port = 8881;
        public string Dns = "1.1.1.1";
        public bool SystemDnsIfNeeded = true;
        public bool OnlyListed;
        public string Language = "";
        public bool SetSystemProxy = true;
        /// <summary>How long a site may stay silent before the next method is tried.</summary>
        public int PatienceMs = 3500;
        public List<string> Sites = new List<string>();
        public List<string> Excluded = new List<string>();
        /// <summary>Names of programs, without ".exe".</summary>
        public List<string> Apps = new List<string>();
        public List<string> ExcludedApps = new List<string>();
        /// <summary>One method for everything. Null: the program finds the right one for each site.</summary>
        public Method? Always;

        public readonly ConcurrentDictionary<string, Method> Learned = new ConcurrentDictionary<string, Method>();
        public readonly string Folder;

        public Settings(string folder) { Folder = folder; }

        public static string DefaultFolder
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SesameDPI"); }
        }

        public static Settings Load(string folder)
        {
            var s = new Settings(folder);
            foreach (string line in Lines(Path.Combine(folder, "settings.txt")))
            {
                int at = line.IndexOf('=');
                if (at < 0) continue;
                string key = line.Substring(0, at).Trim(), value = line.Substring(at + 1).Trim();
                int number;
                switch (key)
                {
                    case "port": if (int.TryParse(value, out number) && number > 1023 && number < 65536) s.Port = number; break;
                    case "patience": if (int.TryParse(value, out number) && number >= 500 && number <= 20000) s.PatienceMs = number; break;
                    case "dns": if (value == "system" || Resolver.Servers.Contains(value)) s.Dns = value; break;
                    case "systemDnsIfNeeded": s.SystemDnsIfNeeded = value != "no"; break;
                    case "onlyListed": s.OnlyListed = value == "yes"; break;
                    case "setSystemProxy": s.SetSystemProxy = value != "no"; break;
                    case "language": s.Language = value; break;
                    case "site": Add(s.Sites, value); break;
                    case "exclude": Add(s.Excluded, value); break;
                    case "app": AddApp(s.Apps, value); break;
                    case "excludeApp": AddApp(s.ExcludedApps, value); break;
                    case "always":
                        Method always;
                        if (Enum.TryParse(value, out always) && Methods.Order.Contains(always)) s.Always = always;
                        break;
                }
            }
            foreach (string line in Lines(Path.Combine(folder, "learned.txt")))
            {
                var parts = line.Split('\t');
                Method method;
                if (parts.Length == 2 && Enum.TryParse(parts[1], out method) && Enum.IsDefined(typeof(Method), method)) s.Learned[parts[0]] = method;
            }
            return s;
        }

        public void Save()
        {
            var lines = new List<string>
            {
                "port=" + Port, "patience=" + PatienceMs, "dns=" + Dns,
                "systemDnsIfNeeded=" + YesNo(SystemDnsIfNeeded), "onlyListed=" + YesNo(OnlyListed),
                "setSystemProxy=" + YesNo(SetSystemProxy), "language=" + Language
            };
            lines.AddRange(Sites.Select(x => "site=" + x));
            lines.AddRange(Excluded.Select(x => "exclude=" + x));
            lines.AddRange(Apps.Select(x => "app=" + x));
            lines.AddRange(ExcludedApps.Select(x => "excludeApp=" + x));
            if (Always != null) lines.Add("always=" + Always);
            Write("settings.txt", lines);
            Write("learned.txt", Learned.OrderBy(x => x.Key).Select(x => x.Key + "\t" + x.Value));
        }

        /// <summary>Whether the methods are used at all when this program opens this site.</summary>
        public bool Applies(string host, string app)
        {
            if (Excluded.ToArray().Any(x => Matches(host, x)) || ExcludedApps.Contains(app)) return false;
            return !OnlyListed || Apps.Contains(app) || Sites.ToArray().Any(x => Matches(host, x));
        }

        public static bool Matches(string host, string rule)
        {
            return host.Equals(rule, StringComparison.OrdinalIgnoreCase) || host.EndsWith("." + rule, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Makes "https://www.example.com/page" into "example.com". Null if it is not a site.</summary>
        public static string Clean(string text)
        {
            text = text.Trim().ToLowerInvariant();
            int at = text.IndexOf("://", StringComparison.Ordinal);
            if (at >= 0) text = text.Substring(at + 3);
            text = text.Split('/', '?', '#', ':')[0].TrimStart('*').Trim('.');
            if (text.StartsWith("www.")) text = text.Substring(4);
            return text.Length < 254 && text.IndexOf('.') > 0 && Uri.CheckHostName(text) == UriHostNameType.Dns ? text : null;
        }

        private static void AddApp(List<string> list, string text)
        {
            string app = Sesame.Apps.Clean(text);
            if (app != null && !list.Contains(app)) list.Add(app);
        }

        private static void Add(List<string> list, string text)
        {
            string site = Clean(text);
            if (site != null && !list.Contains(site)) list.Add(site);
        }

        private static string YesNo(bool b) { return b ? "yes" : "no"; }

        private static string[] Lines(string path)
        {
            try { return File.ReadAllLines(path, Encoding.UTF8); }
            catch (IOException) { return new string[0]; }
            catch (UnauthorizedAccessException) { return new string[0]; }
        }

        private void Write(string name, IEnumerable<string> lines)
        {
            Directory.CreateDirectory(Folder);
            string path = Path.Combine(Folder, name), part = path + ".part";
            File.WriteAllLines(part, lines, new UTF8Encoding(false));
            if (File.Exists(path)) File.Replace(part, path, null);
            else File.Move(part, path);
        }
    }
}
