using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;

namespace ScheduleDisconnectLight
{
    public static class ScheduleImageGenerator
    {
        const string ColorOff = "#1E293B";      // світла немає
        // Заливка клітинки показує новий графік, а рамка навколо зміненої частини - що саме змінилось.
        const string FrameAdded = "#FF0000";    // відключення додано
        const string FrameRemoved = "#22C55E";  // відключення скасовано

        static void Text(Graphics g, string value, float x, float y, float size, string color, bool bold = false)
        {
            using (var font = new Font("Segoe UI", size, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel))
            using (var brush = new SolidBrush(ColorTranslator.FromHtml(color)))
                g.DrawString(value, font, brush, x, y);
        }

        static float Measure(Graphics g, string value, float size, bool bold)
        {
            using (var font = new Font("Segoe UI", size, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel))
                return g.MeasureString(value, font, int.MaxValue, StringFormat.GenericTypographic).Width;
        }

        // Status colour: more outages - red, fewer - green, schedule just appeared - blue, otherwise amber.
        static string StatusColor(string status)
        {
            if (status.StartsWith("Плюс", StringComparison.OrdinalIgnoreCase)) return "#DC2626";
            if (status.StartsWith("Мінус", StringComparison.OrdinalIgnoreCase)) return "#16A34A";
            if (status.IndexOf("щойно", StringComparison.OrdinalIgnoreCase) >= 0) return "#2563EB";
            return "#B7791F";
        }

        // The same sign as in the Telegram message, drawn by hand: GDI+ would print emoji in black and white.
        // The sign has the colour of the status text.
        static void StatusIcon(Graphics g, string status, float x, float y, float s)
        {
            string color = StatusColor(status);
            if (status.StartsWith("Плюс", StringComparison.OrdinalIgnoreCase)) AngryFace(g, x, y, s, color);
            else if (status.IndexOf("щойно", StringComparison.OrdinalIgnoreCase) >= 0) Bell(g, x, y, s, color);
            else Heart(g, x, y, s, color);
        }

        static void Heart(Graphics g, float x, float y, float s, string color)
        {
            Func<float, float, PointF> p = (a, b) => new PointF(x + s * a, y + s * b);
            using (var shape = new System.Drawing.Drawing2D.GraphicsPath())
            using (var brush = new SolidBrush(ColorTranslator.FromHtml(color)))
            {
                shape.AddBezier(p(0.5f, 0.94f), p(0.05f, 0.64f), p(-0.08f, 0.14f), p(0.26f, 0.09f));
                shape.AddBezier(p(0.26f, 0.09f), p(0.40f, 0.07f), p(0.50f, 0.17f), p(0.50f, 0.28f));
                shape.AddBezier(p(0.50f, 0.28f), p(0.50f, 0.17f), p(0.60f, 0.07f), p(0.74f, 0.09f));
                shape.AddBezier(p(0.74f, 0.09f), p(1.08f, 0.14f), p(0.95f, 0.64f), p(0.5f, 0.94f));
                shape.CloseFigure();
                g.FillPath(brush, shape);
            }
        }

        static void AngryFace(Graphics g, float x, float y, float s, string color)
        {
            using (var face = new SolidBrush(ColorTranslator.FromHtml(color)))
            using (var dark = new SolidBrush(ColorTranslator.FromHtml("#450A0A")))
            using (var line = new Pen(ColorTranslator.FromHtml("#450A0A"), s * 0.08f))
            {
                line.StartCap = line.EndCap = System.Drawing.Drawing2D.LineCap.Round;
                g.FillEllipse(face, x, y, s, s);
                g.DrawLine(line, x + s * 0.20f, y + s * 0.29f, x + s * 0.42f, y + s * 0.42f);
                g.DrawLine(line, x + s * 0.80f, y + s * 0.29f, x + s * 0.58f, y + s * 0.42f);
                g.FillEllipse(dark, x + s * 0.27f, y + s * 0.44f, s * 0.13f, s * 0.13f);
                g.FillEllipse(dark, x + s * 0.60f, y + s * 0.44f, s * 0.13f, s * 0.13f);
                g.DrawArc(line, x + s * 0.30f, y + s * 0.68f, s * 0.40f, s * 0.24f, 200, 140);
            }
        }

