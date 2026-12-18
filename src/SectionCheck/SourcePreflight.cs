using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using Autodesk.Revit.UI;

namespace SectionCheck
{
    internal partial class CheckForm
    {
        string confirmedSourceSignature;

        void ShowMissingSourceWarnings(CheckReport current)
        {
            SourceWarningBanner.Render(missingSystems, current, ClientSize.Width);
        }

        bool ConfirmSources(UIApplication ui, Settings settings)
        {
            confirmedSourceSignature = null;
            RefreshReadiness();
            var snapshot = SourceCatalog.Collect(ui.ActiveUIDocument.Document, settings);
            using (var form = new SourceSelectionForm(snapshot, settings))
            {
                if (form.ShowDialog(this) != DialogResult.OK)
                {
                    SetMessage(
                        "Проверка не запущена: состав ЭОМ, ОВ1, ОВ2, ВК, АР, РБФ не подтверждён. Прежние результаты не обновлялись."
                    );
                    return false;
                }
                var current = SourceCatalog.Collect(ui.ActiveUIDocument.Document, settings);
                if (!RequiredSources.ConfirmationValid(current, form.Choices, snapshot.Signature))
                {
                    SetMessage(
                        "Состав или доступность моделей изменились. Повторно подтвердите состав; проверка не запущена."
                    );
                    return false;
                }
                settings.ModelComparisons = form.ModelPairs;
                settings.SelectedSystemComparisons = form.SystemComparisons;
                settings.ExpectedLinks = RequiredSources.Files(current, form.Choices);
                settings.SourceRoleFiles = RequiredSources.RoleFiles(current, form.Choices);
                settings.RequireSourceManifest = true;
                StateStore.SaveSettings(config, settings);
                confirmedSourceSignature = current.Signature;
                RefreshReadiness();
                return true;
            }
        }
    }

    internal static class SourceWarningBanner
    {
        public static void Render(FlowLayoutPanel panel, CheckReport report, int width)
        {
            foreach (Control child in panel.Controls.Cast<Control>().ToArray())
                child.Dispose();
            panel.Controls.Clear();
            var messages = report == null ? new string[0] : MissingLinks.Messages(report);
            foreach (var message in messages)
                panel.Controls.Add(
                    new Label
                    {
                        AutoSize = true,
                        ForeColor = Color.DarkRed,
                        Text = message,
                        MaximumSize = new Size(System.Math.Max(250, width - 80), 0),
                    }
                );
            panel.AutoScroll = true;
            panel.MaximumSize = new Size(System.Math.Max(250, width - 80), 120);
            panel.Visible = messages.Length > 0;
        }
    }
}
