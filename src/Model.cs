using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Reflection;
using System.Xml;
using System.Xml.Linq;
using System.ComponentModel;
[assembly: AssemblyTitle("启动哨兵")]
[assembly: AssemblyDescription("Windows 本地自启动只读监测")]
[assembly: AssemblyProduct("启动哨兵")]
[assembly: AssemblyVersion("1.1.2.0")]
[assembly: AssemblyFileVersion("1.1.2.0")]
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
namespace StartupGuard {
internal static class Util {
    public static readonly string Home=Portable.Resolve(AppDomain.CurrentDomain.BaseDirectory);
    public static readonly string Win=Environment.GetFolderPath(Environment.SpecialFolder.Windows);
    public static readonly string Sys=Environment.SystemDirectory;
    public static readonly string[] Sources={"注册表","启动文件夹","计划任务","系统服务","驱动程序","应用启动任务","WMI 订阅","系统登录","资源管理器扩展","组策略脚本"};
    public const string On="已启用", Disabled="已禁用", Conditional="条件触发", Unknown="待确认", Listed="已登记";
    public static string Time(){return DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");}
    public static bool Elevated(){using(var id=WindowsIdentity.GetCurrent())return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);}
    public static string Hash(string value){
        using(var h=SHA256.Create())return Convert.ToBase64String(h.ComputeHash(Encoding.UTF8.GetBytes(value??"")));
    }
    public static string Safe(string value){
        if(String.IsNullOrEmpty(value))return "";
        string s=Regex.Replace(value,@"(?i)((?:--?|/)?(?:password|passwd|pwd|secret|access[_-]?token|refresh[_-]?token|token|api[_-]?key|authorization|client[_-]?secret|cookie|sessionid)[""']?(?:\s*[=:]\s*|\s+)(?:Bearer\s+)?)(?:""[^""]*""|'[^']*'|[^\s&]+)","$1••••");
        s=Regex.Replace(s,@"(?i)(https?://)[^/ \t]+:[^/@ ]+@","$1••••@");
        s=Regex.Replace(s,@"(?i)(https?://[^\s?""']+)\?[^\s""']+","$1?••••");
        s=Regex.Replace(s,@"(?i)(?:eyJ[a-z0-9_-]{8,}\.[a-z0-9_-]{8,}\.[a-z0-9_-]{8,})","••••");
        return Regex.Replace(s,@"[\p{Cc}\u202a-\u202e\u2066-\u2069]"," ").Trim();
    }
    public static string Err(Exception e){
        if(e is UnauthorizedAccessException || e is System.Security.SecurityException || e.HResult==unchecked((int)0x80070005))return "权限不足";
        if(e is FileNotFoundException || e is DirectoryNotFoundException)return "未找到";
        return e.GetType().Name+" 0x"+e.HResult.ToString("X8");
    }
    public static string Clip(string t,int n){return String.IsNullOrEmpty(t)?"":t.Length>n?t.Substring(0,n-1)+"…":t;}
    public static string Join(params string[] p){return String.Join(" · ",p.Where(s=>!String.IsNullOrWhiteSpace(s)));}
    public static string Attr(XElement e,string a){return e==null?"":(string)e.Attribute(a)??"";}
    public static string Node(XElement e,string n){if(e==null)return "";var child=e.Elements().FirstOrDefault(x=>x.Name.LocalName==n);return child==null?"":child.Value.Trim();}
    public static XElement Xml(TextReader reader){
        using(var r=XmlReader.Create(reader,new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=8388608}))return XElement.Load(r);
    }
    public static bool Local(string s){
        if(String.IsNullOrWhiteSpace(s) || !Regex.IsMatch(s,@"^[a-zA-Z]:\\") || s.IndexOfAny(new[]{'"','*','?','<','>','|','\0'})>=0 || s.IndexOf(':',2)>=0)return false;
        try{var d=new DriveInfo(s.Substring(0,3));return d.DriveType==DriveType.Fixed;}catch{return false;}
    }
    public static string CleanPath(string raw){
        string p=Environment.ExpandEnvironmentVariables((raw??"").Trim(' ','\t','"'));
        if(p.StartsWith(@"\??\",StringComparison.OrdinalIgnoreCase)||p.StartsWith(@"\\?\",StringComparison.OrdinalIgnoreCase))p=p.Substring(4);
        if(p.StartsWith(@"\SystemRoot\",StringComparison.OrdinalIgnoreCase))p=Win+p.Substring(11);
        if(p.StartsWith(@"System32\",StringComparison.OrdinalIgnoreCase)||p.StartsWith(@"SysWOW64\",StringComparison.OrdinalIgnoreCase))p=Win+"\\"+p;
        if(p.StartsWith(@"\Windows\",StringComparison.OrdinalIgnoreCase))p=Path.GetPathRoot(Win).TrimEnd('\\')+p;
        if(Regex.IsMatch(p,@"(?i)^[\w.-]+\.(exe|dll|sys|com)$") && File.Exists(Path.Combine(Sys,p)))p=Path.Combine(Sys,p);
        if(Regex.IsMatch(p,@"(?i)^[\w.-]+\.(exe|dll|sys|com)$") && File.Exists(Path.Combine(Win,p)))p=Path.Combine(Win,p);
        return p;
    }
    public static string Target(string command){
        string t=(command??"").Trim();if(t=="")return "";
        if(t.StartsWith("\"")){int end=t.IndexOf('"',1);if(end>0)return CleanPath(t.Substring(1,end-1));}
        var m=Regex.Match(t,@"(?i)^(.+?\.(exe|com|bat|cmd|sys|dll|ps1|vbs|scr|js|msc))(?=\s|,|$)");
        return CleanPath(m.Success?m.Groups[1].Value:t.Split(new[]{' ','\t'},2)[0]);
    }
    public static string FileName(string s){try{return Path.GetFileName(s??"");}catch{return "";}}
    public static string NameOnly(string s){try{return Path.GetFileNameWithoutExtension(s??"");}catch{return "";}}
    public static string Dir(string s){try{return Path.GetDirectoryName(s??"")??"";}catch{return "";}}
    public static string Scope(bool user){return user?"当前用户":"所有用户";}
    public static readonly string[] Shared={"svchost","rundll32","powershell","pwsh","cmd","wscript","cscript","msiexec","taskhostw","regsvr32","dllhost","conhost","mmc","explorer","javaw","java","python","pythonw","node","update","updater","setup","mshta","sihost","winlogon","backgroundtaskhost","taskeng","runtimebroker"};
    public static bool SharedHost(string p){return Shared.Contains(NameOnly(p),StringComparer.OrdinalIgnoreCase);}
}
internal sealed class Entry {
    public string Id {get;set;} public string Source{get;set;} public string Name{get;set;} public string State{get;set;}
    public string When{get;set;} public string Origin{get;set;} public string Scope{get;set;} public string File{get;set;}
    public string Command{get;set;} public string Detail{get;set;} public string Mark{get;set;} public string Config{get;set;}
    public TaskFacts TaskRules{get;set;}
    public string First{get;set;} public string Changed{get;set;} public string Product{get;set;} public string Company{get;set;}
    public string Status{get;set;} public string Version{get;set;} public string Group{get;set;} public string GroupKey{get;set;}
    public bool Stale{get;set;} public bool Dormant{get;set;}
    public Entry Copy(){return (Entry)MemberwiseClone();}
    public static Entry Create(int src,string key,string name,string state,string when,string origin,string scope,string cmd,string file=null,string detail="",string extra=""){
        var p=Util.CleanPath(file??Util.Target(cmd));
        var row=new Entry{Id=Util.Hash(src+"|"+key.ToUpperInvariant()),Source=Util.Sources[src],Name=Util.Safe(name),State=state,When=Util.Safe(when),Origin=Util.Safe(origin),Scope=Util.Safe(scope),Command=Util.Safe(cmd),File=Util.Safe(p),Detail=Util.Safe(detail),Mark=Util.Hash(cmd+"|"+p),Config=Util.Hash(when+"|"+scope+"|"+extra),First="",Changed="",Product="",Company="",Version="",Status="",Group="",GroupKey=""};
        if(row.Name=="")row.Name="（默认值）";
        return row;
    }
    public string Hint(){
        if(Stale)return "来源暂时不可读，显示上次成功记录。";
        if(State==Util.Disabled)return "此入口处于禁用状态，同一软件可能还有其他入口。";
        if(Status=="目标未找到")return "本次未找到目标文件，可能已卸载、移动或暂不可用。";
        if(Source==Util.Sources[4]||Source==Util.Sources[7])return "系统启动相关组件，建议保留并核对发布者。";
        if(Source==Util.Sources[3])return "后台服务可能被其他组件依赖，请先核对服务用途。";
        if(Source==Util.Sources[8])return "已登记的外壳扩展，可能随资源管理器按需加载。";
        if(Source==Util.Sources[6])return "订阅只在满足事件条件时触发，未必随开机运行。";
        if(State==Util.Unknown)return "发现了配置，未能确认当前开关状态。";
        return "是否需要随系统启动取决于使用习惯。本工具仅观察配置。";
    }
    public string Search(){return String.Join(" ",new[]{Name,Product,Company,Source,File,Origin,Scope,When,Command,Group,Detail,State,Status});}
}
internal sealed class Coverage {
    public string Source{get;set;} public int Count{get;set;} public string Timing{get;set;} public string Last{get;set;}
    public string Note{get;set;} public string Issue{get;set;} public bool Partial{get;set;}
}
internal sealed class Batch{
    public int Index; public Dictionary<string,Entry> Items=new Dictionary<string,Entry>(); public Coverage Info=new Coverage();
    readonly HashSet<string> errors=new HashSet<string>(); public HashSet<string> Protected=new HashSet<string>(); public bool KeepAll;
    public Batch(int index,string note){Index=index;Info.Source=Util.Sources[index];Info.Note=note;Info.Last=Util.Time();Info.Issue="";Info.Timing="定期复核";}
    public void Add(Entry e){Items[e.Id]=e;}
    public void Warn(string message,bool protect=true){
        Info.Partial=true;
        if(protect)KeepAll=true;
        if(errors.Count<4 && errors.Add(message))Info.Issue=String.Join("  /  ",errors);
    }
    public void Error(string section,Exception e){Warn(section+" "+Util.Err(e));}
}
internal sealed class Change{
    public long Seq{get;set;} public string At{get;set;} public string Kind{get;set;} public Entry Before{get;set;} public Entry After{get;set;}
    public string Fields{get;set;} public string Reason{get;set;}
    public Entry Row(){return After??Before;}
}
internal sealed class Snapshot {
    public List<Entry> Items=new List<Entry>(); public List<Change> Log=new List<Change>(); public List<Coverage> Reports=new List<Coverage>();
    public DateTime LastScan; public int Duration; public string Reason=""; public bool First; public string Problem=""; public int NewCount;
    public string LastFull="";
}
}
