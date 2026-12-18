using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Forms = System.Windows.Forms;

namespace SectionCheck
{
    internal static class Visualization
    {
        class DisplayState
        {
            public PlanOverlay Overlay;
        }

        static readonly Dictionary<Document, DisplayState> states =
            new Dictionary<Document, DisplayState>();
        public static bool HasDisplay
        {
            get { return states.Count > 0; }
        }

        public static bool Show(
            UIApplication app,
            Issue issue,
            CheckReport report,
            Settings settings
        )
        {
            var uidoc = app.ActiveUIDocument;
            var doc = uidoc.Document;
            var a = Resolve(doc, issue.A);
            var b = Resolve(doc, issue.B);
            var sa = Geometry.Extract(a.Item1, a.Item2);
            var sb = Geometry.Extract(b.Item1, b.Item2);
            if (sa.Count == 0 || sb.Count == 0)
                throw new InvalidOperationException(
                    "Геометрия элементов больше недоступна. Выполните новую проверку."
                );
            var point =
                issue.PointMm == null
                    ? (sa[0].ComputeCentroid() + sb[0].ComputeCentroid()) / 2
                    : new XYZ(
                        issue.PointMm[0] / 304.8,
                        issue.PointMm[1] / 304.8,
                        issue.PointMm[2] / 304.8
                    );
            var levelKey = issue.LevelKey;
            if (String.IsNullOrEmpty(levelKey) && report.SelectedFloors.Count == 1)
                levelKey = report.SelectedFloors[0].Key;
            var view = FindPlanForLevel(uidoc, point, report.Section, settings, levelKey);
            if (view == null)
                return false;
            Clear(doc);
            uidoc.ActiveView = view;
            var references = new List<Reference>();
            foreach (
                var pair in new[] { Tuple.Create(issue.A, a.Item1), Tuple.Create(issue.B, b.Item1) }
            )
            {
                if (pair.Item1.InstancePath == "host")
                    references.Add(new Reference(pair.Item2));
                else
                {
                    var segments = pair.Item1.InstancePath.Split('/');
                    var link = doc.GetElement(segments[1]) as RevitLinkInstance;
                    if (link == null)
                        throw new InvalidOperationException("Экземпляр связи недоступен");
                    references.Add(
                        segments.Length == 2
                            ? new Reference(pair.Item2).CreateLinkReference(link)
                            : new Reference(link)
                    );
                }
            }
            var state = new DisplayState();
            states[doc] = state;
            try
            {
                uidoc.Selection.SetReferences(references);
                var uiview = uidoc.GetOpenUIViews().FirstOrDefault(v => v.ViewId == view.Id);
                if (uiview == null)
                    throw new InvalidOperationException("Не удалось открыть выбранный план этажа.");
                var origin = new XYZ(0, 0, view.GenLevel.ProjectElevation);
                var anchor =
                    point - view.ViewDirection * ((point - origin).DotProduct(view.ViewDirection));
                double size = settings.VisualizationZoomHalfSizeMm / 304.8;
                uiview.ZoomAndCenterRectangle(
                    anchor - view.RightDirection * size - view.UpDirection * size,
                    anchor + view.RightDirection * size + view.UpDirection * size
                );
                uidoc.RefreshActiveView();
                state.Overlay = new PlanOverlay(app, view, sa, sb);
                return true;
            }
            catch
            {
                Clear(doc);
                throw;
            }
        }

        public static void Clear(Document doc)
        {
            DisplayState state;
            if (!states.TryGetValue(doc, out state))
                return;
            if (state.Overlay != null)
                state.Overlay.Dispose();
            states.Remove(doc);
        }

        internal static ViewPlan FindPlan(
            UIDocument uidoc,
            XYZ point,
            string section,
            Settings settings
        )
        {
            return FindPlanForLevel(uidoc, point, section, settings, null);
        }

        internal static ViewPlan FindPlanForLevel(
            UIDocument uidoc,
            XYZ point,
            string section,
            Settings settings,
            string levelKey
        )
        {
            var doc = uidoc.Document;
            var open = new HashSet<int>(uidoc.GetOpenUIViews().Select(v => v.ViewId.IntegerValue));
            var plans = new FilteredElementCollector(doc)
                .OfClass(typeof(ViewPlan))
                .Cast<ViewPlan>()
                .Where(v =>
                    !v.IsTemplate
                    && v.GenLevel != null
                    && (v.ViewType == ViewType.FloorPlan || v.ViewType == ViewType.EngineeringPlan)
                )
                .ToList();
            var level = String.IsNullOrEmpty(levelKey) ? null : doc.GetElement(levelKey) as Level;
            if (!String.IsNullOrEmpty(levelKey) && level == null)
                throw new InvalidOperationException(
                    "Уровень коллизии больше недоступен. Выполните новую проверку."
                );
            if (level != null)
                plans = plans.Where(v => v.GenLevel.UniqueId == levelKey).ToList();
            var choices = plans
                .Select(v => new PlanChoice
                {
                    Key = v.UniqueId,
                    Name = v.Name,
                    IsBasement =
                        level != null
                        || Regex.IsMatch(
                            v.Name + " " + v.GenLevel.Name,
                            settings.BasementPlanPattern,
                            RegexOptions.IgnoreCase
                        ),
                    CanShowPoint = InsideCrop(v, point),
                    IsOpen = open.Contains(v.Id.IntegerValue),
                    IsActive = v.Id == doc.ActiveView.Id,
                    IsSummary = PlanSelection.IsSummaryView(
                        v.Name,
                        ProjectSection(v),
                        settings.BasementSummaryPlanPattern
                    ),
                    IsWholeFloorSummary = PlanSelection.IsWholeFloorName(v.Name, v.GenLevel.Name),
                    MatchesSection = Regex.IsMatch(
                        v.Name,
                        @"секци[яи]\s*№?\s*" + Regex.Escape(section) + @"(?!\d)",
                        RegexOptions.IgnoreCase
                    ),
                })
                .ToList();
            string preference =
                    Identity.Model(doc) + "|" + (level == null ? "basement" : level.UniqueId),
                preferred;
            settings.SummaryPlans.TryGetValue(preference, out preferred);
            bool basement =
                level == null
                || Regex.IsMatch(level.Name, settings.BasementPlanPattern, RegexOptions.IgnoreCase);
            var candidates = PlanSelection.ForNavigation(
                choices,
                preferred,
                basement ? settings.BasementSummaryPlanName : null
            );
            PlanChoice target;
            if (candidates.Count == 1)
                target = candidates[0];
            else if (candidates.Count > 1)
                target = Choose(candidates, "Выберите сводный план этажа");
            else
            {
                var available = choices
                    .Where(c => c.IsBasement && c.CanShowPoint)
                    .OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
                    .ToList();
                if (available.Count == 0)
                    throw new InvalidOperationException(
                        "Не найден план нужного этажа, содержащий выбранную пару. Проверьте наличие сводного плана и его область обрезки."
                    );
                target = Choose(available, "Укажите сводный план этажа — выбор будет сохранён");
            }
            if (target == null)
                return null;
            settings.SummaryPlans[preference] = target.Key;
            return plans.First(v => v.UniqueId == target.Key);
        }

