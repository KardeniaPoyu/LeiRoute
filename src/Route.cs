using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;

namespace LeiRoute
{
    // An instance owns at most one IPv4 host route. Never adopt a route discovered
    // in the table, even if a previous process left it behind.
    internal sealed class Route : IDisposable
    {
        internal const uint LeaseSeconds = 150;
        private const uint NetMgmt = 3;
        private readonly ITable table;
        private readonly Stopwatch renewed = new Stopwatch();
        private Row? owned;

        public Route() : this(new WindowsTable("")) { }
        internal Route(string adapter) : this(new WindowsTable(adapter)) { }
        internal Route(ITable table) { this.table = table; }

        public string Sync(IPAddress target, bool dryRun)
        {
            try
            {
                if (target == null || !IsPublicIPv4(target))
                {
                    if (!dryRun) Release();
                    return target == null ? "Idle" : "Conflict";
                }
                uint ip = BitConverter.ToUInt32(target.GetAddressBytes(), 0);
                if (owned.HasValue && owned.Value.Destination != ip && !dryRun) Release();
                return Reconcile(ip, dryRun);
            }
            catch (Win32Exception) { return "Error"; }
        }

        private string Reconcile(uint ip, bool dryRun)
        {
            // A gateway change requires a fresh lookup without the old /32 masking
            // the route which Windows would otherwise pick.
            if (owned.HasValue && owned.Value.Destination == ip)
            {
                Row current;
                if (table.Find(owned.Value, out current) && IsOurs(current))
                {
                    View view = table.Read(ip);
                    Row next;
                    if (view.Choose(current, out next) == "Needed" && next.SamePath(current)
                        && IsOurs(view.Best))
                    {
                        if (!dryRun && (current.Valid <= LeaseSeconds - 60 || renewed.Elapsed.TotalSeconds >= 65))
                        {
                            // Recheck identity just before changing the entry.
                            if (!table.Find(owned.Value, out current) || !IsOurs(current)) return "Waiting";
                            current.Valid = current.Preferred = LeaseSeconds;
                            table.Renew(current);
                            renewed.Restart();
                        }
                        return "Active";
                    }
                    if (dryRun) return "Conflict";
                    Release();
                }
                else if (!dryRun) owned = null;
            }

            Row path;
            string decision = table.Read(ip).Choose(null, out path);
            if (decision != "Needed" || dryRun) return decision;

            // Create-only: an entry added concurrently must never be replaced.
            // Use a per-entry metric as an additional identity check. A /32 still
            // wins against the /0 irrespective of the default route's metric.
            Row lease = Lease(path, ip);
            table.Create(lease);
            owned = lease;
            renewed.Restart();
            if (!IsOurs(table.Read(ip).Best))
            {
                Release();
                return "Conflict";
            }
            return "Active";
        }

        internal static Row Lease(Row path, uint ip)
        {
            return new Row {
                Luid = path.Luid, Index = path.Index, Family = 2, Destination = ip,
                Prefix = 32, HopFamily = 2, Gateway = path.Gateway, SitePrefix = 32,
                Valid = LeaseSeconds, Preferred = LeaseSeconds, Protocol = NetMgmt,
                Metric = 2000u + (uint)(Guid.NewGuid().GetHashCode() & 4095)
            };
        }

        private bool IsOurs(Row r)
        {
            return owned.HasValue && IsLease(owned.Value, r);
        }

        internal static bool IsLease(Row expected, Row r)
        {
            return r.SameKey(expected) && r.Metric == expected.Metric
                && r.Valid <= LeaseSeconds && r.Preferred <= LeaseSeconds && r.Protocol == NetMgmt
                && r.Immortal == 0 && r.Publish == 0 && r.Loopback == 0 && r.Autoconfigure == 0;
        }

        private void Release()
        {
            Row current;
            if (owned.HasValue && table.Find(owned.Value, out current) && IsOurs(current))
                table.Delete(current);
            owned = null;
        }

        public void Dispose()
        {
            try { Release(); }
            catch (Win32Exception) { /* The finite lease also covers abrupt shutdown. */ }
        }

        internal static bool IsPublicIPv4(IPAddress address)
        {
            if (address.AddressFamily != AddressFamily.InterNetwork) return false;
            byte[] b = address.GetAddressBytes();
            int a = b[0], s = b[1], t = b[2];
            return !(a == 0 || a == 10 || a == 127 || a >= 224
                || (a == 100 && s >= 64 && s <= 127) || (a == 169 && s == 254)
                || (a == 172 && s >= 16 && s <= 31)
                || (a == 192 && (s == 168 || (s == 0 && (t == 0 || t == 2)) || (s == 88 && t == 99)))
                || (a == 198 && (s == 18 || s == 19 || (s == 51 && t == 100)))
                || (a == 203 && s == 0 && t == 113));
        }

