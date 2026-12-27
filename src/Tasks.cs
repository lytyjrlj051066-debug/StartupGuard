using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using System.Runtime.InteropServices;
using Microsoft.Win32;
namespace StartupGuard {
internal sealed partial class Sources {
    static readonly string[] Notes={
        "本用户与计算机的 Run、RunOnce、RunOnceEx、登录策略和 32 位入口。开关按 StartupApproved 推断。",
        "本用户和公共启动目录。解析快捷方式，不运行文件，不跟随网络目标。",
        "由任务计划程序返回的开机、登录、会话及事件触发任务，包含可读的隐藏任务。排除纯定时任务。",
        "自动、延迟、启动依赖、服务事件触发及已禁用服务。排除无触发条件的普通手动服务。",
        "引导、系统、自动、按需和禁用的驱动。设备驱动是否加载取决于硬件与系统状态。",
        "当前账户可见的应用包启动声明。开关来自本机状态记录，无法核实时保留待确认。",
        "本机 root\\subscription 的永久事件绑定。仅登记触发条件，不执行脚本。",
        "Winlogon、用户初始化、登录脚本及 Session Manager 引导入口。",
        "本用户和计算机已批准的外壳扩展及阻止标记。登记不代表每次登录都会加载。",
        "本地组策略脚本清单及可见的开机、登录脚本注册项。不访问域服务器。"
    };
    public List<Batch> Scan(int mask){
        var list=new List<Batch>();var both=(mask&24)!=0;
        if(both)mask|=24;
        for(int n=0;n<10;n++){
            if((mask&(1<<n))==0)continue;
            var b=new Batch(n,Notes[n]);list.Add(b);
            try{
                switch(n){
                    case 0:RegistryItems(b);break;
                    case 1:Folders(b);break;
                    case 2:Tasks(b);if(!Util.Elevated())b.Warn("普通权限仅能枚举本账户可访问的任务，受保护任务可能缺失。",false);break;
                    case 3:var driver=new Batch(4,Notes[4]);list.Add(driver);
                        try{ServicesScan(b,driver);}catch(Exception e){driver.Error("驱动列表",e);throw;}
                        n++;break;
                    case 5:Packages(b);break;
                    case 6:Wmi(b);break;
                    case 7:Login(b);break;
                    case 8:Shell(b);break;
                    case 9:Scripts(b);break;
                }
            }catch(Exception ex){b.Error(b.Info.Source,ex);}
        }
        return list;
    }
    void Tasks(Batch b){
        object scheduler=null,folder=null;try{
            scheduler=Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service",true));
            ((dynamic)scheduler).Connect();
            folder=((dynamic)scheduler).GetFolder(@"\");WalkTasks(b,folder,0);
        }finally{Release(folder);Release(scheduler);}
    }
    void WalkTasks(Batch b,object folder,int depth){
        if(depth>32){b.Warn("部分任务目录过深");return;}
        object tasks=null,children=null;
        try{
            tasks=((dynamic)folder).GetTasks(1);int count=((dynamic)tasks).Count;
            for(int i=1;i<=count;i++){
                object task=null;string path="";
                try{
                    task=((dynamic)tasks)[i];path=((dynamic)task).Path;
                    string raw=((dynamic)task).Xml;
                    if(String.IsNullOrWhiteSpace(raw))throw new FormatException("未返回任务定义。");
                    if(raw.IndexOf("BootTrigger",StringComparison.OrdinalIgnoreCase)<0&&raw.IndexOf("LogonTrigger",StringComparison.OrdinalIgnoreCase)<0&&raw.IndexOf("EventTrigger",StringComparison.OrdinalIgnoreCase)<0&&raw.IndexOf("SessionStateChangeTrigger",StringComparison.OrdinalIgnoreCase)<0)continue;
                    var row=ParseTask(path,raw);
                    if(row!=null){
                        if(row.Stale||row.TaskRules.Pending.Length!=0)b.Warn("个别任务条件暂不可读，已标为待复核。",false);
                        b.Add(row);
                    }
                }catch(Exception ex){
                    if(path=="")b.Error("读取任务",ex);
                    else{b.Protected.Add(Util.Hash("2|"+path.ToUpperInvariant()));b.Warn("个别任务 "+Util.Err(ex),false);}
                }finally{Release(task);}
            }
        }catch(Exception ex){b.Error("任务列表",ex);}finally{Release(tasks);}
        try{
            children=((dynamic)folder).GetFolders(0);int count=((dynamic)children).Count;
            for(int j=1;j<=count;j++){
                object child=null;try{child=((dynamic)children)[j];WalkTasks(b,child,depth+1);}catch(Exception e){b.Error("任务子目录",e);}finally{Release(child);}
            }
        }catch(Exception e){b.Error("任务目录",e);}finally{Release(children);}
    }
    static string Delay(string s){
        if(s=="")return "";try{var t=System.Xml.XmlConvert.ToTimeSpan(s);if(t.TotalSeconds<=0)return "";
            return "延迟 "+(t.TotalSeconds<60?t.TotalSeconds.ToString("0.#")+" 秒":t.TotalMinutes.ToString("0.#")+" 分钟");}catch{return s;}
    }
    public static Entry ParseTask(string path,string raw){
        XElement root;using(var r=new StringReader(raw))root=Util.Xml(r);
        var triggers=root.Elements().FirstOrDefault(t=>t.Name.LocalName=="Triggers");if(triggers==null)return null;
        List<string> names=new List<string>(),details=new List<string>(),cmds=new List<string>();bool any=false,direct=false,incomplete=false;
        foreach(var t in triggers.Elements()){
            string type=t.Name.LocalName;
            var name=type=="BootTrigger"?"开机时":type=="LogonTrigger"?"登录时":type=="EventTrigger"?"事件触发":type=="SessionStateChangeTrigger"?"会话变化":"";
            if(name=="")continue;
            bool? activeFlag=TaskFacts.Flag(t,"Enabled",true);
            if(!activeFlag.HasValue)incomplete=true;
            bool active=activeFlag==true;
            if(active){any=true;if(type=="BootTrigger"||type=="LogonTrigger")direct=true;}
            names.Add(Util.Join(name,Delay(Util.Node(t,"Delay")),!activeFlag.HasValue?"待复核":active?"":"已停用"));
            string more=Util.Join(Util.Node(t,"UserId"),Util.Node(t,"StateChange"),Util.Node(t,"Subscription"));
            if(more!="")details.Add(more);
        }
        if(names.Count==0)return null;
        var settings=root.Elements().FirstOrDefault(t=>t.Name.LocalName=="Settings");
        bool? enabledFlag=TaskFacts.Flag(settings,"Enabled",true);
        if(!enabledFlag.HasValue)incomplete=true;
        bool enabled=enabledFlag==true;
        var actions=root.Elements().FirstOrDefault(t=>t.Name.LocalName=="Actions");
        string file="";
        if(actions!=null)foreach(var a in actions.Elements()){
            string cmd=Util.Node(a,"Command"),args=Util.Node(a,"Arguments");
            if(cmd!=""){
                if(cmds.Count==0)file=Util.CleanPath(cmd);
                cmds.Add(("\""+cmd.Trim('"')+"\" "+args).Trim());
            }else{
                string cls=Util.Node(a,"ClassId");cmds.Add(Util.Join(a.Name.LocalName,cls,Util.Node(a,"Data")));
                Guid g;if(cmds.Count==1&&Guid.TryParse(cls,out g))try{using(var key=Registry.ClassesRoot.OpenSubKey(@"CLSID\"+cls+@"\InprocServer32"))file=Val(key,"");}catch{}
            }
        }
        var principal=root.Descendants().FirstOrDefault(t=>t.Name.LocalName=="Principal");
        string account=Util.Join(Util.Node(principal,"UserId"),Util.Node(principal,"GroupId"));
        if(account=="S-1-5-18")account="SYSTEM";else if(account=="S-1-5-32-545")account="Users";
        string state=incomplete?Util.Unknown:!enabled||!any?Util.Disabled:direct?Util.On:Util.Conditional;
        string when=String.Join("、",names.Distinct());
        string extra=triggers.ToString(SaveOptions.DisableFormatting)+(principal==null?"":principal.ToString(SaveOptions.DisableFormatting))
                     +(actions==null?"":actions.ToString(SaveOptions.DisableFormatting));
        var facts=TaskFacts.Read(triggers,principal,actions,settings);
        var desc=Util.Join(facts.Describe(),String.Join(" / ",details.Distinct()),"已列出启动与事件条件");
        var row=Entry.Create(2,path,Util.FileName(path),state,when,"任务计划程序  "+path,account==""?"任务账户":account,String.Join("  |  ",cmds),file,desc,extra);
        row.TaskRules=facts;row.Stale=incomplete;
        return row;
    }
}
}
