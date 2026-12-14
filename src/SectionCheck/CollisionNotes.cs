using System;
using System.Linq;
using System.Windows.Forms;
namespace SectionCheck {
public class CollisionNote {public string Model,Key,Status="Новая",Assignee="",Comment="",UpdatedUtc;}
public static class CollisionNotes {
 public static readonly string[] Statuses={"Новая","В работе","Согласовано","Устранена"};
 public static string Key(Issue issue){return issue.Key??(issue.A==null?null:issue.A.Key);}
 public static void Apply(CheckReport report,Settings settings){foreach(var issue in report.Remaining.Concat(report.Unverified).Concat(report.Touches).Concat(report.Resolved)){var note=settings.CollisionNotes.LastOrDefault(n=>n.Model==report.Model&&n.Key==Key(issue));issue.WorkflowStatus=note==null?"Новая":note.Status;issue.Assignee=note==null||!CollisionPresentation.Assignees.Contains(note.Assignee)?CollisionPresentation.DefaultAssignee(issue):note.Assignee;issue.Comment=note==null?"":note.Comment;issue.NoteUpdatedUtc=note==null?null:note.UpdatedUtc;}foreach(var section in report.SectionReports)Apply(section,settings);}
}
}