        static void Bell(Graphics g, float x, float y, float s, string color)
        {
            Func<float, float, PointF> p = (a, b) => new PointF(x + s * a, y + s * b);
            using (var shape = new System.Drawing.Drawing2D.GraphicsPath())
            using (var brush = new SolidBrush(ColorTranslator.FromHtml(color)))
            {
                shape.AddBezier(p(0.14f, 0.74f), p(0.30f, 0.58f), p(0.14f, 0.12f), p(0.50f, 0.10f));
                shape.AddBezier(p(0.50f, 0.10f), p(0.86f, 0.12f), p(0.70f, 0.58f), p(0.86f, 0.74f));
                shape.CloseFigure();
                g.FillPath(brush, shape);
                g.FillEllipse(brush, x + s * 0.43f, y, s * 0.14f, s * 0.14f);
                g.FillEllipse(brush, x + s * 0.39f, y + s * 0.77f, s * 0.22f, s * 0.20f);
            }
        }

        // Periods of a day as [start, end] in minutes.
        static List<int[]> ToRanges(ScheduleOneDay day)
        {
            return day.Times.Select(t => new[] {
                Math.Max(0, Math.Min(1440, (int)t.Start.TotalMinutes)),
                Math.Max(0, Math.Min(1440, (int)t.End.TotalMinutes))
            }).ToList();
        }

        // Parts of "from" that are not covered by any period of "what".
        static List<int[]> Subtract(List<int[]> from, List<int[]> what)
        {
            var result = from.Where(r => r[1] > r[0]).ToList();
            foreach (var w in what)
            {
                var next = new List<int[]>();
                foreach (var r in result)
                {
                    if (w[1] <= r[0] || w[0] >= r[1]) { next.Add(r); continue; }
                    if (w[0] > r[0]) next.Add(new[] { r[0], w[0] });
                    if (w[1] < r[1]) next.Add(new[] { w[1], r[1] });
                }
                result = next;
            }
            return result;
        }

        static System.Drawing.Drawing2D.GraphicsPath Rounded(float x, float y, float w, float h, float radius)
        {
            var shape = new System.Drawing.Drawing2D.GraphicsPath();
            shape.AddArc(x, y, radius * 2, radius * 2, 180, 90);
            shape.AddArc(x + w - radius * 2, y, radius * 2, radius * 2, 270, 90);
            shape.AddArc(x + w - radius * 2, y + h - radius * 2, radius * 2, radius * 2, 0, 90);
            shape.AddArc(x, y + h - radius * 2, radius * 2, radius * 2, 90, 90);
            shape.CloseFigure();
            return shape;
        }

        // Parts of the given periods that fall into one hour tile, as rectangles.
        static IEnumerable<RectangleF> Parts(List<int[]> periods, int hour, float x, float y, float w, float h)
        {
            foreach (var r in periods)
            {
                int a = Math.Max(hour * 60, r[0]), b = Math.Min(hour * 60 + 60, r[1]);
                if (b > a) yield return new RectangleF(x + (a - hour * 60) * w / 60, y, (b - a) * w / 60, h);
            }
        }

        static void Fill(Graphics g, IEnumerable<RectangleF> parts, string color)
        {
            using (var brush = new SolidBrush(ColorTranslator.FromHtml(color)))
                foreach (var part in parts)
                    g.FillRectangle(brush, part);
        }

        // Draws once with the base colour, then again inside each part with its own colour (good contrast on any background).
        static void Masked(Graphics g, System.Drawing.Drawing2D.GraphicsPath shape, Action<string> draw, string baseColor,
            params Tuple<List<RectangleF>, string>[] layers)
        {
            var state = g.Save();
            g.SetClip(shape);
            draw(baseColor);
            foreach (var layer in layers)
                foreach (var part in layer.Item1)
                {
                    g.SetClip(shape);
                    g.SetClip(part, System.Drawing.Drawing2D.CombineMode.Intersect);
                    draw(layer.Item2);
                }
            g.Restore(state);
        }

