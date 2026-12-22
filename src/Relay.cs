using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Xml;

namespace LeiRoute
{
    // A relay is a validated observation. It is never read from a command line.
    internal sealed class Relay
    {
        public string Region { get; private set; }
        public IPAddress Address { get; private set; }

        private Relay(string region, IPAddress address)
        {
            Region = region;
            Address = address;
        }

        private static readonly Dictionary<string, Tail> Readers =
            new Dictionary<string, Tail>(StringComparer.OrdinalIgnoreCase);

        public static Relay Detect()
        {
            lock (Readers)
            {
                var live = FindClients();
                foreach (var path in Readers.Keys.Where(p => !live.ContainsKey(p)).ToArray())
                    Readers.Remove(path);

                Relay active = null;
                foreach (var client in live)
                {
                    Tail reader;
                    if (!Readers.TryGetValue(client.Key, out reader))
                        Readers[client.Key] = reader = new Tail();
                    Relay next;
                    try { next = reader.Scan(client.Key, client.Value, DateTime.Now); }
                    catch (UnauthorizedAccessException) { throw new IOException("Relay log unavailable."); }
                    catch (IOException) { throw new IOException("Relay log unavailable."); }
                    if (next == null) continue;
                    // Do not guess between two independent active installations.
                    if (active != null && !active.Address.Equals(next.Address)) return null;
                    active = next;
                }
                return active;
            }
        }

        private static Dictionary<string, Dictionary<int, DateTime>> FindClients()
        {
            var result = new Dictionary<string, Dictionary<int, DateTime>>(StringComparer.OrdinalIgnoreCase);
            int session;
            using (var self = Process.GetCurrentProcess()) session = self.SessionId;
            foreach (var process in Process.GetProcessesByName("leigod"))
            using (process)
            {
                try
                {
                    if (process.SessionId != session) continue;
                    var executable = process.MainModule.FileName;
                    if (!Path.GetFileName(executable).Equals("leigod.exe", StringComparison.OrdinalIgnoreCase)
                        || executable.StartsWith(@"\\", StringComparison.Ordinal)) continue;
                    var root = Path.GetDirectoryName(executable);
                    if (new DriveInfo(Path.GetPathRoot(root)).DriveType != DriveType.Fixed) continue;
                    var resources = Path.Combine(root, "resources");
                    var logs = Path.Combine(resources, "llogs");
                    if (!Directory.Exists(logs) || IsLink(root) || IsLink(resources) || IsLink(logs)) continue;
                    Dictionary<int, DateTime> pids;
                    if (!result.TryGetValue(logs, out pids))
                        result[logs] = pids = new Dictionary<int, DateTime>();
                    pids[process.Id] = process.StartTime;
                }
                catch (Win32Exception) { } // Different integrity level or a process that exited.
                catch (InvalidOperationException) { }
                catch (UnauthorizedAccessException) { }
                catch (DirectoryNotFoundException) { }
                catch (FileNotFoundException) { }
            }
            return result;
        }

        private static bool IsLink(string path)
        {
            return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
        }

        // Only bind the fields needed for routing. Never persist, print or pass through
        // raw JSON, which can contain private account or connection details.
        [DataContract]
        private sealed class Packet
        {
            [DataMember(Name = "method")] public int Method { get; set; }
            [DataMember(Name = "notify")] public int Notify { get; set; }
            [DataMember(Name = "code")] public int Code { get; set; }
            [DataMember(Name = "param")] public Request Param { get; set; }
            [DataMember(Name = "data")] public Result Data { get; set; }
        }

        [DataContract]
        private sealed class Request
        {
            [DataMember(Name = "game_id")] public int Game { get; set; }
            [DataMember(Name = "game_name")] public string Name { get; set; }
            [DataMember(Name = "area_id")] public int Area { get; set; }
        }

