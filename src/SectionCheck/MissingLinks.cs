using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
namespace SectionCheck {
internal static class MissingLinks {
 static string FileName(LinkInfo link){if(!String.IsNullOrWhiteSpace(link.FilePath))return Path.GetFileName(link.FilePath);var match=Regex.Match(link.Name??"",@".+?\.rvt",RegexOptions.IgnoreCase);return match.Success?match.Value:link.Name??"Неизвестная связь";}
 static string Prefix(LinkInfo link){return Regex.Match(FileName(link),@"^[А-ЯЁA-Z]+\d*",RegexOptions.IgnoreCase).Value.ToUpperInvariant();}
 static string Meaning(string prefix){if(prefix.StartsWith("ОВ"))return "отопление и вентиляция";if(prefix=="ВК")return "водоснабжение и канализация";if(prefix=="АР")return "архитектурные решения";if(prefix=="КЖ")return "железобетонные конструкции";if(prefix=="КМ")return "металлические конструкции";if(prefix=="ЭО"||prefix=="ЭОМ")return "электрооборудование";return null;}
 static bool Matches(string group,string prefix){return group==Groups.Heating||group==Groups.Ducts?prefix.StartsWith("ОВ"):group==Groups.Water||group==Groups.Sewer?prefix=="ВК":group==Groups.Trays&&(prefix=="ЭО"||prefix=="ЭОМ");}
 public static string[] Messages(CheckReport report){var loaded=new HashSet<string>(report.Links.Where(l=>l.Model!=null).Select(FileName),StringComparer.OrdinalIgnoreCase);var absent=report.Links.Where(l=>l.Model==null&&!loaded.Contains(FileName(l))).ToList();var needed=absent.Where(l=>l.RequiredForHost).ToList();var fallback=new List<string>();
  var loadedPrefixes=new HashSet<string>(report.Links.Where(l=>l.Model!=null).Select(Prefix),StringComparer.OrdinalIgnoreCase);
  foreach(var group in report.CoverageIssues.Where(i=>i.Code!=null&&i.Code.StartsWith("group_missing_",StringComparison.Ordinal)).Select(i=>i.Code.Substring(14)).Distinct()){var candidates=absent.Where(l=>Matches(group,Prefix(l))&&!loadedPrefixes.Contains(Prefix(l))).ToList();if(candidates.Count>0)needed.AddRange(candidates);else fallback.Add("Не найдена связь раздела «"+group+"» (название файла не определено)");}
  return needed.GroupBy(FileName,StringComparer.OrdinalIgnoreCase).Select(g=>{var file=FileName(g.First());var meaning=Meaning(Prefix(g.First()));return "Отсутствует связь "+file+(meaning==null?"":" ("+meaning+")");}).Concat(fallback).Concat(report.CoverageIssues.Where(i=>i.Code!=null&&i.Code.StartsWith("zone_",StringComparison.Ordinal)).Select(i=>i.Description)).Distinct().ToArray();
 }
}
}
