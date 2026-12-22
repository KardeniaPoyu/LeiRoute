using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using Microsoft.Win32;

namespace LeiRoute
{
    // The event test uses only localhost. The independent IP Helper test
    // exercises two documentation-only addresses on the disposable CI VM.
    internal static class WindowsSmoke
    {
        internal static void Run()
        {
            if (!Setup.Elevated || Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true" ||
                Environment.GetEnvironmentVariable("RUNNER_ENVIRONMENT") != "github-hosted")
                throw new InvalidOperationException("Use the disposable Windows CI runner.");
            CheckLeases();
            CheckDiscovery();
            int pid;
            using (var self = Process.GetCurrentProcess()) pid = self.Id;
            long started = DateTime.UtcNow.ToFileTimeUtc();
            uint loopback = BitConverter.ToUInt32(IPAddress.Loopback.GetAddressBytes(), 0);
            using (var udp = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0)))
            using (var sender = new UdpClient(AddressFamily.InterNetwork))
            using (var seenUdp = new ManualResetEvent(false))
            using (var seenTcp = new ManualResetEvent(false))
            {
                var endpoint = (IPEndPoint)udp.Client.LocalEndPoint;
                var listener = new TcpListener(IPAddress.Loopback, 0);
                listener.Start();
                try
                {
                    int port = ((IPEndPoint)listener.LocalEndpoint).Port;
                    foreach (bool includeTcp in new[] { false, true })
                    {
                        seenUdp.Reset();
                        seenTcp.Reset();
                        using (var source = new NetworkEvents(includeTcp,
                            (id, time) => id == pid && time >= started,
                            (id, time, ip, remote, tcp) => {
                                if (ip != loopback) return;
                                if (!tcp && remote == endpoint.Port) seenUdp.Set();
                                if (tcp && remote == port) seenTcp.Set();
                            }))
                        using (var tcp = new TcpClient(AddressFamily.InterNetwork))
                        {
                            tcp.Connect(IPAddress.Loopback, port);
                            using (var other = listener.AcceptTcpClient())
                            {
                                byte[] data = new byte[32];
                                for (int i = 0; i < 32 && (!seenUdp.WaitOne(0) ||
                                    (includeTcp && !seenTcp.WaitOne(0))); ++i)
                                {
                                    if (source.Ended) throw new Exception("ETW consumer exited early.");
                                    sender.Send(data, data.Length, endpoint);
                                    tcp.GetStream().Write(data, 0, data.Length);
                                    Thread.Sleep(250);
                                }
                            }
                            if (!seenUdp.WaitOne(0)) throw new Exception("Missing UDP send from test PID.");
                            if (seenTcp.WaitOne(0) != includeTcp) throw new Exception("Unexpected TCP filter result.");
                        }
                        Console.WriteLine("Verified local send metadata and port order, TCP enabled = " + includeTcp);
                    }
                }
                finally { listener.Stop(); }
            }
        }

        static void CheckDiscovery()
        {
            string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "LeiRouteDemoClient.exe");
            const string title = "LeiRoute示例游戏加速器";
            string subkey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\LeiRouteDemo-" +
                Guid.NewGuid().ToString("N");
            var start = new ProcessStartInfo(path) { UseShellExecute = false, CreateNoWindow = true };
            using (var demo = Process.Start(start))
            {
                try
                {
                    if (new ClientScanner().Running().Live.ContainsKey(demo.Id))
                        throw new Exception("Unregistered product should not be matched.");
                    using (var key = Registry.CurrentUser.CreateSubKey(subkey))
                    {
                        key.SetValue("DisplayName", title);
                        key.SetValue("InstallLocation", Path.GetDirectoryName(path));
                        key.SetValue("DisplayIcon", "\"" + path + "\",0");
                    }
                    var scanner = new ClientScanner();
                    var found = scanner.Running();
                    if (!found.Live.ContainsKey(demo.Id) || found.Names[demo.Id] != title)
                        throw new Exception("Did not identify the live demonstration product.");
                    demo.Kill();
                    demo.WaitForExit();
                    if (scanner.Running().Live.ContainsKey(demo.Id))
                        throw new Exception("Stopped product retained.");
                    Console.WriteLine("Verified automatic detection of a running unlisted game accelerator fixture and exit.");
                }
                finally
                {
                    if (!demo.HasExited) demo.Kill();
                    Registry.CurrentUser.DeleteSubKey(subkey, false);
                }
            }
        }

        static void CheckLeases()
        {
            var native = new Route.WindowsTable("");
            var created = new System.Collections.Generic.List<Route.Row>();
            try
            {
                foreach (var text in new[] { "192.0.2.219", "203.0.113.222" })
                {
                    uint ip = BitConverter.ToUInt32(IPAddress.Parse(text).GetAddressBytes(), 0);
                    var path = native.Read(ip).Best;
                    if (path.Index == 0 || path.Gateway == 0 || path.Prefix != 0)
                        throw new Exception("Expected a normal gateway for TEST-NET on the runner.");
                    var lease = Route.Lease(path, ip);
                    native.Create(lease);
                    created.Add(lease);
                }
                foreach (var lease in created)
                {
                    Route.Row current;
                    if (!native.Find(lease, out current) || !Route.IsLease(lease, current) ||
                        !Route.IsLease(lease, native.Read(lease.Destination).Best))
                        throw new Exception("Native lease identity mismatch.");
                    current.Valid = current.Preferred = 60;
                    native.Renew(current);
                    if (!native.Find(lease, out current) || current.Valid > 60)
                        throw new Exception("Native lifetime did not change.");
                    current.Valid = current.Preferred = Route.LeaseSeconds;
                    native.Renew(current);
                    if (!native.Find(lease, out current) || current.Valid <= 60 || !Route.IsLease(lease, current))
                        throw new Exception("Native renewal failed.");
                }
            }
            finally
            {
                foreach (var lease in created)
                {
                    Route.Row current;
                    if (native.Find(lease, out current) && Route.IsLease(lease, current))
                        native.Delete(current);
                }
            }
            foreach (var lease in created)
            {
                Route.Row current;
                if (native.Find(lease, out current)) throw new Exception("Failed to release TEST-NET lease.");
            }
            Console.WriteLine("Verified creation, selection, renewal and cleanup of two native IPv4 host routes.");
        }
    }
}
