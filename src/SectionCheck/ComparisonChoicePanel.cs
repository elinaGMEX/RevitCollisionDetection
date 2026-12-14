using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
namespace SectionCheck {
internal sealed class ComparisonChoicePanel:UserControl {
 readonly ModelSourceSnapshot snapshot;readonly Settings settings;
 readonly CheckedListBox models=new CheckedListBox{Dock=DockStyle.Fill,CheckOnClick=true,HorizontalScrollbar=true,Name="ComparisonModels",AccessibleName="Модели набора для сравнения"};
 readonly CheckedListBox systems=new CheckedListBox{Dock=DockStyle.Fill,CheckOnClick=true,HorizontalScrollbar=true,Name="SystemComparisons",AccessibleName="Обязательные сравнения инженерных систем"};
 readonly DataGridView grid=new DataGridView{Dock=DockStyle.Fill,Name="ModelComparisons",AutoGenerateColumns=false,AllowUserToAddRows=false,AllowUserToDeleteRows=false,RowHeadersVisible=false,AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.Fill,AutoSizeRowsMode=DataGridViewAutoSizeRowsMode.AllCells,BindingContext=new BindingContext()};
 readonly Label counts=new Label{Dock=DockStyle.Fill,AutoSize=true};BindingList<ModelComparisonRule> rows;bool updating;
 public event EventHandler SelectionChanged;
 public ComparisonChoicePanel(ModelSourceSnapshot source,Settings options){snapshot=source;settings=options;Dock=DockStyle.Fill;
  var layout=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=2,RowCount=2,Padding=new Padding(8)};layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,62));layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,38));layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));
  var explanation=new Label{AutoSize=true,Dock=DockStyle.Fill,Text="По умолчанию отмечены все обязательные сравнения. Выберите две, три или несколько моделей набора — их пары отметятся автоматически. Затем можно уточнить отдельные пары связей и систем. Одинаковый файл в паре — проверка внутри модели. Проверяются поддерживаемые инженерные группы и назначенные свободные зоны."};layout.Controls.Add(explanation,0,0);layout.SetColumnSpan(explanation,2);
  var linksGroup=new GroupBox{Text="Связи и их сравнения",Dock=DockStyle.Fill};var links=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=4};links.RowStyles.Add(new RowStyle(SizeType.Absolute,135));links.RowStyles.Add(new RowStyle(SizeType.AutoSize));links.RowStyles.Add(new RowStyle(SizeType.Percent,100));links.RowStyles.Add(new RowStyle(SizeType.AutoSize));links.Controls.Add(models,0,0);var linkActions=new FlowLayoutPanel{AutoSize=true,Dock=DockStyle.Fill};linkActions.Controls.Add(UxDialog.Button("Выбрать все",(s,e)=>SelectAllModels(true)));linkActions.Controls.Add(UxDialog.Button("Снять все",(s,e)=>SelectAllModels(false)));linkActions.Controls.Add(UxDialog.Button("Только между моделями",(s,e)=>{foreach(var row in rows)if(row.Available&&row.FirstKey==row.SecondKey)row.Enabled=false;ResetRows();}));links.Controls.Add(linkActions,0,1);
  grid.Columns.Add(new DataGridViewCheckBoxColumn{DataPropertyName="Enabled",HeaderText="Выбор",FillWeight=22});grid.Columns.Add(new DataGridViewTextBoxColumn{DataPropertyName="FirstLabel",HeaderText="Первая модель",ReadOnly=true,FillWeight=58});grid.Columns.Add(new DataGridViewTextBoxColumn{DataPropertyName="SecondLabel",HeaderText="Вторая модель",ReadOnly=true,FillWeight=58});grid.Columns.Add(new DataGridViewTextBoxColumn{DataPropertyName="State",HeaderText="Состояние",ReadOnly=true,FillWeight=50});grid.DefaultCellStyle.WrapMode=DataGridViewTriState.True;links.Controls.Add(grid,0,2);links.Controls.Add(counts,0,3);linksGroup.Controls.Add(links);layout.Controls.Add(linksGroup,0,1);
  var systemGroup=new GroupBox{Text="Обязательные сравнения инженерных систем",Dock=DockStyle.Fill};var systemActions=new FlowLayoutPanel{AutoSize=true,Dock=DockStyle.Top};systemActions.Controls.Add(UxDialog.Button("Все обязательные",(s,e)=>SelectAllSystems(true)));systemActions.Controls.Add(UxDialog.Button("Снять все",(s,e)=>SelectAllSystems(false)));systemGroup.Controls.Add(systems);systemGroup.Controls.Add(systemActions);layout.Controls.Add(systemGroup,1,1);Controls.Add(layout);
  updating=true;foreach(var model in snapshot.Sources.Where(s=>s.Available).OrderBy(s=>s.File,StringComparer.OrdinalIgnoreCase))models.Items.Add(model,true);foreach(var pair in SystemPairs.All)systems.Items.Add(pair,true);updating=false;
  models.ItemCheck+=(s,e)=>{if(updating||rows==null)return;var selected=new HashSet<string>();for(int i=0;i<models.Items.Count;i++)if(i==e.Index?e.NewValue==CheckState.Checked:models.GetItemChecked(i))selected.Add(((ModelSource)models.Items[i]).Key);ApplyModelSet(selected);};
  systems.ItemCheck+=(s,e)=>{if(!updating)BeginRefresh();};grid.CurrentCellDirtyStateChanged+=(s,e)=>{if(grid.IsCurrentCellDirty)grid.CommitEdit(DataGridViewDataErrorContexts.Commit);};grid.CellValueChanged+=(s,e)=>{if(!updating&&e.RowIndex>=0){updating=true;rows.ResetItem(e.RowIndex);StyleRows();updating=false;Changed();}};
 }
 void BeginRefresh(){if(IsHandleCreated)BeginInvoke(new Action(()=>{if(!IsDisposed)Changed();}));else Changed();}
 public void Rebuild(IDictionary<string,string> choices){var previous=rows==null?null:rows.ToDictionary(r=>ComparisonSelection.Key(r.FirstKey,r.SecondKey),r=>r.Enabled);updating=true;var values=ComparisonSelection.Build(snapshot,settings,choices,false);if(previous!=null)foreach(var row in values){bool enabled;if(previous.TryGetValue(ComparisonSelection.Key(row.FirstKey,row.SecondKey),out enabled))row.Enabled=enabled;}rows=new BindingList<ModelComparisonRule>(values);grid.DataSource=rows;StyleRows();updating=false;Changed();}
 void StyleRows(){for(int i=0;i<rows.Count&&i<grid.Rows.Count;i++){grid.Rows[i].Cells[0].ReadOnly=!rows[i].Available;grid.Rows[i].DefaultCellStyle.ForeColor=rows[i].Available&&(!rows[i].Mandatory||rows[i].Enabled)?SystemColors.ControlText:Color.DarkRed;}}
 void ResetRows(){updating=true;rows.ResetBindings();StyleRows();updating=false;Changed();}
 void ApplyModelSet(HashSet<string> selected){foreach(var row in rows)row.Enabled=!row.Available||selected.Contains(row.FirstKey)&&selected.Contains(row.SecondKey);ResetRows();}
 void SelectAllModels(bool value){updating=true;for(int i=0;i<models.Items.Count;i++)models.SetItemChecked(i,value);updating=false;ApplyModelSet(new HashSet<string>(models.CheckedItems.Cast<ModelSource>().Select(s=>s.Key)));}
 void SelectAllSystems(bool value){updating=true;for(int i=0;i<systems.Items.Count;i++)systems.SetItemChecked(i,value);updating=false;Changed();}
 void Changed(){if(rows!=null)counts.Text="Связи: "+rows.Count(r=>r.Enabled&&r.Available)+" из "+rows.Count(r=>r.Available)+" доступных пар. Системы: "+systems.CheckedItems.Count+" из "+systems.Items.Count+". Неполный выбор разрешён.";var handler=SelectionChanged;if(handler!=null)handler(this,EventArgs.Empty);}
 public List<ModelComparisonRule> SelectedModels(){grid.EndEdit();return rows.ToList();}
 public List<string> SelectedSystems(){return systems.CheckedItems.Cast<string>().ToList();}
}
}