        [DataContract]
        private sealed class Result
        {
            [DataMember(Name = "game_id")] public int Game { get; set; }
            [DataMember(Name = "acc_result")] public int? Success { get; set; }
            [DataMember(Name = "first_area_text")] public string Area { get; set; }
            [DataMember(Name = "speed_ip")] public string Ip { get; set; }
            [DataMember(Name = "line_delay")] public int? Delay { get; set; }
        }

        internal static IPAddress PublicAddress(string text)
        {
            IPAddress ip;
            if (String.IsNullOrEmpty(text) || text.Length > 15 || !IPAddress.TryParse(text, out ip)
                || ip.ToString() != text) return null;
            var b = ip.GetAddressBytes();
            if (b.Length != 4 || b[0] == 0 || b[0] == 10 || b[0] == 127 || b[0] >= 224
                || (b[0] == 100 && b[1] >= 64 && b[1] <= 127)
                || (b[0] == 169 && b[1] == 254)
                || (b[0] == 172 && b[1] >= 16 && b[1] <= 31)
                || (b[0] == 192 && (b[1] == 168 || (b[1] == 0 && (b[2] == 0 || b[2] == 2))
                                     || (b[1] == 88 && b[2] == 99)))
                || (b[0] == 198 && (b[1] == 18 || b[1] == 19 || (b[1] == 51 && b[2] == 100)))
                || (b[0] == 203 && b[1] == 0 && b[2] == 113)) return null;
            return ip;
        }

        internal sealed class Session
        {
            private readonly DataContractJsonSerializer decoder = new DataContractJsonSerializer(typeof(Packet));
            private Relay candidate;
            private int pid, game, requestedGame, requestedArea;
            private DateTime started, nodeTime, heartbeat, last;

            internal Relay Current(Dictionary<int, DateTime> live, DateTime now)
            {
                DateTime actual;
                if (candidate == null || !live.TryGetValue(pid, out actual) || started != actual
                    || heartbeat < nodeTime || heartbeat < now.AddSeconds(-90)
                    || heartbeat > now.AddSeconds(5)) return null;
                return candidate;
            }

            internal void Accept(string line, Dictionary<int, DateTime> live, DateTime now)
            {
                if (line.Length < 32 || line.Length > 65536 || line[0] != '[') return;
                var end = line.IndexOf(']');
                int id;
                DateTime when, launch;
                if (end < 2 || end > 11 || line.Length <= end + 25 || line[end + 1] != '['
                    || !Int32.TryParse(line.Substring(1, end - 1), NumberStyles.None,
                        CultureInfo.InvariantCulture, out id)
                    || !live.TryGetValue(id, out launch)
                    || !DateTime.TryParseExact(line.Substring(end + 2, 23), "yyyy-MM-dd HH:mm:ss.fff",
                        CultureInfo.InvariantCulture, DateTimeStyles.None, out when)
                    || when < launch || when > now.AddSeconds(5) || when < last) return;
                int pos = line.IndexOf('{', end + 25);
                if (pos < 0 || (line.IndexOf("100006", pos, StringComparison.Ordinal) < 0
                             && line.IndexOf("100007", pos, StringComparison.Ordinal) < 0
                             && line.IndexOf("100008", pos, StringComparison.Ordinal) < 0)) return;
                Packet packet;
                try
                {
                    using (var stream = new MemoryStream(Encoding.UTF8.GetBytes(line.Substring(pos))))
                        packet = (Packet)decoder.ReadObject(stream);
                }
                catch (SerializationException) { return; }
                catch (XmlException) { return; }
                catch (FormatException) { return; }
                catch (OverflowException) { return; }
                if (packet == null || packet.Method < 100006 || packet.Method > 100008) return;
                if (packet.Method == 100006 || packet.Method == 100007 || packet.Notify == 36)
                {
                    last = when;
                    candidate = null;
                    if (packet.Method == 100006 && packet.Param == null) return; // start acknowledgement
                    pid = id;
                    started = launch;
                    requestedGame = requestedArea = 0;
                    if (packet.Method == 100006 && packet.Param != null)
                    {
                        requestedGame = String.Equals(packet.Param.Name, "Valorant",
                            StringComparison.OrdinalIgnoreCase) ? packet.Param.Game : -1;
                        requestedArea = packet.Param.Area;
                    }
                    return;
                }
                var data = packet.Data;
                if (packet.Notify == 1)
                {
                    last = when;
                    candidate = null;
                    if (data == null || data.Success != 0 || packet.Code != 200
                        || (data.Game != 1559 && data.Game != 7557)) return;
                    int area;
                    if (!Int32.TryParse(data.Area, NumberStyles.None, CultureInfo.InvariantCulture, out area)
                        || area <= 0) return;
                    var ip = PublicAddress(data.Ip);
                    if (ip == null) return;
                    var sameRequest = id == pid && started == launch && requestedGame != 0;
                    if (sameRequest && requestedGame != data.Game) return;
                    string region;
                    if ((data.Game == 1559 && area == 2552) || (data.Game == 7557 && area == 15259))
                        region = "日服";
                    else if (data.Game == 7557 && area == 15257) region = "中国港服";
                    else if (sameRequest && requestedArea == area) region = "VALORANT";
                    else return;
                    if (!sameRequest) requestedGame = requestedArea = 0;
                    candidate = new Relay(region, ip);
                    game = data.Game;
                    pid = id;
                    started = launch;
                    nodeTime = when;
                    heartbeat = DateTime.MinValue;
                }
                else if (packet.Notify == 7 && candidate != null && pid == id && started == launch
                    && when >= nodeTime && data != null)
                {
                    last = when;
                    if (game != data.Game) candidate = null;
                    else if (packet.Code == 200 && data.Delay.HasValue) heartbeat = when;
                }
            }
        }

