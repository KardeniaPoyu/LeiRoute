using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Net;
using Row = LeiRoute.Route.Row;
using Link = LeiRoute.Route.Link;
using Kind = LeiRoute.Route.Kind;

namespace LeiRoute
{
    // All transitions use an isolated in-memory table. No network access or
    // administrator privileges are required to run these tests.
    internal static class RouteTests
    {
        private static readonly IPAddress A = IPAddress.Parse("8.8.8.8");
        private static readonly IPAddress B = IPAddress.Parse("1.1.1.1");
        private static uint Raw(IPAddress ip) { return BitConverter.ToUInt32(ip.GetAddressBytes(), 0); }
        private static void Require(bool value, string name)
        {
            if (!value) throw new InvalidOperationException("Route test: " + name);
        }

        private static Row Default(uint index, uint metric)
        {
            return new Row {
                Luid = index + 10, Index = index, Family = 2, HopFamily = 2,
                Gateway = index + 100, Valid = uint.MaxValue, Metric = metric
            };
        }

        private sealed class FakeTable : Route.ITable
        {
            internal readonly List<Row> Rows = new List<Row> { Default(1, 0), Default(2, 0) };
            internal readonly Dictionary<uint, Link> Links = new Dictionary<uint, Link> {
                { 1, new Link { Kind = Kind.Tunnel } },
                { 2, new Link { Kind = Kind.Physical, Metric = 30 } },
                { 3, new Link { Kind = Kind.Physical, Metric = 10 } },
                { 4, new Link { Kind = Kind.Other, Metric = 80 } }
            };
            internal int Adds, Deletes, Renewals;
            internal bool Reject;
            public Route.View Read(uint ip)
            {
                var result = new Route.View();
                ulong bestCost = ulong.MaxValue;
                foreach (Row r in Rows)
                {
                    if (r.Prefix >= 1 && r.Prefix <= 3) result.SplitRoutes.Add(r);
                    if (!r.Covers(ip)) continue;
                    Link link = Links[r.Index];
                    result.Links[r.Index] = link;
                    result.Covering.Add(r);
                    if (link.Kind == Kind.Down) continue;
                    ulong cost = link.Metric + (ulong)r.Metric;
                    if (r.Prefix > result.Best.Prefix || (r.Prefix == result.Best.Prefix && cost < bestCost))
                    {
                        bestCost = cost;
                        result.Best = r;
                    }
                }
                return result;
            }
            public bool Find(Row key, out Row row)
            {
                row = Rows.Find(r => r.SameKey(key));
                return row.Index != 0;
            }
            public void Create(Row row)
            {
                Require(row.Prefix == 32 && row.Valid == Route.LeaseSeconds && row.Preferred == row.Valid,
                        "only a leased /32 may be created");
                if (Reject) throw new Win32Exception(5);
                Require(!Rows.Exists(r => r.Prefix == 32 && r.Destination == row.Destination), "no overwrite");
                Rows.Add(row);
                ++Adds;
            }
            public void Renew(Row row)
            {
                Rows[Rows.FindIndex(r => r.SameKey(row))] = row;
                ++Renewals;
            }
            public void Delete(Row row)
            {
                Require(Rows.RemoveAll(r => r.SameKey(row)) == 1, "delete one key");
                ++Deletes;
            }
        }

