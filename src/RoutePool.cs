using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;

namespace LeiRoute
{
    // One finite lease per IP, shared by all observations of that IP.
    internal sealed class RoutePool : IDisposable
    {
        private readonly Func<Route> create;
        private readonly Dictionary<IPAddress, Route> leases = new Dictionary<IPAddress, Route>();

        internal RoutePool(string adapter) : this(() => new Route(adapter)) { }
        internal RoutePool(Func<Route> factory) { create = factory; }

        internal string Update(IEnumerable<IPAddress> candidates, out string summary)
        {
            var wanted = new HashSet<IPAddress>(candidates);
            bool invalid = wanted.Count > Profile.MaxTargets ||
                wanted.Any(ip => ip == null || !Route.IsPublicIPv4(ip));
            if (invalid) wanted.Clear();
            foreach (var ip in leases.Keys.Where(ip => !wanted.Contains(ip)).ToArray())
            {
                leases[ip].Dispose();
                leases.Remove(ip);
            }

            summary = "";
            if (invalid) return "Overflow";
            if (wanted.Count == 0) return "Idle";
            int active = 0, direct = 0, conflict = 0, error = 0;
            foreach (var ip in wanted)
            {
                Route route;
                if (!leases.TryGetValue(ip, out route)) leases.Add(ip, route = create());
                switch (route.Sync(ip, false))
                {
                    case "Active": ++active; break;
                    case "Direct": ++direct; break;
                    case "Conflict": ++conflict; break;
                    case "Error": ++error; break;
                }
            }
            summary = String.Format("已直连 {0} / {1} 个节点，其中 {2} 个由 LeiRoute 管理。", active + direct, wanted.Count, active);
            if (active + direct == wanted.Count) return active > 0 ? "Active" : "Direct";
            if (active + direct > 0) return "Partial";
            if (error > 0) return "Error";
            if (conflict > 0) return "Conflict";
            return "Waiting";
        }

        public void Dispose()
        {
            foreach (var route in leases.Values) route.Dispose();
            leases.Clear();
        }
    }
}
