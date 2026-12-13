using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using TicketBooking.Shared;

namespace TicketBooking.LoadBalancer
{
    internal class Program
    {
        static void Main(string[] args)
        {
            Console.OutputEncoding = Encoding.UTF8;

            Dictionary<string, string> settings = LoadAppSettings();
            int listenPort = ParseIntSetting(GetArg(args, "--port") ?? GetSetting(settings, "ListenPort"), 9000);
            int intervalMs = ParseIntSetting(GetArg(args, "--interval") ?? GetSetting(settings, "HealthCheckIntervalMs"), 5000);
            string mode = (GetArg(args, "--mode") ?? GetSetting(settings, "HealthCheckMode") ?? "TlsPing").Trim();
            bool useTlsPing = !string.Equals(mode, "TcpConnect", StringComparison.OrdinalIgnoreCase);

            string rawNodes = GetArg(args, "--nodes") ?? GetSetting(settings, "BackendNodes");
            List<BackendNode> nodes = ParseBackendNodes(rawNodes);
            if (nodes.Count == 0)
            {
                nodes = new List<BackendNode>
                {
                    new BackendNode("Server-1", "127.0.0.1", 8001),
                    new BackendNode("Server-2", "127.0.0.1", 8002)
                };
            }

            string allowedNodeThumbprints = GetArg(args, "--node-thumbprints") ?? GetSetting(settings, "AllowedNodeThumbprints");
            string rawTlsMode = GetArg(args, "--tls-mode") ?? GetSetting(settings, "NodeTlsValidationMode");
            TlsValidationMode defaultTlsMode = string.IsNullOrWhiteSpace(allowedNodeThumbprints)
                ? TlsValidationMode.AnyCertificate
                : TlsValidationMode.ChainOrThumbprint;
            TlsValidationMode nodeTlsMode = TlsValidationHelper.ParseMode(rawTlsMode, defaultTlsMode);
            string nodeTlsTargetHost = GetArg(args, "--tls-host") ?? GetSetting(settings, "NodeTlsTargetHost") ?? "localhost";

            AutoSpawnOptions autoSpawn = new AutoSpawnOptions
            {
                Enabled = ParseBoolSetting(GetArg(args, "--autospawn") ?? GetSetting(settings, "AutoSpawnBackupEnabled"), true),
                ServerExePath = GetArg(args, "--server-exe") ?? GetSetting(settings, "ServerExePath"),
                BindIp = GetArg(args, "--backup-ip") ?? GetSetting(settings, "BackupServerBindIp") ?? "0.0.0.0",
                BasePort = ParseIntSetting(GetArg(args, "--backup-port") ?? GetSetting(settings, "BackupServerBasePort"), 8003),
                MaxAutoSpawnedServers = ParseNonNegativeIntSetting(GetArg(args, "--max-spawn") ?? GetSetting(settings, "MaxAutoSpawnedServers"), 10),
                MaxConsecutiveFailures = ParseNonNegativeIntSetting(GetSetting(settings, "MaxConsecutiveSpawnFailures"), 3),
                CooldownSeconds = ParseNonNegativeIntSetting(GetSetting(settings, "AutoSpawnCooldownSeconds"), 5),
                StartupTimeoutMs = ParseIntSetting(GetSetting(settings, "AutoSpawnStartupTimeoutMs"), 10000)
            };

            Console.Title = $"TicketBooking - TCP Load Balancer (Port {listenPort})";
            Console.WriteLine($"Chế độ HealthCheck: {(useTlsPing ? "TlsPing" : "TcpConnect")} ({intervalMs} ms) | TLS Node: {nodeTlsMode} | Auto-Heal: {(autoSpawn.Enabled ? "BẬT" : "TẮT")}");

            TcpLoadBalancer lb = new TcpLoadBalancer(
                listenPort,
                nodes,
                intervalMs,
                useTlsPing,
                nodeTlsMode,
                allowedNodeThumbprints,
                nodeTlsTargetHost,
                autoSpawn);
            try
            {
                lb.Start();
            }
            catch (Exception ex)
            {
                Console.ForegroundColor = ConsoleColor.Red;
                Console.WriteLine($"[LOI] Không thể khởi động Load Balancer tại cổng {listenPort}: {ex.Message}");
                Console.ResetColor();
                return;
            }

            if (Console.IsInputRedirected)
            {
                using (System.Threading.ManualResetEventSlim exitEvent = new System.Threading.ManualResetEventSlim(false))
                {
                    Console.CancelKeyPress += (s, e) => { e.Cancel = true; exitEvent.Set(); };
                    exitEvent.Wait();
                }
            }
            else
            {
                Console.WriteLine("Phím tắt: [S] Xem bảng phân tải | [H] Sinh thêm Server dự phòng | [C] Xóa màn hình & xem bảng | [Q] Dừng Load Balancer");
                while (true)
                {
                    ConsoleKey key = Console.ReadKey(true).Key;
                    if (key == ConsoleKey.Q)
                        break;
                    if (key == ConsoleKey.S)
                        lb.PrintStatusDashboard();
                    else if (key == ConsoleKey.H)
                        _ = lb.TriggerManualBackupSpawnAsync();
                    else if (key == ConsoleKey.C)
                    {
                        try { Console.Clear(); } catch { }
                        lb.PrintStatusDashboard();
                    }
                }
            }
            lb.Stop();
        }

