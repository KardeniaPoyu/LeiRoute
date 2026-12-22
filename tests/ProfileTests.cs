using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;

namespace LeiRoute
{
    static class ProfileTests
    {
        const string App = @"C:\Games\游戏加速器\relay helper.exe";
        static readonly long Epoch = new DateTime(2025, 5, 1, 10, 0, 0, DateTimeKind.Utc).ToFileTimeUtc();
        static long At(int seconds) { return Epoch + seconds * TimeSpan.TicksPerSecond; }
        static readonly uint A = Raw("8.8.4.4"), B = Raw("1.0.0.1");

        static uint Raw(string ip) { return BitConverter.ToUInt32(IPAddress.Parse(ip).GetAddressBytes(), 0); }
        static void Check(bool ok, string label)
        {
            if (!ok) throw new InvalidOperationException("Profile test: " + label);
        }

        static void Reject(Action create)
        {
            try { create(); }
            catch (ArgumentException) { return; }
            catch (FormatException) { return; }
            throw new InvalidOperationException("Invalid profile accepted");
        }

        static void Burst(TrafficWindow window, uint ip, int second, int port = 3400, bool tcp = false, int pid = 1)
        {
            for (int i = 0; i < 15; ++i) window.Observe(pid, At(second), ip, port, tcp);
        }

        internal static void Run()
        {
            var fixedIPs = new Profile(Source.Addresses, "自定义网卡", "8.8.4.4，1.0.0.1\n8.8.4.4", "");
            var selected = new Profile(Source.Process, "", App + "\n" + App.ToLowerInvariant(), "4444, 3300，3300");
            Check(selected.Ports.SequenceEqual(new[] { 3300, 4444 }) && selected.Apps.Length == 1, "deduplicate apps and ports");
            Check(fixedIPs.Addresses.Length == 2, "deduplicate IPs");
            foreach (Profile p in new[] { new Profile(), selected, fixedIPs })
            {
                var decoded = Profile.Decode(p.Encode());
                Check(decoded.Mode == p.Mode && decoded.Encode() == p.Encode(), "round trip");
            }
            foreach (string input in new[] { "", "10.0.0.1", "::1", "10.5", "1.1.1.1:8000", "1.1.1.1/32",
                "1.1.1.1,garbage", "192.0.2.1", "198.18.5.1", String.Join(" ", Enumerable.Range(1, 9).Select(i => "1.1.1." + i)) })
                Reject(() => new Profile(Source.Addresses, "", input, ""));
            foreach (string path in new[] { "", "name.exe", @"\\share\net\app.exe", @"C:\A\..\a.exe", @"C:\app.cmd",
                @"C:\foo.exe:stream.exe", @"C:\x.exe --args", @"C:\a*.exe" })
                Reject(() => new Profile(Source.Process, "", path, ""));
            foreach (string ports in new[] { "0", "-1", "65536", "11.0", "10-20", "x", String.Join(",", Enumerable.Range(1, 17)) })
                Reject(() => new Profile(Source.Process, "", App, ports));
            Reject(() => new Profile(Source.LeiGod, "test\nnewline", "", ""));
            Reject(() => Profile.Decode("invalid-data"));
            Reject(() => Profile.Decode(new string('a', 8200)));
            using (var self = Process.GetCurrentProcess())
                Check(ProcessImage.LocalPath(self) != null, "query own path");

            string state;
            var live = new Dictionary<int, long> { { 1, At(0) }, { 2, At(0) } };
            var w = new TrafficWindow(new int[0]);
            w.Allow(live);
            foreach (int t in new[] { 0, 2, 3 })
            {
                Burst(w, A, t, 443);
                Burst(w, A, t, 8443);
                Burst(w, A, t, 3000, true);
                Burst(w, B, t, 5000, false, 3);
                Burst(w, Raw("192.168.2.1"), t);
                Burst(w, Raw("198.18.0.5"), t);
            }
            Burst(w, A, -5);
            Burst(w, A, -3);
            Burst(w, A, 3);
            Check(w.Snapshot(At(3), out state).Length == 0, "ignore burst, private IPs, other PID, web, TCP and stale events");
            Burst(w, A, 5);
            Check(w.Snapshot(At(5), out state).Single().ToString() == "8.8.4.4", "stable UDP");
            Burst(w, B, 7); Burst(w, B, 10);
            Burst(w, B, 7, 4200, false, 2); Burst(w, B, 10, 4200, false, 2);
            Check(w.Snapshot(At(10), out state).Length == 2, "two IPs across multiple apps");
            Check(w.Snapshot(At(26), out state).Single().ToString() == "1.0.0.1", "old relay retired");
            w.Allow(new Dictionary<int, long> { { 1, At(11) } });
            Check(w.Snapshot(At(27), out state).Length == 0, "process ended and PID recycled");

            w = new TrafficWindow(new[] { 4500 });
            w.Allow(live);
            Burst(w, A, 1, 4500, true); Burst(w, A, 4, 4500, true);
            Burst(w, B, 1, 5500); Burst(w, B, 4, 5500);
            Check(w.Snapshot(At(5), out state).Single().ToString() == "8.8.4.4", "exact requested TCP port only");
            for (int i = 1; i <= 9; ++i)
            {
                Burst(w, Raw("1.2.3." + i), 8, 4500);
                Burst(w, Raw("1.2.3." + i), 12, 4500);
            }
            Check(w.Snapshot(At(12), out state).Length == 0 && state == "Overflow", "too many targets");
            Check(w.Snapshot(At(34), out state).Length == 0 && state == "Learning", "recover after timeout");
        }
    }
}
