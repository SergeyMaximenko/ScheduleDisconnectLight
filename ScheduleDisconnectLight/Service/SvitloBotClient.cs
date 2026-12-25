using Newtonsoft.Json.Linq;
using System;
using System.Net.Http;
using System.Text;

namespace Service
{
    internal static class SvitloBotClient
    {
        private static readonly HttpClient Client = new HttpClient(
            new HttpClientHandler { AllowAutoRedirect = false })
        {
            // Worker може до 10 с чекати кінця хвилини і ще до 10 с відправляти пінг.
            Timeout = TimeSpan.FromSeconds(30)
        };

        static SvitloBotClient()
        {
            Client.DefaultRequestHeaders.UserAgent.ParseAdd("ScheduleDisconnectLight/1.0");
        }

        private const string PingUrl = "https://c13-svitlobot.sergeymaximenko.workers.dev/api/svitlobot/ping";

        /// <summary>
        /// Викликає Worker СвітлоБота. Зі статусом (щойно прочитаним із Deye) Worker запам'ятовує його;
        /// без статусу повторює останній відомий. Так само (без статусу) щохвилини викликає cron-job.org.
        /// </summary>
        /// <param name="gridStatus">1 - світло є, 0 - немає, null - інвертор зараз цього не показав.</param>
        /// <param name="measuredAt">Київський час виміру.</param>
        internal static void Ping(int? gridStatus, DateTime? measuredAt)
        {
            if (!Api.IsGitHub())
                return;

            try
            {
                var secret = Environment.GetEnvironmentVariable("CRON_SECRET");
                if (string.IsNullOrWhiteSpace(secret))
                {
                    Alert("Не задано CRON_SECRET у GitHub Actions.");
                    return;
                }

                using (var request = new HttpRequestMessage(HttpMethod.Post, PingUrl))
                {
                    request.Headers.Add("X-Cron-Secret", secret.Trim());
                    if (gridStatus.HasValue && measuredAt.HasValue)
                    {
                        var body = new JObject { ["gridStatus"] = gridStatus.Value, ["measuredAt"] = WorkerSync.Ms(measuredAt) };
                        request.Content = new StringContent(body.ToString(Newtonsoft.Json.Formatting.None), Encoding.UTF8, "application/json");
                    }
                    using (var response = Client.SendAsync(request).GetAwaiter().GetResult())
                    {
                        int code = (int)response.StatusCode;
                        var text = response.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                        JObject result;
                        try { result = JObject.Parse(text); }
                        catch (Newtonsoft.Json.JsonException)
                        {
                            Alert($"Worker HTTP {code}. Некоректна відповідь.");
                            return;
                        }
                        var action = result.Value<string>("action");
                        var upstream = result.Value<int?>("httpStatus");
                        Console.WriteLine($"SvitloBot: Worker HTTP {code}, action={action}, API={upstream}");
                        if (!response.IsSuccessStatusCode || result.Value<bool?>("ok") != true)
                            Alert($"Worker HTTP {code}." + (upstream.HasValue ? $" СвітлоБот HTTP {upstream}." : ""));
                        else if (action == "rate-limited" && result["previous"]?["ok"]?.Value<bool>() == false)
                            Alert("Попередню спробу Worker не підтверджено. Очікуємо наступний пінг.");
                    }
                }
            }
            catch (OperationCanceledException)
            {
                Alert("Worker не відповів за 30 с.");
            }
            catch (Exception ex)
            {
                Alert($"Запит не завершено ({ex.GetType().Name}).");
            }
        }

        private static void Alert(string reason)
        {
            Console.WriteLine($"SvitloBot: ping - {reason}");
            try
            {
                new SenderTelegram { SendType = SendType.OnlyTest }.Send(
                    $"⚠️ Не вдалося підтвердити пінг СвітлоБота\n" +
                    $"{Api.DateTimeUaCurrent:dd.MM.yyyy HH:mm} за Києвом\n{reason}");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"SvitloBot: Telegram alert failed ({ex.GetType().Name})");
            }
        }
    }
}