        public static void Run()
        {
            var t = new FakeTable();
            using (var route = new Route(t))
            {
                foreach (string ip in new[] { "::1", "127.0.0.1", "169.254.2.4", "100.64.0.1",
                                              "198.18.1.1", "192.168.1.1", "0.0.0.0", "239.0.0.8" })
                    Require(route.Sync(IPAddress.Parse(ip), false) == "Conflict", "nonpublic target");
                Require(route.Sync(A, true) == "Needed" && t.Adds == 0, "dry run");
                Require(route.Sync(A, false) == "Active" && t.Rows[2].Destination == Raw(A), "first relay");
                Require(route.Sync(null, true) == "Idle" && t.Deletes == 0, "read-only idle");
                Require(route.Sync(A, false) == "Active" && t.Adds == 1 && t.Renewals == 0, "no churn");
                Row old = t.Rows[2];
                old.Valid = old.Preferred = 45;
                t.Rows[2] = old;
                Require(route.Sync(A, true) == "Active" && t.Renewals == 0, "dry run does not renew");
                Require(route.Sync(A, false) == "Active" && t.Renewals == 1, "renew");
                Require(route.Sync(B, false) == "Active" && t.Rows[2].Destination == Raw(B), "switch");
                Row wifi = t.Rows[1];
                ++wifi.Gateway;
                t.Rows[1] = wifi;
                Require(route.Sync(B, false) == "Active" && t.Rows[2].Gateway == wifi.Gateway, "new gateway");
                t.Rows.RemoveAt(2);
                Require(route.Sync(B, false) == "Active" && t.Adds == 4, "restore missing lease");
                Require(route.Sync(null, false) == "Idle" && t.Rows.Count == 2, "stopped");
                t.Reject = true;
                Require(route.Sync(A, false) == "Error" && t.Rows.Count == 2, "permission denied");
            }

            t = new FakeTable();
            t.Rows.Add(Default(3, 27));
            using (var route = new Route(t))
            {
                Require(route.Sync(A, false) == "Active" && t.Rows[3].Index == 2, "aggregate costs");
                t.Rows[2] = Default(3, 4);
                Require(route.Sync(A, false) == "Active" && t.Rows[3].Index == 3, "wired preference");
                t.Rows[2] = Default(3, 20);
                Require(route.Sync(A, false) == "Conflict" && t.Rows.Count == 3, "equal costs");
                t.Rows.RemoveAt(2);
                Require(route.Sync(A, false) == "Active", "back to one interface");
                t.Rows.Add(Default(4, 1));
                Require(route.Sync(A, false) == "Conflict" && t.Rows.Count == 3, "other VPN");
                Row split = Default(4, 1);
                split.Destination = Raw(IPAddress.Parse("8.8.0.0"));
                split.Prefix = 16;
                t.Rows[2] = split;
                Require(route.Sync(A, false) == "Conflict", "specific policy");
                Require(route.Sync(B, false) == "Active", "unrelated subnet");
            }
            Require(t.Rows.Count == 3, "dispose releases owned lease");
            t = new FakeTable();
            using (var route = new Route(t))
            {
                Require(route.Sync(A, false) == "Active", "prepare modified lease");
                Row replacement = t.Rows[2];
                replacement.Metric = 1;
                replacement.Valid = replacement.Preferred = uint.MaxValue;
                t.Rows[2] = replacement;
                Require(route.Sync(A, false) == "Direct", "keep manually modified route");
            }
            using (var route = new Route(t))
                Require(route.Sync(A, false) == "Direct", "preserve prior host route");
            Require(t.Deletes == 0 && t.Renewals == 0, "manual route untouched");
            t = new FakeTable();
            t.Rows.RemoveAt(1);
            using (var route = new Route(t))
                Require(route.Sync(A, false) == "Waiting" && t.Adds == 0, "no physical network");
            TestTunnels();
            TestPool();
            TestAutomaticTransitions();
        }

        static void TestAutomaticTransitions()
        {
            var t = new FakeTable();
            int bindings = 0;
            var client = new ClientSet { HasLeiGod = true };
            var first = new Discovery(new[] { "neko-tun" }, client, Source.Auto);
            var next = new Discovery(new[] { "Mihomo" }, client, Source.Auto);
            var none = new Discovery(new string[0], client, Source.Auto);
            var two = new Discovery(new[] { "A", "B" }, client, Source.Auto);
            var stopped = new Discovery(new[] { "Mihomo" }, new ClientSet(), Source.Auto);
            using (var monitor = new RouteMonitor(new Profile(), name => {
                ++bindings;
                return new RoutePool(() => new Route(t));
            }))
            {
                Require(monitor.Poll(none, () => A) == "NoTunnel" && t.Adds == 0, "waiting for proxy");
                Require(monitor.Poll(first, () => null) == "Idle", "waiting for acceleration");
                Require(monitor.Poll(first, () => A) == "Active" && bindings == 1, "auto first node");
                Require(monitor.Poll(first, () => B) == "Active" && t.Deletes == 1 && bindings == 1, "auto switch");
                Require(monitor.Poll(next, () => B) == "Active" && t.Deletes == 2 && bindings == 2, "proxy replaced");
                Require(monitor.Poll(two, () => A) == "ManyTunnels" && t.Rows.Count == 2, "two default tunnels");
                Require(monitor.Poll(next, () => A) == "Active", "proxy recovered");
                Require(monitor.Poll(stopped, () => A) == "NoClient" && t.Rows.Count == 2, "stopped client");
                Require(monitor.Poll(next, () => A) == "Active", "client returned");
                Require(monitor.Poll(none, () => A) == "NoTunnel" && t.Adds == t.Deletes, "proxy disabled");
            }
        }

