using System;
using System.Collections.Generic;
using System.Globalization;

namespace LeiRoute
{
    // Invented packets only. Addresses are parse inputs; no network calls are made.
    internal static class RelayTests
    {
        private static readonly DateTime Epoch = new DateTime(2025, 1, 1, 23, 59, 58);
        private static readonly Dictionary<int, DateTime> Live = new Dictionary<int, DateTime>
        {
            { 100, Epoch.AddMinutes(-4) }, { 101, Epoch.AddMinutes(-1) }
        };

        private static void Check(bool ok, string label)
        {
            if (!ok) throw new InvalidOperationException("Relay test: " + label);
        }

        private static void Feed(Relay.Session s, int t, string body, int pid = 100)
        {
            DateTime time = Epoch.AddSeconds(t);
            var line = String.Format(CultureInfo.InvariantCulture, "[{0}][{1:yyyy-MM-dd HH:mm:ss.fff}] [socket]: {2}",
                pid, time, body.Replace('\'', '"'));
            s.Accept(line, Live, time);
        }

        private static string Node(int game, int area, string address, int result = 0)
        {
            return "{'code':200,'method':100008,'notify':1,'data':{'node_ping':9,'game_id':" +
                game + ",'acc_result':" + result + ",'first_area_text':'" + area +
                "','speed_ip':'" + address + "'}}";
        }

        private static string Beat(int game)
        {
            return "{'code':200,'method':100008,'notify':7,'data':{'game_id':" + game + ",'line_delay':33}}";
        }

        private static void Region(int game, int area)
        {
            var s = new Relay.Session();
            Feed(s, 0, "{'method':100006,'param':{'game_name':'Valorant','game_id':" +
                game + ",'area_id':" + area + "}}");
            Feed(s, 1, Node(game, area, "1.1.1.1"));
            Check(s.Current(Live, Epoch.AddSeconds(1)) == null, "heartbeat required");
            Feed(s, 4, Beat(game));
            Relay selected = s.Current(Live, Epoch.AddSeconds(5));
            Check(selected != null && selected.Address.ToString() == "1.1.1.1", "region " + area);
        }

        public static void Run()
        {
            Region(1559, 2552);
            Region(7557, 15259);
            Region(7557, 15257);
            Region(1559, 9999);
            Region(99123, 765432);
            foreach (string ip in new[] { null, "1", "1.2.3.04", "1.2.3.4:1", "1.2.3.4/32", "1.2.3.4 ", "::1",
                "0.1.2.3", "127.0.0.1", "169.254.10.1", "10.0.0.1", "172.31.9.1", "192.168.1.1", "100.64.0.1",
                "192.0.2.1", "198.51.100.1", "203.0.113.1", "198.19.1.3", "224.1.1.1", "255.255.255.255" })
                Check(Relay.PublicAddress(ip) == null, "reject invalid or non-public endpoint");

            var s = new Relay.Session();
            Feed(s, -400, Node(1559, 2552, "1.1.1.1"));
            Feed(s, 0, Beat(1559));
            Check(s.Current(Live, Epoch) == null, "before process start");
            Feed(s, 1, Node(1559, 2552, "1.1.1.1"));
            Feed(s, 2, Beat(1559), 101);
            Check(s.Current(Live, Epoch.AddSeconds(2)) == null, "heartbeat PID");
            Feed(s, 3, Beat(1559));
            Check(s.Current(Live, Epoch.AddSeconds(3)) != null, "cross midnight");
            Check(s.Current(new Dictionary<int, DateTime> { { 100, Epoch } }, Epoch.AddSeconds(4)) == null,
                "PID reused");
            Check(s.Current(Live, Epoch.AddSeconds(94)) == null, "stale heartbeat");
            Feed(s, 4, Node(1559, 2552, "8.8.8.8"));
            Feed(s, 5, Beat(1559));
            Check(s.Current(Live, Epoch.AddSeconds(6)).Address.ToString() == "8.8.8.8", "same region change");
            Feed(s, 7, Node(7557, 15257, "1.1.1.1"));
            Feed(s, 8, Beat(7557));
            Check(s.Current(Live, Epoch.AddSeconds(8)).Address.ToString() == "1.1.1.1", "changed region");
            Feed(s, 9, "{'method':100007}");
            Feed(s, 10, Beat(7557));
            Check(s.Current(Live, Epoch.AddSeconds(10)) == null, "stopped");
            Feed(s, 11, Node(7557, 15257, "1.1.1.1", 8));
            Feed(s, 12, Beat(7557));
            Check(s.Current(Live, Epoch.AddSeconds(12)) == null, "failed acceleration");
            Feed(s, 13, Node(2222, 2552, "1.1.1.1"));
            Feed(s, 14, Beat(2222));
            Check(s.Current(Live, Epoch.AddSeconds(14)) != null, "other game");
            Feed(s, 15, Node(1559, 9999, "1.1.1.1"));
            Feed(s, 16, Beat(1559));
            Check(s.Current(Live, Epoch.AddSeconds(16)) != null, "new region");
            Feed(s, 17, "{'method':100008,'notify':1,'data':{'game_id':");
            Feed(s, 18, Node(1559, 2552, "1.1.1.1"));
            Feed(s, 19, Beat(7557));
            Check(s.Current(Live, Epoch.AddSeconds(19)) == null, "mismatched game");
            Feed(s, 20, Node(1559, 2552, "1.1.1.1"));
            Feed(s, 21, Beat(1559));
            Feed(s, 22, "{'method':100008,'notify':36}");
            Check(s.Current(Live, Epoch.AddSeconds(22)) == null, "terminal event");
            Feed(s, 23, "{'method':100006,'param':{'game_name':'Example Game','game_id':31827}}");
            Feed(s, 24, Node(7557, 15257, "1.1.1.1"));
            Feed(s, 25, Beat(7557));
            Check(s.Current(Live, Epoch.AddSeconds(25)) == null, "ignore stale result from a previous game");
            Feed(s, 26, "{'code':200,'method':100008,'notify':1,'data':{" +
                "'game_id':31827,'acc_result':0,'speed_ip':'8.8.4.4'}}");
            Feed(s, 27, Beat(31827));
            Check(s.Current(Live, Epoch.AddSeconds(27)).Address.ToString() == "8.8.4.4", "no area or title required");
            Feed(s, 28, Node(0, 999, "1.1.1.1"));
            Feed(s, 29, Beat(0));
            Check(s.Current(Live, Epoch.AddSeconds(29)) == null, "invalid game id");
        }
    }
}
