using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security;
using Microsoft.Win32;

namespace LeiRoute
{
    // Only compact labels and process identities leave discovery. No command
    // line, IP, registry entry or executable path is written to the status file.
    internal sealed class ClientSet
    {
        internal const string LeiGod = "雷神加速器";
        internal bool HasLeiGod;
        internal readonly Dictionary<int, long> Live = new Dictionary<int, long>();
        internal readonly Dictionary<int, string> Names = new Dictionary<int, string>();

        internal string Label()
        {
            var names = new SortedSet<string>(Names.Values, StringComparer.Ordinal);
            if (HasLeiGod) names.Add(LeiGod);
            return names.Count > 1 ? "已发现 " + names.Count + " 款加速器" : names.FirstOrDefault() ?? "";
        }
    }

    // An executable name is a hint, never a sufficient reason to route traffic.
    // Require either an installation record for that product and location, or
    // corresponding product metadata on a local executable.
    internal sealed class ClientScanner
    {
        internal sealed class Brand
        {
            internal readonly string Label;
            internal readonly string[] Titles;
            internal readonly string[] Programs;

            internal Brand(string label, string titles, string programs)
            {
                Label = label;
                Titles = titles.Split('|');
                Programs = programs.Split('|');
            }
            internal bool HasTitle(string title)
            {
                if (String.IsNullOrWhiteSpace(title) || title.Length > 200) return false;
                string clean = title.Trim().Replace(" ", "");
                return Titles.Any(t => clean.Equals(t, StringComparison.OrdinalIgnoreCase) ||
                    (clean.Length > t.Length && clean.StartsWith(t, StringComparison.OrdinalIgnoreCase) &&
                    "vV(（-0123456789".IndexOf(clean[t.Length]) >= 0));
            }
        }

        static readonly Brand[] Brands = {
            new Brand("网易 UU", "网易UU加速器|网易UU网游加速器|UU加速器|UU网游加速器|网易UU|UUBooster|UUGameBooster",
                "uu|uu_ball|uu_neths_helper|uu_neth_helper|uubooster|uugameassistant"),
            new Brand("迅游", "迅游加速器|迅游网游加速器|迅游国际网游加速器|迅游国际版|迅游国际加速器|XunYou",
                "xunyou|xunyouint|sngaccelerator"),
            new Brand("奇游", "奇游加速器|奇游电竞加速器|奇游网游加速器|Qiyou",
                "qiyou|qyacc|qiyuacc|qiyouclient|qiyouacc"),
            new Brand("海豚", "海豚加速器|海豚网游加速器|海豚游戏加速器", "haitun|haitunaccelerator|haitunjsq"),
            new Brand("腾讯加速器", "腾讯网游加速器|腾讯加速器|腾讯游戏加速器", "qqgameacc|taccelerator")
        };

        internal sealed class Install
        {
            internal Brand Product;
            internal string Folder, Main;

            internal bool Contains(string path)
            {
                return String.Equals(Main, path, StringComparison.OrdinalIgnoreCase) ||
                    (Folder != null && path.StartsWith(Folder, StringComparison.OrdinalIgnoreCase));
            }
        }

        static readonly Dictionary<string, Brand> Known = Brands
            .SelectMany(x => x.Programs.Select(p => new { Name = p, Product = x }))
            .ToDictionary(x => x.Name, x => x.Product, StringComparer.OrdinalIgnoreCase);
        readonly List<Install> installs = new List<Install>();
        readonly HashSet<string> registeredApps = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly Stopwatch age = new Stopwatch();

        static string LocalAbsolute(string input)
        {
            if (String.IsNullOrWhiteSpace(input) || input.Length > 1024) return null;
            string path = input.Trim().Trim('"').TrimEnd('\\');
            if (path.Length <= 3 || path[1] != ':' || path[2] != '\\' || path.IndexOf(':', 2) >= 0 ||
                path.IndexOfAny(new[] { '*', '?', '"', '/', '<', '>', '|' }) >= 0 || path.Any(Char.IsControl))
                return null;
            try { return path == Path.GetFullPath(path) ? path : null; }
            catch (ArgumentException) { return null; }
            catch (NotSupportedException) { return null; }
            catch (IOException) { return null; }
        }

        // Unknown products must explicitly describe a game accelerator. Do not
        // treat any generic "booster", VPN or download manager as a client.
        internal static Brand ProductFromTitle(string title)
        {
            if (String.IsNullOrWhiteSpace(title) || title.Length > 200) return null;
            var brand = Brands.FirstOrDefault(b => b.HasTitle(title));
            if (brand != null) return brand;
            string clean = title.Trim().Replace(" ", "");
            foreach (string suffix in new[] { "游戏加速器", "网游加速器", "电竞加速器" })
            {
                int at = clean.IndexOf(suffix, StringComparison.Ordinal);
                if (at < 1 || at > 18) continue;
                string label = clean.Substring(0, at + suffix.Length);
                if (!label.All(c => Char.IsLetterOrDigit(c) || c == '-' || c == '+')) continue;
                var generic = new Brand(label, label, "");
                if (generic.HasTitle(title)) return generic;
            }
            return null;
        }