        private static Dictionary<string, string> LoadAppSettings()
        {
            Dictionary<string, string> result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                string baseDir = AppDomain.CurrentDomain.BaseDirectory;
                string[] candidates =
                {
                    Path.Combine(baseDir, "TicketBooking.LoadBalancer.exe.config"),
                    Path.Combine(baseDir, AppDomain.CurrentDomain.FriendlyName + ".config")
                };

                string configPath = candidates.FirstOrDefault(File.Exists);
                if (!string.IsNullOrWhiteSpace(configPath))
                {
                    XDocument doc = XDocument.Load(configPath);
                    foreach (XElement el in doc.Descendants("appSettings").Elements("add"))
                    {
                        string key = (string)el.Attribute("key");
                        string value = (string)el.Attribute("value");
                        if (!string.IsNullOrWhiteSpace(key))
                        {
                            result[key.Trim()] = value ?? string.Empty;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[WARN] Không đọc được App.config, dùng cấu hình mặc định: {ex.Message}");
            }
            return result;
        }

        private static string GetSetting(Dictionary<string, string> settings, string key)
        {
            string val;
            return settings.TryGetValue(key, out val) ? val : null;
        }

        private static string GetArg(string[] args, string flag)
        {
            if (args == null) return null;
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (string.Equals(args[i], flag, StringComparison.OrdinalIgnoreCase))
                    return args[i + 1];
            }
            return null;
        }

        private static int ParseIntSetting(string raw, int fallback)
        {
            int val;
            return int.TryParse(raw, out val) && val > 0 && val <= 65535 ? val : fallback;
        }

        private static int ParseNonNegativeIntSetting(string raw, int fallback)
        {
            int val;
            return int.TryParse(raw, out val) && val >= 0 ? val : fallback;
        }

        private static bool ParseBoolSetting(string raw, bool fallback)
        {
            if (string.IsNullOrWhiteSpace(raw)) return fallback;
            bool val;
            return bool.TryParse(raw.Trim(), out val) ? val : fallback;
        }

        private static List<BackendNode> ParseBackendNodes(string raw)
        {
            List<BackendNode> nodes = new List<BackendNode>();
            if (string.IsNullOrWhiteSpace(raw)) return nodes;

            string[] entries = raw.Split(new[] { ';', ',' }, StringSplitOptions.RemoveEmptyEntries);
            int index = 1;
            foreach (string entry in entries)
            {
                string trimmed = entry.Trim();
                if (string.IsNullOrEmpty(trimmed)) continue;

                string name = $"Server-{index}";
                string endpoint = trimmed;
                int eqIdx = trimmed.IndexOf('=');
                if (eqIdx > 0)
                {
                    name = trimmed.Substring(0, eqIdx).Trim();
                    endpoint = trimmed.Substring(eqIdx + 1).Trim();
                }

                int colonIdx = endpoint.LastIndexOf(':');
                int port;
                if (colonIdx > 0 && int.TryParse(endpoint.Substring(colonIdx + 1).Trim(), out port) && port > 0 && port <= 65535)
                {
                    string host = endpoint.Substring(0, colonIdx).Trim();
                    if (!string.IsNullOrWhiteSpace(host))
                    {
                        nodes.Add(new BackendNode(name, host, port));
                        index++;
                    }
                }
            }
            return nodes;
        }
    }
}