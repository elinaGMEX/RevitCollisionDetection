using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace SectionCheck
{
    // A self-contained paginated print PDF. Raster pages preserve Cyrillic without an installed PDF printer.
    public static class PdfReport
    {
        public static void Save(CheckReport report, string path)
        {
            string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var writer = new Pages(report))
                {
                    writer.Content();
                    writer.Save(temporary);
                }
                if (File.Exists(path))
                    File.Replace(temporary, path, null);
                else
                    File.Move(temporary, path);
            }
            finally
            {
                if (File.Exists(temporary))
                    File.Delete(temporary);
            }
        }

        sealed class Pages : IDisposable
        {
            const int Width = 1240,
                Height = 1754,
                Margin = 70;
            readonly CheckReport report;
            readonly List<byte[]> pages = new List<byte[]>();
            Bitmap bitmap;
            Graphics graphics;
            float y;
            readonly Font normal = new Font("Segoe UI", 19, FontStyle.Regular, GraphicsUnit.Pixel),
                bold = new Font("Segoe UI", 20, FontStyle.Bold, GraphicsUnit.Pixel),
                heading = new Font("Segoe UI", 27, FontStyle.Bold, GraphicsUnit.Pixel),
                small = new Font("Segoe UI", 16, FontStyle.Regular, GraphicsUnit.Pixel);
            readonly StringFormat format = new StringFormat(StringFormatFlags.LineLimit);
            readonly Color ink = Color.FromArgb(28, 43, 58),
                blue = Color.FromArgb(0, 85, 170),
                red = Color.FromArgb(180, 0, 0);

            public Pages(CheckReport value)
            {
                report = value;
                NewPage();
            }

            void NewPage()
            {
                FinishPage();
                bitmap = new Bitmap(Width, Height, PixelFormat.Format24bppRgb);
                bitmap.SetResolution(150, 150);
                graphics = Graphics.FromImage(bitmap);
                graphics.PageUnit = GraphicsUnit.Pixel;
                graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                graphics.Clear(Color.White);
                using (var brush = new SolidBrush(blue))
                    graphics.DrawString("Координация инженерных сетей", bold, brush, Margin, 35);
                using (var pen = new Pen(Color.FromArgb(204, 218, 230)))
                    graphics.DrawLine(pen, Margin, 66, Width - Margin, 66);
                y = 90;
            }

            void FinishPage()
            {
                if (bitmap == null)
                    return;
                using (var brush = new SolidBrush(Color.DimGray))
                    graphics.DrawString(
                        "Страница " + (pages.Count + 1) + "  |  Запуск " + report.RunId,
                        small,
                        brush,
                        Margin,
                        Height - 52
                    );
                graphics.Dispose();
                using (var stream = new MemoryStream())
                {
                    var codec = ImageCodecInfo
                        .GetImageEncoders()
                        .First(c => c.MimeType == "image/jpeg");
                    using (var parameters = new EncoderParameters(1))
                    {
                        parameters.Param[0] = new EncoderParameter(
                            System.Drawing.Imaging.Encoder.Quality,
                            92L
                        );
                        bitmap.Save(stream, codec, parameters);
                    }
                    pages.Add(stream.ToArray());
                }
                bitmap.Dispose();
                bitmap = null;
                graphics = null;
            }

            void Space(float height)
            {
                if (y + height > Height - 90)
                    NewPage();
            }

            void Text(string value, Font font, Color color)
            {
                var remaining = (value ?? "-").Replace('\t', ' ');
                if (remaining.Length == 0)
                    remaining = "-";
                while (remaining.Length > 0)
                {
                    Space(font.Height * 2);
                    int chars,
                        lines;
                    float available = Height - 90 - y;
                    var size = graphics.MeasureString(
                        remaining,
                        font,
                        new SizeF(Width - 2 * Margin, available),
                        format,
                        out chars,
                        out lines
                    );
                    if (chars == 0)
                    {
                        NewPage();
                        continue;
                    }
                    using (var brush = new SolidBrush(color))
                        graphics.DrawString(
                            remaining.Substring(0, chars),
                            font,
                            brush,
                            new RectangleF(Margin, y, Width - 2 * Margin, available),
                            format
                        );
                    y += size.Height + 8;
                    remaining = remaining.Substring(chars);
                    if (remaining.Length > 0)
                        NewPage();
                }
            }

            void Heading(string value)
            {
                Space(110);
                y += 12;
                Text(value, heading, blue);
            }

            public void Content()
            {
                Heading("Отчёт о проверке");
                Text("Область экспорта: " + (report.DisplayScope ?? "Вся проверка"), small, ink);
                Text("Секции: " + report.Section, normal, ink);
                Text(
                    "Изоляция: "
                        + (report.InsulationChecked ? "смоделированная" : "отключена")
                        + ". Минимальный зазор: "
                        + report.MinimumClearanceMm.ToString("F2")
                        + " мм (0 — отключён).",
                    normal,
                    ink
                );
                Text(
                    "Статус: " + report.Status,
                    bold,
                    report.Status == "Проверка выполнена" ? ink : red
                );
                Text(
                    "Этажи: " + String.Join(", ", report.SelectedFloors.Select(f => f.Name)),
                    normal,
                    ink
                );
                Text("Начало проверки: " + report.StartedUtc + " UTC", small, ink);
                Text(
                    "Элементов: "
                        + report.Inventory.Count
                        + "; коллизий: "
                        + report.Remaining.Count
                        + "; не проверено: "
                        + report.Unverified.Count,
                    normal,
                    ink
                );
                Text(report.CoordinateSystem, small, ink);
                foreach (var message in MissingLinks.Messages(report))
                    Text(message, bold, red);
                if (report.CoverageIssues.Count > 0)
                {
                    Heading("Полнота проверки");
                    foreach (var issue in report.CoverageIssues)
                    {
                        Text(issue.Description, bold, red);
                        Text("Что сделать: " + issue.Action, normal, ink);
                    }
                }
                Heading("Область проверки");
                foreach (var floor in report.FloorResults)
                {
                    Text(floor.Name + " - " + floor.Status, bold, ink);
                    Text(floor.ScopeSource ?? "Область не определена", normal, ink);
                    if (floor.MinMm != null && floor.MaxMm != null)
                        Text(
                            "Низ / верх: "
                                + floor.MinMm[2].ToString("F1")
                                + " / "
                                + floor.MaxMm[2].ToString("F1")
                                + " мм",
                            small,
                            ink
                        );
                }
                Heading("Сводка по группам");
                foreach (var row in report.Summary)
                    Text(
                        row.Group
                            + ". "
                            + row.Result
                            + ". Найдено: "
                            + row.Found
                            + "; исправлено: "
                            + row.Fixed
                            + "; осталось: "
                            + row.Remaining
                            + "; не проверено: "
                            + row.Unverified,
                        small,
                        ink
                    );
                var presented = CollisionPresentation.Rows(report, "Все");
                for (int category = 0; category < IssueCategories.Names.Length; category++)
                {
                    var rows = presented
                        .Where(row => IssueCategories.Index(row.Issue) == category)
                        .ToList();
                    if (rows.Count > 0)
                        NewPage();
                    Heading(IssueCategories.Names[category]);
                    Text("Пар элементов: " + rows.Count, normal, ink);
                    foreach (var row in rows)
                        Issue(row.Issue, row.Result, row.Issue.Number);
                    if (rows.Count == 0)
                        Text(ResultLabels.Category(report, category, "Все"), normal, ink);
                }
                NewPage();
                Heading("Выбранные сравнения");
                Text(String.Join("; ", report.CheckedPairs ?? SystemPairs.All), normal, ink);
                if (report.ModelComparisons != null)
                    foreach (var pair in report.ModelComparisons)
                        Text(
                            pair.FirstLabel
                                + " ↔ "
                                + (
                                    pair.FirstKey == pair.SecondKey
                                        ? "внутри модели"
                                        : pair.SecondLabel
                                )
                                + " — "
                                + pair.State,
                            small,
                            pair.Enabled && pair.Available ? ink : red
                        );
                NewPage();
                Heading("Связанные модели");
                foreach (
                    var link in report
                        .Links.GroupBy(l => (l.FilePath ?? l.Name) + "|" + l.Status)
                        .Select(g => g.First())
                )
                {
                    Space(80);
                    Text(
                        String.IsNullOrWhiteSpace(link.FilePath)
                            ? link.Name
                            : Path.GetFileName(link.FilePath),
                        bold,
                        ink
                    );
                    Text(
                        link.ReferenceType + " - " + link.Status,
                        small,
                        link.RequiredForHost && link.Model == null ? red : ink
                    );
                }
                Heading("Примечание");
                Text(
                    "Проверены выбранные пары систем и назначенные свободные зоны. Смоделированная изоляция учитывается только при включённом флажке. Неоднозначный зазор отмечается «Не проверено». Модель Revit автоматически не сохранялась и не синхронизировалась. Подробные реестры элементов и технические данные сохранены в HTML и JSON отчётах.",
                    normal,
                    ink
                );
            }

            float Measure(string value, Font font)
            {
                return graphics
                        .MeasureString(
                            value ?? "-",
                            font,
                            new SizeF(Width - 2 * Margin, 10000),
                            format
                        )
                        .Height + 8;
            }

            float ElementHeight(ElementInfo info, string role)
            {
                return info == null
                    ? 0
                    : Measure(role + ": " + info.Group + " - ID " + info.Id, bold)
                        + Measure(info.Name, normal)
                        + Measure(
                            "Система: " + info.System + ". Файл: " + Path.GetFileName(info.File),
                            small
                        );
            }

            void Issue(Issue issue, string status, int number)
            {
                Space(150);
                Text(number + ". " + status, bold, status == "Не проверено" ? red : blue);
                Element(issue.A, "Первая система");
                Element(issue.B, "Вторая система");
                Text(
                    "Кто исправляет: "
                        + (
                            String.IsNullOrWhiteSpace(issue.Assignee)
                                ? "Не назначен"
                                : issue.Assignee
                        ),
                    bold,
                    ink
                );
                if (!String.IsNullOrWhiteSpace(issue.Comment))
                    Text(issue.Comment, small, ink);
                y += 15;
            }

            void Element(ElementInfo info, string role)
            {
                if (info == null)
                    return;
                Text(
                    role
                        + ": "
                        + (String.IsNullOrWhiteSpace(info.System) ? info.Group : info.System)
                        + " — ID "
                        + info.Id,
                    normal,
                    ink
                );
            }

            public void Save(string path)
            {
                FinishPage();
                using (var stream = new FileStream(path, FileMode.Create, FileAccess.Write))
                {
                    var offsets = new List<long> { 0 };
                    Action<string> write = s =>
                    {
                        var bytes = Encoding.ASCII.GetBytes(s);
                        stream.Write(bytes, 0, bytes.Length);
                    };
                    Action<int, string> obj = (id, body) =>
                    {
                        while (offsets.Count <= id)
                            offsets.Add(0);
                        offsets[id] = stream.Position;
                        write(id + " 0 obj\n" + body + "\nendobj\n");
                    };
                    write("%PDF-1.4\n");
                    obj(1, "<< /Type /Catalog /Pages 2 0 R >>");
                    obj(
                        2,
                        "<< /Type /Pages /Count "
                            + pages.Count
                            + " /Kids ["
                            + String.Join(
                                " ",
                                Enumerable.Range(0, pages.Count).Select(i => (3 + i * 3) + " 0 R")
                            )
                            + "] >>"
                    );
                    for (int i = 0; i < pages.Count; i++)
                    {
                        int page = 3 + i * 3,
                            img = page + 1,
                            content = page + 2;
                        obj(
                            page,
                            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595.28 841.89] /Resources << /XObject << /Im "
                                + img
                                + " 0 R >> >> /Contents "
                                + content
                                + " 0 R >>"
                        );
                        while (offsets.Count <= img)
                            offsets.Add(0);
                        offsets[img] = stream.Position;
                        write(
                            img
                                + " 0 obj\n<< /Type /XObject /Subtype /Image /Width "
                                + Width
                                + " /Height "
                                + Height
                                + " /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /DCTDecode /Length "
                                + pages[i].Length
                                + " >>\nstream\n"
                        );
                        stream.Write(pages[i], 0, pages[i].Length);
                        write("\nendstream\nendobj\n");
                        var commands = "q 595.28 0 0 841.89 0 0 cm /Im Do Q\n";
                        obj(
                            content,
                            "<< /Length "
                                + Encoding.ASCII.GetByteCount(commands)
                                + " >>\nstream\n"
                                + commands
                                + "endstream"
                        );
                    }
                    long xref = stream.Position;
                    write("xref\n0 " + offsets.Count + "\n0000000000 65535 f \n");
                    foreach (var offset in offsets.Skip(1))
                        write(offset.ToString("D10", CultureInfo.InvariantCulture) + " 00000 n \n");
                    write(
                        "trailer\n<< /Size "
                            + offsets.Count
                            + " /Root 1 0 R >>\nstartxref\n"
                            + xref
                            + "\n%%EOF\n"
                    );
                }
            }

            public void Dispose()
            {
                if (graphics != null)
                    graphics.Dispose();
                if (bitmap != null)
                    bitmap.Dispose();
                normal.Dispose();
                bold.Dispose();
                heading.Dispose();
                small.Dispose();
                format.Dispose();
            }
        }
    }
}