        static void TestTunnels()
        {
            foreach (string alias in new[] { "neko-tun", "Mihomo", "Meta", "CLASH", "Clash.Meta",
                "singbox_tun", "sing-box", "sing-tun", "xray_tun" })
            {
                Require(Route.MatchesTunnel(alias, ""), "known tunnel " + alias);
                Require(!Route.MatchesTunnel(alias, "My Device"), "explicit override");
            }
            Require(!Route.MatchesTunnel("Office VPN", ""), "unknown VPN protected");
            Require(!Route.MatchesTunnel("Not-Mihomo", ""), "exact alias");
            Require(Route.MatchesTunnel("自定义 Tun", "自定义 TUN"), "selected tunnel");

            for (int bits = 1; bits <= 3; ++bits)
            {
                var t = new FakeTable();
                t.Rows.RemoveAt(0);
                for (int i = 0; i < (1 << bits); i++)
                {
                    Row part = Default(1, 90);
                    part.Prefix = (byte)bits;
                    part.Destination = (uint)IPAddress.HostToNetworkOrder(i << (32 - bits));
                    t.Rows.Add(part);
                }
                using (var route = new Route(t))
                {
                    Require(route.Sync(A, false) == "Active", "split default beats physical cost");
                    Require(route.Sync(IPAddress.Parse("210.1.2.3"), true) == "Needed", "upper half of split");
                    var companion = t.Rows[1 << bits];
                    t.Rows.RemoveAt(1 << bits);
                    Require(route.Sync(A, false) == "Conflict" && t.Deletes == 1, "incomplete split");
                    companion.Index = 4;
                    t.Rows.Add(companion);
                    Require(route.Sync(A, false) == "Conflict", "companion on wrong adapter");
                }
            }
            var both = new FakeTable();
            both.Links[4] = new Link { Kind = Kind.Tunnel, Metric = 15 };
            both.Rows.Add(Default(4, 0));
            using (var route = new Route(both))
                Require(route.Sync(A, false) == "Conflict", "two active tunnel defaults");
        }

        static void TestPool()
        {
            var t = new FakeTable();
            string summary;
            using (var pool = new RoutePool(() => new Route(t)))
            {
                Require(pool.Update(new[] { A, B, B }, out summary) == "Active" &&
                    t.Adds == 2 && summary.Contains("2 / 2"), "deduplicated simultaneous nodes");
                Require(pool.Update(new[] { B }, out summary) == "Active" && t.Deletes == 1 &&
                    t.Adds == 2 && t.Rows[2].Destination == Raw(B), "keep unrelated node on switch");
                t.Reject = true;
                Require(pool.Update(new[] { A, B }, out summary) == "Partial" && t.Deletes == 1,
                    "one failed create leaves other lease");
                t.Reject = false;
                var many = new List<IPAddress>();
                for (int i = 1; i <= Profile.MaxTargets + 1; ++i) many.Add(IPAddress.Parse("9.9.9." + i));
                Require(pool.Update(many, out summary) == "Overflow" && t.Rows.Count == 2, "cap");
                many.RemoveAt(0);
                Require(pool.Update(many, out summary) == "Active" && t.Rows.Count == 10, "eight routes");
                Require(pool.Update(new IPAddress[0], out summary) == "Idle" && t.Rows.Count == 2, "release all");
                pool.Update(new[] { A, B }, out summary);
            }
            Require(t.Rows.Count == 2 && t.Adds == t.Deletes, "clean pool disposal");
        }
    }
}