        internal enum Kind { Down, Physical, Tunnel, Other }

        internal static bool IsVirtualAdapter(System.Net.NetworkInformation.NetworkInterface nic)
        {
            try
            {
                var ip = nic.GetIPProperties().GetIPv4Properties();
                return ip != null && WindowsTable.IsVirtual((uint)ip.Index);
            }
            catch (System.Net.NetworkInformation.NetworkInformationException) { return false; }
        }

        // Exact aliases only. A custom selection replaces automatic recognition.
        internal static bool MatchesTunnel(string alias, string selected)
        {
            if (String.IsNullOrWhiteSpace(alias)) return false;
            if (!String.IsNullOrEmpty(selected))
                return String.Equals(alias, selected, StringComparison.OrdinalIgnoreCase);
            switch (alias.ToLowerInvariant())
            {
                case "neko-tun": case "nekoray": case "nekobox":
                case "singbox_tun": case "sing-box": case "sing-tun": case "singbox":
                case "xray_tun": case "xray-tun":
                case "mihomo": case "meta": case "clash": case "clash.meta": return true;
                default: return false;
            }
        }

        // A renamed adapter can still have a proxy-specific driver description.
        // A generic Wintun, TAP or WireGuard adapter is not sufficient evidence.
        internal static bool MatchesTunnel(string alias, string description, string selected)
        {
            if (MatchesTunnel(alias, selected)) return true;
            if (!String.IsNullOrEmpty(selected) || String.IsNullOrWhiteSpace(description)) return false;
            string name = description.Trim();
            int suffix = name.LastIndexOf(" #", StringComparison.Ordinal);
            uint number;
            if (suffix > 0 && UInt32.TryParse(name.Substring(suffix + 2), out number)) name = name.Substring(0, suffix);
            if (!name.EndsWith(" Tunnel", StringComparison.OrdinalIgnoreCase)) return false;
            return MatchesTunnel(name.Substring(0, name.Length - 7), "");
        }

