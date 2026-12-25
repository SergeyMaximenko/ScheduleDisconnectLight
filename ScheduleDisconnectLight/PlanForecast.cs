using System;
using System.Collections.Generic;
using System.Linq;

namespace ScheduleDisconnectLight
{
    /// <summary>
    /// Прогноз планових відключень для картки «Мережа на вході» на сайті (C13PowerDashboard).
    /// Тут лише розрахунок «на зараз»; тексти й зворотний відлік робить сайт.
    /// Інтервали та поріг «раніше графіка» ті самі, що в повідомленнях Telegram (LightMessage).
    /// Контракт полів: C13PowerDashboard/INGEST.md.
    /// </summary>
    public class PlanForecast
    {
        /// <summary>planned, done, expected, unplanned, unknownTime, noInfo; null - стан мережі невідомий</summary>
        public string State;

        /// <summary>expected: коли очікується увімкнення. planned: кінець відключення за графіком, яке триває зараз.</summary>
        public DateTime? PowerOn;

        /// <summary>Наступне планове відключення (час київський)</summary>
        public DateTime? PowerOff;

        public DateTime? PowerOffEnd;

        public bool IsEmergency;

        /// <param name="schedule">null - графік сформувати не вдалося</param>
        /// <param name="gridStatus">1 - світло є, 0 - немає, null - невідомо</param>
        /// <param name="gridDate">коли стан мережі змінився востаннє</param>
        public static PlanForecast Build(Schedule schedule, int? gridStatus, DateTime? gridDate, bool isEmergency, DateTime now)
        {
            var result = new PlanForecast { IsEmergency = isEmergency };
            if (!gridStatus.HasValue)
            {
                return result;
            }

            var intervals = schedule == null ? new List<LightMessage.Interval>() : LightMessage.GetIntervals(schedule);

            // «Відключень немає» і «графік не отримано» тут однакові: порожній список.
            if (intervals.Count == 0)
            {
                result.State = "noInfo";
                return result;
            }

            var current = intervals.FirstOrDefault(i => now >= i.Start && now < i.End);

            if (gridStatus.Value == 1)
            {
                var next = current != null
                    ? intervals.FirstOrDefault(i => i.Start >= current.End)
                    : intervals.FirstOrDefault(i => i.Start > now);

                if (current == null && next == null)
                {
                    result.State = "done";
                    return result;
                }

                result.State = "planned";
                result.PowerOn = current?.End;
                result.PowerOff = next?.Start;
                result.PowerOffEnd = next?.End;
                return result;
            }

            // Світла немає. Орієнтир - останнє відключення за графіком з моменту, коли воно зникло: те, що триває,
            // що вже минуло (світло мало бути), або те, до початку якого на той момент лишалося не більше пів години.
            var covering = current;
            if (covering == null && gridDate.HasValue)
            {
                covering = intervals.LastOrDefault(i => gridDate.Value < i.End
                    && (i.Start <= now || gridDate.Value >= i.Start - LightMessage.EarlyWindow));
            }

            if (covering != null)
            {
                result.State = "expected";
                result.PowerOn = covering.End;
                return result;
            }

            // Учорашнього графіка вже немає, а при екстрених графіки не діють: «позапланове» не стверджуємо
            var fromEarlierDay = gridDate.HasValue && gridDate.Value.Date < now.Date;
            result.State = isEmergency || fromEarlierDay ? "unknownTime" : "unplanned";

            var upcoming = intervals.FirstOrDefault(i => i.Start > now);
            result.PowerOff = upcoming?.Start;
            result.PowerOffEnd = upcoming?.End;
            return result;
        }
    }
}