        // Frame around a tile (outside it, after a white gap), only along the given parts of the hour.
        static void Frame(Graphics g, RectangleF tile, float radius, float gap, float width, IEnumerable<RectangleF> parts, string color)
        {
            float offset = gap + width / 2, outer = gap + width + 1;
            using (var path = Rounded(tile.X - offset, tile.Y - offset, tile.Width + offset * 2, tile.Height + offset * 2, radius + offset))
            using (var pen = new Pen(ColorTranslator.FromHtml(color), width))
                foreach (var part in parts)
                {
                    // A part that reaches the tile edge takes the side of the frame too.
                    float left = part.Left <= tile.Left + 0.5f ? tile.Left - outer : part.Left;
                    float right = part.Right >= tile.Right - 0.5f ? tile.Right + outer : part.Right;
                    var state = g.Save();
                    g.SetClip(new RectangleF(left, tile.Y - outer, right - left, tile.Height + outer * 2));
                    g.DrawPath(pen, path);
                    g.Restore(state);
                }
        }

        static void Sparkle(Graphics g, float cx, float cy, float r, string color)
        {
            var points = new PointF[8];
            for (int i = 0; i < 8; i++)
            {
                double radius = i % 2 == 0 ? r : r * 0.28, angle = i * Math.PI / 4 - Math.PI / 2;
                points[i] = new PointF((float)(cx + radius * Math.Cos(angle)), (float)(cy + radius * Math.Sin(angle)));
            }
            using (var brush = new SolidBrush(ColorTranslator.FromHtml(color)))
                g.FillPolygon(brush, points);
        }

        // The "НОВЕ!" badge is shown before this date; the note about the frames stays.
        static readonly DateTime NewBadgeEnds = new DateTime(2027, 2, 1);

        static void Legend(Graphics g, float top, int width, bool isNew)
        {
            const string badge = "НОВЕ!", note = "P.S. Зміни від попереднього графіка обведені рамкою:";
            float noteWidth = Measure(g, note, 24, false);
            float noteX = (width - noteWidth) / 2;
            if (isNew)
            {
                // Orange badge catches the eye and does not mix up with the red and green frames.
                const float sparksWidth = 64;
                float badgeWidth = Measure(g, badge, 24, true) + 32;
                float startX = (width - sparksWidth - badgeWidth - 12 - noteWidth) / 2;
                // Drawn sparkles: GDI+ would print emoji in black and white.
                Sparkle(g, startX + 28, top + 19, 18, "#F59E0B");
                Sparkle(g, startX + 50, top + 3, 9, "#FBBF24");
                Sparkle(g, startX + 9, top + 3, 7, "#FBBF24");
                float badgeX = startX + sparksWidth;
                using (var shape = Rounded(badgeX, top - 2, badgeWidth, 38, 12))
                using (var brush = new SolidBrush(ColorTranslator.FromHtml("#F97316")))
                    g.FillPath(brush, shape);
                Text(g, badge, badgeX + 12, top, 24, "#FFFFFF", true);
                noteX = badgeX + badgeWidth + 12;
            }
            Text(g, note, noteX, top, 24, "#334155");
            top += 46;
            // fill, frame (null - usual border), text
            var items = new[] {
                Tuple.Create(ColorOff, FrameAdded, "додали відключення"),
                Tuple.Create("#FFFFFF", FrameRemoved, "скасували відключення")
            };
            const float box = 34, size = 24, gapText = 10, gapItem = 40;
            float total = items.Sum(i => box + gapText + Measure(g, i.Item3, size, false)) + gapItem * (items.Length - 1);
            float x = (width - total) / 2;
            foreach (var item in items)
            {
                // A framed item is drawn smaller, so the frame fits into the same square.
                float inset = item.Item2 == null ? 0 : 6;
                var square = new RectangleF(x + inset, top + 4 + inset, box - inset * 2, box - inset * 2);
                float radius = item.Item2 == null ? 7 : 4;
                using (var shape = Rounded(square.X, square.Y, square.Width, square.Height, radius))
                {
                    using (var brush = new SolidBrush(ColorTranslator.FromHtml(item.Item1)))
                        g.FillPath(brush, shape);
                    using (var border = new Pen(ColorTranslator.FromHtml("#D1D5DB"), 2))
                        g.DrawPath(border, shape);
                }
                if (item.Item2 != null) Frame(g, square, radius, 2, 4, new[] { square }, item.Item2);
                Text(g, item.Item3, x + box + gapText, top + 4, size, "#334155");
                x += box + gapText + Measure(g, item.Item3, size, false) + gapItem;
            }
        }

