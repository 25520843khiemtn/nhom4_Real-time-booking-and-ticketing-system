using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using System.Xml.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace TicketBooking.Server
{
    public class AiChatService
    {
        private static readonly HttpClient _httpClient = new HttpClient();
        private readonly string _apiKey;
        private readonly string _modelName;
        private readonly string _keyFileName;

        static AiChatService()
        {
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            _httpClient.Timeout = TimeSpan.FromSeconds(25);
        }

        public AiChatService()
        {
            _modelName = ReadConfigSetting("GeminiModel", "gemini-3.1-flash-lite");
            _keyFileName = ReadConfigSetting("GeminiApiKeyFile", "gemini_key.txt");
            _apiKey = LoadApiKey();
        }

        private string LoadApiKey()
        {
            string keyPath = Path.IsPathRooted(_keyFileName)
                ? _keyFileName
                : Path.Combine(AppDomain.CurrentDomain.BaseDirectory, _keyFileName);
            if (File.Exists(keyPath))
                return File.ReadAllText(keyPath).Trim();

            return string.Empty;
        }

        private static string ReadConfigSetting(string key, string fallback)
        {
            try
            {
                string baseDir = AppDomain.CurrentDomain.BaseDirectory;
                string[] candidates =
                {
                    Path.Combine(baseDir, "TicketBooking.Server.exe.config"),
                    Path.Combine(baseDir, AppDomain.CurrentDomain.FriendlyName + ".config")
                };

                string configPath = candidates.FirstOrDefault(File.Exists);
                if (!string.IsNullOrWhiteSpace(configPath))
                {
                    XDocument doc = XDocument.Load(configPath);
                    XElement entry = doc
                        .Descendants("appSettings")
                        .Elements("add")
                        .FirstOrDefault(e => string.Equals((string)e.Attribute("key"), key, StringComparison.OrdinalIgnoreCase));

                    string value = entry != null ? (string)entry.Attribute("value") : null;
                    if (!string.IsNullOrWhiteSpace(value)) return value.Trim();
                }
            }
            catch
            {
            }
            return fallback;
        }

        public async Task<string> AskAsync(string userPrompt, string movieContext)
        {
            if (string.IsNullOrWhiteSpace(_apiKey))
                return $"Server chưa có file {_keyFileName} trong thư mục chạy ({AppDomain.CurrentDomain.BaseDirectory}).";

            if (string.IsNullOrWhiteSpace(userPrompt))
                return "Bạn muốn tìm phim thể loại gì, đi xem cùng ai hay tầm giá bao nhiêu để mình gợi ý nhé?";

            string systemPrompt =
                "Bạn là trợ lý tư vấn đặt vé rạp chiếu phim thân thiện, trả lời tiếng Việt ngắn gọn (4-6 dòng).\n" +
                "QUY TẮC:\n" +
                "1. CHỈ tư vấn phim có trong danh sách bên dưới, tuyệt đối không bịa phim bên ngoài.\n" +
                "2. Phim có số 'Đã bán' cao nhất là phim đang HOT nhất rạp.\n" +
                "3. Chọn 2-3 phim hợp yêu cầu của khách, nêu rõ tên phim, thể loại, giá vé và lý do nên xem.\n\n" +
                movieContext;

            var payload = new
            {
                system_instruction = new
                {
                    parts = new[] { new { text = systemPrompt } }
                },
                contents = new[]
                {
                    new
                    {
                        role = "user",
                        parts = new[] { new { text = userPrompt } }
                    }
                },
                generationConfig = new
                {
                    temperature = 0.7,
                    maxOutputTokens = 400
                }
            };

            string url = string.Format(
                "https://generativelanguage.googleapis.com/v1beta/models/{0}:generateContent",
                _modelName);

            string jsonBody = JsonConvert.SerializeObject(payload);

            try
            {
                using (var request = new HttpRequestMessage(HttpMethod.Post, url))
                {
                    request.Headers.TryAddWithoutValidation("x-goog-api-key", _apiKey);
                    request.Content = new StringContent(jsonBody, Encoding.UTF8, "application/json");

                    using (HttpResponseMessage response = await _httpClient.SendAsync(request).ConfigureAwait(false))
                    {
                        string responseString = await response.Content.ReadAsStringAsync().ConfigureAwait(false);

                        if (!response.IsSuccessStatusCode)
                            return "AI đang bận (HTTP " + (int)response.StatusCode + ").";

                        JObject json = JObject.Parse(responseString);
                        string reply = (string)json.SelectToken("candidates[0].content.parts[0].text");
                        return string.IsNullOrWhiteSpace(reply)
                            ? "Mình chưa rõ ý bạn, bạn nói cụ thể thể loại phim muốn xem nhé!"
                            : reply.Trim();
                    }
                }
            }
            catch (Exception ex)
            {
                return "Lỗi gọi AI: " + ex.Message;
            }
        }
    }
}