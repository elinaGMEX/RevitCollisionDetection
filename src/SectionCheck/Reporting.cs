using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;

namespace SectionCheck
{
    public static class Reporting
    {
        static string E(object v)
        {
            return WebUtility.HtmlEncode(v == null ? "" : Convert.ToString(v));
        }

        public static string Save(CheckReport r, string folder)
        {
            Directory.CreateDirectory(folder);
            string name =
                "section-" + (r.Section.Length > 60 ? "multiple" : Safe(r.Section)) + "-" + r.RunId;
            StateStore.Write(Path.Combine(folder, name + ".json"), Json.Write(r));
            var s = new StringBuilder(
                "<!doctype html><html lang='ru'><meta charset='utf-8'><title>Координация инженерных сетей</title><style>body{font:14px Segoe UI,sans-serif;margin:28px;color:#16212c}table{border-collapse:collapse;width:100%;margin:18px 0}td,th{border:1px solid #bcc7d0;padding:7px;text-align:left;vertical-align:top}th{background:#edf2f6}small{color:#536270}h1{font-size:24px}h2{font-size:19px}pre{white-space:pre-wrap}</style>"
            );
            s.Append(
                "<h1>Координация инженерных сетей — секции "
                    + E(r.Section)
                    + " — "
                    + E(r.Status)
                    + "</h1><p>Этажи: "
                    + E(
                        r.SelectedFloors.Count > 0
                            ? String.Join(", ", r.SelectedFloors.Select(f => f.Name))
                            : "не определены"
                    )
                    + ".</p><p>Запуск "
                    + E(r.RunId)
                    + "; "
                    + E(r.StartedUtc)
                    + " UTC. "
                    + E(r.CoordinateSystem)
                    + ".</p>"
            );
            s.Append(
                "<p><strong>Область экспорта: </strong>"
                    + E(r.DisplayScope ?? "Вся проверка")
                    + "</p><p>Геометрия: Коллизия / Не проверено / Устранено проверкой.</p>"
            );
            foreach (var message in MissingLinks.Messages(r))
                s.Append("<p style='color:#be0000;font-weight:700'>" + E(message) + "</p>");
            CategoryTables(s, r);
            s.Append(
                "<details><summary style='padding:14px;cursor:pointer'>Сводка и полнота проверки</summary>"
            );
            if (r.FloorResults.Count > 0)
            {
                s.Append(
                    "<h2>Этажи проверки</h2><table><tr><th>Этаж</th><th>Область</th><th>Низ / верх, мм</th><th>Статус</th></tr>"
                );
                foreach (var floor in r.FloorResults)
                    s.Append(
                        "<tr><td>"
                            + E(floor.Name)
                            + "</td><td>"
                            + E(floor.ScopeSource)
                            + "</td><td>"
                            + E(floor.MinMm == null ? null : floor.MinMm[2].ToString("F2"))
                            + " / "
                            + E(floor.MaxMm == null ? null : floor.MaxMm[2].ToString("F2"))
                            + "</td><td>"
                            + E(floor.Status)
                            + "</td></tr>"
                    );
                s.Append("</table>");
            }
            s.Append(
                "<p>Контур: "
                    + E(r.ScopeSource)
                    + ". Подтверждён: "
                    + r.ScopeConfirmed
                    + ". Мин.: "
                    + E(Point(r.ScopeMinMm))
                    + "; макс.: "
                    + E(Point(r.ScopeMaxMm))
                    + ".</p>"
            );
            s.Append(
                "<h2>Выбранные сравнения инженерных систем</h2><p>"
                    + E(String.Join("; ", r.CheckedPairs ?? SystemPairs.All))
                    + "</p>"
            );
            if (r.ModelComparisons != null && r.ModelComparisons.Count > 0)
            {
                s.Append(
                    "<h2>Сравнения связей</h2><table><tr><th>Первая модель</th><th>Вторая модель</th><th>Выбор и доступность</th></tr>"
                );
                foreach (var pair in r.ModelComparisons)
                    s.Append(
                        "<tr><td>"
                            + E(pair.FirstLabel)
                            + "</td><td>"
                            + E(
                                pair.FirstKey == pair.SecondKey
                                    ? "Внутри той же модели"
                                    : pair.SecondLabel
                            )
                            + "</td><td"
                            + (!pair.Enabled || !pair.Available ? " style='color:#be0000'" : "")
                            + ">"
                            + E(pair.State)
                            + "</td></tr>"
                    );
                s.Append("</table>");
            }
            if (r.CoverageIssues.Count > 0)
            {
                s.Append(
                    "<h2>Что мешает полной проверке</h2><table><tr><th>Проблема</th><th>Что сделать</th></tr>"
                );
                foreach (var item in r.CoverageIssues)
                    s.Append(
                        "<tr><td>"
                            + E(item.Description)
                            + "</td><td>"
                            + E(item.Action)
                            + "</td></tr>"
                    );
                s.Append("</table>");
            }
            else
                foreach (var l in r.Limitations)
                    s.Append("<p><strong>Не проверено: </strong>" + E(l) + "</p>");
            if (r.Unsupported.Count > 0)
            {
                s.Append("<h2>Не проверены: неподдерживаемые категории</h2><ul>");
                foreach (var item in r.Unsupported.Distinct())
                    s.Append("<li>" + E(item) + "</li>");
                s.Append("</ul>");
            }
            if (r.Unlocated.Count > 0)
            {
                s.Append("<h2>Не удалось определить положение элементов</h2><ul>");
                foreach (var item in r.Unlocated)
                    s.Append("<li>" + Element(item) + " — положение в объёме не подтверждено</li>");
                s.Append("</ul>");
            }
            if (r.ConnectionEvidence.Count > 0)
            {
                s.Append("<details><summary>Основания проверки соединений</summary><ul>");
                foreach (var item in r.ConnectionEvidence.Distinct())
                    s.Append("<li>" + E(item) + "</li>");
                s.Append("</ul></details>");
            }
            s.Append(
                "<p>Изоляция: "
                    + (r.InsulationChecked ? "проверяется только смоделированная" : "отключена")
                    + ". Минимальный зазор: "
                    + r.MinimumClearanceMm.ToString("F2")
                    + " мм (0 — отключён).</p>"
            );
            s.Append(
                "<table><tr><th>Группа проверки</th><th>Результат</th><th>Найдено</th><th>Исправлено</th><th>Осталось</th><th>Не проверено</th></tr>"
            );
            foreach (var row in r.Summary)
            {
                s.Append(
                    "<tr><td>"
                        + E(row.Group)
                        + "</td><td>"
                        + E(row.Result)
                        + "</td><td>"
                        + row.Found
                        + "</td><td>"
                        + row.Fixed
                        + "</td><td>"
                        + row.Remaining
                        + "</td><td>"
                        + row.Unverified
                        + "</td></tr>"
                );
            }
            s.Append(
                "</table><p><small>Найдено/осталось: подтверждённые пары смоделированной геометрии. Физические пересечения проверяются по Solid. Смоделированная изоляция проверяется только при включённом флажке; отсутствующая изоляция не рассчитывается. Неподтверждённый зазор отмечается «Не проверено». «Не проверено» — диагностические задачи по парам и элементам этой группы. Общие ограничения связей и границ перечислены выше и не прибавляются ко всем строкам. Неопределённые системы показаны отдельно. Исправлено — только ранее подтверждённые пары, для которых новая проверка доказала отсутствие нарушения в том же подтверждённом объёме.</small></p>"
            );
            s.Append(
                "<p>Ошибка булевой операции не считается доказательством отсутствия пересечения. Неоднозначные пары остаются «Не проверено». Bounding Box используется только для отбора кандидатов.</p>"
            );
            s.Append("<h2>Пояснения к сбору элементов</h2><ul>");
            foreach (var note in r.CollectionNotes)
                s.Append("<li>" + E(note) + "</li>");
            s.Append("</ul>");
            s.Append(
                "<h2>Связанные модели</h2><table><tr><th>Модель</th><th>Тип связи</th><th>Статус</th></tr>"
            );
            foreach (var l in r.Links)
                s.Append(
                    "<tr><td>"
                        + E(l.Name)
                        + "<details><summary>Путь и технические данные</summary>"
                        + E(l.FilePath)
                        + "<br>"
                        + E(l.Path)
                        + "</details></td><td>"
                        + E(l.ReferenceType)
                        + "</td><td>"
                        + E(l.Status)
                        + "</td></tr>"
                );
            s.Append("</table>");
            s.Append(
                "<h2>Полнота сбора</h2><p>Элементов: "
                    + r.Inventory.Count
                    + "; кандидатов пар: "
                    + r.CandidatePairs
                    + "; проверено пар: "
                    + r.TestedPairs
                    + "; зон соединения: "
                    + r.ConnectionZones
                    + "; штатных сборочных пар: "
                    + r.StandardPairs.Count
                    + "; пользовательских исключений: "
                    + r.Excluded
                    + ".</p><table><tr><th>Файл / экземпляр</th><th>Группа</th><th>Количество</th></tr>"
            );
            foreach (
                var g in r.Inventory.GroupBy(x => new
                {
                    x.File,
                    x.InstancePath,
                    x.Group,
                })
            )
                s.Append(
                    "<tr><td>"
                        + E(g.Key.File)
                        + " / "
                        + E(g.Key.InstancePath)
                        + "</td><td>"
                        + E(g.Key.Group)
                        + "</td><td>"
                        + g.Count()
                        + "</td></tr>"
                );
            s.Append(
                "</table><p>Изменений инженерных сетей, отверстий и связанных моделей не выполнялось. Сохранение/синхронизация Revit не выполнялись. Полный реестр элементов и технические данные находятся в JSON рядом с отчётом.</p></html>"
            );
            s.Replace("</p></html>", "</p></details></html>");
            string path = Path.Combine(folder, name + ".html");
            StateStore.Write(path, s.ToString());
            try
            {
                ReportRetention.Cleanup(folder, 200, 30, r.RunId);
            }
            catch (Exception ex)
            {
                DiagnosticLog.Record("Report retention", ex);
            }
            return path;
        }

