using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace TicketBooking.Server
{
    public class AiChatService
    {
        private static readonly HttpClient _httpClient = new HttpClient();
        private readonly string _apiKey;
        private const string ModelName = "gemini-3.1-flash-lite";

        static AiChatService()
        {
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            _httpClient.Timeout = TimeSpan.FromSeconds(25);
        }

        public AiChatService()
        {
            _apiKey = LoadApiKey();
        }

        private string LoadApiKey()
        {
            string keyPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "gemini_key.txt");
            if (File.Exists(keyPath))
                return File.ReadAllText(keyPath).Trim();

            return string.Empty;
        }

        public async Task<string> AskAsync(string userPrompt, string movieContext)
        {
            if (string.IsNullOrWhiteSpace(_apiKey))
                return "Server chưa có file gemini_key.txt trong thư mục bin\\Debug.";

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
                "https://generativelanguage.googleapis.com/v1beta/models/{0}:generateContent?key={1}",
                ModelName, _apiKey);

            string jsonBody = JsonConvert.SerializeObject(payload);
            var content = new StringContent(jsonBody, Encoding.UTF8, "application/json");

            try
            {
                HttpResponseMessage response = await _httpClient.PostAsync(url, content);
                string responseString = await response.Content.ReadAsStringAsync();

                if (!response.IsSuccessStatusCode)
                    return "AI đang bận (HTTP " + (int)response.StatusCode + ").";

                JObject json = JObject.Parse(responseString);
                string reply = (string)json.SelectToken("candidates[0].content.parts[0].text");
                return string.IsNullOrWhiteSpace(reply)
                    ? "Mình chưa rõ ý bạn, bạn nói cụ thể thể loại phim muốn xem nhé!"
                    : reply.Trim();
            }
            catch (Exception ex)
            {
                return "Lỗi gọi AI: " + ex.Message;
            }
        }
    }
}