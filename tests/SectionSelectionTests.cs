using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using SectionCheck;
class SectionSelectionTests {
 static void Main(string[] args){AppDomain.CurrentDomain.AssemblyResolve+=(sender,e)=>{string path=Path.Combine(args[0],new AssemblyName(e.Name).Name+".dll");return File.Exists(path)?Assembly.LoadFrom(path):null;};Run();}
 static void Assert(bool condition,string name){if(!condition)throw new Exception(name);}
 static Issue Pair(string key){return new Issue{Key=key,Kind="Тело — тело",Group="Водопровод — Водопровод",Floors=new[]{"Подвал"},A=new ElementInfo{Key="a"},B=new ElementInfo{Key="b"}};}
 static CheckReport Report(string section){return new CheckReport{Section=section,Model="test-model",ScopeConfirmed=true,Status="Проверка выполнена",Remaining=new List<Issue>{Pair("shared")},Inventory=new List<ElementInfo>{new ElementInfo{Key="a"}},SelectedFloors=new List<FloorChoice>{new FloorChoice{Key="basement",Name="Подвал"}}};}
 [MethodImpl(MethodImplOptions.NoInlining)] static void Run(){
  Assert(SectionSelection.Resolve("2",new[]{"11","2"},new string[0]).SequenceEqual(new[]{"2","11"}),"Add, deduplicate and sort sections");
  Assert(SectionSelection.Resolve("Все секции",new[]{"99"},new[]{"11","1","2"}).SequenceEqual(new[]{"1","2","11"}),"All sections uses the full catalog");
  Assert(SectionSelection.Resolve("",new string[0],new[]{"1"}).Count==0,"Empty selection must not mean all sections");
  var first=Report("1");var second=Report("2");second.Remaining.Add(Pair("other"));second.Resolved.Add(Pair("shared"));
  var merged=BatchReports.Combine(new List<CheckReport>{first,second},new List<string>{"1","2"});
  Assert(merged.Remaining.Count==2&&merged.Inventory.Count==1,"Shared boundary pairs and inventory are deduplicated");
  Assert(merged.Remaining.First(i=>i.Key=="shared").Sections.SequenceEqual(new[]{"1","2"}),"Shared pair keeps both sections");
  Assert(first.Remaining[0].Sections.SequenceEqual(new[]{"1"}),"Combining does not merge individual report membership");
  Assert(merged.Resolved.Count==0,"Active pair is never reported as resolved");
  Assert(merged.SectionReports.Count==2&&merged.Status=="Проверка выполнена","Individual scopes remain available for plan display");
  var roundtrip=Json.Read<CheckReport>(Json.Write(merged));Assert(roundtrip.SectionReports.Count==2&&roundtrip.Remaining.Count==2,"Batch report serialization");
  var partial=BatchReports.Combine(new List<CheckReport>{Report("1")},new List<string>{"1","2"});
  Assert(partial.Cancelled&&!partial.ScopeConfirmed&&partial.Status!="Проверка выполнена"&&partial.Limitations.Any(s=>s.Contains("2")),"Unvisited section prevents a complete result");
  Assert(BatchReports.Combine(new List<CheckReport>{first},new List<string>{"1"})==first,"Single section preserves existing behavior");
  Console.WriteLine("Section selection and batch reports: 11 checks passed.");
 }
}