        internal static Install Registration(string title, string folder, string icon)
        {
            var brand = ProductFromTitle(title);
            if (brand == null) return null;
            string root = LocalAbsolute(folder), main = null;
            if (!String.IsNullOrEmpty(icon))
            {
                int end = icon.LastIndexOf(".exe", StringComparison.OrdinalIgnoreCase);
                if (end > 0) main = LocalAbsolute(icon.Substring(0, end + 4));
            }
            if (main != null && root == null) root = Path.GetDirectoryName(main);
            if (main == null && !Brands.Contains(brand)) return null;
            if (root == null || root.Length <= 3 || root.Equals(Environment.GetFolderPath(
                Environment.SpecialFolder.ProgramFiles), StringComparison.OrdinalIgnoreCase) ||
                root.Equals(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), StringComparison.OrdinalIgnoreCase))
                return null;
            return new Install { Product = brand, Folder = root.TrimEnd('\\') + "\\", Main = main };
        }

        static string ReadValue(RegistryKey key, string name)
        {
            return key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
        }

        void RefreshInstalls()
        {
            if (age.IsRunning && age.Elapsed.TotalSeconds < 60) return;
            installs.Clear();
            registeredApps.Clear();
            foreach (var hive in new[] { RegistryHive.LocalMachine, RegistryHive.CurrentUser })
            foreach (var view in new[] { RegistryView.Registry32, RegistryView.Registry64 })
            {
                try
                {
                    using (var root = RegistryKey.OpenBaseKey(hive, view))
                    using (var list = root.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"))
                    {
                        if (list == null) continue;
                        foreach (var id in list.GetSubKeyNames())
                        {
                            try
                            {
                                using (var key = list.OpenSubKey(id))
                                {
                                    if (key == null) continue;
                                    string title = ReadValue(key, "DisplayName");
                                    if (ProductFromTitle(title) == null) continue;
                                    var record = Registration(title, ReadValue(key, "InstallLocation"), ReadValue(key, "DisplayIcon"));
                                    if (record == null) continue;
                                    installs.Add(record);
                                    if (record.Main != null) registeredApps.Add(Path.GetFileNameWithoutExtension(record.Main));
                                }
                            }
                            catch (UnauthorizedAccessException) { }
                            catch (SecurityException) { }
                            catch (IOException) { }
                        }
                    }
                }
                catch (UnauthorizedAccessException) { }
                catch (SecurityException) { }
                catch (IOException) { }
            }
            age.Restart();
        }

        internal static string Identify(string path, IEnumerable<Install> installed, Func<string> product)
        {
            Brand brand;
            if (String.IsNullOrEmpty(path) || !path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return null;
            if (Known.TryGetValue(Path.GetFileNameWithoutExtension(path), out brand))
            {
                if (installed.Any(x => x.Product == brand && x.Contains(path))) return brand.Label;
                return brand.HasTitle(product()) ? brand.Label : null;
            }
            foreach (Install entry in installed)
                if (String.Equals(entry.Main, path, StringComparison.OrdinalIgnoreCase)
                    && entry.Product.HasTitle(product())) return entry.Product.Label;
            return null;
        }

        internal ClientSet Running()
        {
            RefreshInstalls();
            int desktop;
            using (var self = Process.GetCurrentProcess()) desktop = self.SessionId;
            var found = new ClientSet();
            foreach (var process in Process.GetProcesses())
            using (process)
            {
                try
                {
                    string name = process.ProcessName;
                    bool lei = name.Equals("leigod", StringComparison.OrdinalIgnoreCase);
                    if (!lei && !Known.ContainsKey(name) && !registeredApps.Contains(name)) continue;
                    if (process.SessionId != desktop && (lei || process.SessionId != 0)) continue;
                    string path = ProcessImage.LocalPath(process);
                    if (path == null || new DriveInfo(Path.GetPathRoot(path)).DriveType != DriveType.Fixed) continue;
                    if (lei)
                    {
                        if (Directory.Exists(Path.Combine(Path.GetDirectoryName(path), "resources", "llogs")))
                            found.HasLeiGod = true;
                        continue;
                    }
                    string label = Identify(path, installs, () => FileVersionInfo.GetVersionInfo(path).ProductName);
                    if (label == null) continue;
                    found.Live[process.Id] = process.StartTime.ToFileTimeUtc();
                    found.Names[process.Id] = label;
                }
                catch (Win32Exception) { }
                catch (InvalidOperationException) { }
                catch (UnauthorizedAccessException) { }
                catch (IOException) { }
                catch (SecurityException) { }
            }
            return found;
        }
    }
}