        // Only offer an automatic match when the interface is up and actually
        // has a complete IPv4 default. Re-evaluate after each proxy change.
        internal static string[] FindTunnels(string selected)
        {
            var defaults = WindowsTable.DefaultAdapters();
            var matches = new List<string>();
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up ||
                    !MatchesTunnel(nic.Name, nic.Description, selected)) continue;
                try
                {
                    var ip = nic.GetIPProperties().GetIPv4Properties();
                    if (ip != null && defaults.Contains((uint)ip.Index) && WindowsTable.IsVirtual((uint)ip.Index))
                        matches.Add(nic.Name);
                }
                catch (NetworkInformationException) { }
            }
            return matches.ToArray();
        }

        internal struct Link
        {
            internal Kind Kind;
            internal uint Metric;
        }

        internal sealed class View
        {
            internal Row Best;
            internal readonly List<Row> Covering = new List<Row>();
            internal readonly List<Row> SplitRoutes = new List<Row>();
            internal readonly Dictionary<uint, Link> Links = new Dictionary<uint, Link>();

            // A pair of /1s (or a complete set of /2s or /3s) is a split
            // default. A single policy subnet on a tunnel is not.
            internal bool DefaultLike(Row row)
            {
                if (row.Prefix == 0) return true;
                if (row.Prefix > 3) return false;
                int bits = 0;
                foreach (Row part in SplitRoutes)
                {
                    if (part.Family != 2 || part.Index != row.Index || part.Luid != row.Luid ||
                        part.Valid == 0 || part.Prefix != row.Prefix) continue;
                    uint n = (uint)IPAddress.NetworkToHostOrder((int)part.Destination);
                    bits |= 1 << (int)(n >> (32 - row.Prefix));
                }
                return bits == (1 << (1 << row.Prefix)) - 1;
            }

            internal string Choose(Row? skip, out Row physical)
            {
                physical = new Row();
                Link actual;
                if (Best.Index == 0 || !Links.TryGetValue(Best.Index, out actual) || actual.Kind == Kind.Down)
                    return "Waiting";
                if (!skip.HasValue)
                {
                    if (actual.Kind == Kind.Physical) return "Direct";
                    if (actual.Kind != Kind.Tunnel || !DefaultLike(Best)) return "Conflict";
                }
                ulong tunCost = ulong.MaxValue, cost = ulong.MaxValue;
                uint tunnel = 0;
                bool split = false;
                bool ambiguous = false;
                foreach (Row row in Covering)
                {
                    if (skip.HasValue && row.SameKey(skip.Value)) continue;
                    Link link = Links[row.Index];
                    if (link.Kind == Kind.Down || row.Valid == 0) continue;
                    // A competing VPN, host route or matching subnet vetoes creation.
                    ulong total = (ulong)link.Metric + row.Metric;
                    if (link.Kind == Kind.Tunnel)
                    {
                        if (!DefaultLike(row) || (tunnel != 0 && tunnel != row.Index)) return "Conflict";
                        tunnel = row.Index;
                        split |= row.Prefix > 0;
                        tunCost = Math.Min(tunCost, total);
                    }
                    else if (row.Prefix != 0 || link.Kind == Kind.Other) return "Conflict";
                    else if (link.Kind == Kind.Physical && row.Gateway != 0 && row.HopFamily == 2)
                    {
                        if (total < cost) { cost = total; physical = row; ambiguous = false; }
                        else if (total == cost && !physical.SamePath(row)) ambiguous = true;
                    }
                }
                if (tunCost == ulong.MaxValue || cost == ulong.MaxValue) return "Waiting";
                if (ambiguous || (!split && tunCost > cost)) return "Conflict";
                return "Needed";
            }
        }

        internal interface ITable
        {
            View Read(uint ip);
            bool Find(Row key, out Row row);
            void Create(Row row);
            void Renew(Row row);
            void Delete(Row row);
        }

        // Windows SDK netioapi.h, MIB_IPFORWARD_ROW2. Addresses retain the four
        // bytes in SOCKADDR_IN order. Use the full native stride including padding.
        [StructLayout(LayoutKind.Explicit, Size = 104)]
        internal struct Row
        {
            [FieldOffset(0)]  internal ulong Luid;
            [FieldOffset(8)]  internal uint Index;
            [FieldOffset(12)] internal ushort Family;
            [FieldOffset(16)] internal uint Destination;
            [FieldOffset(40)] internal byte Prefix;
            [FieldOffset(44)] internal ushort HopFamily;
            [FieldOffset(48)] internal uint Gateway;
            [FieldOffset(72)] internal byte SitePrefix;
            [FieldOffset(76)] internal uint Valid;
            [FieldOffset(80)] internal uint Preferred;
            [FieldOffset(84)] internal uint Metric;
            [FieldOffset(88)] internal uint Protocol;
            [FieldOffset(92)] internal byte Loopback;
            [FieldOffset(93)] internal byte Autoconfigure;
            [FieldOffset(94)] internal byte Publish;
            [FieldOffset(95)] internal byte Immortal;

            internal bool SamePath(Row rhs)
            {
                return Index == rhs.Index && Luid == rhs.Luid && Gateway == rhs.Gateway && HopFamily == rhs.HopFamily;
            }
            internal bool SameKey(Row rhs)
            {
                return SamePath(rhs) && Family == rhs.Family && Prefix == rhs.Prefix && Destination == rhs.Destination;
            }
            internal bool Covers(uint ip)
            {
                if (Family != 2 || Prefix > 32) return false;
                uint different = (uint)IPAddress.NetworkToHostOrder((int)(ip ^ Destination));
                return Prefix == 0 || (different >> (32 - Prefix)) == 0;
            }
        }

        internal sealed class WindowsTable : ITable
        {
            private readonly string adapter;
            internal WindowsTable(string adapter) { this.adapter = adapter; }

            [StructLayout(LayoutKind.Explicit, Size = 28)]
            private struct Address
            {
                [FieldOffset(0)] internal ushort Family;
                [FieldOffset(4)] internal uint IP;
            }

            [StructLayout(LayoutKind.Explicit, Size = 1352)]
            private struct IfRow // MIB_IF_ROW2
            {
                [FieldOffset(0)] internal ulong Luid;
                [FieldOffset(8)] internal uint Index;
                [FieldOffset(1128)] internal uint Type;
                [FieldOffset(1132)] internal uint TunnelType;
                [FieldOffset(1152)] internal byte Flags;
                [FieldOffset(1156)] internal uint OperStatus;
            }

            [StructLayout(LayoutKind.Explicit, Size = 168)]
            private struct IpIfRow // MIB_IPINTERFACE_ROW
            {
                [FieldOffset(0)] internal ushort Family;
                [FieldOffset(8)] internal ulong Luid;
                [FieldOffset(148)] internal uint Metric;
                [FieldOffset(156)] internal byte Connected;
            }

            private const string Dll = "iphlpapi.dll";
            [DllImport(Dll)] private static extern int GetIpForwardTable2(ushort family, out IntPtr table);
            [DllImport(Dll)] private static extern void FreeMibTable(IntPtr table);
            [DllImport(Dll)] private static extern int GetBestRoute2(IntPtr luid, uint index, IntPtr source,
                ref Address address, uint options, out Row best, out Address selectedSource);
            [DllImport(Dll)] private static extern int GetIfEntry2(ref IfRow row);
            [DllImport(Dll)] private static extern int GetIpInterfaceEntry(ref IpIfRow row);
            [DllImport(Dll, ExactSpelling = true, CharSet = CharSet.Unicode)]
            private static extern int ConvertInterfaceLuidToAlias(ref ulong luid, StringBuilder alias, UIntPtr capacity);
            [DllImport(Dll)] private static extern int GetIpForwardEntry2(ref Row row);
            [DllImport(Dll)] private static extern int CreateIpForwardEntry2(ref Row row);
            [DllImport(Dll)] private static extern int SetIpForwardEntry2(ref Row row);
            [DllImport(Dll)] private static extern int DeleteIpForwardEntry2(ref Row row);

            private static void Check(int code) { if (code != 0) throw new Win32Exception(code); }
            private static bool Missing(int code) { return code == 1168 || code == 2; }

            internal static bool IsVirtual(uint index)
            {
                var link = new IfRow { Index = index };
                return GetIfEntry2(ref link) == 0 && Virtual(link);
            }

            static bool Virtual(IfRow link)
            {
                return (link.Flags & 3) == 0 && (link.Type == 53 || link.Type == 131 || link.Type == 6);
            }

            private Link ReadLink(ulong luid)
            {
                IfRow link = new IfRow { Luid = luid };
                Check(GetIfEntry2(ref link));
                if (link.OperStatus != 1) return new Link();
                IpIfRow ip = new IpIfRow { Family = 2, Luid = luid };
                Check(GetIpInterfaceEntry(ref ip));
                if (ip.Connected == 0) return new Link();
                Kind kind = Kind.Other;
                if ((link.Flags & 3) == 1 && link.TunnelType == 0 && (link.Type == 6 || link.Type == 71))
                    kind = Kind.Physical; // Hardware, not filter; Ethernet or IEEE 802.11
                else if (Virtual(link))
                {
                    StringBuilder name = new StringBuilder(257);
                    Check(ConvertInterfaceLuidToAlias(ref luid, name, (UIntPtr)257));
                    if (MatchesTunnel(name.ToString(), adapter)) kind = Kind.Tunnel;
                }
                return new Link { Kind = kind, Metric = ip.Metric };
            }

            public View Read(uint ip)
            {
                View view = new View();
                Address address = new Address { Family = 2, IP = ip }, source;
                int status = GetBestRoute2(IntPtr.Zero, 0, IntPtr.Zero, ref address, 0, out view.Best, out source);
                if (Missing(status) || status == 1231 || status == 1232) return new View();
                Check(status);
                foreach (Row row in ReadRows())
                {
                    if (row.Prefix >= 1 && row.Prefix <= 3) view.SplitRoutes.Add(row);
                    if (!row.Covers(ip)) continue;
                    if (!view.Links.ContainsKey(row.Index)) view.Links[row.Index] = ReadLink(row.Luid);
                    view.Covering.Add(row);
                }
                return view;
            }

            internal static HashSet<uint> DefaultAdapters()
            {
                var result = new HashSet<uint>();
                var view = new View();
                foreach (Row row in ReadRows())
                {
                    if (row.Family != 2 || row.Valid == 0) continue;
                    if (row.Prefix == 0) result.Add(row.Index);
                    else if (row.Prefix <= 3) view.SplitRoutes.Add(row);
                }
                foreach (Row row in view.SplitRoutes)
                    if (!result.Contains(row.Index) && view.DefaultLike(row)) result.Add(row.Index);
                return result;
            }

            static IEnumerable<Row> ReadRows()
            {
                IntPtr buffer;
                Check(GetIpForwardTable2(2, out buffer));
                try
                {
                    int count = Marshal.ReadInt32(buffer);
                    int stride = Marshal.SizeOf(typeof(Row));
                    for (int i = 0; i < count; ++i)
                    {
                        // MIB_IPFORWARD_TABLE2.Table starts at the 8-byte aligned offset.
                        IntPtr entry = IntPtr.Add(buffer, checked(8 + i * stride));
                        yield return (Row)Marshal.PtrToStructure(entry, typeof(Row));
                    }
                }
                finally { FreeMibTable(buffer); }
            }

            public bool Find(Row key, out Row row)
            {
                row = key;
                int code = GetIpForwardEntry2(ref row);
                if (Missing(code)) return false;
                Check(code);
                return true;
            }
            public void Create(Row row) { Check(CreateIpForwardEntry2(ref row)); }
            public void Renew(Row row) { Check(SetIpForwardEntry2(ref row)); }
            public void Delete(Row row)
            {
                int code = DeleteIpForwardEntry2(ref row);
                if (!Missing(code)) Check(code);
            }
        }
    }
}