        static void CategoryTables(StringBuilder s, CheckReport r)
        {
            var rows = CollisionPresentation.Rows(r, "Все");
            for (int index = 0; index < IssueCategories.Names.Length; index++)
            {
                var visible = rows.Where(row => IssueCategories.Index(row.Issue) == index).ToList();
                s.Append(
                    "<details><summary style='font-size:18px;font-weight:600;padding:14px;background:#edf2f6;margin:8px 0;cursor:pointer'>"
                        + E(IssueCategories.Names[index])
                        + " — "
                        + E(ResultLabels.Category(r, index, "Все"))
                        + "; пар: "
                        + visible.Count
                        + "</summary>"
                );
                Table(s, visible);
                s.Append("</details>");
            }
        }

        static void Table(StringBuilder s, List<PresentedCollision> rows)
        {
            s.Append(
                "<table><tr><th>№</th><th>Результат</th><th>Первая система / ID</th><th>Вторая система / ID</th><th>Кто исправляет</th></tr>"
            );
            foreach (var row in rows)
            {
                var i = row.Issue;
                s.Append(
                    "<tr><td>"
                        + i.Number
                        + "</td><td>"
                        + E(row.Result)
                        + (
                            row.HasUnverified
                                ? "<br><small>часть условий этой пары не проверена</small>"
                                : ""
                        )
                        + (
                            String.IsNullOrWhiteSpace(i.Reason)
                                ? ""
                                : "<details><summary>Пояснение</summary>"
                                    + E(i.Reason)
                                    + "</details>"
                        )
                        + "</td><td>"
                        + CompactElement(i.A)
                        + "</td><td>"
                        + CompactElement(i.B)
                        + "</td><td><strong>"
                        + E(String.IsNullOrWhiteSpace(i.Assignee) ? "Не назначен" : i.Assignee)
                        + "</strong>"
                        + (String.IsNullOrWhiteSpace(i.Comment) ? "" : "<br>" + E(i.Comment))
                        + "</td></tr>"
                );
            }
            s.Append("</table>");
        }

        static string CompactElement(ElementInfo e)
        {
            return e == null
                ? "—"
                : "<strong>"
                    + E(String.IsNullOrWhiteSpace(e.System) ? e.Group : e.System)
                    + "</strong><br>ID "
                    + E(e.Id);
        }

        static string Element(ElementInfo e)
        {
            return CompactElement(e);
        }

        static string Point(double[] p)
        {
            return p == null ? "не определены" : String.Join("; ", p.Select(x => x.ToString("F2")));
        }

        public static string Safe(string name)
        {
            foreach (char c in Path.GetInvalidFileNameChars())
                name = name.Replace(c, '_');
            return name;
        }
    }
}
