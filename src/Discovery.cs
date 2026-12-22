using System;
using System.Linq;
using System.Net;

namespace LeiRoute
{
    // A read-only snapshot is also used by the unelevated first-run panel.
    // The panel never subscribes to events or opens relay logs.
    internal sealed class Discovery
    {
        internal string Adapter, Client, Issue;
        internal readonly ClientSet Clients;

        internal Discovery(string[] tunnels, ClientSet clients, Source mode)
        {
            Clients = clients;
            Adapter = tunnels.Length == 1 ? tunnels[0] : "";
            Issue = tunnels.Length == 0 ? "NoTunnel" : tunnels.Length > 1 ? "ManyTunnels" : "";
            switch (mode)
            {
                case Source.Addresses: Client = "固定 IP"; break;
                case Source.LeiGod: Client = "雷神日志"; break;
                case Source.Process: Client = "手动指定进程"; break;
                default: Client = clients.Label(); break;
            }
        }

        internal static Discovery Inspect(Profile profile, ClientScanner scanner)
        {
            return new Discovery(Route.FindTunnels(profile.Adapter),
                profile.Mode == Source.Auto ? scanner.Running() : new ClientSet(), profile.Mode);
        }

        internal string NetworkLabel
        {
            get { return Issue == "ManyTunnels" ? "多张 TUN 网卡" : Adapter; }
        }
    }

    internal sealed class RouteMonitor : IDisposable
    {
        readonly Profile profile;
        readonly ClientScanner scanner = new ClientScanner();
        readonly ActivitySource activity;
        readonly Func<string, RoutePool> factory;
        RoutePool routes;
        string selected;
        internal string Client, Network, Summary;

        internal RouteMonitor(Profile profile) : this(profile, adapter => new RoutePool(adapter)) { }
        internal RouteMonitor(Profile profile, Func<string, RoutePool> factory)
        {
            this.profile = profile;
            this.factory = factory;
            activity = new ActivitySource(profile);
        }

        internal string Poll()
        {
            Discovery detected = Discovery.Inspect(profile, scanner);
            return Poll(detected, () => {
                Relay relay = Relay.Detect();
                return relay == null ? null : relay.Address;
            });
        }

        internal string Poll(Discovery detected, Func<IPAddress> readLog)
        {
            Summary = "";
            Network = detected.NetworkLabel;
            Client = detected.Client;
            if (!String.Equals(selected, detected.Adapter, StringComparison.OrdinalIgnoreCase))
            {
                if (routes != null) routes.Dispose();
                routes = null;
                selected = detected.Adapter;
            }
            if (detected.Issue.Length != 0)
            {
                activity.Dispose();
                if (profile.Mode == Source.LeiGod && readLog() == null) return "Idle";
                if (profile.Mode == Source.Process && activity.Selected().Count == 0) return "NoProcess";
                return detected.Issue;
            }
            if (routes == null) routes = factory(selected);
            string idle = "Idle";
            IPAddress[] targets;
            if (profile.Mode == Source.Addresses) targets = profile.Addresses;
            else if (profile.Mode == Source.Process) targets = activity.Read(out idle);
            else
            {
                // Prefer the confirmed session to inferred activity. Stop the
                // event consumer if the accelerator exits or changes to LeiGod.
                var clients = detected.Clients;
                IPAddress relay = profile.Mode == Source.LeiGod || clients.HasLeiGod ? readLog() : null;
                if (relay != null)
                {
                    activity.Dispose();
                    Client = ClientSet.LeiGod + " · 日志";
                    targets = new[] { relay };
                }
                else if (profile.Mode == Source.Auto && clients.Live.Count > 0)
                {
                    string active;
                    targets = activity.Read(clients.Live, clients.Names, out idle, out active);
                    if (active.Length > 0) Client = active + " · 进程";
                }
                else
                {
                    activity.Dispose();
                    if (profile.Mode == Source.Auto && !clients.HasLeiGod) idle = "NoClient";
                    targets = new IPAddress[0];
                }
            }
            string state = routes.Update(targets, out Summary);
            return state == "Idle" ? idle : state;
        }

        public void Dispose()
        {
            activity.Dispose();
            if (routes != null) routes.Dispose();
        }
    }
}