        // File offsets point after the last complete newline. A partial record is
        // reread next time; no raw line or handle is retained between polls.
        internal sealed class Tail
        {
            private Session session = new Session();
            private string file;
            private DateTime created;
            private long offset;
            private bool skipping;

            internal Relay Scan(string folder, Dictionary<int, DateTime> live, DateTime now)
            {
                var files = new DirectoryInfo(folder).EnumerateFiles("socket-*.log")
                    .Where(f => (f.Attributes & FileAttributes.ReparsePoint) == 0)
                    .OrderByDescending(f => f.LastWriteTimeUtc).ThenByDescending(f => f.Name)
                    .Take(3).Reverse().ToArray();
                int first = Array.FindIndex(files, f => f.FullName == file && f.CreationTimeUtc == created);
                if (first < 0 || files[first].Length < offset)
                {
                    first = 0;
                    file = null;
                    session = new Session();
                }
                for (int i = first; i < files.Length; i++)
                {
                    var f = files[i];
                    if (file != f.FullName)
                    {
                        file = f.FullName;
                        created = f.CreationTimeUtc;
                        offset = Math.Max(0L, f.Length - 32L * 1024 * 1024);
                        skipping = offset != 0;
                    }
                    if (f.Length == offset) continue;
                    using (var input = new FileStream(file, FileMode.Open, FileAccess.Read,
                        FileShare.ReadWrite | FileShare.Delete))
                    {
                        input.Position = offset;
                        var bytes = new byte[16384];
                        var line = new byte[65536];
                        int used = 0;
                        while (input.Position < f.Length)
                        {
                            long start = input.Position;
                            int n = input.Read(bytes, 0, (int)Math.Min(bytes.Length, f.Length - start));
                            if (n == 0) break;
                            for (int j = 0; j < n; j++)
                            {
                                if (bytes[j] == 10)
                                {
                                    if (!skipping && used > 0)
                                        session.Accept(Encoding.UTF8.GetString(line, 0, used), live, now);
                                    skipping = false;
                                    used = 0;
                                    offset = start + j + 1;
                                }
                                else if (used == line.Length) skipping = true;
                                else if (!skipping) line[used++] = bytes[j];
                            }
                            if (skipping) offset = input.Position;
                        }
                    }
                }
                return session.Current(live, now);
            }
        }
    }
}