        const int DayHeight = 564;  // height of one day: header, percent line and grid
        const int GridTop = 116;    // where the tiles start inside a day

        // Share of the day without light, as in the message; the arrow goes down when outages got fewer.
        static void Percent(Graphics g, ScheduleOneDay day, string status, float y)
        {
            int percent = (int)Math.Round(day.Times.Sum(t => (t.End - t.Start).TotalMinutes) * 100.0 / (60.0 * 24.0), 0);
            bool down = status != null && status.StartsWith("Мінус", StringComparison.OrdinalIgnoreCase);
            using (var pen = new Pen(ColorTranslator.FromHtml("#475569"), 3.5f))
            {
                pen.StartCap = pen.EndCap = System.Drawing.Drawing2D.LineCap.Round;
                pen.LineJoin = System.Drawing.Drawing2D.LineJoin.Round;
                Func<float, float, PointF> p = (a, b) => new PointF(22 + a, y + 8 + (down ? 22 - b : b));
                g.DrawLines(pen, new[] { p(0, 20), p(9, 11), p(16, 15), p(28, 3) });
                g.DrawLines(pen, new[] { p(19, 3), p(28, 3), p(28, 12) });
            }
            string value = percent + "%";
            Text(g, value, 62, y, 28, "#1E293B", true);
            Text(g, "часу без світла", 62 + Measure(g, value, 28, true) + 10, y, 28, "#475569");
        }

