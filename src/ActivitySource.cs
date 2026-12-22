using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;

namespace LeiRoute
{
    // PID selection comes from the verified accelerator list or the exact
    // executable paths selected by the user. No executable is started.
    internal sealed class ActivitySource : IDisposable
    {
        readonly Profile profile;
        readonly TrafficWindow window;
        NetworkEvents events;
        internal ActivitySource(Profile profile)
        {
            this.profile = profile;
            window = new TrafficWindow(profile.Ports);
        }

        internal IPAddress[] Read(out string state)
        {
            string ignored;
            return Read(Selected(), null, out state, out ignored);
        }

        internal Dictionary<int, long> Selected()
        {
            var live = new Dictionary<int, long>();
            int desktop;
            using (var self = Process.GetCurrentProcess()) desktop = self.SessionId;
            foreach (string path in profile.Apps)
            {
                foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(path)))
                using (p)
                {
                    try
                    {
                        // Some accelerators put their relay in a Windows service.
                        if (p.SessionId != desktop && p.SessionId != 0) continue;
                        if (String.Equals(ProcessImage.LocalPath(p), path, StringComparison.OrdinalIgnoreCase))
                            live[p.Id] = p.StartTime.ToFileTimeUtc();
                    }
                    catch (InvalidOperationException) { }
                    catch (Win32Exception) { }
                }
            }
            return live;
        }

        internal IPAddress[] Read(Dictionary<int, long> live, Dictionary<int, string> clients,
            out string state, out string active)
        {
            active = "";
            if (events != null && events.Ended) Dispose();
            window.Allow(live);
            if (live.Count == 0)
            {
                Dispose();
                state = "NoProcess";
                return new IPAddress[0];
            }
            if (events == null)
            {
                try { events = new NetworkEvents(profile.Ports.Length > 0, window.Matches, window.Observe); }
                catch (Win32Exception)
                {
                    state = "Unavailable";
                    return new IPAddress[0];
                }
            }
            return window.Snapshot(DateTime.UtcNow.ToFileTimeUtc(), clients, out state, out active);
        }

        public void Dispose()
        {
            if (events != null) { events.Dispose(); events = null; }
            window.Allow(new Dictionary<int, long>());
        }
    }

    // A few test pings or a burst during server selection must not install
    // routes. Require repeated sends to the same endpoint spread over time.
    internal sealed class TrafficWindow
    {
        const int Threshold = 10, Span = 12, Hold = 20, Capacity = 256;
        const long Second = TimeSpan.TicksPerSecond;
        readonly HashSet<int> ports;
        readonly Dictionary<Endpoint, Count> entries = new Dictionary<Endpoint, Count>();
        volatile Dictionary<int, long> live = new Dictionary<int, long>();
        long saturatedUntil;

        internal TrafficWindow(int[] ports) { this.ports = new HashSet<int>(ports); }

        struct Endpoint : IEquatable<Endpoint>
        {
            internal int Pid, Port;
            internal uint Ip;
            public bool Equals(Endpoint other)
            {
                return Ip == other.Ip && Pid == other.Pid && Port == other.Port;
            }
            public override bool Equals(object other)
            {
                return other is Endpoint && Equals((Endpoint)other);
            }
            public override int GetHashCode()
            {
                return unchecked((((int)Ip * 397) ^ Pid) * 397 ^ Port);
            }
        }

        sealed class Count
        {
            internal long Start, Last;
            internal int Sends;
            internal bool Confirmed;
        }

        // Replace the entire PID snapshot. An event from a previous use of the
        // PID cannot satisfy the new start time.
        internal void Allow(Dictionary<int, long> processes)
        {
            lock (entries)
            {
                live = new Dictionary<int, long>(processes);
                foreach (var pair in entries.ToArray())
                    if (!Matches(pair.Key.Pid, pair.Value.Start)) entries.Remove(pair.Key);
                if (live.Count == 0) saturatedUntil = 0;
            }
        }

        internal bool Matches(int pid, long time)
        {
            long started;
            return live.TryGetValue(pid, out started) && started <= time;
        }

        internal void Observe(int pid, long time, uint ip, int port, bool tcp)
        {
            if (ports.Count == 0 ? (tcp || port < 1024 || port == 8080 || port == 8443) : !ports.Contains(port))
                return;
            var key = new Endpoint { Pid = pid, Ip = ip, Port = tcp ? -port : port };
            lock (entries)
            {
                if (!Matches(pid, time)) return;
                Count value;
                if (!entries.TryGetValue(key, out value))
                {
                    if (!Route.IsPublicIPv4(new IPAddress((long)ip))) return;
                    if (entries.Count >= Capacity) { saturatedUntil = time + Hold * Second; return; }
                    entries.Add(key, value = new Count { Start = time });
                }
                if (time < value.Last) return;
                if (time - value.Last > Hold * Second || (!value.Confirmed && time - value.Start > Span * Second))
                {
                    value.Confirmed = false;
                    value.Start = time;
                    value.Sends = 0;
                }
                value.Last = time;
                if (!value.Confirmed && ++value.Sends >= Threshold && time - value.Start >= 2 * Second)
                    value.Confirmed = true;
            }
        }

        internal IPAddress[] Snapshot(long now, out string state)
        {
            string ignored;
            return Snapshot(now, null, out state, out ignored);
        }

        internal IPAddress[] Snapshot(long now, Dictionary<int, string> clients, out string state, out string label)
        {
            label = "";
            var active = new HashSet<uint>();
            var products = new HashSet<string>();
            lock (entries)
            {
                foreach (var pair in entries.ToArray())
                {
                    var value = pair.Value;
                    if (value.Last < now - Hold * Second || value.Last > now + 2 * Second)
                        entries.Remove(pair.Key);
                    else if (value.Confirmed)
                    {
                        if (clients != null)
                        {
                            string name;
                            if (!clients.TryGetValue(pair.Key.Pid, out name)) continue;
                            products.Add(name);
                        }
                        active.Add(pair.Key.Ip);
                    }
                }
                if (products.Count > 1)
                {
                    state = "Multiple";
                    return new IPAddress[0];
                }
                if (products.Count == 1) label = products.Single();
                if (saturatedUntil > now || active.Count > Profile.MaxTargets)
                {
                    state = "Overflow";
                    return new IPAddress[0];
                }
            }
            state = "Learning";
            return active.Select(raw => new IPAddress((long)raw)).ToArray();
        }
    }
}
