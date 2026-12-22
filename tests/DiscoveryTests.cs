using System;
using System.Collections.Generic;
using System.Net;
using System.Linq;

namespace LeiRoute
{
    internal static class DiscoveryTests
    {
        static void Require(bool ok, string label)
        {
            if (!ok) throw new InvalidOperationException("Discovery: " + label);
        }

        internal static void Run()
        {
            var profile = new Profile();
            Require(profile.Mode == Source.Auto && profile.Adapter == "" &&
                profile.Apps.Length == 0 && profile.Addresses.Length == 0, "zero-input first run");
            var old = Profile.Decode(Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(
                "LeiRoute/1\nProcess\nMy Adapter\n3301\n\nC:\\Games\\Example.exe")));
            Require(old.Mode == Source.Process && old.Adapter == "My Adapter" && old.Ports.Single() == 3301,
                "keep old manual settings");
            Require(Route.MatchesTunnel("Renamed", "sing-tun Tunnel", ""), "renamed tunnel");
            Require(Route.MatchesTunnel("Renamed", "Mihomo Tunnel #2", ""), "duplicate device description");
            Require(!Route.MatchesTunnel("Renamed", "Mihomo Tunnel", "other"), "explicit selection wins");
            Require(!Route.MatchesTunnel("work VPN", "WireGuard Tunnel", ""), "unknown VPN");
            Require(!Route.MatchesTunnel("work VPN", "Wintun Userspace Tunnel", ""), "generic driver");
            Require(!Route.MatchesTunnel("office", "sing-tun Tunnel spoof", ""), "description not a substring");

            var uu = ClientScanner.Registration("网易 UU 加速器 5.3", @"D:\Games\UU\", @"""D:\Games\UU\uu.exe"",0");
            var xy = ClientScanner.Registration("迅游网游加速器", null, @"D:\Games\XunYou\XunYou.exe,0");
            var custom = ClientScanner.Registration("示例游戏加速器 v1.2", @"D:\Games\Example",
                @"""D:\Games\Example\other.exe"",0");
            Require(uu != null && xy != null && custom != null, "install evidence");
            var apps = new[] { uu, xy, custom };
            Require(ClientScanner.Identify(@"D:\Games\UU\bin\uu_ball.exe", apps, () => null) == "网易 UU",
                "registered worker");
            Require(ClientScanner.Identify(@"D:\Games\XunYou\XUNYOU.EXE", apps, () => null) == "迅游",
                "icon and case-insensitive path");
            Require(ClientScanner.Identify(@"D:\Games\UU Other\UU.exe", apps, () => null) == null,
                "directory boundary");
            Require(ClientScanner.Identify(@"D:\Games\UU\browser.exe", apps, () => "UU加速器") == null,
                "unrelated app in install directory");
            Require(ClientScanner.Identify(@"D:\Other\UU.exe", apps, () => "Text editor") == null,
                "same name without product evidence");
            Require(ClientScanner.Identify(@"D:\Other\qyacc.exe", apps, () => "奇游电竞加速器") == "奇游",
                "portable branded image");
            Require(ClientScanner.Identify(@"D:\Other\haitun.exe", apps, () => "海豚加速器") == "海豚",
                "portable second brand");
            Require(ClientScanner.Identify(@"D:\Other\QQGameAcc.exe", apps, () => "腾讯网游加速器") == "腾讯加速器",
                "portable third brand");
            Require(ClientScanner.Identify(@"D:\Games\Example\other.exe", apps, () => "示例游戏加速器") == "示例游戏加速器",
                "unlisted brand with matching metadata");
            Require(ClientScanner.Identify(@"D:\Games\Example\other.exe", apps, () => "Other") == null,
                "unlisted brand requires product title");
            Require(ClientScanner.Identify(@"D:\Other\other.exe", apps, () => "示例游戏加速器") == null,
                "unlisted brand requires exact path");
            foreach (string unrelated in new[] { null, "下载加速器", "网络加速器", "UU看图", "UU加速器插件", "示例游戏加速器安装包" })
                Require(ClientScanner.Registration(unrelated, @"C:\Tools", @"C:\Tools\other.exe") == null,
                    "reject unrelated product");
            Require(ClientScanner.Registration("UU加速器", @"\\host\share", null) == null, "reject remote folder");
            Require(ClientScanner.Registration("UU加速器", @"D:\", null) == null, "reject drive root");
            TestActivity();
        }

        static void TestActivity()
        {
            long start = DateTime.UtcNow.ToFileTimeUtc();
            long second = TimeSpan.TicksPerSecond;
            var w = new TrafficWindow(new int[0]);
            var ids = new Dictionary<int, long> { { 1, start }, { 2, start } };
            var names = new Dictionary<int, string> { { 1, "client A" }, { 2, "client B" } };
            w.Allow(ids);
            string state, active;
            uint a = BitConverter.ToUInt32(IPAddress.Parse("1.2.3.4").GetAddressBytes(), 0);
            uint b = BitConverter.ToUInt32(IPAddress.Parse("8.8.4.4").GetAddressBytes(), 0);
            for (int i = 0; i < 12; ++i)
                w.Observe(1, start + (i / 4) * second, a, 2001, false);
            Require(w.Snapshot(start + 3 * second, names, out state, out active).Length == 1 &&
                active == "client A", "idle background client ignored");
            for (int i = 0; i < 12; ++i)
                w.Observe(2, start + (4 + i / 4) * second, b, 2002, false);
            Require(w.Snapshot(start + 7 * second, names, out state, out active).Length == 0 &&
                state == "Multiple", "ambiguous products pause");
            names[2] = "client A";
            Require(w.Snapshot(start + 8 * second, names, out state, out active).Length == 2 &&
                active == "client A", "two workers for a single product");
            names[2] = "client B";
            Require(w.Snapshot(start + 23 * second, names, out state, out active).Length == 1 &&
                active == "client B", "automatically recover after switching apps");
            w.Allow(new Dictionary<int, long>());
            Require(w.Snapshot(start + 24 * second, names, out state, out active).Length == 0, "stop clears targets");
        }
    }
}
