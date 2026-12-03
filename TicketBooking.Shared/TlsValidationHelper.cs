using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Security;
using System.Security.Cryptography.X509Certificates;

namespace TicketBooking.Shared
{
    public enum TlsValidationMode
    {
        ChainOrThumbprint = 0,
        Thumbprint = 1,
        Chain = 2,
        AnyCertificate = 3
    }

    /// <summary>
    /// Chuẩn hóa và kiểm tra chứng chỉ TLS dùng chung giữa Client, Server PeerSync và Load Balancer.
    /// </summary>
    public static class TlsValidationHelper
    {
        public static string NormalizeThumbprint(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return string.Empty;

            return raw
                .Replace(" ", string.Empty)
                .Replace(":", string.Empty)
                .Replace("-", string.Empty)
                .Trim()
                .ToUpperInvariant();
        }

        public static List<string> ParseThumbprints(params string[] csvSources)
        {
            HashSet<string> result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (csvSources == null)
                return result.ToList();

            foreach (string source in csvSources)
            {
                if (string.IsNullOrWhiteSpace(source))
                    continue;

                string[] parts = source.Split(new[] { ',', ';', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                foreach (string part in parts)
                {
                    string normalized = NormalizeThumbprint(part);
                    if (!string.IsNullOrEmpty(normalized))
                    {
                        result.Add(normalized);
                    }
                }
            }

            return result.ToList();
        }

        public static TlsValidationMode ParseMode(string raw, TlsValidationMode fallback)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return fallback;

            TlsValidationMode parsed;
            if (Enum.TryParse(raw.Trim(), true, out parsed))
                return parsed;

            return fallback;
        }

        public static bool ValidateServerCertificate(
            X509Certificate certificate,
            SslPolicyErrors sslPolicyErrors,
            TlsValidationMode mode,
            IEnumerable<string> allowedThumbprints)
        {
            if (certificate == null)
                return false;

            if (mode == TlsValidationMode.AnyCertificate)
                return true;

            bool chainValid = sslPolicyErrors == SslPolicyErrors.None;
            if (mode == TlsValidationMode.Chain)
                return chainValid;

            if (mode == TlsValidationMode.ChainOrThumbprint && chainValid)
                return true;

            string actualThumbprint = NormalizeThumbprint(certificate.GetCertHashString());
            if (string.IsNullOrEmpty(actualThumbprint) || allowedThumbprints == null)
                return false;

            foreach (string candidate in allowedThumbprints)
            {
                if (string.Equals(actualThumbprint, NormalizeThumbprint(candidate), StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }
    }
}
