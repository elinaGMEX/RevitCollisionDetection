using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using Autodesk.Revit.UI;
using TextBox = System.Windows.Forms.TextBox;
using ComboBox = System.Windows.Forms.ComboBox;
namespace SectionCheck {
internal partial class CheckForm : Form {
 readonly UIApplication app;readonly CheckController controller; readonly ComboBox section=new ComboBox{Width=95,DropDownStyle=ComboBoxStyle.DropDown,AutoCompleteMode=AutoCompleteMode.SuggestAppend,AutoCompleteSource=AutoCompleteSource.ListItems,MaxDropDownItems=20};
 const string AllSections="Все секции";readonly List<string> addedSections=new List<string>();readonly AdditionalSelectionRows sectionTags=new AdditionalSelectionRows(),floorTags=new AdditionalSelectionRows();
 readonly TabControl specialistTabs=new TabControl{Dock=DockStyle.Fill};
 readonly Label status=new Label{AutoSize=true,Text="Укажите строительную секцию. Проверка не изменяет инженерные сети."};
 readonly DataGridView grid=new DataGridView{Dock=DockStyle.Fill,ReadOnly=true,AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.Fill,SelectionMode=DataGridViewSelectionMode.FullRowSelect,MultiSelect=false,AllowUserToAddRows=false,AutoGenerateColumns=true};
 readonly List<Button> buttons=new List<Button>(); CheckReport report; string reportPath;bool running;
 readonly FlowLayoutPanel categories=new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,WrapContents=false,AutoScroll=true,Padding=new Padding(8)};
 readonly FlowLayoutPanel missingSystems=new FlowLayoutPanel{Dock=DockStyle.Top,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,FlowDirection=FlowDirection.TopDown,WrapContents=false,Padding=new Padding(10,5,10,5),BackColor=System.Drawing.Color.FromArgb(255,244,244),Visible=false};
 readonly List<ViewRow> allRows=new List<ViewRow>();readonly List<Button> categoryButtons=new List<Button>();int expanded=-1;
 readonly string config;
 List<FloorChoice> availableFloors=new List<FloorChoice>(),selectedFloors=new List<FloorChoice>();readonly ComboBox floorList=new ComboBox{Width=235,DropDownStyle=ComboBoxStyle.DropDownList,MaxDropDownItems=20};
 readonly string folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),"SectionCheck","Reports");
 public bool AllowClose;
 public CheckForm(UIApplication application,CheckController owner,string configPath) {app=application;controller=owner;config=configPath??Path.Combine(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location),"settings.json");InitializeUx();}
 string SelectedSpecialist{get{return specialistTabs.SelectedTab==null?"Все":specialistTabs.SelectedTab.Text;}}
 IEnumerable<ViewRow> VisibleRows(){return allRows.Where(r=>Specialists.Includes(r.Issue,SelectedSpecialist)&&Matches(r));}

 void EditSources(object sender,EventArgs e){controller.Submit(ui=>{var settings=Settings.Load(config);if(ConfirmSources(ui,settings))SetMessage("Состав доступных моделей подтверждён. Отсутствующие разделы будут показаны красным как непроверенные.");});}
 void EditOptions(object sender,EventArgs e){var settings=Settings.Load(config);using(var form=new CheckOptionsForm(settings))if(form.ShowDialog(this)==DialogResult.OK){settings.CheckInsulation=form.Insulation;settings.MinimumClearanceMm=form.Clearance;StateStore.SaveSettings(config,settings);RefreshReadiness();SetMessage("Настройки типов и зазоров сохранены. Выполните новую проверку.");}}
 void EditZones(object sender,EventArgs e){controller.Submit(ui=>{var settings=Settings.Load(config);using(var form=new ZoneSelectionForm(ui.ActiveUIDocument.Document,settings))if(form.ShowDialog(this)==DialogResult.OK){settings.ZoneFamilies=form.Value;StateStore.SaveSettings(config,settings);RefreshReadiness();SetMessage("Назначено типов семейств путей эвакуации: "+form.Value.Count+". Выполните новую проверку.");}});}
 void RefreshSections(){var current=section.Text;var values=SectionCatalog.CollectForStartup(app.ActiveUIDocument.Document,Settings.Load(config));section.BeginUpdate();try{section.Items.Clear();section.Items.AddRange(values.Cast<object>().ToArray());section.Items.Add(AllSections);section.Text=current;}finally{section.EndUpdate();}}
 void AddSection(object sender,EventArgs e){if(section.Text.Trim()==AllSections){section.Text="";}sectionTags.AddRow(null);}
 void RenderSectionTags(){sectionTags.Configure(section.Items.Cast<object>().Where(v=>v.ToString()!=AllSections).ToArray(),true,section.Width);sectionTags.SetValues(addedSections.Cast<object>());}
 List<string> RequestedSections(){return SectionSelection.Resolve(section.Text,sectionTags.Values.Select(v=>v.ToString()),section.Items.Cast<string>().Where(v=>v!=AllSections));}
 void AddFloor(object sender,EventArgs e){if((floorList.SelectedItem as FloorChoice)!=null&&((FloorChoice)floorList.SelectedItem).Key=="*")floorList.SelectedIndex=-1;floorTags.AddRow(null);}
 void UpdateFloorSelection(){var current=floorList.SelectedItem as FloorChoice;selectedFloors=current!=null&&current.Key=="*"?availableFloors.ToList():floorTags.Values.OfType<FloorChoice>().Concat(current==null?new FloorChoice[0]:new[]{current}).GroupBy(f=>f.Key).Select(g=>g.First()).ToList();if(report!=null)SetMessage("Область изменена. Для актуальных результатов запустите проверку.");}
 Button Add(Control p,string name,EventHandler handler){var b=new Button{Text=name,AutoSize=true};b.Click+=(sender,args)=>{RuntimeEntry.BeginUi();try{handler(sender,args);}catch(Exception ex){SetMessage("Команда не выполнена: "+ex.Message);MessageBox.Show(this,ex.Message,"Координация инженерных сетей");}finally{RuntimeEntry.EndUi();}};p.Controls.Add(b);buttons.Add(b);return b;}
 void Run(object sender,EventArgs e) {
  bool allSections=section.Text.Trim()==AllSections;var requested=RequestedSections();if(requested.Count==0&&!allSections){MessageBox.Show(this,"Выберите хотя бы одну секцию.");return;}
  if(selectedFloors.Count==0){MessageBox.Show(this,"Выберите хотя бы один этаж.");return;}
  var keys=selectedFloors.Select(f=>f.Key).ToList();bool all=(floorList.SelectedItem as FloorChoice)!=null&&((FloorChoice)floorList.SelectedItem).Key=="*";SetMessage("Подготовка подтверждения состава моделей…");controller.Submit(ui=>{var settings=Settings.Load(config);if(!ConfirmSources(ui,settings))return;if(allSections){SetMessage("Собираются все секции по параметрам моделей…");requested=SectionCatalog.Collect(ui.ActiveUIDocument.Document,settings).ToList();if(requested.Count==0){SetMessage("Не найдены секции для проверки.");return;}}RunInRevit(requested,keys,all);});
 }
 void RunInRevit(List<string> requestedSections,List<string> selectedKeys,bool all) {
  foreach(var b in buttons)b.Enabled=false;running=true;UseWaitCursor=true;status.Text="Проверка геометрии…";Refresh();
  var progress=new Form{Text="Координация инженерных сетей",Width=420,Height=140,StartPosition=FormStartPosition.Manual,ControlBox=false,FormBorderStyle=FormBorderStyle.FixedDialog};
  var elapsed=System.Diagnostics.Stopwatch.StartNew();var progressText=new Label{Text="Подготовка геометрии. Модель не изменяется.",Dock=DockStyle.Fill,Padding=new Padding(10)};var progressBar=new ProgressBar{Style=ProgressBarStyle.Marquee,Dock=DockStyle.Top,Height=8};progress.Controls.Add(progressBar);var cancel=new Button{Text="Отменить проверку",Dock=DockStyle.Bottom,Height=32};bool cancelled=false;cancel.Click+=(s,args)=>{cancelled=true;cancel.Enabled=false;progressText.Text="Отмена принята. Завершаем текущую геометрическую операцию…";};
  progress.Controls.Add(progressText);progress.Controls.Add(cancel);var screen=Screen.FromControl(this).WorkingArea;progress.Location=new System.Drawing.Point(screen.Left+(screen.Width-progress.Width)/2,screen.Top+(screen.Height-progress.Height)/2);progress.Show(this);progress.Refresh();
  try {
   var settings=Settings.Load(config);var document=app.ActiveUIDocument.Document;
   settings.SelectedLevelKeys=selectedKeys;
   settings.CheckAllFloors=all;
   var results=new List<CheckReport>();foreach(var requestedSection in requestedSections){if(cancelled)break;status.Text="Проверка секции "+requestedSection+" ("+(results.Count+1)+" из "+requestedSections.Count+")…";Refresh();
   string latest=Path.Combine(folder,"latest-bodies-"+Reporting.Safe(Identity.Model(document))+"-"+Reporting.Safe(requestedSection)+"-"+Floors.SelectionKey(Floors.Selected(document,settings))+".json");
   CheckReport previous=null;
   if(File.Exists(latest))try{previous=Json.Read<CheckReport>(File.ReadAllText(latest));}catch(Exception ex){SetMessage("Предыдущий отчёт повреждён; история исправлений недоступна: "+ex.Message);MessageBox.Show(this,"Не удалось прочитать историю. Новая геометрия будет проверена, но исчезновение прежних коллизий не подтвердит исправление.\n"+ex.Message,"История проверки");}
   var uiPump=System.Diagnostics.Stopwatch.StartNew();var result=Engine.Run(document,requestedSection,settings,previous,()=>{if(uiPump.ElapsedMilliseconds>=100){if(!cancelled)progressText.Text="Проверка секции "+requestedSection+" · "+(results.Count+1)+" из "+requestedSections.Count+" · прошло "+elapsed.Elapsed.ToString(@"mm\:ss")+". Модель не изменяется.";System.Windows.Forms.Application.DoEvents();uiPump.Restart();}return cancelled;});
   Reporting.Save(result,folder);if(!result.Cancelled&&result.ScopeConfirmed)StateStore.Write(latest,Json.Write(result));results.Add(result);if(result.Cancelled)break;}
   if(results.Count==0){SetMessage("Проверка отменена до начала проверки секций.");return;}
   var previousDisplayed=report;report=BatchReports.Combine(results,requestedSections);comparisonText=UxResults.Comparison(previousDisplayed,report);reportPath=Reporting.Save(report,folder);
   progress.Close();progress.Dispose();LoadReport(report,reportPath);
  }catch(Exception ex){report=null;reportPath=null;allRows.Clear();grid.DataSource=null;expanded=-1;BuildCategories();UpdateMissingSystems(new CheckReport());SetMessage("Проверка не выполнена: "+ex.Message+". Предыдущий отчёт не является результатом этого запуска.");}
  finally{if(!progress.IsDisposed){progress.Close();progress.Dispose();}running=false;}
 }
 public void LoadReport(CheckReport value,string path){report=value;reportPath=path;addedSections.Clear();if(report.SelectedSections.Count>1){var available=section.Items.Cast<string>().Where(v=>v!=AllSections).ToList();if(available.Count==report.SelectedSections.Count&&available.All(report.SelectedSections.Contains))section.Text=AllSections;else{section.Text=report.SelectedSections[0];addedSections.AddRange(report.SelectedSections.Skip(1));}}else section.Text=report.Section;RenderSectionTags();floorTags.SetValues(new object[0]);floorList.SelectedItem=report.SelectedFloors.Count==0?null:availableFloors.FirstOrDefault(f=>f.Key==report.SelectedFloors[0].Key);floorTags.SetValues(report.SelectedFloors.Skip(1).Select(f=>availableFloors.FirstOrDefault(a=>a.Key==f.Key)).Where(f=>f!=null).Cast<object>());UpdateFloorSelection();RebuildDisplayedRows(Settings.Load(config));expanded=-1;grid.Visible=false;UpdateMissingSystems(report);RefreshReadiness();ApplyFilters();SetMessage(report.Status+". Завершено: "+report.FinishedUtc+" UTC. Причины — «Управление → Полнота проверки».");}
 void UpdateMissingSystems(CheckReport current){ShowMissingSourceWarnings(current);comparisonSummary.Text=(current==null||String.IsNullOrEmpty(current.Status)?"":current.Status+" · причин неполноты: "+current.Limitations.Count+". ")+comparisonText;comparisonSummary.ForeColor=current!=null&&current.Status=="Проверка неполная"?System.Drawing.Color.DarkRed:System.Drawing.Color.FromArgb(45,55,65);}
 internal static string[] MissingSystemMessages(CheckReport current){return MissingLinks.Messages(current);}
 void BuildCategories(){foreach(var button in categoryButtons)button.Dispose();categoryButtons.Clear();categories.Controls.Clear();foreach(int index in CollisionPresentation.Categories(SelectedSpecialist)){int selected=index;var header=new CategoryHeaderButton{Text=CategoryTitle(index,false),Tag=index,Width=Math.Max(200,categories.ClientSize.Width-28),Height=42,TextAlign=System.Drawing.ContentAlignment.MiddleLeft,Font=new System.Drawing.Font(Font,System.Drawing.FontStyle.Regular)};header.Click+=(s,e)=>ToggleCategory(selected);categoryButtons.Add(header);categories.Controls.Add(header);}}
 string CategoryTitle(int index,bool open){var rows=VisibleRows().Where(r=>IssueCategories.Index(r.Issue)==index).ToList();return (open?"▼ ":"▶ ")+CollisionPresentation.CategoryName(index,SelectedSpecialist)+(report==null?" — проверка ещё не запускалась":" · коллизий "+rows.Count(r=>r.Результат_проверки=="Коллизия")+" · не проверено "+rows.Count(r=>r.HasUnverified)+" · устранено "+rows.Count(r=>r.Результат_проверки=="Устранено проверкой"));}
 public void ToggleCategory(int index){if(index<0||index>=IssueCategories.Names.Length)return;bool close=expanded==index;expanded=close?-1:index;grid.Visible=false;categories.Controls.Remove(grid);foreach(var button in categoryButtons)button.Text=CategoryTitle((int)button.Tag,(int)button.Tag==expanded);if(close){UpdateSelection();return;}var header=categoryButtons.FirstOrDefault(b=>(int)b.Tag==index);if(header==null)return;grid.DataSource=VisibleRows().Where(r=>IssueCategories.Index(r.Issue)==index).ToList();grid.Width=header.Width;categories.Controls.Add(grid);categories.Controls.SetChildIndex(grid,categories.Controls.GetChildIndex(header)+1);grid.Height=Math.Max(130,categories.ClientSize.Height-80);grid.Visible=true;UpdateSelection();}
 public void SetBusy(bool busy){grid.Enabled=!busy;specialistTabs.Enabled=!busy;foreach(var b in buttons)b.Enabled=!busy;section.Enabled=!busy;sectionTags.Enabled=!busy;floorList.Enabled=!busy;floorTags.Enabled=!busy;UseWaitCursor=busy;search.Enabled=!busy;resultFilter.Enabled=!busy;ownerFilter.Enabled=!busy;minimumDiameter.Enabled=!busy;exportScope.Enabled=!busy;managementStrip.Enabled=!busy;foreach(var item in managementItems)item.Enabled=!busy;if(!busy)UpdateSelection();undoExclusion.Enabled=!busy&&lastExclusions.Count>0;}
 public void SetMessage(string text){status.ForeColor=System.Drawing.Color.FromArgb(45,55,65);status.Text=text;}
 void ShowCoverage(object sender,EventArgs e){if(report==null){SetMessage("Сначала выполните проверку.");return;}using(var form=new CoverageForm(report))form.ShowDialog(this);}
 void OpenReport(object sender,EventArgs e){if(report==null)return;var export=ExportReport();string file=Reporting.Save(export,folder);Process.Start(new ProcessStartInfo(file){UseShellExecute=true});SetMessage("HTML-отчёт: "+exportScope.Text+". "+file);}
 void SavePdf(object sender,EventArgs e){if(report==null)return;var export=ExportReport();using(var dialog=new SaveFileDialog{Title="PDF: "+exportScope.Text,Filter="PDF (*.pdf)|*.pdf",DefaultExt="pdf",AddExtension=true,FileName="Проверка_секции_"+Reporting.Safe(report.Section)+".pdf",OverwritePrompt=true})if(dialog.ShowDialog(this)==DialogResult.OK)try{UseWaitCursor=true;PdfReport.Save(export,dialog.FileName);SetMessage("PDF сохранён ("+exportScope.Text+"): "+dialog.FileName);}catch(Exception ex){MessageBox.Show(this,"Не удалось сохранить PDF: "+ex.Message);}finally{UseWaitCursor=false;}}
 void EditConfig(object sender,EventArgs e){using(var form=new BasicSettingsForm(Settings.Load(config)))if(form.ShowDialog(this)==DialogResult.OK){StateStore.SaveSettings(config,form.Value);RefreshReadiness();SetMessage("Настройки сохранены. Запустите новую проверку.");}}
 void EditScope(object sender,EventArgs e) {
  if(report!=null&&report.SectionReports.Count>0){MessageBox.Show(this,String.Join(Environment.NewLine,report.SectionReports.Select(r=>"Секция "+r.Section+": "+r.ScopeSource)),"Границы выбранных секций");return;}
  if(report!=null&&Settings.Load(config).UseGridSectionBounds){MessageBox.Show(this,report.ScopeSource=="Отдельные объёмы выбранных этажей"?"Границы всех этажей определяются по секционным осям. Названия граничных осей указаны в отчёте для каждого этажа.":report.ScopeSource??"Контур по осям ещё не определён. Выполните проверку.","Границы секции по осям");return;}
  if(report!=null&&report.SelectedFloors.Count!=1){MessageBox.Show(this,"Для подтверждения границ выберите один этаж и выполните проверку. Контуры сохраняются отдельно для каждого этажа.");return;}
  if(report==null||report.ScopeMinMm==null){MessageBox.Show(this,"Сначала выполните предварительную проверку. Если границы не найдены, задайте полигон в настройках.");return;}
  var settings=Settings.Load(config);var floor=report.SelectedFloors.FirstOrDefault();var existing=settings.Scopes.FirstOrDefault(x=>x.Model==report.Model&&x.Section==report.Section&&(floor==null||x.LevelKey==floor.Key||String.IsNullOrEmpty(x.LevelKey)&&floor.IsBasement));
  using(var form=new ScopeForm(report,existing))if(form.ShowDialog(this)==DialogResult.OK) {
   form.Value.LevelKey=floor==null?null:floor.Key;settings.Scopes.RemoveAll(x=>x.Model==report.Model&&x.Section==report.Section&&(x.LevelKey==form.Value.LevelKey||floor!=null&&floor.IsBasement&&String.IsNullOrEmpty(x.LevelKey)));settings.Scopes.Add(form.Value);StateStore.SaveSettings(config,settings);Run(sender,e);
  }
 }
 Issue Selected(){var row=!grid.Visible||grid.CurrentRow==null?null:grid.CurrentRow.DataBoundItem as ViewRow;return row==null?null:row.Issue;}
 void ShowIssue(object sender,EventArgs e) {
  var issue=Selected();if(issue==null||issue.A==null||issue.B==null){MessageBox.Show(this,"Выберите строку с двумя элементами.");return;}
  try{var settings=Settings.Load(config);var current=report;controller.Submit(ui=>ShowInRevit(ui,issue,current,settings));}catch(Exception ex){SetMessage(ex.Message);}
 }
 public void ShowInRevit(UIApplication ui,Issue issue,CheckReport current,Settings settings){var sectionReport=current.SectionReports.FirstOrDefault(r=>issue.Sections!=null&&issue.Sections.Contains(r.Section))??current;var previousPlans=CanonicalJson.Write(settings.SummaryPlans);if(!Visualization.Show(ui,issue,sectionReport,settings)){SetMessage("Показ отменён: план не выбран.");return;}if(previousPlans!=CanonicalJson.Write(settings.SummaryPlans))StateStore.SaveSettings(config,settings);SetMessage("Показана пара: "+issue.A.Group+" — ID "+issue.A.Id+" / "+issue.B.Group+" — ID "+issue.B.Id+". Список коллизий остаётся открыт. "+current.Status);}
 void Exclude(object sender,EventArgs e){var issue=Selected();if(issue==null||issue.A==null||issue.B==null||report==null)return;controller.Submit(ui=>{var settings=controller.ProjectSettings(config);using(var confirm=new ExclusionReasonForm(issue,UxExclusions.Reasons(settings))){if(confirm.ShowDialog(this)!=DialogResult.OK)return;var added=UxExclusions.Add(settings,report,issue,confirm.Reason);controller.SaveProjectExclusions(settings);lastExclusions=added;undoExclusion.Enabled=lastExclusions.Count>0;RefreshDisplayedExclusions(settings);SetMessage("Пара исключена без пересчёта. Исключение и причина записаны в модель. Сохраните / синхронизируйте проект для передачи коллегам.");}});}
 class ViewRow {
  public int Номер{get{return Issue.Number;}}public Issue Issue{get;set;}public bool HasUnverified{get;set;}
  public string Результат_проверки{get;set;}public string Кто_исправляет{get;set;}public string Комментарий{get;set;}public string Секции{get;set;}public string Этажи{get;set;}public string Группа{get;set;}public string Тип{get;set;}public string Первый_элемент{get;set;}public string Второй_элемент{get;set;}public string Примечание{get;set;}
  public ViewRow(Issue i,string state){Issue=i;Результат_проверки=state;Кто_исправляет=i.Assignee;Комментарий=i.Comment;Секции=String.Join(", ",i.Sections??new string[0]);Этажи=String.Join(", ",i.Floors??new string[0]);Группа=i.Group;Тип=i.Kind;Первый_элемент=i.A==null?"—":"ID "+i.A.Id;Второй_элемент=i.B==null?"—":"ID "+i.B.Id;Примечание=i.Reason;}
  public static string Describe(ElementInfo e){if(e==null)return "—";return e.Group+" — ID "+e.Id+Environment.NewLine+e.Name+Environment.NewLine+"Система: "+(String.IsNullOrWhiteSpace(e.System)?"не назначена":e.System)+Environment.NewLine+"Файл: "+Path.GetFileName(e.File);}
 }
}
}
