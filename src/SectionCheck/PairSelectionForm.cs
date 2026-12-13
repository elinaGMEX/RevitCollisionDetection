using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
namespace SectionCheck {
internal sealed class PairSelectionForm:Form {
 readonly CheckedListBox list=new CheckedListBox{Dock=DockStyle.Fill,CheckOnClick=true};
 public List<string> Value{get;private set;}
 public PairSelectionForm(Settings settings){Text="Пары проверяемых систем";Width=660;Height=650;StartPosition=FormStartPosition.CenterParent;var selected=SystemPairs.Selected(settings);foreach(var pair in SystemPairs.All)list.Items.Add(pair,selected.Contains(pair));var actions=new FlowLayoutPanel{Dock=DockStyle.Bottom,AutoSize=true};var all=new Button{Text="Выбрать все",AutoSize=true};var none=new Button{Text="Снять все",AutoSize=true};var save=new Button{Text="Применить",AutoSize=true};var cancel=new Button{Text="Отмена",DialogResult=DialogResult.Cancel,AutoSize=true};all.Click+=(s,e)=>{for(int i=0;i<list.Items.Count;i++)list.SetItemChecked(i,true);};none.Click+=(s,e)=>{for(int i=0;i<list.Items.Count;i++)list.SetItemChecked(i,false);};save.Click+=(s,e)=>{Value=list.CheckedItems.Cast<string>().ToList();if(Value.Count==0){MessageBox.Show(this,"Выберите хотя бы одну пару систем.");return;}DialogResult=DialogResult.OK;};actions.Controls.AddRange(new Control[]{all,none,save,cancel});Controls.Add(list);Controls.Add(actions);CancelButton=cancel;}
}
}
