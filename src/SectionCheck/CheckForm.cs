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
internal class CheckForm : Form {
 readonly UIApplication app;readonly CheckController controller; readonly ComboBox section=new ComboBox{Width=95,DropDownStyle=ComboBoxStyle.DropDown,AutoCompleteMode=AutoCompleteMode.SuggestAppend,AutoCompleteSource=AutoCompleteSource.ListItems,MaxDropDownItems=20};
 const string AllSections="Все секции";readonly List<string> addedSections=new List<string>();readonly FlowLayoutPanel sectionTags=new FlowLayoutPanel{AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,WrapContents=true,MaximumSize=new System.Drawing.Size(260,0)};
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
 public CheckForm(UIApplication application,CheckController owner,string configPath) {
  app=application;controller=owner;config=configPath??Path.Combine(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location),"settings.json");Text="Проверка пересечений в секции — Revit 2023";var area=Screen.FromHandle(application.MainWindowHandle).WorkingArea;Width=Math.Min(1100,Math.Max(700,area.Width/2));Height=Math.Min(800,area.Height-60);MinimumSize=new System.Drawing.Size(700,430);StartPosition=FormStartPosition.Manual;Location=new System.Drawing.Point(area.Right-Width-12,area.Top+30);
  var top=new FlowLayoutPanel{Dock=DockStyle.Top,AutoSize=true,Padding=new Padding(8)};
  var selectors=new TableLayoutPanel{AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,ColumnCount=2,RowCount=3,Margin=new Padding(0,0,8,0)};
  selectors.Controls.Add(new Label{Text="Секция №",AutoSize=true,Margin=new Padding(0,6,6,0)},0,0);var sectionPicker=new FlowLayoutPanel{AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,WrapContents=false,Margin=new Padding(0)};sectionPicker.Controls.Add(section);var plus=Add(sectionPicker,"+",AddSection);plus.AutoSizeMode=AutoSizeMode.GrowAndShrink;plus.MinimumSize=new System.Drawing.Size(26,23);selectors.Controls.Add(sectionPicker,1,0);selectors.Controls.Add(sectionTags,1,1);
  selectors.Controls.Add(new Label{Text="Этаж",AutoSize=true,Margin=new Padding(0,6,6,0)},0,2);selectors.Controls.Add(floorList,1,2);top.Controls.Add(selectors);
  floorList.SelectedIndexChanged+=(s,e)=>{var floor=floorList.SelectedItem as FloorChoice;selectedFloors=floor==null?new List<FloorChoice>():floor.Key=="*"?availableFloors.ToList():new List<FloorChoice>{floor};if(report!=null&&floor!=null)SetMessage("Выбрано: "+floor.Name+". Нажмите «Проверить / перепроверить» для новой проверки.");};
  var mainActions=new FlowLayoutPanel{AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,WrapContents=false,Margin=new Padding(0)};top.Controls.Add(mainActions);Add(mainActions,"Проверить / перепроверить",Run);Add(mainActions,"Показать на плане",ShowIssue);
  Add(top,"Отчёт",OpenReport);Add(top,"Сохранить PDF",SavePdf);Add(top,"Полнота проверки",ShowCoverage);Add(top,"Границы секции",EditScope);Add(top,"Исключить пару",Exclude);Add(top,"Настройки",EditConfig);
  var bottom=new FlowLayoutPanel{Dock=DockStyle.Bottom,AutoSize=true,Padding=new Padding(8)};bottom.Controls.Add(status);
  grid.Dock=DockStyle.None;grid.Height=400;grid.Visible=false;Controls.Add(categories);Controls.Add(missingSystems);Controls.Add(top);Controls.Add(bottom);
  grid.BindingContext=new BindingContext();grid.AutoGenerateColumns=false;foreach(var name in new[]{"Статус","Секции","Этажи","Группа","Тип","Первый_элемент","Второй_элемент","Примечание"})grid.Columns.Add(new DataGridViewTextBoxColumn{Name=name,HeaderText=name,DataPropertyName=name});
  categories.SizeChanged+=(s,e)=>{foreach(Control control in categories.Controls)control.Width=Math.Max(400,categories.ClientSize.Width-30);};
  missingSystems.SizeChanged+=(s,e)=>{foreach(Control control in missingSystems.Controls)control.MaximumSize=new System.Drawing.Size(Math.Max(350,ClientSize.Width-30),0);};
  grid.DefaultCellStyle.WrapMode=DataGridViewTriState.True;grid.AutoSizeRowsMode=DataGridViewAutoSizeRowsMode.DisplayedCells;
  grid.CellToolTipTextNeeded+=(s,e)=>{if(e.RowIndex>=0&&e.ColumnIndex>=0){e.ToolTipText=Convert.ToString(grid.Rows[e.RowIndex].Cells[e.ColumnIndex].Value);var row=grid.Rows[e.RowIndex].DataBoundItem as ViewRow;if(row!=null&&grid.Columns[e.ColumnIndex].Name=="Примечание"&&!String.IsNullOrWhiteSpace(row.Issue.TechnicalReason))e.ToolTipText+=Environment.NewLine+row.Issue.TechnicalReason;}};
  FormClosing+=(s,e)=>{if(!AllowClose&&(running||controller.IsBusy)){e.Cancel=true;SetMessage("Дождитесь завершения команды или отмените текущую проверку.");}};
  FormClosed+=(s,e)=>controller.Dispose();
  RefreshSections();var initialSettings=Settings.Load(config);availableFloors=Floors.Collect(app.ActiveUIDocument.Document,initialSettings);floorList.Items.AddRange(availableFloors.Cast<object>().ToArray());floorList.Items.Add(new FloorChoice{Key="*",Name="Все этажи"});var basement=availableFloors.Where(f=>f.IsBasement).ToList();if(basement.Count==1)floorList.SelectedItem=basement[0];BuildCategories();
 }
 void RefreshSections(){var current=section.Text;var values=SectionCatalog.Collect(app.ActiveUIDocument.Document,Settings.Load(config));section.BeginUpdate();try{section.Items.Clear();section.Items.AddRange(values.Cast<object>().ToArray());section.Items.Add(AllSections);section.Text=current;}finally{section.EndUpdate();}}
 void AddSection(object sender,EventArgs e){var value=section.Text.Trim();if(value==AllSections){addedSections.Clear();RenderSectionTags();return;}else if(value.Length>0&&!addedSections.Contains(value))addedSections.Add(value);section.Text="";RenderSectionTags();}
 void RenderSectionTags(){foreach(Control child in sectionTags.Controls.Cast<Control>().ToArray())child.Dispose();sectionTags.Controls.Clear();foreach(var value in addedSections){var selected=value;var chip=new Button{Text="Секция "+value+" ×",AutoSize=true};chip.Click+=(s,e)=>{addedSections.Remove(selected);RenderSectionTags();};sectionTags.Controls.Add(chip);}}
 List<string> RequestedSections(){return SectionSelection.Resolve(section.Text,addedSections,section.Items.Cast<string>().Where(v=>v!=AllSections));}
 Button Add(FlowLayoutPanel p,string name,EventHandler handler){var b=new Button{Text=name,AutoSize=true};b.Click+=handler;p.Controls.Add(b);buttons.Add(b);return b;}
 void Run(object sender,EventArgs e) {
  var requested=RequestedSections();if(requested.Count==0){MessageBox.Show(this,"Выберите хотя бы одну секцию.");return;}
  if(selectedFloors.Count==0){MessageBox.Show(this,"Выберите хотя бы один этаж.");return;}
  var keys=selectedFloors.Select(f=>f.Key).ToList();bool all=((FloorChoice)floorList.SelectedItem).Key=="*";controller.Submit(ui=>RunInRevit(requested,keys,all));
 }
 void RunInRevit(List<string> requestedSections,List<string> selectedKeys,bool all) {
  foreach(var b in buttons)b.Enabled=false;running=true;UseWaitCursor=true;status.Text="Проверка геометрии…";Refresh();
  var progress=new Form{Text="Проверка пересечений в секции",Width=420,Height=140,StartPosition=FormStartPosition.CenterParent,ControlBox=false,FormBorderStyle=FormBorderStyle.FixedDialog};
  var cancel=new Button{Text="Отменить проверку",Dock=DockStyle.Bottom,Height=32};bool cancelled=false;cancel.Click+=(s,args)=>{cancelled=true;cancel.Enabled=false;};
  progress.Controls.Add(new Label{Text="Идёт проверка текущей геометрии.\nИзменения инженерных сетей не выполняются.",Dock=DockStyle.Fill,Padding=new Padding(10)});progress.Controls.Add(cancel);progress.Show(this);progress.Refresh();
  try {
   var settings=Settings.Load(config);var document=app.ActiveUIDocument.Document;
   settings.SelectedLevelKeys=selectedKeys;
   settings.CheckAllFloors=all;
   var results=new List<CheckReport>();foreach(var requestedSection in requestedSections){if(cancelled)break;status.Text="Проверка секции "+requestedSection+" ("+(results.Count+1)+" из "+requestedSections.Count+")…";Refresh();
   string latest=Path.Combine(folder,"latest-bodies-"+Reporting.Safe(Identity.Model(document))+"-"+Reporting.Safe(requestedSection)+"-"+Floors.SelectionKey(Floors.Selected(document,settings))+".json");
   CheckReport previous=null;
   if(File.Exists(latest))try{previous=Json.Read<CheckReport>(File.ReadAllText(latest));}catch{}
   var result=Engine.Run(document,requestedSection,settings,previous,()=>{System.Windows.Forms.Application.DoEvents();return cancelled;});
   Reporting.Save(result,folder);if(!result.Cancelled)File.WriteAllText(latest,Json.Write(result));results.Add(result);if(result.Cancelled)break;}
   if(results.Count==0){SetMessage("Проверка отменена до начала проверки секций.");return;}
   report=BatchReports.Combine(results,requestedSections);reportPath=Reporting.Save(report,folder);
   progress.Close();progress.Dispose();LoadReport(report,reportPath);
  }catch(Exception ex){SetMessage("Ошибка проверки: "+ex.Message);}
  finally{if(!progress.IsDisposed){progress.Close();progress.Dispose();}running=false;}
 }
 public void LoadReport(CheckReport value,string path) {
   report=value;reportPath=path;addedSections.Clear();if(report.SelectedSections.Count>1){var available=section.Items.Cast<string>().Where(v=>v!=AllSections).ToList();if(available.Count==report.SelectedSections.Count&&available.All(report.SelectedSections.Contains))section.Text=AllSections;else{addedSections.AddRange(report.SelectedSections);section.Text="";}}else section.Text=report.Section;RenderSectionTags();
   UpdateMissingSystems(report);
   if(report.SelectedFloors.Count==1)floorList.SelectedItem=availableFloors.FirstOrDefault(f=>f.Key==report.SelectedFloors[0].Key);else if(report.SelectedFloors.Count>1)floorList.SelectedIndex=floorList.Items.Count-1;
   var rows=new List<ViewRow>();
   rows.AddRange(report.Remaining.Select(i=>new ViewRow(i,"Коллизия")));
   rows.AddRange(report.Unverified.Select(i=>new ViewRow(i,"Не проверено")));
   rows.AddRange(report.Touches.Select(i=>new ViewRow(i,"Касание")));
   allRows.Clear();allRows.AddRange(rows);expanded=-1;grid.Visible=false;categories.Controls.Remove(grid);categories.Controls.Clear();categoryButtons.Clear();
   BuildCategories();
   grid.DataSource=rows.Take(0).ToList();
   if(grid.Columns.Contains("Issue"))grid.Columns["Issue"].Visible=false;
   if(grid.Columns.Contains("Примечание"))grid.Columns["Примечание"].FillWeight=300;
   if(grid.Columns.Contains("Группа"))grid.Columns["Группа"].FillWeight=200;
   grid.Columns["Первый_элемент"].HeaderText="Первый элемент (красный)";grid.Columns["Первый_элемент"].FillWeight=300;
   grid.Columns["Второй_элемент"].HeaderText="Второй элемент (синий)";grid.Columns["Второй_элемент"].FillWeight=300;
   status.ForeColor=report.Status=="Проверка выполнена"?System.Drawing.Color.DarkGreen:System.Drawing.Color.DarkOrange;
   status.Text=report.Status+". Элементов: "+report.Inventory.Count+"; коллизий: "+report.Remaining.Count+"; условий полноты: "+report.Limitations.Count+". Кнопка «Полнота проверки» объясняет причины.";
 }
 void UpdateMissingSystems(CheckReport current){foreach(Control child in missingSystems.Controls.Cast<Control>().ToArray())child.Dispose();missingSystems.Controls.Clear();foreach(var text in MissingSystemMessages(current)){var label=new Label{Text=text,AutoSize=true,MaximumSize=new System.Drawing.Size(Math.Max(350,ClientSize.Width-30),0),ForeColor=System.Drawing.Color.FromArgb(190,0,0),Font=new System.Drawing.Font(Font,System.Drawing.FontStyle.Bold),Margin=new Padding(0,2,0,2)};missingSystems.Controls.Add(label);}missingSystems.Visible=missingSystems.Controls.Count>0;}
 internal static string[] MissingSystemMessages(CheckReport current){return MissingLinks.Messages(current);}
 void BuildCategories(){foreach(var button in categoryButtons)button.Dispose();categoryButtons.Clear();categories.Controls.Clear();for(int index=0;index<IssueCategories.Names.Length;index++){int selected=index;var header=new Button{Text=CategoryTitle(index,false),Tag=index,Width=Math.Max(400,categories.ClientSize.Width-30),Height=48,TextAlign=System.Drawing.ContentAlignment.MiddleLeft,Font=new System.Drawing.Font(Font,System.Drawing.FontStyle.Bold)};header.Click+=(s,e)=>ToggleCategory(selected);categoryButtons.Add(header);categories.Controls.Add(header);}}
 string CategoryTitle(int index,bool open){return (open?"▼ ":"▶ ")+IssueCategories.Names[index]+" — коллизий: "+allRows.Count(r=>r.Статус=="Коллизия"&&IssueCategories.Index(r.Issue)==index)+"; не проверено: "+allRows.Count(r=>r.Статус=="Не проверено"&&IssueCategories.Index(r.Issue)==index);}
 public void ToggleCategory(int index){if(index<0||index>=IssueCategories.Names.Length)return;bool close=expanded==index;expanded=close?-1:index;grid.Visible=false;categories.Controls.Remove(grid);foreach(var button in categoryButtons)button.Text=CategoryTitle((int)button.Tag,(int)button.Tag==expanded);if(close)return;var header=categoryButtons.FirstOrDefault(b=>(int)b.Tag==index);if(header==null)return;grid.DataSource=allRows.Where(r=>IssueCategories.Index(r.Issue)==index).ToList();grid.Width=header.Width;categories.Controls.Add(grid);categories.Controls.SetChildIndex(grid,categories.Controls.GetChildIndex(header)+1);grid.Visible=true;}
 public void SetBusy(bool busy){foreach(var b in buttons)b.Enabled=!busy;section.Enabled=!busy;sectionTags.Enabled=!busy;floorList.Enabled=!busy;UseWaitCursor=busy;}
 public void SetMessage(string text){status.Text=text;}
 void ShowCoverage(object sender,EventArgs e){if(report==null){SetMessage("Сначала выполните проверку.");return;}using(var form=new CoverageForm(report))form.ShowDialog(this);}
 void OpenReport(object sender,EventArgs e){if(reportPath!=null)Process.Start(new ProcessStartInfo(reportPath){UseShellExecute=true});}
 void SavePdf(object sender,EventArgs e){if(report==null){SetMessage("Сначала выполните проверку.");return;}using(var dialog=new SaveFileDialog{Title="Сохранить отчёт в PDF",Filter="PDF (*.pdf)|*.pdf",DefaultExt="pdf",AddExtension=true,FileName="Проверка_секции_"+(report.SelectedSections.Count>1?"нескольких_секций":Reporting.Safe(report.Section))+".pdf",OverwritePrompt=true})if(dialog.ShowDialog(this)==DialogResult.OK)try{UseWaitCursor=true;PdfReport.Save(report,dialog.FileName);SetMessage("PDF сохранён: "+dialog.FileName);}catch(Exception ex){MessageBox.Show(this,"Не удалось сохранить PDF: "+ex.Message);}finally{UseWaitCursor=false;}}
 void EditConfig(object sender,EventArgs e){Process.Start(new ProcessStartInfo("notepad.exe","\""+config+"\""){UseShellExecute=true});}
 void EditScope(object sender,EventArgs e) {
  if(report!=null&&report.SectionReports.Count>0){MessageBox.Show(this,String.Join(Environment.NewLine,report.SectionReports.Select(r=>"Секция "+r.Section+": "+r.ScopeSource)),"Границы выбранных секций");return;}
  if(report!=null&&Settings.Load(config).UseGridSectionBounds){MessageBox.Show(this,report.ScopeSource=="Отдельные объёмы выбранных этажей"?"Границы всех этажей определяются по секционным осям. Названия граничных осей указаны в отчёте для каждого этажа.":report.ScopeSource??"Контур по осям ещё не определён. Выполните проверку.","Границы секции по осям");return;}
  if(report!=null&&report.SelectedFloors.Count!=1){MessageBox.Show(this,"Для подтверждения границ выберите один этаж и выполните проверку. Контуры сохраняются отдельно для каждого этажа.");return;}
  if(report==null||report.ScopeMinMm==null){MessageBox.Show(this,"Сначала выполните предварительную проверку. Если границы не найдены, задайте полигон в настройках.");return;}
  var settings=Settings.Load(config);var floor=report.SelectedFloors.FirstOrDefault();var existing=settings.Scopes.FirstOrDefault(x=>x.Model==report.Model&&x.Section==report.Section&&(floor==null||x.LevelKey==floor.Key||String.IsNullOrEmpty(x.LevelKey)&&floor.IsBasement));
  using(var form=new ScopeForm(report,existing))if(form.ShowDialog(this)==DialogResult.OK) {
   form.Value.LevelKey=floor==null?null:floor.Key;settings.Scopes.RemoveAll(x=>x.Model==report.Model&&x.Section==report.Section&&(x.LevelKey==form.Value.LevelKey||floor!=null&&floor.IsBasement&&String.IsNullOrEmpty(x.LevelKey)));settings.Scopes.Add(form.Value);File.WriteAllText(config,Json.Write(settings));Run(sender,e);
  }
 }
 Issue Selected(){var row=grid.CurrentRow==null?null:grid.CurrentRow.DataBoundItem as ViewRow;return row==null?null:row.Issue;}
 void ShowIssue(object sender,EventArgs e) {
  var issue=Selected();if(issue==null||issue.A==null||issue.B==null){MessageBox.Show(this,"Выберите строку с двумя элементами.");return;}
  try{var settings=Settings.Load(config);var current=report;controller.Submit(ui=>ShowInRevit(ui,issue,current,settings));}catch(Exception ex){SetMessage(ex.Message);}
 }
 public void ShowInRevit(UIApplication ui,Issue issue,CheckReport current,Settings settings){var sectionReport=current.SectionReports.FirstOrDefault(r=>issue.Sections!=null&&issue.Sections.Contains(r.Section))??current;Visualization.Show(ui,issue,sectionReport,settings);SetMessage("Показана пара: "+issue.A.Group+" — ID "+issue.A.Id+" / "+issue.B.Group+" — ID "+issue.B.Id+". Список коллизий остаётся открыт. "+current.Status);}
 void Exclude(object sender,EventArgs e) {
  var issue=Selected();if(issue==null||issue.A==null||issue.B==null)return;
  var settings=Settings.Load(config);
  foreach(var selected in issue.Sections??new[]{report.Section})if(!settings.Exclusions.Any(x=>x.Model==report.Model&&x.Section==selected&&Identity.Pair(x.A,x.B)==issue.Key))settings.Exclusions.Add(new Exclusion{Model=report.Model,Section=selected,A=issue.A.Key,B=issue.B.Key,Reason="Исключено пользователем в интерфейсе Revit; не означает исправление"});
  File.WriteAllText(config,Json.Write(settings));Run(sender,e);
 }
 class ViewRow {
  public Issue Issue{get;set;}
  public string Статус{get;set;}public string Секции{get;set;}public string Этажи{get;set;}public string Группа{get;set;}public string Тип{get;set;}public string Первый_элемент{get;set;}public string Второй_элемент{get;set;}public string Примечание{get;set;}
  public ViewRow(Issue i,string state){Issue=i;Статус=state;Секции=String.Join(", ",i.Sections??new string[0]);Этажи=String.Join(", ",i.Floors??new string[0]);Группа=i.Group;Тип=i.Kind;Первый_элемент=Describe(i.A);Второй_элемент=Describe(i.B);Примечание=i.Reason;}
  static string Describe(ElementInfo e){if(e==null)return "—";return e.Group+" — ID "+e.Id+Environment.NewLine+e.Name+Environment.NewLine+"Система: "+(String.IsNullOrWhiteSpace(e.System)?"не назначена":e.System)+Environment.NewLine+"Файл: "+Path.GetFileName(e.File);}
 }
}
}
