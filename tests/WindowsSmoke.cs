using System;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Threading;

namespace LeiRoute
{
    // Elevated CI check using only the test program and localhost. The event
    // source runs without the route manager so it cannot write any route.
    internal static class WindowsSmoke
    {
        internal static void Run()
        {
            if (!Setup.Elevated || Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true")
                throw new InvalidOperationException("Use the disposable Windows CI runner.");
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
    }
}