        // Only days included in the notification are rendered. Empty schedules are
        // explicitly marked unknown because the source model has no publication flag.
        // previous[i] - the schedule of the same day sent last time; null - there was none, nothing is highlighted.
        public static byte[] Generate(IEnumerable<ScheduleOneDay> schedules, DateTime today, bool emergency = false, string[] statuses = null,
            ScheduleOneDay[] previous = null)
        {
            var days = schedules.ToList();
            if (days.Count < 1 || days.Count > 2) throw new ArgumentException("Expected one or two days.");
            // The note explains the frames, so it is drawn only when at least one frame is on the picture.
            bool legend = !emergency && days.Where((d, i) => previous != null && i < previous.Length && previous[i] != null &&
                d.Times != null && d.Times.Count > 0 && previous[i].Times != null &&
                (Subtract(ToRanges(d), ToRanges(previous[i])).Count > 0 || Subtract(ToRanges(previous[i]), ToRanges(d)).Count > 0)).Any();
            // The bottom keeps an empty line and a divider, so the picture does not merge with the message text under it.
            using (var bitmap = new Bitmap(1080, days.Count * DayHeight + (legend ? 144 : 20)))
            using (var g = Graphics.FromImage(bitmap))
            using (var stream = new MemoryStream())
            {
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                g.Clear(Color.White);
                // Date and status share one font and one line. A long line makes the headers of all days smaller.
                var titles = new string[days.Count];
                var texts = new string[days.Count];
                float headerSize = 32;
                for (int index = 0; index < days.Count; index++)
                {
                    var date = days[index].Date;
                    string relative = date.Date == today.Date ? " (сьогодні)" :
                        date.Date == today.Date.AddDays(1) ? " (завтра)" : "";
                    string[] weekdays = { "Нд", "Пн", "Вт", "Ср", "Чт", "Пт", "Сб" };
                    texts[index] = statuses != null && index < statuses.Length ? statuses[index] : null;
                    titles[index] = date.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture) +
                        " " + weekdays[(int)date.DayOfWeek] + relative;
                    if (string.IsNullOrEmpty(texts[index])) continue;
                    titles[index] += ",";
                    while (headerSize > 18 && 20 + Measure(g, titles[index], headerSize, true) + headerSize * 1.57f +
                        Measure(g, texts[index], headerSize, true) > bitmap.Width - 22) headerSize -= 1;
                }
                for (int index = 0; index < days.Count; index++)
                {
                    var day = days[index];
                    int top = index * DayHeight;
                    float headerY = top + 18 + (32 - headerSize) * 0.6f;
                    Text(g, titles[index], 20, headerY, headerSize, "#1E293B", true);
                    // Status text from the Telegram message, right after the date.
                    string status = texts[index];
                    if (!string.IsNullOrEmpty(status))
                    {
                        float iconX = 24 + Measure(g, titles[index], headerSize, true) + headerSize * 0.45f;
                        float iconSize = headerSize * 0.95f;
                        StatusIcon(g, status, iconX, headerY + headerSize * 0.26f, iconSize);
                        Text(g, status, iconX + iconSize + 2, headerY, headerSize, StatusColor(status), true);
                    }
                    if (emergency || day.Times == null || day.Times.Count == 0)
                    {
                        Text(g, emergency ? "Екстрені відключення — графік не діє" : "Графік відсутній або відключень не заплановано",
                            20, top + 180, 28, "#64748B");
                        continue;
                    }
                    Percent(g, day, status, top + 66);
                    var ranges = ToRanges(day);
                    // An empty previous schedule was sent too ("no outages"), so everything in the new one counts as added.
                    var old = previous != null && index < previous.Length && previous[index] != null &&
                        previous[index].Times != null ? ToRanges(previous[index]) : null;
                    var added = old == null ? new List<int[]>() : Subtract(ranges, old);
                    var removed = old == null ? new List<int[]>() : Subtract(old, ranges);

                    for (int hour = 0; hour < 24; hour++)
                    {
                        // Cell of the grid; the tile is 2 px smaller on each side to leave room for the frame.
                        float cellX = 16 + (hour % 6) * 176, cellY = top + GridTop + (hour / 6) * 108;
                        float x = cellX + 2, y = cellY + 2;
                        const float w = 156, h = 88, radius = 14;
                        var offParts = Parts(ranges, hour, x, y, w, h).ToList();
                        var addedParts = Parts(added, hour, x, y, w, h).ToList();
                        var removedParts = Parts(removed, hour, x, y, w, h).ToList();
                        using (var shape = Rounded(x, y, w, h, radius))
                        {
                            var state = g.Save();
                            g.SetClip(shape);
                            Fill(g, offParts, ColorOff);
                            g.Restore(state);
                            using (var border = new Pen(ColorTranslator.FromHtml("#E5E7EB"), 2))
                                g.DrawPath(border, shape);
                            var tile = new RectangleF(x, y, w, h);
                            Frame(g, tile, radius, 3, 5, addedParts, FrameAdded);
                            Frame(g, tile, radius, 3, 5, removedParts, FrameRemoved);
                            bool fullOff = ranges.Any(r => r[0] <= hour * 60 && r[1] >= hour * 60 + 60);
                            bool fullOn = !ranges.Any(r => r[0] < hour * 60 + 60 && r[1] > hour * 60);
                            string label = hour.ToString("00") + ":00";
                            float labelX = fullOff || fullOn ? cellX + 52 : cellX + 37;
                            // Render the same label through each background mask for good contrast.
                            Masked(g, shape, color => Text(g, label, labelX, cellY + 28, 30, color), "#273244",
                                Tuple.Create(offParts, "#FFFFFF"));
                            if (fullOn || fullOff)
                            {
                                // Vector lightning avoids dependence on emoji fonts.
                                PointF[] bolt = { new PointF(cellX+31,cellY+31), new PointF(cellX+22,cellY+48), new PointF(cellX+29,cellY+48), new PointF(cellX+25,cellY+61), new PointF(cellX+40,cellY+41), new PointF(cellX+32,cellY+41) };
                                using (var brush = new SolidBrush(ColorTranslator.FromHtml(fullOff ? "#ADB7C6" : "#F2C94C")))
                                    g.FillPolygon(brush, bolt);
                                if (fullOff)
                                    using (var slash = new Pen(ColorTranslator.FromHtml("#ADB7C6"), 2))
                                        g.DrawLine(slash, cellX+20, cellY+31, cellX+41, cellY+61);
                            }
                        }
                    }
                }
                if (legend) Legend(g, days.Count * DayHeight + 12, bitmap.Width, today.Date < NewBadgeEnds);
                using (var divider = new Pen(ColorTranslator.FromHtml("#CBD5E1"), 3))
                    g.DrawLine(divider, 16, bitmap.Height - 12, bitmap.Width - 16, bitmap.Height - 12);
                bitmap.Save(stream, ImageFormat.Png);
                return stream.ToArray();
            }
        }
    }
}
