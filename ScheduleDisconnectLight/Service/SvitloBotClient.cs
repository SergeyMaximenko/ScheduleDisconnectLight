using Newtonsoft.Json.Linq;
using System;
using System.Net.Http;

namespace Service
{
    internal static class SvitloBotClient
    {
        private static readonly HttpClient Client = new HttpClient(
            new HttpClientHandler { AllowAutoRedirect = false })
        {
            Timeout = TimeSpan.FromSeconds(10)
        };

        internal static string SelectEndpoint(VoltageState grid, bool changed, TimeSpan? sincePreviousRun)
        {
            if (grid == VoltageState.Off && changed)
                return "channelPingOff";

            if (grid != VoltageState.On)
                return null;

            // Не дублюємо звичайний пінг при швидкому повторному запуску Actions.
            if (!changed && sincePreviousRun >= TimeSpan.Zero && sincePreviousRun < TimeSpan.FromMinutes(1))
                return null;

            return "channelPing";
        }

        internal static void Report(VoltageState grid, bool changed, TimeSpan? sincePreviousRun)
        {
            
            if (!Api.IsGitHub())
                return;
            

            var endpoint = SelectEndpoint(grid, changed, sincePreviousRun);
            if (endpoint == null)
                return;

            try
            {
                var key = KeyParam.Get().SvitloBotChannelKey;
                if (string.IsNullOrWhiteSpace(key))
                {
                    Alert(endpoint, "Не задано SVITLOBOT_CHANNEL_KEY у GitHub Actions.");
                    return;
                }

                var url = "https://api.svitlobot.in.ua/" + endpoint
                    + "?channel_key=" + Uri.EscapeDataString(key.Trim())
                    + "&device=deye&model=Deye&app=1.0";

                using (var response = Client.GetAsync(url).GetAwaiter().GetResult())
                {
                    int code = (int)response.StatusCode;
                    Console.WriteLine($"SvitloBot: {endpoint} HTTP {code}");
                    var body = response.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                    var reason = FailureReason(code, body);
                    if (reason != null)
                        Alert(endpoint, $"HTTP {code}. {reason}");
                }
            }
            catch (OperationCanceledException)
            {
                Alert(endpoint, "Час очікування відповіді вичерпано (10 с).");
            }
            catch (Exception ex)
            {
                // URL із ключем може потрапити в текст винятку або відповідь сервера.
                Alert(endpoint, $"Запит не завершено ({ex.GetType().Name}).");
            }
        }

        internal static string FailureReason(int code, string body)
        {
            switch (code)
            {
                case 400: return "Перевір ключ каналу та режим технічної перерви.";
                case 401:
                case 403: return "API відхилив доступ.";
                case 429: return "Перевищено ліміт запитів.";
            }
            if (code >= 500) return "Помилка сервера СвітлоБота.";
            if (code < 200 || code >= 300) return "API не підтвердив прийняття запиту.";

            var text = (body ?? "").Trim();
            if (text.StartsWith("{"))
            {
                try
                {
                    var result = JObject.Parse(text);
                    var error = result["error"];
                    if (IsFailure((string)result["ok"]) || IsFailure((string)result["success"])
                        || IsFailure((string)result["status"])
                        || (error != null && error.HasValues)
                        || (error is JValue && !string.IsNullOrWhiteSpace(error.ToString())
                            && error.ToString() != "0" && !error.ToString().Equals("false", StringComparison.OrdinalIgnoreCase)))
                        return "API повідомив про помилку в JSON.";
                }
                catch (Exception ex) when (ex is Newtonsoft.Json.JsonException || ex is ArgumentException)
                {
                    return "Некоректна JSON-відповідь.";
                }
            }
            else if (IsFailure(text) || text.StartsWith("error", StringComparison.OrdinalIgnoreCase)
                || text.StartsWith("<", StringComparison.Ordinal)
                || text.IndexOf("once request per minute", StringComparison.OrdinalIgnoreCase) >= 0)
                return "API повернув помилку або неочікувану сторінку.";

            // 202 означає, що запит уже прийнятий у чергу.
            return null;
        }

        private static bool IsFailure(string value)
        {
            switch (value?.Trim().ToLowerInvariant())
            {
                case "0": case "false": case "failed": case "failure": case "error": case "not ok":
                    return true;
                default: return false;
            }
        }

        private static void Alert(string endpoint, string reason)
        {
            Console.WriteLine($"SvitloBot: {endpoint} - {reason}");
            try
            {
                string state = endpoint == "channelPingOff" ? "світло зникло" : "світло є";
                new SenderTelegram { SendType = SendType.OnlyTest }.Send(
                    $"⚠️ СвітлоБот не підтвердив отримання статусу\n" +
                    $"Deye — {state} ({endpoint})\n" +
                    $"{Api.DateTimeUaCurrent:dd.MM.yyyy HH:mm} за Києвом\n{reason}");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"SvitloBot: Telegram alert failed ({ex.GetType().Name})");
            }
        }
    }
}
