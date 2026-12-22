using System;
using System.Collections.Generic;
using System.Globalization;

namespace Sesame
{
    public static class Texts
    {
        private static readonly Dictionary<string, string[]> all = new Dictionary<string, string[]>
        {
            { "home", new[] { "Gate", "Kapı" } },
            { "choose", new[] { "Sites and apps", "Siteler ve uygulamalar" } },
            { "test", new[] { "Test a site", "Site testi" } },
            { "settings", new[] { "Settings", "Ayarlar" } },
            { "closed", new[] { "The gate is closed", "Kapı kapalı" } },
            { "closedHint", new[] { "Click it to open. Nothing on this computer is changed now.", "Açmak için tıkla. Şu an bilgisayarında hiçbir şey değişmiş değil." } },
            { "opened", new[] { "The gate is open", "Kapı açık" } },
            { "openedAll", new[] { "Blocked sites are opened for every program that uses the proxy of Windows.", "Windows vekil ayarını kullanan her programda engelli siteler açılır." } },
            { "openedChosen", new[] { "Only for what you have chosen: {0} sites, {1} apps.", "Yalnızca seçtiklerin için: {0} site, {1} uygulama." } },
            { "openedManual", new[] { "Set 127.0.0.1:{0} as the proxy in your program.", "Programında vekil olarak 127.0.0.1:{0} ayarla." } },
            { "everything", new[] { "Everything", "Her şey" } },
            { "onlyChosen", new[] { "Only what I choose", "Yalnızca seçtiklerim" } },
            { "down", new[] { "received", "alınan" } },
            { "up", new[] { "sent", "gönderilen" } },
            { "helped", new[] { "opened", "açılan" } },
            { "blockedCount", new[] { "still blocked", "açılamayan" } },
            { "connections", new[] { "Connections", "Bağlantılar" } },
            { "noConnections", new[] { "Open the gate and visit a site. You will see here what happens.", "Kapıyı aç ve bir siteye gir. Olan biteni burada görürsün." } },
            { "chosen", new[] { "Chosen", "Seçtiklerim" } },
            { "exceptions", new[] { "Exceptions", "İstisnalar" } },
            { "chosenHint", new[] { "Used in the mode \"Only what I choose\". One of both is enough: a chosen site in any app, or any site in a chosen app.", "\"Yalnızca seçtiklerim\" modunda kullanılır. Biri yeter: her uygulamada seçili site ya da seçili uygulamada her site." } },
            { "exceptionsHint", new[] { "These are never touched, in both modes. Good for banks and for games that do not like it.", "Bunlara iki modda da hiç dokunulmaz. Banka siteleri ve sorun çıkaran oyunlar için." } },
            { "sites", new[] { "Sites", "Siteler" } },
            { "apps", new[] { "Apps", "Uygulamalar" } },
            { "add", new[] { "Add", "Ekle" } },
            { "browse", new[] { "Find on disk", "Diskte bul" } },
            { "openNow", new[] { "Open now", "Şu an açık" } },
            { "packs", new[] { "Ready lists", "Hazır listeler" } },
            { "startWith", new[] { "Start an app through the gate", "Uygulamayı kapıdan geçirerek başlat" } },
            { "startWithHint", new[] { "For apps that do not look at the proxy of Windows. Close the app first.", "Windows vekil ayarına bakmayan uygulamalar için. Önce uygulamayı kapat." } },
            { "remove", new[] { "Remove", "Kaldır" } },
            { "notASite", new[] { "That is not the address of a site. Example: example.com", "Bu bir site adresi değil. Örnek: example.com" } },
            { "notAnApp", new[] { "That is not the name of a program. Example: game.exe", "Bu bir program adı değil. Örnek: oyun.exe" } },
            { "testHint", new[] { "Opens the site with every method and shows which ones work with your provider.", "Siteyi her yöntemle açar ve sağlayıcında hangilerinin çalıştığını gösterir." } },
            { "start", new[] { "Test", "Dene" } },
            { "testing", new[] { "Testing…", "Deneniyor…" } },
            { "asItIs", new[] { "Without SesameDPI", "SesameDPI olmadan" } },
            { "onlyDns", new[] { "Only encrypted DNS", "Yalnızca şifreli DNS" } },
            { "Split", new[] { "Split", "Bölme" } },
            { "Record", new[] { "TLS records", "TLS kayıtları" } },
            { "Disorder", new[] { "Wrong order", "Ters sıra" } },
            { "RecordDisorder", new[] { "TLS records + wrong order", "TLS kayıtları + ters sıra" } },
            { "Chunks", new[] { "Small pieces", "Küçük parçalar" } },
            { "RecordChunks", new[] { "TLS records + small pieces", "TLS kayıtları + küçük parçalar" } },
            { "Works", new[] { "Works", "Çalışıyor" } },
            { "CutOff", new[] { "Connection cut", "Bağlantı kesildi" } },
            { "Silent", new[] { "No answer", "Cevap yok" } },
            { "WrongCertificate", new[] { "Somebody else answers", "Başkası cevap veriyor" } },
            { "NoAddress", new[] { "No address found", "Adres bulunamadı" } },
            { "NotReachable", new[] { "Address not reachable", "Adrese ulaşılamıyor" } },
            { "sumFree", new[] { "This site is not blocked for you.", "Bu site sende engelli değil." } },
            { "sumDns", new[] { "Only the DNS is blocked. The encrypted DNS is enough.", "Yalnızca DNS engellenmiş. Şifreli DNS yetiyor." } },
            { "sumHelp", new[] { "The site is blocked, and it opens with: {0}", "Site engelli, şununla açılıyor: {0}" } },
            { "sumNone", new[] { "No method works. It may be blocked by its address, or it is down. A VPN is needed for that.", "Hiçbir yöntem çalışmıyor. Adresi engellenmiş ya da site kapalı olabilir. Bunun için VPN gerekir." } },
            { "method", new[] { "Method", "Yöntem" } },
            { "automatic", new[] { "Automatic", "Otomatik" } },
            { "methodHint", new[] { "Automatic tries them one after the other and remembers for each site what has worked.", "Otomatik, yöntemleri sırayla dener ve her sitede çalışanı hatırlar." } },
            { "forget", new[] { "Forget what was learned ({0})", "Öğrenilenleri unut ({0})" } },
            { "dns", new[] { "Encrypted DNS", "Şifreli DNS" } },
            { "dnsOff", new[] { "Off", "Kapalı" } },
            { "dnsFallback", new[] { "Use the DNS of Windows if no encrypted server answers", "Şifreli sunucuların hiçbiri cevap vermezse Windows'un DNS'ini kullan" } },
            { "windows", new[] { "Windows", "Windows" } },
            { "setProxy", new[] { "Set the proxy of Windows while the gate is open", "Kapı açıkken Windows vekil ayarını yap" } },
            { "autostart", new[] { "Start with Windows, with the gate open", "Windows ile başlat, kapı açık olsun" } },
            { "port", new[] { "Port", "Port" } },
            { "language", new[] { "Language", "Dil" } },
            { "limits", new[] { "What it cannot do", "Neyi yapamaz" } },
            { "limitsText", new[] { "It is not a VPN: your address stays visible, and nothing is encrypted that was not encrypted before. It cannot open sites that are blocked by their address. Voice chat and most games use UDP, which does not go through it.", "VPN değildir: adresin görünür kalır, önceden şifreli olmayan hiçbir şey şifrelenmez. Adresinden engellenen siteleri açamaz. Sesli sohbet ve çoğu oyun UDP kullanır, bu da buradan geçmez." } },
            { "direct", new[] { "not touched", "dokunulmadı" } },
            { "tryNumber", new[] { "try {0}", "{0}. deneme" } },
            { "stateBlocked", new[] { "blocked", "engelli" } },
            { "stateFailed", new[] { "failed", "olmadı" } },
            { "show", new[] { "Show", "Göster" } },
            { "open", new[] { "Open the gate", "Kapıyı aç" } },
            { "close", new[] { "Close the gate", "Kapıyı kapat" } },
            { "quit", new[] { "Quit", "Çık" } },
            { "stillHere", new[] { "SesameDPI keeps running down here.", "SesameDPI burada çalışmaya devam ediyor." } },
            { "portUsed", new[] { "Port {0} is already used by another program. Choose another one in the settings.", "{0} portunu başka bir program kullanıyor. Ayarlardan başka bir port seç." } },
            { "programs", new[] { "Programs", "Programlar" } }
        };

        public static string Language = "en";

        public static string Default { get { return CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "tr" ? "tr" : "en"; } }

        public static string Get(string key, params object[] values)
        {
            string text = all[key][Language == "tr" ? 1 : 0];
            return values.Length == 0 ? text : string.Format(CultureInfo.InvariantCulture, text, values);
        }

        public static string Size(long bytes)
        {
            string[] units = { "B", "KB", "MB", "GB", "TB" };
            double n = bytes;
            int u = 0;
            while (n >= 1000 && u < 4) { n /= 1000; u++; }
            return n.ToString(u == 0 || n >= 100 ? "0" : "0.0", CultureInfo.GetCultureInfo(Language)) + " " + units[u];
        }

        public static IEnumerable<string> Keys { get { return all.Keys; } }
    }
}
