using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;

namespace LeiRoute
{
    internal enum Source { Auto, LeiGod, Process, Addresses }

    // This is data only. Neither the installer nor the monitor ever starts
    // a selected program or opens a user-selected file.
    internal sealed class Profile
    {
        internal const int MaxTargets = 8;
        internal const int MaxApps = 4;
        internal readonly Source Mode;
        internal readonly string Adapter;
        internal readonly string[] Apps;
        internal readonly int[] Ports;
        internal readonly IPAddress[] Addresses;

        internal Profile() : this(Source.Auto, "", "", "") { }

        internal Profile(Source mode, string adapter, string input, string ports)
        {
            Mode = mode;
            Adapter = adapter.Trim();
            if (Adapter.Length > 256 || Adapter.Any(Char.IsControl))
                throw new ArgumentException("请检查 TUN 网卡名称。");
            Apps = new string[0];
            Ports = new int[0];
            Addresses = new IPAddress[0];

            if (mode == Source.Auto || mode == Source.LeiGod) return;
            if (mode == Source.Process)
            {
                Apps = input.Split(new[] {'\r', '\n'}, StringSplitOptions.RemoveEmptyEntries)
                    .Select(p => p.Trim()).Where(p => p.Length > 0)
                    .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                if (Apps.Length == 0 || Apps.Length > MaxApps)
                    throw new ArgumentException("请选择 1 到 4 个加速器程序。");
                foreach (string path in Apps)
                {
                    if (path.Length < 8 || path.Length > 259 || !Char.IsLetter(path[0])
                        || path[1] != ':' || path[2] != '\\' || path.IndexOf(':', 2) >= 0
                        || path.IndexOfAny(new [] { '"', '|', '<', '>', '*', '?', '/' }) >= 0
                        || path.Any(Char.IsControl) || !path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                        || path != Path.GetFullPath(path) || Path.GetFileNameWithoutExtension(path).Length == 0)
                        throw new ArgumentException("请选择本机加速器的 .exe 文件。");
                }
                var numbers = new SortedSet<int>();
                foreach (var item in Tokens(ports))
                {
                    int p;
                    if (!Int32.TryParse(item, NumberStyles.None, CultureInfo.InvariantCulture, out p)
                        || p < 1 || p > 65535) throw new ArgumentException("端口必须为 1 到 65535 的整数。");
                    numbers.Add(p);
                }
                if (numbers.Count > 16) throw new ArgumentException("最多指定 16 个端口。");
                Ports = numbers.ToArray();
                return;
            }
            if (mode != Source.Addresses) throw new ArgumentException("未知节点来源。");
            Addresses = Tokens(input).Select(Relay.PublicAddress).Distinct().ToArray();
            if (Addresses.Length == 0 || Addresses.Length > MaxTargets || Addresses.Contains(null))
                throw new ArgumentException("请填写 1 到 8 个公网 IPv4 地址，不带端口或掩码。");
        }

        static string[] Tokens(string input)
        {
            return input.Split(new[] { ' ', '\t', '\r', '\n', ',', '，', ';', '；' },
                StringSplitOptions.RemoveEmptyEntries);
        }

        internal string Encode()
        {
            var lines = new [] { "LeiRoute/1", Mode.ToString(), Adapter,
                String.Join(",", Ports), String.Join(",", Addresses.Select(a => a.ToString())), String.Join("\n", Apps) };
            return Convert.ToBase64String(Encoding.UTF8.GetBytes(String.Join("\n", lines)));
        }

        internal static Profile Decode(string value)
        {
            if (value == null || value.Length > 8192) throw new FormatException("配置文件无效。");
            var lines = new UTF8Encoding(false, true).GetString(Convert.FromBase64String(value)).Split('\n');
            Source mode;
            if (lines.Length < 6 || lines[0] != "LeiRoute/1" || !Enum.TryParse(lines[1], out mode))
                throw new FormatException("无法读取此版本的配置。");
            var result = new Profile(mode, lines[2], mode == Source.Addresses ? lines[4] :
                String.Join("\n", lines.Skip(5)), lines[3]);
            if (result.Encode() != value) throw new FormatException("配置不完整，请重新设置。");
            return result;
        }
    }
}
