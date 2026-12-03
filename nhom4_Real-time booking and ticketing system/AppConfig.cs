using System;
using System.Collections.Generic;
using System.Configuration;
using TicketBooking.Shared;

namespace nhom4_Real_time_booking_and_ticketing_system
{
    public static class AppConfig
    {
        public static string ServerThumbprint
        {
            get { return TlsValidationHelper.NormalizeThumbprint(ConfigurationManager.AppSettings["ServerThumbprint"]); }
        }

        public static string AllowedThumbprintsCsv
        {
            get
            {
                List<string> combined = TlsValidationHelper.ParseThumbprints(
                    ConfigurationManager.AppSettings["ServerThumbprint"],
                    ConfigurationManager.AppSettings["AllowedThumbprints"]);
                return string.Join(";", combined);
            }
        }

        public static TlsValidationMode TlsValidationMode
        {
            get
            {
                return TlsValidationHelper.ParseMode(
                    ConfigurationManager.AppSettings["TlsValidationMode"],
                    TlsValidationMode.ChainOrThumbprint);
            }
        }

        public static string TlsTargetHost
        {
            get
            {
                string raw = ConfigurationManager.AppSettings["TlsTargetHost"];
                return string.IsNullOrWhiteSpace(raw) ? null : raw.Trim();
            }
        }

        public static int ConnectTimeoutMs
        {
            get
            {
                int val;
                if (int.TryParse(ConfigurationManager.AppSettings["ConnectTimeoutMs"], out val) && val >= 1000)
                    return val;
                return 5000;
            }
        }

        public static int KeepAliveIntervalSeconds
        {
            get
            {
                int val;
                if (int.TryParse(ConfigurationManager.AppSettings["KeepAliveIntervalSeconds"], out val) && val >= 0)
                    return val;
                return 30;
            }
        }
    }
}