        static string ProjectSection(ViewPlan view)
        {
            var parameter = view.LookupParameter("ADSK_Штамп Раздел проекта");
            return parameter != null && parameter.StorageType == StorageType.String
                ? parameter.AsString()
                : null;
        }

        static PlanChoice Choose(List<PlanChoice> candidates, string title)
        {
            using (
                var form = new Forms.Form
                {
                    Text = title,
                    Width = 700,
                    Height = 155,
                    StartPosition = Forms.FormStartPosition.CenterScreen,
                    FormBorderStyle = Forms.FormBorderStyle.FixedDialog,
                }
            )
            {
                var list = new Forms.ComboBox
                {
                    Dock = Forms.DockStyle.Top,
                    DropDownStyle = Forms.ComboBoxStyle.DropDownList,
                };
                list.Items.AddRange(candidates.Select(c => (object)c.Name).ToArray());
                list.SelectedIndex = -1;
                var button = new Forms.Button
                {
                    Text = "Открыть сводный план",
                    Enabled = false,
                    Dock = Forms.DockStyle.Bottom,
                    DialogResult = Forms.DialogResult.OK,
                };
                list.SelectedIndexChanged += (s, e) => button.Enabled = list.SelectedIndex >= 0;
                form.Controls.Add(list);
                form.Controls.Add(button);
                form.AcceptButton = button;
                return form.ShowDialog() == Forms.DialogResult.OK
                    ? candidates[list.SelectedIndex]
                    : null;
            }
        }

        static bool InsideCrop(ViewPlan view, XYZ point)
        {
            if (!view.CropBoxActive)
                return true;
            var box = view.CropBox;
            var p = box.Transform.Inverse.OfPoint(point);
            if (p.X < box.Min.X || p.X > box.Max.X || p.Y < box.Min.Y || p.Y > box.Max.Y)
                return false;
            try
            {
                using (var manager = view.GetCropRegionShapeManager())
                {
                    var loops = manager.GetCropShape();
                    if (loops.Count > 0)
                        return loops.Count(loop => InsideLoop(loop, view, point)) % 2 == 1;
                }
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException(
                    "Не удалось проверить область обрезки плана «" + view.Name + "».",
                    ex
                );
            }
            return true;
        }

        static bool InsideLoop(CurveLoop loop, View view, XYZ point)
        {
            var points = loop.SelectMany(c => c.Tessellate()).ToList();
            double x = point.DotProduct(view.RightDirection),
                y = point.DotProduct(view.UpDirection);
            bool inside = false;
            for (int i = 0, j = points.Count - 1; i < points.Count; j = i++)
            {
                double xi = points[i].DotProduct(view.RightDirection),
                    yi = points[i].DotProduct(view.UpDirection),
                    xj = points[j].DotProduct(view.RightDirection),
                    yj = points[j].DotProduct(view.UpDirection);
                if ((yi > y) != (yj > y) && x < (xj - xi) * (y - yi) / (yj - yi) + xi)
                    inside = !inside;
            }
            return inside;
        }

        static Tuple<Element, Transform> Resolve(Document host, ElementInfo info)
        {
            var doc = host;
            var transform = Transform.Identity;
            foreach (var segment in info.InstancePath.Split('/').Skip(1))
            {
                var link = doc.GetElement(segment) as RevitLinkInstance;
                if (link == null || link.GetLinkDocument() == null)
                    throw new InvalidOperationException("Связь недоступна");
                transform = transform.Multiply(link.GetTotalTransform());
                doc = link.GetLinkDocument();
            }
            var e = doc.GetElement(info.UniqueId);
            if (e == null)
                throw new InvalidOperationException("Элемент удалён или заменён");
            return Tuple.Create(e, transform);
        }

        public static void ClearAll()
        {
            foreach (var doc in states.Keys.ToList())
                Clear(doc);
        }
    }
}
