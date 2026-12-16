using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
namespace SectionCheck {
internal sealed class CheckController : IExternalEventHandler,IDisposable {
 static readonly Dictionary<Document,CheckController> sessions=new Dictionary<Document,CheckController>();
 public static bool AnyBusy{get{return sessions.Values.Any(s=>s.IsBusy);}}
 public static int SessionCount{get{return sessions.Count;}}
 public static long LastOpenMilliseconds{get;private set;}
 readonly Document document;ExternalEvent externalEvent;Action<UIApplication> pending;bool disposed;
 public ProjectExclusionState SharedExclusions{get;private set;}
 public Settings ProjectSettings(string path){var settings=Settings.Load(path);ProjectExclusionData.Apply(settings,Identity.Model(document),SharedExclusions);return settings;}
 public void SaveProjectExclusions(Settings settings){SharedExclusions=ProjectExclusions.Write(document,SharedExclusions,ProjectExclusionData.Replace(SharedExclusions,Identity.Model(document),settings.Exclusions));}
 public int ImportProjectExclusions(string json){var next=ProjectExclusionData.Import(SharedExclusions,Identity.Model(document),json);int count=next.Decisions.Count-(SharedExclusions==null?0:SharedExclusions.Decisions.Count);if(count>0)SharedExclusions=ProjectExclusions.Write(document,SharedExclusions,next);return count;}
 public CheckForm Form {get;private set;}public bool IsBusy {get{return pending!=null||executing;}}bool executing;
 CheckController(Document doc){document=doc;}
 public static CheckController Open(UIApplication app,string configPath) {
  var startup=System.Diagnostics.Stopwatch.StartNew();
  EscapeReset.Start();
  var doc=app.ActiveUIDocument.Document;CheckController existing;
  if(sessions.TryGetValue(doc,out existing)&&!existing.Form.IsDisposed){existing.SharedExclusions=ProjectExclusions.Read(doc);existing.Form.RefreshProjectExclusions();if(existing.Form.WindowState==FormWindowState.Minimized)existing.Form.WindowState=FormWindowState.Normal;existing.Form.Show();existing.Form.Activate();WindowLayout.Restore(existing.Form);LastOpenMilliseconds=startup.ElapsedMilliseconds;return existing;}
  Visualization.Clear(doc);
  var controller=new CheckController(doc);try{controller.externalEvent=ExternalEvent.Create(controller);int migrated;controller.SharedExclusions=ProjectExclusions.MigrateLegacy(doc,Settings.Load(configPath),out migrated);
  controller.Form=new CheckForm(app,controller,configPath);sessions[doc]=controller;
  controller.Form.Show(new RevitOwner(app.MainWindowHandle));if(migrated>0)controller.Form.SetMessage("В модель перенесены общие исключения: "+migrated+". Сохраните модель; для передачи коллегам выполните синхронизацию. Основной файл автоматически не сохраняется.");LastOpenMilliseconds=startup.ElapsedMilliseconds;return controller;}catch{if(controller.Form!=null)controller.Form.Dispose();controller.Dispose();if(sessions.Count==0&&!Visualization.HasDisplay)EscapeReset.Stop();throw;}
 }
 public bool Submit(Action<UIApplication> action) {
  if(disposed||IsBusy)return false;pending=action;Form.SetBusy(true);
  try{var result=externalEvent.Raise();if(result==ExternalEventRequest.Accepted||result==ExternalEventRequest.Pending)return true;pending=null;Form.SetBusy(false);Form.SetMessage("Revit пока не принял команду. Повторите после завершения текущего действия.");return false;}
  catch(Exception ex){pending=null;Form.SetBusy(false);Form.SetMessage(ex.Message);return false;}
 }
 public void Execute(UIApplication app) {
  if(disposed||pending==null)return;var action=pending;pending=null;executing=true;
  try{if(!document.IsValidObject||app.ActiveUIDocument==null||!app.ActiveUIDocument.Document.Equals(document)){Form.SetMessage("Для этой проверки активируйте исходный проект Revit.");return;}SharedExclusions=ProjectExclusions.Read(document);action(app);}
  catch(Exception ex){Form.SetMessage("Не удалось выполнить команду: "+(ex.InnerException??ex).Message);}
  finally{executing=false;if(!Form.IsDisposed)Form.SetBusy(false);}
 }
 public void RequestClose(){if(disposed)return;if(IsBusy){Form.SetMessage("Дождитесь завершения команды или нажмите «Отменить проверку».");return;}Submit(ui=>{Visualization.Clear(document);Form.AllowClose=true;Form.Close();});}
 public string GetName(){return "Координация инженерных сетей";}
 public void Dispose(){if(disposed)return;disposed=true;pending=null;sessions.Remove(document);Visualization.Clear(document);if(externalEvent!=null){externalEvent.Dispose();externalEvent=null;}}
 public static void CloseAll(){foreach(var session in sessions.Values.ToList()){session.Form.AllowClose=true;session.Form.Close();session.Dispose();}sessions.Clear();}
 public static void DisplayError(Document doc,string error){CheckController session;if(sessions.TryGetValue(doc,out session)&&!session.Form.IsDisposed)session.Form.SetMessage(error);}
 public static void DisplayCleared(Document doc){CheckController session;if(sessions.TryGetValue(doc,out session)&&!session.Form.IsDisposed)session.Form.SetMessage("Подсветка сброшена клавишей Escape. Список коллизий сохранён.");}
 sealed class RevitOwner : IWin32Window {public IntPtr Handle{get;private set;}public RevitOwner(IntPtr handle){Handle=handle;}}
}
}
