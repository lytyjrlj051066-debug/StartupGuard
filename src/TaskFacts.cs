using System;
using System.Linq;
using System.Collections.Generic;
using System.Text;
using System.Xml.Linq;

namespace StartupGuard {
// The old Config hash remains available for the first comparison with a 1.1.x
// inventory. This section is saved only for scheduled tasks. No raw XML is stored.
internal sealed class TaskFacts {
    public const int Current = 1;
    public int Version {get;set;}
    public string Triggers {get;set;}
    public string Principal {get;set;}
    public string Actions {get;set;}
    public Dictionary<string,string> Settings {get;set;}
    public string[] Pending {get;set;}

    sealed class Rule {
        public readonly string Key,Label;
        public readonly bool DefaultValue;
        public Rule(string key,string label,bool value){Key=key;Label=label;DefaultValue=value;}
    }
    // Microsoft Task Scheduler settingsType schema, not the defaults of the UI.
    static readonly Rule[] Rules={
        new Rule("Hidden","隐藏任务",false),
        new Rule("DisallowStartIfOnBatteries","电池供电时禁止启动",true),
        new Rule("StopIfGoingOnBatteries","切换到电池时停止",true),
        new Rule("RunOnlyIfNetworkAvailable","仅联网时运行",false),
        new Rule("RunOnlyIfIdle","仅空闲时运行",false),
        new Rule("WakeToRun","唤醒运行",false),
        new Rule("StartWhenAvailable","错过后补运行",false),
        new Rule("AllowStartOnDemand","允许手动运行",true)
    };
    static bool? ParseValue(string text){
        switch(text.Trim().ToLowerInvariant()){
            case "1":case "true":return true;
            case "0":case "false":return false;
            default:return null;
        }
    }
    public static bool? Flag(XElement section,string name,bool fallback){
        if(section==null)return fallback;
        var nodes=section.Elements().Where(x=>x.Name.LocalName==name&&x.Name.Namespace==section.Name.Namespace).Take(2).ToList();
        if(nodes.Count==0)return fallback;
        if(nodes.Count>1||nodes[0].HasElements)return null;
        return ParseValue(nodes[0].Value);
    }

    static void Part(StringBuilder b,string value){
        b.Append(value.Length.ToString(System.Globalization.CultureInfo.InvariantCulture)).Append(':').Append(value);
    }
    static void AppendXml(StringBuilder b,XElement el,int depth){
        if(depth>128)throw new FormatException("任务嵌套层数超限。");
        b.Append('E');Part(b,el.Name.ToString());
        foreach(var attr in el.Attributes().Where(a=>!a.IsNamespaceDeclaration)
            .OrderBy(a=>a.Name.ToString(),StringComparer.Ordinal)){
            b.Append('A');Part(b,attr.Name.ToString());Part(b,attr.Value);
        }
        // Preserve action order, arguments, case and meaningful whitespace.
        // Whitespace-only XML indentation, comments and attribute order are ignored.
        foreach(var n in el.Nodes()){
            var child=n as XElement;
            if(child!=null){
                if(el.Name.LocalName.EndsWith("Trigger",StringComparison.Ordinal)&&
                   child.Name.LocalName=="Enabled"&&child.Name.Namespace==el.Name.Namespace&&
                   !child.HasAttributes&&!child.HasElements&&ParseValue(child.Value)==true)continue;
                AppendXml(b,child,depth+1);continue;
            }
            var text=n as XText;
            if(text==null||String.IsNullOrWhiteSpace(text.Value))continue;
            string value=text.Value;
            if(el.Name.LocalName=="Enabled"){
                bool? enabled=ParseValue(value);
                if(enabled.HasValue)value=enabled.Value?"true":"false";
            }
            b.Append('T');Part(b,value);
        }
        b.Append('/');
    }
    static string Key(XElement node){
        if(node==null)return "";
        var result=new StringBuilder();AppendXml(result,node,0);
        return Util.Hash(result.ToString());
    }
    public static TaskFacts Read(XElement triggers,XElement principal,XElement actions,XElement settings){
        var values=new Dictionary<string,string>();
        var pending=new List<string>();
        foreach(var rule in Rules){
            bool? flag=Flag(settings,rule.Key,rule.DefaultValue);
            if(flag.HasValue)values.Add(rule.Key,flag.Value?"开":"关");
            else pending.Add(rule.Key);
        }
        return new TaskFacts{Version=Current,Triggers=Key(triggers),Principal=Key(principal),
            Actions=Key(actions),Settings=values,Pending=pending.ToArray()};
    }
    string Value(string key){
        string result;
        return Settings!=null&&Settings.TryGetValue(key,out result)&&(result=="开"||result=="关")?result:null;
    }
    bool IsUnknown(string key){return Pending!=null && Array.IndexOf(Pending,key)>=0;}
    public string Describe(){
        return String.Join(" · ",Rules.Select(rule=>rule.Label+" "+(IsUnknown(rule.Key)?"待复核":Value(rule.Key)??"待复核")));
    }
    public static bool Usable(TaskFacts t){return t!=null&&t.Version==Current&&t.Settings!=null;}
    public static bool Same(TaskFacts a,TaskFacts b){
        if(a==b)return true;
        if(!Usable(a)||!Usable(b))return false;
        return a.Triggers==b.Triggers&&a.Principal==b.Principal&&a.Actions==b.Actions&&
            Rules.All(r=>a.Value(r.Key)==b.Value(r.Key)&&a.IsUnknown(r.Key)==b.IsUnknown(r.Key));
    }
    public static void Compare(Entry old,Entry now,List<string> fields){
        var a=old.TaskRules;var b=now.TaskRules;
        if(!Usable(a)||!Usable(b)){
            if(old.Config==now.Config)return;
            // The old hash already included the action. Don't describe one path
            // edit as an additional anonymous change of settings.
            if(old.When!=now.When)fields.Add("触发条件");
            else if(old.Scope!=now.Scope||old.Mark==now.Mark)fields.Add("配置或作用范围");
            return;
        }
        if(a.Triggers!=b.Triggers)fields.Add("触发条件");
        if(a.Principal!=b.Principal)fields.Add("任务账户或权限");
        if(a.Actions!=b.Actions&&old.Mark==now.Mark)fields.Add("执行配置");
        foreach(var rule in Rules){
            var before=a.Value(rule.Key);var after=b.Value(rule.Key);
            if(b.IsUnknown(rule.Key)){
                // Retain the last known value for comparison after read recovery.
                if(before!=null)b.Settings[rule.Key]=before;
            }else if(before!=null&&after!=null&&before!=after){
                fields.Add(rule.Label+"由"+before+"改为"+after);
            }
        }
    }
}
}
